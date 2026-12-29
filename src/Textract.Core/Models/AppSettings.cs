using System.Text.Json.Serialization;

namespace Textract.Core.Models;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8
}

public sealed class AppSettings
{
    public HotkeyModifiers CaptureModifiers { get; set; } = HotkeyModifiers.Ctrl | HotkeyModifiers.Alt;
    public string CaptureKey { get; set; } = "Space";

    public bool AutoCopyAfterAreaSelect { get; set; } = false;
    public bool ShowToastOnCopy { get; set; } = true;
    public bool PauseMediaDuringCapture { get; set; } = false;
    public bool LaunchAtStartup { get; set; } = false;

    [JsonIgnore]
    public string CaptureHotkeyDisplay => Utilities.HotkeyFormatter.Format(CaptureModifiers, CaptureKey);

    public AppSettings Clone() => new()
    {
        CaptureModifiers = CaptureModifiers,
        CaptureKey = CaptureKey,
        AutoCopyAfterAreaSelect = AutoCopyAfterAreaSelect,
        ShowToastOnCopy = ShowToastOnCopy,
        PauseMediaDuringCapture = PauseMediaDuringCapture,
        LaunchAtStartup = LaunchAtStartup
    };
}
