using System.Drawing;
using System.Windows.Forms;
using Textract.App.Assets;
using Textract.Core.Models;

namespace Textract.App.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _captureItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly Icon _idleIcon;
    private readonly Icon _activeIcon;
    private bool _disposed;

    public event Action? CaptureRequested;
    public event Action? SettingsRequested;
    public event Action<bool>? StartupToggled;
    public event Action? ExitRequested;

    public TrayIconService(AppSettings settings)
    {
        _idleIcon = IconFactory.CreateTrayIcon(active: false);
        _activeIcon = IconFactory.CreateTrayIcon(active: true);

        var menu = new ContextMenuStrip
        {
            BackColor = Color.FromArgb(36, 36, 36),
            ForeColor = Color.FromArgb(240, 240, 240),
            ShowImageMargin = false,
            Renderer = new MatteMenuRenderer()
        };

        _captureItem = new ToolStripMenuItem($"Select area\t({settings.CaptureHotkeyDisplay})")
        {
            ForeColor = Color.FromArgb(242, 242, 242),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        _captureItem.Click += (_, _) => CaptureRequested?.Invoke();

        var settingsItem = new ToolStripMenuItem("Settings…") { ForeColor = Color.FromArgb(230, 230, 230) };
        settingsItem.Click += (_, _) => SettingsRequested?.Invoke();

        _startupItem = new ToolStripMenuItem("Launch at startup")
        {
            Checked = StartupService.IsEnabled(),
            CheckOnClick = true,
            ForeColor = Color.FromArgb(230, 230, 230)
        };
        _startupItem.CheckedChanged += (_, _) => StartupToggled?.Invoke(_startupItem.Checked);

        var exitItem = new ToolStripMenuItem("Exit") { ForeColor = Color.FromArgb(230, 230, 230) };
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(_captureItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(settingsItem);
        menu.Items.Add(_startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _idleIcon,
            Text = Truncate($"Textract ({settings.CaptureHotkeyDisplay})", 63),
            Visible = true,
            ContextMenuStrip = menu
        };
        _notifyIcon.DoubleClick += (_, _) => CaptureRequested?.Invoke();
    }

    public void UpdateSettings(AppSettings settings)
    {
        _captureItem.Text = $"Select area\t({settings.CaptureHotkeyDisplay})";
        _startupItem.Checked = StartupService.IsEnabled();
        _notifyIcon.Text = Truncate($"Textract ({settings.CaptureHotkeyDisplay})", 63);
    }

    public void SetCapturing(bool active)
    {
        if (_disposed) return;
        _notifyIcon.Icon = active ? _activeIcon : _idleIcon;
    }

    public void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        if (_disposed) return;
        _notifyIcon.ShowBalloonTip(3500, title, message, icon);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _idleIcon.Dispose();
        _activeIcon.Dispose();
    }

    private sealed class MatteMenuRenderer : ToolStripProfessionalRenderer
    {
        public MatteMenuRenderer() : base(new MatteColorTable()) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected)
            {
                using var b = new SolidBrush(Color.FromArgb(56, 56, 56));
                e.Graphics.FillRectangle(b, new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2));
            }
            else
            {
                base.OnRenderMenuItemBackground(e);
            }
        }
    }

    private sealed class MatteColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => Color.FromArgb(62, 62, 62);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuStripGradientBegin => Color.FromArgb(36, 36, 36);
        public override Color MenuStripGradientEnd => Color.FromArgb(36, 36, 36);
        public override Color ToolStripDropDownBackground => Color.FromArgb(36, 36, 36);
        public override Color ImageMarginGradientBegin => Color.FromArgb(36, 36, 36);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(36, 36, 36);
        public override Color ImageMarginGradientEnd => Color.FromArgb(36, 36, 36);
        public override Color SeparatorDark => Color.FromArgb(58, 58, 58);
        public override Color SeparatorLight => Color.FromArgb(58, 58, 58);
    }
}
