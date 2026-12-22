using System.Diagnostics;
using OpenMacroBoard.SDK;
using StreamDeckSharp;

namespace StreamyDeckyDuck.Devices;

/// <summary>Elgato Stream Deck access. The only file that uses the StreamDeckSharp library.</summary>
public sealed class ElgatoDeck : IDeck
{
    private static readonly IUsbHidHardware[] FifteenKeyModels =
        [Hardware.StreamDeck, Hardware.StreamDeckRev2, Hardware.StreamDeckMK2];

    private readonly IMacroBoard board;

    private ElgatoDeck(string name, IMacroBoard board)
    {
        Name = name;
        this.board = board;
        board.KeyStateChanged += (_, e) => KeyChanged?.Invoke(new KeyChange(e.Key, e.IsDown));
        board.ConnectionStateChanged += (_, e) => ConnectionChanged?.Invoke(e.NewConnectionState);
    }

    public string Name { get; }
    public int Columns => board.Keys.CountX;
    public int Rows => board.Keys.CountY;
    public int KeySize => board.Keys.KeySize;

    public event Action<KeyChange>? KeyChanged;
    public event Action<bool>? ConnectionChanged;

    /// <summary>Names of the connected 15-key decks. Does not open them.</summary>
    public static IReadOnlyList<string> List() =>
        [.. StreamDeck.EnumerateDevices(FifteenKeyModels)
            .Select(d => $"{d.DeviceName} ({d.Keys.CountX}x{d.Keys.CountY} keys, {d.Keys.KeySize}px)")];

    /// <summary>True while Elgato's own app is running; it would draw over our keys.</summary>
    public static bool IsElgatoAppRunning()
    {
        var processes = Process.GetProcessesByName("StreamDeck");
        foreach (var process in processes)
        {
            process.Dispose();
        }

        return processes.Length > 0;
    }

    /// <summary>Opens the first connected 15-key deck, or returns null if there is none.</summary>
    public static ElgatoDeck? OpenFirst()
    {
        var device = StreamDeck.EnumerateDevices(FifteenKeyModels).FirstOrDefault();
        if (device is null)
        {
            return null;
        }

        var board = device.Open();
        if (!board.IsConnected)
        {
            // The library does not throw when Windows refuses to open the device.
            board.Dispose();
            throw new IOException($"Found {device.DeviceName} but could not open it. Is another program using it?");
        }

        return new ElgatoDeck(device.DeviceName, board);
    }

    public void SetBrightness(int percent) => board.SetBrightness((byte)percent);

    public void SetKeyImage(int key, KeyImage? image) =>
        board.SetKeyBitmap(key, image is null
            ? KeyBitmap.Black
            : KeyBitmap.Create.FromBgr24Array(image.Size, image.Size, image.Bgr));

    /// <summary>Closes the deck, which also puts the Elgato logo back on it.</summary>
    public void Dispose() => board.Dispose();
}
