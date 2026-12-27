using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Textract.App.Assets;
using Textract.App.Native;
using Textract.App.Services;
using Textract.Core.Models;
using Textract.Core.Utilities;

namespace Textract.App.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _working;
    private readonly string _settingsFilePath;

    public AppSettings? SavedSettings { get; private set; }
    public event Action? CaptureRequested;

    public SettingsWindow(AppSettings currentSettings, string settingsFilePath)
    {
        InitializeComponent();
        var icon = IconFactory.CreateWindowIcon();
        Icon = icon;
        HeaderLogoImage.Source = icon;
        _working = currentSettings.Clone();
        _settingsFilePath = settingsFilePath;

        SourceInitialized += (_, _) => Win32Interop.EnableImmersiveDarkTitleBar(new WindowInteropHelper(this).Handle);
        PopulateControls();
    }

    private void PopulateControls()
    {
        CaptureHotkeyBox.Text = _working.CaptureHotkeyDisplay;
        AutoCopyCheck.IsChecked = _working.AutoCopyAfterAreaSelect;
        ShowToastCheck.IsChecked = _working.ShowToastOnCopy;
        PauseMediaCheck.IsChecked = _working.PauseMediaDuringCapture;
        LaunchAtStartupCheck.IsChecked = StartupService.IsEnabled();
        ValidateWarning();
    }

    private void OnSelectAreaNowClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        CaptureRequested?.Invoke();
        Close();
    }

    private void OnHotkeyBoxGotFocus(object sender, RoutedEventArgs e) => CaptureHotkeyBox.SelectAll();

    private void OnCaptureHotkeyKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var mods = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Ctrl;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;

        var keyName = HotkeyFormatter.NormalizeKeyName(key.ToString());
        if (!HotkeyFormatter.IsValidCombo(mods, keyName))
        {
            HotkeyWarningText.Text = "Include Ctrl, Alt, Shift, or Win (or use F1–F24 / PrintScreen).";
            HotkeyWarningText.Visibility = Visibility.Visible;
            return;
        }

        _working.CaptureModifiers = mods;
        _working.CaptureKey = keyName;
        CaptureHotkeyBox.Text = _working.CaptureHotkeyDisplay;
        ValidateWarning();
    }

    private void ValidateWarning()
    {
        if (HotkeyFormatter.TryGetKnownConflict(_working.CaptureModifiers, _working.CaptureKey, out var msg))
        {
            HotkeyWarningText.Text = msg;
            HotkeyWarningText.Visibility = Visibility.Visible;
        }
        else
        {
            HotkeyWarningText.Visibility = Visibility.Collapsed;
        }
    }

    private void OnResetCaptureHotkey(object sender, RoutedEventArgs e)
    {
        _working.CaptureModifiers = HotkeyModifiers.Ctrl | HotkeyModifiers.Alt;
        _working.CaptureKey = "Space";
        CaptureHotkeyBox.Text = _working.CaptureHotkeyDisplay;
        ValidateWarning();
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e)
    {
        var dir = Path.GetDirectoryName(Logger.LogFilePath);
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private void OnOpenSettingsFileClick(object sender, RoutedEventArgs e)
    {
        var dir = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(_settingsFilePath))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_settingsFilePath}\"") { UseShellExecute = true });
        else if (!string.IsNullOrEmpty(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        _working.AutoCopyAfterAreaSelect = AutoCopyCheck.IsChecked == true;
        _working.ShowToastOnCopy = ShowToastCheck.IsChecked == true;
        _working.PauseMediaDuringCapture = PauseMediaCheck.IsChecked == true;
        _working.LaunchAtStartup = LaunchAtStartupCheck.IsChecked == true;

        StartupService.SetEnabled(_working.LaunchAtStartup);
        SavedSettings = _working;
        DialogResult = true;
        Close();
    }
}
