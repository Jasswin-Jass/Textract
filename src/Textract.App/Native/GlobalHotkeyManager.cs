using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Textract.Core.Models;
using Textract.Core.Utilities;

namespace Textract.App.Native;

public sealed class GlobalHotkeyManager : IDisposable
{
    public const int CaptureHotkeyId = 1001;

    private HwndSource? _source;
    private readonly Dictionary<int, Action> _callbacks = [];
    private bool _disposed;

    public void Initialize()
    {
        if (_source is not null) return;
        var parameters = new HwndSourceParameters("TextractHotkeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public (bool Success, string? Error) Register(int id, HotkeyModifiers modifiers, string keyName, Action callback)
    {
        Initialize();
        Unregister(id);

        if (!TryConvertVirtualKey(keyName, out uint vk))
            return (false, $"Unsupported key '{keyName}'.");

        uint winMods = Win32Interop.MOD_NOREPEAT;
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) winMods |= Win32Interop.MOD_ALT;
        if (modifiers.HasFlag(HotkeyModifiers.Ctrl)) winMods |= Win32Interop.MOD_CONTROL;
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) winMods |= Win32Interop.MOD_SHIFT;
        if (modifiers.HasFlag(HotkeyModifiers.Win)) winMods |= Win32Interop.MOD_WIN;

        if (!Win32Interop.RegisterHotKey(_source!.Handle, id, winMods, vk))
        {
            int err = Marshal.GetLastWin32Error();
            var label = HotkeyFormatter.Format(modifiers, keyName);
            return (false, err == 1409
                ? $"Shortcut '{label}' is already in use by another application."
                : $"Could not register shortcut '{label}' (Win32 error {err}).");
        }

        _callbacks[id] = callback;
        return (true, null);
    }

    public void Unregister(int id)
    {
        if (_source is not null && _source.Handle != IntPtr.Zero)
            Win32Interop.UnregisterHotKey(_source.Handle, id);
        _callbacks.Remove(id);
    }

    public void UnregisterAll()
    {
        foreach (var id in _callbacks.Keys.ToList())
            Unregister(id);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (_callbacks.TryGetValue(id, out var cb))
            {
                handled = true;
                cb();
            }
        }
        return IntPtr.Zero;
    }

    public static bool TryConvertVirtualKey(string keyName, out uint virtualKey)
    {
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(keyName)) return false;

        var norm = HotkeyFormatter.NormalizeKeyName(keyName);
        if (norm.Length == 1 && char.IsLetterOrDigit(norm[0]))
        {
            virtualKey = char.ToUpperInvariant(norm[0]);
            return true;
        }

        var mapped = norm switch
        {
            "Space" => Key.Space,
            "Enter" => Key.Return,
            "Tab" => Key.Tab,
            "Esc" => Key.Escape,
            "Back" or "Backspace" => Key.Back,
            "Delete" => Key.Delete,
            "Insert" => Key.Insert,
            "Home" => Key.Home,
            "End" => Key.End,
            "PageUp" => Key.PageUp,
            "PageDown" => Key.PageDown,
            "PrintScreen" or "Snapshot" => Key.Snapshot,
            "Pause" => Key.Pause,
            "`" => Key.OemTilde,
            "-" => Key.OemMinus,
            "=" => Key.OemPlus,
            "[" => Key.OemOpenBrackets,
            "]" => Key.OemCloseBrackets,
            "\\" => Key.OemPipe,
            ";" => Key.OemSemicolon,
            "'" => Key.OemQuotes,
            "," => Key.OemComma,
            "." => Key.OemPeriod,
            "/" => Key.OemQuestion,
            _ => Key.None
        };

        if (mapped == Key.None && !Enum.TryParse(norm, ignoreCase: true, out mapped))
            return false;

        int vk = KeyInterop.VirtualKeyFromKey(mapped);
        if (vk <= 0) return false;
        virtualKey = (uint)vk;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        _source?.RemoveHook(WndProc);
        _source?.Dispose();
        _source = null;
    }
}
