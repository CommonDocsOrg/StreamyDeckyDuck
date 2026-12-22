using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Tests;

internal sealed class FakeDeck : IDeck
{
    public readonly KeyImage?[] Images = new KeyImage?[15];
    public readonly List<int> Drawn = [];

    public string Name => "Fake";
    public int Columns => 5;
    public int Rows => 3;
    public int KeySize => 72;

    public event Action<KeyChange>? KeyChanged;
    public event Action<bool>? ConnectionChanged;

    public int? Brightness { get; private set; }
    public void SetBrightness(int percent) => Brightness = percent;

    public void SetKeyImage(int key, KeyImage? image)
    {
        Images[key] = image;
        Drawn.Add(key);
    }

    public void Down(int key) => KeyChanged?.Invoke(new KeyChange(key, true));
    public void Up(int key) => KeyChanged?.Invoke(new KeyChange(key, false));

    public void Tap(int key)
    {
        Down(key);
        Up(key);
    }

    public void Connect(bool connected) => ConnectionChanged?.Invoke(connected);

    public void Dispose()
    {
    }
}

/// <summary>
/// Records what would have happened to the PC, and behaves like Windows for volume keys.
/// Any target containing "missing" does not exist.
/// </summary>
internal sealed class FakeWindows : IWindowsActions
{
    public readonly List<string> Did = [];
    public bool Fail;
    public AudioState? Audio = new AudioState(0.5f, false);

    public void SendMediaKey(MediaAction action)
    {
        Do($"media {action}");
        Audio = (action, Audio) switch
        {
            (MediaAction.VolumeDown, { } a) => a with { Volume = a.Volume - 0.02f },
            (MediaAction.VolumeUp, { } a) => new AudioState(a.Volume + 0.02f, false),
            (MediaAction.Mute, { } a) => a with { Muted = !a.Muted },
            _ => Audio,
        };
    }

    public AudioState? ReadAudio() => Audio;
    public void SetAudio(AudioState state) => Audio = state;
    public void Open(string target, string arguments, bool newWindow) => Do($"open {target} [{arguments}]{(newWindow ? " new" : "")}");
    public string? Find(string target) => target.Contains("missing") ? null : target;
    public Bitmap? ReadIcon(string target, int size) => null;

    public AppInfo? Front;
    public IReadOnlyList<AppInfo> Running = [], Pinned = [], Installed = [];
    /// <summary>Runs inside calls to Windows, to make them slow.</summary>
    public Action Stall = () => { };

    public AppInfo? ForegroundApp()
    {
        Stall();
        return Front;
    }

    /// <summary>The program in front, such as "notepad.exe". "desktop" is the shell, and null is nothing at all.</summary>
    public volatile string? FrontProgram;
    public volatile bool AppIsOpen = true;
    public SendKeysResult Accepts = SendKeysResult.Sent;
    public FrontWindow? ReadFront() => FrontProgram is { } name ? new FrontWindow(name.GetHashCode(), $@"C:\{name}", [], name == "desktop") : null;
    public bool IsOnScreen(nint window) => AppIsOpen;

    public SendKeysResult SendShortcut(KeyShortcut shortcut, nint window)
    {
        if (Accepts == SendKeysResult.Sent)
        {
            lock (Did)
            {
                Did.Add($"keys {shortcut.Text}");
            }
        }

        return Accepts;
    }

    public IReadOnlyList<AppInfo> RunningApps() => Running;
    public IReadOnlyList<AppInfo> PinnedApps() => Pinned;
    public IReadOnlyList<AppInfo> InstalledApps() => [.. Running.Union(Pinned).Union(Installed)];

    public void WatchForeground()
    {
    }

    private void Do(string what)
    {
        if (Fail)
        {
            throw new InvalidOperationException("boom");
        }

        Did.Add(what);
    }
}

internal sealed class FakeTime : TimeProvider
{
    private DateTimeOffset now = new(2026, 1, 2, 15, 4, 5, TimeSpan.Zero);

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => now.Ticks;
    public override DateTimeOffset GetUtcNow() => now;
    public void Pass(double milliseconds) => now = now.AddMilliseconds(milliseconds);
}

internal sealed class FakeDesktop : IDesktop
{
    /// <summary>Front to back, as Windows keeps them. Windows below 100 belong to "app", the rest to other apps.</summary>
    public readonly List<nint> Stack = [];
    public readonly HashSet<nint> Minimised = [];
    public bool Refuse;

    public nint Foreground => Stack.FirstOrDefault(w => !Minimised.Contains(w));
    public IReadOnlyList<nint> WindowsOf(string target) => [.. Stack.Where(w => w < 100 && target == "app")];

    public bool BringToFront(nint window)
    {
        if (Refuse)
        {
            return false;
        }

        Minimised.Remove(window);
        Stack.Remove(window);
        Stack.Insert(0, window);
        return true;
    }
}
