namespace StreamyDeckyDuck.Windows;

/// <summary>A keyboard shortcut such as "Ctrl+Shift+X".</summary>
/// <param name="Modifiers">Virtual keys that are held, in the order they go down.</param>
public sealed record KeyShortcut(string Text, IReadOnlyList<ushort> Modifiers, ushort Key)
{
    private static readonly Dictionary<string, ushort> ModifierKeys = new(StringComparer.OrdinalIgnoreCase) { ["Ctrl"] = 0x11, ["Shift"] = 0x10, ["Alt"] = 0x12 };

    private static readonly Dictionary<string, ushort> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Backspace"] = 0x08, ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Esc"] = 0x1B, ["Space"] = 0x20, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["End"] = 0x23, ["Home"] = 0x24, ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["Insert"] = 0x2D, ["Delete"] = 0x2E,
        ["Plus"] = 0xBB, ["Comma"] = 0xBC, ["Minus"] = 0xBD, ["Period"] = 0xBE,
    };

    /// <summary>Keys that share a code with the number pad and need a flag to be told apart from it.</summary>
    public bool IsExtended => Key is >= 0x21 and <= 0x2E;

    /// <exception cref="ArgumentException">It is not a shortcut that can be sent.</exception>
    public static KeyShortcut Parse(string text)
    {
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = new List<ushort>();
        foreach (var part in parts[..^1])
        {
            modifiers.Add(ModifierKeys.TryGetValue(part, out var modifier) && !modifiers.Contains(modifier) ? modifier : throw Wrong(text));
        }

        return new KeyShortcut(text, modifiers, KeyOf(parts[^1]) ?? throw Wrong(text));
    }

    private static ushort? KeyOf(string name) =>
        name.Length == 1 && char.IsAsciiLetterOrDigit(name[0]) ? char.ToUpperInvariant(name[0])
        : NamedKeys.TryGetValue(name, out var key) ? key
        : name.Length is 2 or 3 && name[0] is 'F' or 'f' && int.TryParse(name[1..], out var number) && number is >= 1 and <= 24 ? (ushort)(0x6F + number)
        : null;

    private static ArgumentException Wrong(string text) => new(
        $"\"{text}\" is not a shortcut. Use Ctrl, Shift and Alt, then one key, such as \"Ctrl+Shift+X\". The Windows key cannot be sent");
}
