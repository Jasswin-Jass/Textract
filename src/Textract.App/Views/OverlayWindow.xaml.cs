using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Textract.App.Capture;
using Textract.App.Native;
using Textract.App.Ocr;
using Textract.Core.Models;
using Textract.Core.Text;

namespace Textract.App.Views;

public sealed record OverlayCopyResult(
    bool Copied,
    string Text,
    int WordCount,
    int LineCount);

public partial class OverlayWindow : Window
{
    private enum OverlayStage
    {
        SelectingArea,
        RecognizingArea,
        SelectingText
    }

    private readonly CapturedFrame _frame;
    private readonly RapidOcrService _ocr;
    private readonly AppSettings _settings;

    private OverlayStage _stage = OverlayStage.SelectingArea;
    private CancellationTokenSource? _ocrCts;

    private bool _isDrawingArea;
    private System.Windows.Point _areaStartCanvas;
    private Rect _areaCanvas;
    private PixelRect _areaImage;

    private OcrDocument? _document;
    private SelectionEngine? _selection;
    private bool _isDraggingText;
    private DateTime _lastClickTime;
    private int _clickCount;
    private int _lastClickWordIdx = -1;

    private readonly SolidColorBrush _wordTint = CreateFrozenBrush(System.Windows.Media.Color.FromArgb(26, 255, 255, 255));
    private readonly SolidColorBrush _wordStroke = CreateFrozenBrush(System.Windows.Media.Color.FromArgb(62, 255, 255, 255));
    private readonly SolidColorBrush _selFill = CreateFrozenBrush(System.Windows.Media.Color.FromArgb(105, 43, 125, 233));
    private readonly SolidColorBrush _selStroke = CreateFrozenBrush(System.Windows.Media.Color.FromArgb(225, 92, 160, 248));

    public OverlayCopyResult Result { get; private set; } = new(false, string.Empty, 0, 0);

    public OverlayWindow(CapturedFrame frame, RapidOcrService ocr, AppSettings settings)
    {
        InitializeComponent();
        _frame = frame;
        _ocr = ocr;
        _settings = settings;
        FrameImage.Source = frame.DisplayBitmap;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += (_, _) => _ocrCts?.Cancel();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var mon = _frame.Monitor;

        // Position in exact physical pixels so mixed-DPI monitors line up 1:1.
        Win32Interop.SetWindowPos(
            hwnd,
            Win32Interop.HWND_TOPMOST,
            mon.Left,
            mon.Top,
            mon.Width,
            mon.Height,
            Win32Interop.SWP_SHOWWINDOW);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32Interop.SetForegroundWindow(hwnd);
        Activate();
        InteractionCanvas.Focus();
        Keyboard.Focus(InteractionCanvas);
        UpdateFullDimBounds();

        if (_frame.LikelyBlackOrDrm)
        {
            PromptBar.Visibility = Visibility.Collapsed;
            NoticeTitle.Text = "Protected or blank screen";
            NoticeBody.Text = "Windows returned a black frame. DRM-protected video apps (like Netflix or Prime Video) block screen capture at the OS level.";
            NoticeCard.Visibility = Visibility.Visible;
        }
    }

    private double ScaleX => _frame.Image.Width > 0 ? InteractionCanvas.ActualWidth / _frame.Image.Width : 1.0;
    private double ScaleY => _frame.Image.Height > 0 ? InteractionCanvas.ActualHeight / _frame.Image.Height : 1.0;

