using System.Windows.Input;

namespace Ticpic.App.Models;

public sealed class HotkeyChord
{
    public bool Ctrl { get; set; }
    public bool Alt { get; set; }
    public bool Shift { get; set; }
    public string KeyName { get; set; } = "R";

    public static HotkeyChord Parse(string? text, HotkeyChord fallback)
    {
        if (string.IsNullOrWhiteSpace(text))
            return fallback.Clone();

        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return fallback.Clone();

        var chord = new HotkeyChord();
        foreach (var part in parts.Take(parts.Length - 1))
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
                chord.Ctrl = true;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                chord.Alt = true;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                chord.Shift = true;
        }

        chord.KeyName = NormalizeKeyName(parts[^1]);
        return Enum.TryParse<Key>(chord.KeyName, true, out _) ? chord : fallback.Clone();
    }

    public static HotkeyChord FromKey(ModifierKeys modifiers, Key key) =>
        new()
        {
            Ctrl = modifiers.HasFlag(ModifierKeys.Control),
            Alt = modifiers.HasFlag(ModifierKeys.Alt),
            Shift = modifiers.HasFlag(ModifierKeys.Shift),
            KeyName = key.ToString()
        };

    public bool TryGetVirtualKey(out uint vk)
    {
        vk = 0;
        if (!Enum.TryParse<Key>(KeyName, true, out var parsed) || parsed is Key.None or Key.System)
            return false;
        if (parsed is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return false;
        var value = KeyInterop.VirtualKeyFromKey(parsed);
        if (value <= 0)
            return false;
        vk = (uint)value;
        return true;
    }

    public uint Modifiers =>
        (Ctrl ? Native.NativeMethods.MOD_CONTROL : 0)
        | (Alt ? Native.NativeMethods.MOD_ALT : 0)
        | (Shift ? Native.NativeMethods.MOD_SHIFT : 0)
        | Native.NativeMethods.MOD_NOREPEAT;

    public bool IsValid => TryGetVirtualKey(out _);

    public HotkeyChord Clone() => new() { Ctrl = Ctrl, Alt = Alt, Shift = Shift, KeyName = KeyName };

    public override string ToString()
    {
        var parts = new List<string>();
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        parts.Add(DisplayKey(KeyName));
        return string.Join("+", parts);
    }

    private static string NormalizeKeyName(string name)
    {
        if (name.Length == 1 && char.IsDigit(name[0]))
            return "D" + name;
        return name;
    }

    private static string DisplayKey(string name)
    {
        if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1]))
            return name[1].ToString();
        return name switch
        {
            "Space" => "Space",
            "OemPlus" => "+",
            "OemMinus" => "-",
            _ => name
        };
    }
}
