namespace HighlightActions.Core;

public readonly record struct Hotkey(uint Modifiers, uint VirtualKey)
{
    /// <summary>The text form, or null when this is not a usable hotkey. Shift alone is refused: it would swallow normal typing.</summary>
    public string? Format()
    {
        var key = VirtualKey switch
        {
            0x20 => "Space",
            (>= 0x30 and <= 0x39) or (>= 0x41 and <= 0x5A) => ((char)VirtualKey).ToString(),
            >= 0x70 and <= 0x87 => $"F{VirtualKey - 0x6F}",
            _ => null,
        };
        if (key is null || (Modifiers & 11) == 0) return null;
        return ((Modifiers & 2) != 0 ? "Ctrl+" : "") + ((Modifiers & 1) != 0 ? "Alt+" : "")
            + ((Modifiers & 4) != 0 ? "Shift+" : "") + ((Modifiers & 8) != 0 ? "Win+" : "") + key;
    }

    /// <summary>Parses text such as "Ctrl+Alt+Space". Needs at least one non-Shift modifier and exactly one key.</summary>
    public static Hotkey? Parse(string? text)
    {
        uint modifiers = 0, key = 0;
        foreach (var part in (text ?? "").Split('+', StringSplitOptions.TrimEntries))
        {
            var name = part.ToUpperInvariant();
            uint modifier = name switch { "ALT" => 1, "CTRL" or "CONTROL" => 2, "SHIFT" => 4, "WIN" => 8, _ => 0 };
            if (modifier != 0) { modifiers |= modifier; continue; }
            if (key != 0) return null;
            if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0])) key = name[0];
            else if (name == "SPACE") key = 0x20;
            else if (name.Length is 2 or 3 && name[0] == 'F' && int.TryParse(name.AsSpan(1), out var n) && n is >= 1 and <= 24) key = (uint)(0x6F + n);
            else return null;
        }
        return (modifiers & 11) != 0 && key != 0 ? new Hotkey(modifiers, key) : null;
    }
}