    private System.Windows.Point CanvasToImage(System.Windows.Point pt) =>
        new(pt.X / Math.Max(0.0001, ScaleX), pt.Y / Math.Max(0.0001, ScaleY));

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateFullDimBounds();
        if (!_areaCanvas.IsEmpty)
        {
            UpdateCutoutDim(_areaCanvas);
            PositionAreaToolbar();
            RenderWordHighlights();
            RenderSelection();
        }
    }

    private void UpdateFullDimBounds()
    {
        FullDim.Width = Math.Max(0, InteractionCanvas.ActualWidth);
        FullDim.Height = Math.Max(0, InteractionCanvas.ActualHeight);
        Canvas.SetLeft(FullDim, 0);
        Canvas.SetTop(FullDim, 0);
    }

    private void UpdateCutoutDim(Rect r)
    {
        double cw = Math.Max(0, InteractionCanvas.ActualWidth);
        double ch = Math.Max(0, InteractionCanvas.ActualHeight);

        FullDim.Visibility = Visibility.Collapsed;
        DimTop.Visibility = Visibility.Visible;
        DimBottom.Visibility = Visibility.Visible;
        DimLeft.Visibility = Visibility.Visible;
        DimRight.Visibility = Visibility.Visible;
        AreaBorder.Visibility = Visibility.Visible;

        double left = Math.Clamp(r.Left, 0, cw);
        double top = Math.Clamp(r.Top, 0, ch);
        double right = Math.Clamp(r.Right, 0, cw);
        double bottom = Math.Clamp(r.Bottom, 0, ch);

        SetRect(DimTop, 0, 0, cw, top);
        SetRect(DimBottom, 0, bottom, cw, Math.Max(0, ch - bottom));
        SetRect(DimLeft, 0, top, left, Math.Max(0, bottom - top));
        SetRect(DimRight, right, top, Math.Max(0, cw - right), Math.Max(0, bottom - top));
        SetRect(AreaBorder, left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private static void SetRect(System.Windows.Shapes.Rectangle rect, double x, double y, double w, double h)
    {
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        rect.Width = Math.Max(0, w);
        rect.Height = Math.Max(0, h);
    }

    private void PositionSizeLabel(Rect r)
    {
        SizeLabelText.Text = $"{(int)Math.Round(r.Width / ScaleX)} × {(int)Math.Round(r.Height / ScaleY)}";
        SizeLabel.Visibility = Visibility.Visible;
        SizeLabel.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double lx = Math.Clamp(r.Left, 6, Math.Max(6, InteractionCanvas.ActualWidth - SizeLabel.DesiredSize.Width - 6));
        double ly = r.Top >= SizeLabel.DesiredSize.Height + 10 ? r.Top - SizeLabel.DesiredSize.Height - 6 : r.Bottom + 6;
        Canvas.SetLeft(SizeLabel, lx);
        Canvas.SetTop(SizeLabel, ly);
    }

    private void PositionAreaToolbar()
    {
        if (_areaCanvas.IsEmpty)
        {
            AreaToolbar.Visibility = Visibility.Collapsed;
            return;
        }

        AreaToolbar.Visibility = Visibility.Visible;
        AreaToolbar.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double tw = AreaToolbar.DesiredSize.Width;
        double th = AreaToolbar.DesiredSize.Height;
        double cw = InteractionCanvas.ActualWidth;
        double ch = InteractionCanvas.ActualHeight;

        double left = Math.Clamp(_areaCanvas.Right - tw, 10, Math.Max(10, cw - tw - 10));
        double top;
        if (_areaCanvas.Bottom + th + 10 <= ch)
            top = _areaCanvas.Bottom + 8;
        else if (_areaCanvas.Top - th - 10 >= 0)
            top = _areaCanvas.Top - th - 8;
        else
            top = Math.Max(10, ch - th - 12);

        Canvas.SetLeft(AreaToolbar, left);
        Canvas.SetTop(AreaToolbar, top);
    }

    private void ResetToAreaSelection()
    {
        _ocrCts?.Cancel();
        _stage = OverlayStage.SelectingArea;
        _isDrawingArea = false;
        _isDraggingText = false;
        _areaCanvas = Rect.Empty;
        _areaImage = default;
        _document = null;
        _selection = null;

        WordPillsLayer.Children.Clear();
        SelectionLayer.Children.Clear();
        DimTop.Visibility = Visibility.Collapsed;
        DimBottom.Visibility = Visibility.Collapsed;
        DimLeft.Visibility = Visibility.Collapsed;
        DimRight.Visibility = Visibility.Collapsed;
        AreaBorder.Visibility = Visibility.Collapsed;
        AreaToolbar.Visibility = Visibility.Collapsed;
        SizeLabel.Visibility = Visibility.Collapsed;
        FullDim.Visibility = Visibility.Visible;
        PromptBar.Visibility = Visibility.Visible;
        InteractionCanvas.Cursor = System.Windows.Input.Cursors.Cross;
    }

    private async void BeginOcrForAreaAsync(Rect canvasRect)
    {
        _ocrCts?.Cancel();
        var cts = new CancellationTokenSource();
        _ocrCts = cts;

        _stage = OverlayStage.RecognizingArea;
        _areaCanvas = canvasRect;
        var p1 = CanvasToImage(canvasRect.TopLeft);
        var p2 = CanvasToImage(canvasRect.BottomRight);
        _areaImage = PixelRect.FromPoints(p1.X, p1.Y, p2.X, p2.Y).ClampTo(_frame.Image.Width, _frame.Image.Height);

        WordPillsLayer.Children.Clear();
        SelectionLayer.Children.Clear();
        SizeLabel.Visibility = Visibility.Collapsed;
        PromptBar.Visibility = Visibility.Collapsed;
        AreaStatusText.Text = "Reading…";
        SelectAllBtn.IsEnabled = false;
        CopyBtn.IsEnabled = false;
        CopyBtn.Content = "Copy all";
        InteractionCanvas.Cursor = System.Windows.Input.Cursors.Wait;
        PositionAreaToolbar();

        try
        {
            var doc = await _ocr.RecognizeRegionAsync(_frame.Image, _areaImage, cts.Token);
            if (cts.IsCancellationRequested) return;

            _document = doc;
            _selection = new SelectionEngine(doc);
            _stage = OverlayStage.SelectingText;
            InteractionCanvas.Cursor = System.Windows.Input.Cursors.IBeam;

            if (doc.IsEmpty)
            {
                AreaStatusText.Text = "No text found";
                SelectAllBtn.IsEnabled = false;
                CopyBtn.IsEnabled = false;
                PositionAreaToolbar();
                return;
            }

            SelectAllBtn.IsEnabled = true;
            CopyBtn.IsEnabled = true;
            RenderWordHighlights();
            UpdateStatus();
            PositionAreaToolbar();

            if (_settings.AutoCopyAfterAreaSelect)
            {
                CopyCurrentOrAll();
            }
        }
        catch (OperationCanceledException)
        {
            // Replaced by a new area selection or closed.
        }
        catch (Exception ex)
        {
            Services.Logger.Error("Region OCR failed.", ex);
            _stage = OverlayStage.SelectingText;
            InteractionCanvas.Cursor = System.Windows.Input.Cursors.Cross;
            AreaStatusText.Text = "OCR failed — try another area";
            PositionAreaToolbar();
        }
    }

    private void RenderWordHighlights()
    {
        WordPillsLayer.Children.Clear();
        if (_document is null || _document.IsEmpty) return;

        double sx = ScaleX;
        double sy = ScaleY;
        foreach (var word in _document.AllWords)
        {
            var r = word.Bounds;
            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = Math.Max(2, (r.Width * sx) + 2),
                Height = Math.Max(2, (r.Height * sy) + 2),
                RadiusX = 2,
                RadiusY = 2,
                Fill = _wordTint,
                Stroke = _wordStroke,
                StrokeThickness = 0.6
            };
            Canvas.SetLeft(rect, (r.Left * sx) - 1);
            Canvas.SetTop(rect, (r.Top * sy) - 1);
            WordPillsLayer.Children.Add(rect);
        }
    }

    private void RenderSelection()
    {
        SelectionLayer.Children.Clear();
        if (_document is null || _selection is null) return;

        var selected = _selection.GetSelectedWordIndices();
        if (selected.Count == 0)
        {
            UpdateStatus();
            return;
        }

        double sx = ScaleX;
        double sy = ScaleY;

        foreach (var line in _document.Lines)
        {
            PixelRect run = default;
            bool inRun = false;
            foreach (var w in line.Words)
            {
                if (selected.Contains(w.Index))
                {
                    run = inRun ? PixelRect.Union(run, w.Bounds) : w.Bounds;
                    inRun = true;
                }
                else if (inRun)
                {
                    AddSelectionRect(run, sx, sy);
                    inRun = false;
                }
            }
            if (inRun) AddSelectionRect(run, sx, sy);
        }

        UpdateStatus();
    }

    private void AddSelectionRect(PixelRect r, double sx, double sy)
    {
        var rect = new System.Windows.Shapes.Rectangle
        {
            Width = Math.Max(2, (r.Width * sx) + 3),
            Height = Math.Max(2, (r.Height * sy) + 2),
            RadiusX = 2,
            RadiusY = 2,
            Fill = _selFill,
            Stroke = _selStroke,
            StrokeThickness = 0.9
        };
        Canvas.SetLeft(rect, (r.Left * sx) - 1.5);
        Canvas.SetTop(rect, (r.Top * sy) - 1);
        SelectionLayer.Children.Add(rect);
    }

    private void UpdateStatus()
    {
        if (_document is null || _selection is null) return;

        int sel = _selection.GetSelectedWordCount();
        if (sel > 0)
        {
            AreaStatusText.Text = $"{sel} word{(sel == 1 ? "" : "s")} selected";
            CopyBtn.Content = "Copy";
        }
        else
        {
            int lines = _document.Lines.Count;
            AreaStatusText.Text = $"{lines} line{(lines == 1 ? "" : "s")} found";
            CopyBtn.Content = "Copy all";
        }
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        InteractionCanvas.Focus();
        Keyboard.Focus(InteractionCanvas);

        if (_frame.LikelyBlackOrDrm) return;

        var pt = e.GetPosition(InteractionCanvas);

        // If we are selecting an area OR user clicks outside the existing box, start a new area drag.
        if (_stage == OverlayStage.SelectingArea || (_stage == OverlayStage.SelectingText && !_areaCanvas.Contains(pt)))
        {
            _ocrCts?.Cancel();
            _isDrawingArea = true;
            _isDraggingText = false;
            _areaStartCanvas = pt;
            _document = null;
            _selection = null;
            WordPillsLayer.Children.Clear();
            SelectionLayer.Children.Clear();
            AreaToolbar.Visibility = Visibility.Collapsed;
            PromptBar.Visibility = Visibility.Collapsed;
            InteractionCanvas.Cursor = System.Windows.Input.Cursors.Cross;
            UpdateCutoutDim(new Rect(pt, pt));
            InteractionCanvas.CaptureMouse();
            e.Handled = true;
            return;
        }

        if (_stage != OverlayStage.SelectingText || _selection is null || _document is null || _document.IsEmpty)
            return;

        // Native text selection strictly inside the chosen area!
        var imgPt = CanvasToImage(pt);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        var hit = _selection.HitTestNearestWord(imgPt.X, imgPt.Y, maxDistance: 48);
        var now = DateTime.UtcNow;
        if (hit is not null && hit.Index == _lastClickWordIdx && (now - _lastClickTime).TotalMilliseconds <= 420)
            _clickCount++;
        else
            _clickCount = 1;
        _lastClickTime = now;
        _lastClickWordIdx = hit?.Index ?? -1;

        if (_clickCount >= 3 && hit is not null)
        {
            _selection.SelectLine(hit.LineIndex, additive: ctrl);
            _isDraggingText = false;
            RenderSelection();
            PositionAreaToolbar();
            e.Handled = true;
            return;
        }

        if (_clickCount == 2 && hit is not null)
        {
            _selection.SelectWord(hit.Index, additive: ctrl);
            _isDraggingText = false;
            RenderSelection();
            PositionAreaToolbar();
            e.Handled = true;
            return;
        }

        _isDraggingText = true;
        _selection.BeginDrag(imgPt.X, imgPt.Y, additive: ctrl, extendFromAnchor: shift && _selection.HasSelection);
        InteractionCanvas.CaptureMouse();
        RenderSelection();
        PositionAreaToolbar();
        e.Handled = true;
    }

    private void OnCanvasMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var pt = e.GetPosition(InteractionCanvas);

        if (_isDrawingArea)
        {
            var r = new Rect(_areaStartCanvas, pt);
            UpdateCutoutDim(r);
            PositionSizeLabel(r);
            return;
        }

        if (_isDraggingText && _selection is not null)
        {
            var imgPt = CanvasToImage(pt);
            _selection.UpdateDrag(imgPt.X, imgPt.Y);
            RenderSelection();
            return;
        }

        if (_stage == OverlayStage.SelectingText && !_areaCanvas.IsEmpty)
        {
            InteractionCanvas.Cursor = _areaCanvas.Contains(pt)
                ? System.Windows.Input.Cursors.IBeam
                : System.Windows.Input.Cursors.Cross;
        }
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDrawingArea)
        {
            _isDrawingArea = false;
            InteractionCanvas.ReleaseMouseCapture();

            var r = new Rect(_areaStartCanvas, e.GetPosition(InteractionCanvas));
            if (r.Width < 10 || r.Height < 10)
            {
                ResetToAreaSelection();
                return;
            }

            BeginOcrForAreaAsync(r);
            e.Handled = true;
            return;
        }

        if (_isDraggingText && _selection is not null)
        {
            _isDraggingText = false;
            InteractionCanvas.ReleaseMouseCapture();
            _selection.EndDrag();
            RenderSelection();
            PositionAreaToolbar();
            e.Handled = true;
        }
    }

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_selection is { HasSelection: true })
            {
                _selection.Clear();
                RenderSelection();
                PositionAreaToolbar();
            }
            else if (_stage != OverlayStage.SelectingArea)
            {
                ResetToAreaSelection();
            }
            else
            {
                Close();
            }
        }
        else if (ctrl && e.Key == Key.A && _selection is not null)
        {
            e.Handled = true;
            _selection.SelectAll();
            RenderSelection();
            PositionAreaToolbar();
        }
        else if ((ctrl && e.Key == Key.C) || e.Key == Key.Enter)
        {
            if (_stage == OverlayStage.SelectingText && _document is { IsEmpty: false })
            {
                e.Handled = true;
                CopyCurrentOrAll();
            }
        }
    }

    private void CopyCurrentOrAll()
    {
        if (_document is null || _document.IsEmpty) return;

        IReadOnlyList<OcrWord> wordsToCopy;
        if (_selection is { HasSelection: true })
        {
            var indices = _selection.GetSelectedWordIndices();
            wordsToCopy = _document.AllWords.Where(w => indices.Contains(w.Index)).ToList();
        }
        else
        {
            wordsToCopy = _document.AllWords;
        }

        var formatted = ExactLayoutFormatter.Format(wordsToCopy);
        if (string.IsNullOrEmpty(formatted)) return;

        int lineCount = formatted.Replace("\r\n", "\n").Split('\n').Length;
        Result = new OverlayCopyResult(true, formatted, wordsToCopy.Count, lineCount);
        Close();
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        if (_selection is null) return;
        _selection.SelectAll();
        RenderSelection();
        PositionAreaToolbar();
    }

    private void OnNewAreaClick(object sender, RoutedEventArgs e) => ResetToAreaSelection();
    private void OnCopyClick(object sender, RoutedEventArgs e) => CopyCurrentOrAll();
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private static SolidColorBrush CreateFrozenBrush(System.Windows.Media.Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }
}
