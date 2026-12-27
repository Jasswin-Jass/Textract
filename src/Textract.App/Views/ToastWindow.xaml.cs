using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Textract.App.Views;

public partial class ToastWindow : Window
{
    private readonly DispatcherTimer _dismissTimer;

    public sealed record ToastAction(string Label, Action Callback);

    public ToastWindow(
        string title,
        string? detail,
        IReadOnlyList<ToastAction>? actions = null,
        double durationSeconds = 3.6)
    {
        InitializeComponent();
        TitleText.Text = title;
        DetailText.Text = string.IsNullOrWhiteSpace(detail)
            ? string.Empty
            : detail.Replace("\r", " ").Replace("\n", " / ");
        DetailText.Visibility = string.IsNullOrWhiteSpace(detail) ? Visibility.Collapsed : Visibility.Visible;

        if (actions is { Count: > 0 })
        {
            ActionsPanel.Visibility = Visibility.Visible;
            foreach (var action in actions)
            {
                var btn = new System.Windows.Controls.Button
                {
                    Content = action.Label,
                    Style = (Style)FindResource("SecondaryButton"),
                    Padding = new Thickness(9, 4, 9, 4),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 0, 6, 0)
                };
                btn.Click += (_, _) =>
                {
                    action.Callback();
                    Close();
                };
                ActionsPanel.Children.Add(btn);
            }
        }

        _dismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(durationSeconds) };
        _dismissTimer.Tick += (_, _) => FadeAndClose();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + wa.Width - ActualWidth - 6;
        Top = wa.Top + wa.Height - ActualHeight - 6;

        Opacity = 0;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        _dismissTimer.Start();
    }

    private void OnMouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => _dismissTimer.Stop();
    private void OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => _dismissTimer.Start();
    private void OnCloseClick(object sender, RoutedEventArgs e) => FadeAndClose();

    private void FadeAndClose()
    {
        _dismissTimer.Stop();
        var anim = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(160));
        anim.Completed += (_, _) =>
        {
            try { Close(); } catch { }
        };
        BeginAnimation(OpacityProperty, anim);
    }
}
