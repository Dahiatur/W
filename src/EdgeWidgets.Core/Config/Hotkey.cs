namespace EdgeWidgets.Core.Config;

/// <summary>
/// A global keyboard shortcut written as text, such as "Win+Shift+W" or "Ctrl+Alt+F9", in the
/// form RegisterHotKey wants (MOD_* flags and a virtual-key code).
/// </summary>
public readonly record struct Hotkey(uint Modifiers, uint Key)
{
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    /// <summary>
    /// Parses "Mod+Mod+Key". Keys: A-Z, 0-9, F1-F24, Space. At least one modifier is required,
    /// so a plain letter can never be stolen from normal typing. Empty or "none" means no hotkey
    /// (returns false with <paramref name="error"/> null).
    /// </summary>
    public static bool TryParse(string? text, out Hotkey hotkey, out string? error)
    {
        hotkey = default;
        error = null;
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            return false;

        uint mods = 0, key = 0;
        foreach (string raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string p = raw.ToUpperInvariant();
            switch (p)
            {
                case "CTRL" or "CONTROL": mods |= MOD_CONTROL; continue;
                case "ALT": mods |= MOD_ALT; continue;
                case "SHIFT": mods |= MOD_SHIFT; continue;
                case "WIN" or "WINDOWS": mods |= MOD_WIN; continue;
            }
            if (key != 0) { error = $"\"{text}\" has more than one key"; return false; }
            if (p.Length == 1 && (char.IsAsciiLetterUpper(p[0]) || char.IsAsciiDigit(p[0]))) key = p[0];
            else if (p == "SPACE") key = 0x20;
            else if (p.Length is 2 or 3 && p[0] == 'F' && int.TryParse(p[1..], out int f) && f is >= 1 and <= 24)
                key = (uint)(0x70 + f - 1);
            else { error = $"unknown key \"{raw}\" in \"{text}\""; return false; }
        }
        if (key == 0) { error = $"\"{text}\" has no key"; return false; }
        if (mods == 0) { error = $"\"{text}\" needs Ctrl, Alt, Shift or Win"; return false; }
        hotkey = new Hotkey(mods, key);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if ((Modifiers & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((Modifiers & MOD_ALT) != 0) parts.Add("Alt");
        if ((Modifiers & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((Modifiers & MOD_WIN) != 0) parts.Add("Win");
        parts.Add(Key switch
        {
            0x20 => "Space",
            >= 0x70 and <= 0x87 => "F" + (Key - 0x6F),
            _ => ((char)Key).ToString(),
        });
        return string.Join("+", parts);
    }
}
