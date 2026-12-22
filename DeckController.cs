using System.Collections.Concurrent;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Weather;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck;

/// <summary>
/// Connects the settings file, the keys it describes and the deck. The left column and the bottom row
/// are fixed bars; the keys between them show the current page. It works without a deck too, so that settings
/// and plugins stay up to date while the deck is away.
/// </summary>
public sealed class DeckController
{
    private static readonly TimeSpan SlowChecksEvery = TimeSpan.FromMilliseconds(400);

    private readonly string settingsPath;
    private readonly IWindowsActions windows;
    private readonly ClockWeather weather;
    private readonly PluginManager plugins;
    private readonly TimeProvider time;
    private readonly Action<string> log;
    private readonly Navigator navigator = new();
    private readonly ConcurrentQueue<(string Plugin, Action<Navigator> Change)> navigations = new(); // from plugins
    private readonly AppTools tools;
    private readonly HomeFade fade;
    private readonly KeyServices services;

    private readonly Lock gate = new(); // deck events arrive on other threads
    private readonly Dictionary<int, (IKey? Key, string Content)> shown = [];
    private readonly Dictionary<int, IKey> down = []; // the page may change before the key is let go

    private IDeck? deck;
    private Settings? settings;
    private (DateTime Written, long Length)? loadedVersion;
    private bool triedToLoad;
    private volatile int keysDown; // for plugins, which must not wait for the gate
    private bool muted;
    private long? lastSlowChecks;

