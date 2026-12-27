using Textract.Core.Models;

namespace Textract.Core.Utilities;

public static class HotkeyFormatter
{
    public static string Format(HotkeyModifiers modifiers, string key)
    {
        var parts = new List<string>(5);
        if (modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        if (modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (!string.IsNullOrWhiteSpace(key)) parts.Add(NormalizeKeyName(key));
        return string.Join(" + ", parts);
    }

    public static string NormalizeKeyName(string key) => key.Trim() switch
    {
        "Return" => "Enter",
        "Escape" => "Esc",
        "OemTilde" or "Oem3" => "`",
        "OemMinus" => "-",
        "OemPlus" => "=",
        "OemOpenBrackets" => "[",
        "OemCloseBrackets" => "]",
        "OemPipe" or "Oem5" => "\\",
        "OemSemicolon" or "Oem1" => ";",
        "OemQuotes" or "Oem7" => "'",
        "OemComma" => ",",
        "OemPeriod" => ".",
        "OemQuestion" or "Oem2" => "/",
        var k when k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1]) => k[1].ToString(),
        var k => k
    };

    public static bool TryGetKnownConflict(HotkeyModifiers modifiers, string key, out string conflictDescription)
    {
        var formatted = Format(modifiers, key);
        switch (formatted)
        {
            case "Win + Shift + T":
                conflictDescription = "Conflicts with PowerToys Text Extractor.";
                return true;
            case "Win + Shift + S":
                conflictDescription = "Conflicts with Windows Snipping Tool.";
                return true;
            case "Ctrl + C":
            case "Ctrl + A":
            case "Ctrl + V":
            case "Ctrl + X":
            case "Ctrl + Z":
                conflictDescription = "Conflicts with standard Windows editing shortcuts.";
                return true;
            case "Alt + Tab":
            case "Alt + F4":
                conflictDescription = "Conflicts with Windows system navigation shortcuts.";
                return true;
            default:
                conflictDescription = string.Empty;
                return false;
        }
    }

    public static bool IsValidCombo(HotkeyModifiers modifiers, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        var norm = NormalizeKeyName(key);
        if (norm is "Ctrl" or "Alt" or "Shift" or "Win" or "LeftCtrl" or "RightCtrl" or "LeftAlt" or "RightAlt" or "LeftShift" or "RightShift" or "LWin" or "RWin")
            return false;
        // Function keys F1-F24 or PrintScreen are valid without modifiers; other keys require at least one modifier.
        if (modifiers == HotkeyModifiers.None)
        {
            if (norm is "PrintScreen" or "Snapshot" or "Pause") return true;
            if (norm.Length >= 2 && norm[0] == 'F' && int.TryParse(norm[1..], out var fn) && fn is >= 1 and <= 24)
                return true;
            return false;
        }
        return true;
    }
}
