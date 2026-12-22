namespace StreamyDeckyDuck.Devices;

/// <summary>
/// A connected deck of keys. Key numbers start at 0 in the top-left corner and
/// run left to right, then down (0-14 on a 5x3 deck).
/// </summary>
public interface IDeck : IDisposable
{
    string Name { get; }
    int Columns { get; }
    int Rows { get; }

    /// <summary>Width and height of a key image, in pixels.</summary>
    int KeySize { get; }

    /// <summary>Raised on a background thread when a key goes down or up.</summary>
    event Action<KeyChange>? KeyChanged;

    /// <summary>Raised on a background thread when the deck is unplugged (false) or plugged back in (true).</summary>
    event Action<bool>? ConnectionChanged;

    /// <param name="percent">1 to 100</param>
    void SetBrightness(int percent);

    /// <summary>Shows an image on a key, or turns the key black if the image is null.</summary>
    void SetKeyImage(int key, KeyImage? image);
}

public readonly record struct KeyChange(int Key, bool IsDown);

/// <summary>A square image: 3 bytes per pixel (blue, green, red), rows from the top.</summary>
public sealed record KeyImage(int Size, byte[] Bgr);