    public DeckController(
        string settingsPath, IWindowsActions windows, WeatherSource weatherSource, TimeProvider time, Action<string> log)
    {
        this.settingsPath = settingsPath;
        this.windows = windows;
        this.time = time;
        this.log = log;
        weather = new ClockWeather(weatherSource);
        plugins = new PluginManager();
        PluginServices = new PluginServices(windows, weatherSource, time, (plugin, change) => navigations.Enqueue((plugin, change)), log,
            () => keysDown > 0, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "data"));
        tools = new AppTools(plugins, navigator, windows, time);
        fade = new HomeFade(time);
        services = new KeyServices(windows, navigator, weather, plugins, time, () => muted, tools, fade);
    }

    private const int Columns = 5, Rows = 3, KeyCount = Columns * Rows;

    /// <summary>Add plugins before the first <see cref="Tick"/>.</summary>
    public PluginManager Plugins => plugins;

    public PluginServices PluginServices { get; }

    public Theme Theme => settings?.Theme ?? new Theme();

    /// <summary>The 15 keys as the given settings would show them, without using them. For the settings window.</summary>
    public IReadOnlyList<IKey?> PreviewKeys(string json, string page)
    {
        var preview = SettingsFile.Parse(json, Columns, Rows, services);
        return [.. Enumerable.Range(0, KeyCount).Select(number => KeyAt(number, preview, page))];
    }

    /// <summary>Starts using a deck. Shows the duck on the middle key; the next <see cref="Tick"/> replaces it.</summary>
    public void Attach(IDeck newDeck)
    {
        if (newDeck.Columns != Columns || newDeck.Rows != Rows)
        {
            throw new ArgumentException("Only decks with 5x3 keys are supported");
        }

        lock (gate)
        {
            deck = newDeck;
            deck.KeyChanged += OnKeyChanged;
            deck.ConnectionChanged += OnConnectionChanged;
            shown.Clear();
            for (var key = 0; key < KeyCount; key++)
            {
                deck.SetKeyImage(key, key == KeyCount / 2 ? DuckImage.Create(deck.KeySize) : null);
            }

            SetBrightness();
        }
    }

    /// <summary>Stops using the deck, without closing it.</summary>
    public void Detach()
    {
        lock (gate)
        {
            if (deck is not null)
            {
                deck.KeyChanged -= OnKeyChanged;
                deck.ConnectionChanged -= OnConnectionChanged;
                deck = null;
                down.Clear();
                keysDown = 0;
            }
        }
    }

    /// <summary>Reads the settings again and restarts the plugins.</summary>
    public void Reload()
    {
        lock (gate)
        {
            triedToLoad = false;
            plugins.RestartAll();
        }
    }

    /// <summary>Call many times a second: notices holds, setting changes and anything that needs redrawing.</summary>
    public void Tick()
    {
        lock (gate)
        {
            foreach (var (number, key) in down)
            {
                Run(number, key, key.WhileDown);
            }

            if (lastSlowChecks is null || time.GetElapsedTime(lastSlowChecks.Value) >= SlowChecksEvery)
            {
                lastSlowChecks = time.GetTimestamp();
                LoadSettingsIfChanged();
                CheckMuted();
                windows.WatchForeground();
                weather.Tick();
                TickPlugins();
            }

            while (navigations.TryDequeue(out var navigation))
            {
                if (tools.MayNavigate(navigation.Plugin))
                {
                    navigation.Change(navigator);
                }
            }

            if (settings is not null)
            {
                tools.Tick(busy: down.Count > 0);
            }

            DrawChangedKeys();
        }
    }

    private void TickPlugins()
    {
        var visible = deck is null ? [] : Enumerable.Range(0, KeyCount).Select(KeyAt).OfType<IPluginKey>().Select(key => key.View).ToHashSet();
        plugins.Tick(visible);
    }

    private void SetBrightness()
    {
        if (settings?.Brightness is { } percent)
        {
            deck?.SetBrightness(percent);
        }
    }

    private void CheckMuted() => muted = windows.ReadAudio() is { Muted: true };

    private void LoadSettingsIfChanged()
    {
        var file = new FileInfo(settingsPath);
        (DateTime, long)? version = file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
        if (triedToLoad && version == loadedVersion)
        {
            return;
        }

        try
        {
            if (version is null)
            {
                throw new FormatException("The file does not exist");
            }

            if (SettingsMigration.Migrate(settingsPath, time.GetLocalNow()) is { } backup)
            {
                log($"Settings changed to the new format. The old file is kept as {backup}");
                file.Refresh();
                version = (file.LastWriteTimeUtc, file.Length);
            }

            var loaded = SettingsFile.Parse(File.ReadAllText(settingsPath), Columns, Rows, services);
            foreach (var problem in loaded.Problems)
            {
                log($"Settings: {problem}");
            }

            log($"Settings loaded with {loaded.Problems.Count} problems from {settingsPath}");
            settings = loaded;
            navigator.SetPages([.. loaded.Pages.Keys], SettingsFile.HomePage);
            weather.Configure(loaded.WeatherLocation, loaded.WeatherUnit);
            tools.Setup = loaded.AppTools;
            plugins.Apply(loaded.Plugins, loaded.Theme);
            SetBrightness();
            shown.Clear();
        }
        catch (FormatException ex)
        {
            log($"Settings not loaded from {settingsPath}: {ex.Message}");
            log(settings is null ? "Fix and save the file to try again." : "Keeping the previous keys. Fix and save the file to try again.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!triedToLoad)
            {
                log($"Cannot read {settingsPath} yet: {ex.Message}");
            }

            triedToLoad = true;
            loadedVersion = null; // probably still being saved: try again soon
            return;
        }

        triedToLoad = true;
        loadedVersion = version;
    }

    private bool IsOnBar(int number) => number % Columns == 0 || number / Columns == Rows - 1;

    private IKey? KeyAt(int number)
    {
        if (settings is null)
        {
            return null;
        }

        var own = KeyAt(number, settings, navigator.Current);
        return IsOnBar(number) && settings.Takeovers.GetValueOrDefault(navigator.Current) is { } takeover
            ? takeover.Replace(own, number / Columns == Rows - 1, number % Columns) ?? own
            : own;
    }

    private static IKey? KeyAt(int number, Settings settings, string page)
    {
        var (row, column) = Math.DivRem(number, Columns);
        return column == 0 ? settings.LeftBar[row]
            : row == Rows - 1 ? settings.BottomBar[column - 1]
            : settings.Pages[page][row * (Columns - 1) + column - 1];
    }

    private void DrawChangedKeys()
    {
        fade.Tick(settings?.Takeovers.GetValueOrDefault(navigator.Current) is { HidesHome: true } takeover ? takeover : null);
        if (settings is null || deck is null)
        {
            return;
        }

        for (var number = 0; number < KeyCount; number++)
        {
            var key = KeyAt(number);
            var wanted = (key, key?.Content ?? "");
            if (shown.TryGetValue(number, out var current) && current == wanted)
            {
                continue;
            }

            shown[number] = wanted;
            try
            {
                deck.SetKeyImage(number, key?.Draw(deck.KeySize) ?? KeyPainter.Paint(
                    deck.KeySize, IsOnBar(number) ? settings.Theme.BarBackground : settings.Theme.GridBackground, _ => { }));
            }
            catch (Exception ex)
            {
                log($"Key {number} ({key?.Name ?? "empty"}) could not be drawn: {ex.Message}");
            }
        }
    }

    private void OnKeyChanged(KeyChange change)
    {
        lock (gate)
        {
            if (change.IsDown)
            {
                if (KeyAt(change.Key) is { } key)
                {
                    down[change.Key] = key;
                    keysDown = down.Count;
                    if (key is IPluginKey plugin)
                    {
                        tools.PluginKeyPressed(plugin.View.Plugin);
                    }

                    Run(change.Key, key, key.Press);
                }
            }
            else if (down.Remove(change.Key, out var key))
            {
                keysDown = down.Count;
                Run(change.Key, key, key.Release);
            }

            DrawChangedKeys();
        }
    }

    private void Run(int number, IKey key, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            log($"Key {number} ({key.Name}) failed: {ex.Message}");
        }
    }

    private void OnConnectionChanged(bool connected)
    {
        log(connected ? "Deck connected" : "Deck disconnected");
        lock (gate)
        {
            down.Clear(); // the release will never arrive, so it must not count as a hold
            keysDown = 0;
            if (connected)
            {
                shown.Clear();
                SetBrightness();
                DrawChangedKeys();
            }
        }
    }
}
