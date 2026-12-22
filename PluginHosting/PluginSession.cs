using System.Collections.Concurrent;
using System.Text.Json;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Weather;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.PluginHosting;

/// <summary>What plugins need from the rest of the app.</summary>
/// <param name="DataFolder">Has a folder for each plugin.</param>
/// <param name="Navigate">Queues a page change, because plugins are on other threads.</param>
public sealed record PluginServices(
    IWindowsActions Windows, WeatherSource Weather, TimeProvider Time, Action<Action<Navigator>> Navigate, Action<string> Log,
    Func<bool> IsKeyDown, string DataFolder);

/// <summary>A tile after drawing. Two with equal pictures have the same Version, so they are not redrawn.</summary>
internal sealed record DrawnTile(string Name, KeyImage Image, Action? Press, int Version);

/// <summary>
/// One run of a plugin, from start to stop. All plugin code runs on this session's thread and the app never waits
/// for it, so a plugin that hangs only loses its own keys.
/// </summary>
internal sealed class PluginSession : IPluginHost
{
    public const int KeySize = 72;
    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(5);

    private readonly PluginManifest manifest;
    private readonly PluginServices services;
    private readonly IReadOnlyDictionary<string, JsonElement> values;
    private readonly BlockingCollection<Action> calls = [];
    private readonly CancellationTokenSource stopping = new();
    private readonly Lock gate = new();
    private readonly Dictionary<string, DrawnTile> keys = [];
    private readonly Dictionary<string, IReadOnlyList<DrawnTile>> pages = [];
    private readonly Dictionary<string, IReadOnlyList<Choice>> choices = [];
    private readonly Dictionary<string, Action> actions = [];
    private readonly Dictionary<string, string> notes = [];
    private readonly Dictionary<string, JsonElement> defaults = [];
    private readonly List<Repeat> repeats = [];
    private DeckPlugin? plugin;
    private long callStarted; // 0 between calls
    private int versions;

    public PluginSession(
        PluginManifest manifest, Func<DeckPlugin> create, IReadOnlyDictionary<string, JsonElement> values, Theme theme, PluginServices services)
    {
        this.manifest = manifest;
        this.values = values;
        this.services = services;
        Theme = theme;
        Stopping = stopping.Token;
        Call(() =>
        {
            plugin = create();
            plugin.Start(this);
        });
        new Thread(RunCalls) { IsBackground = true, Name = $"Plugin {manifest.Id}" }.Start();
    }

    /// <summary>Why the plugin was stopped, or null while it is fine.</summary>
    public string? Error { get; private set; }

    public Theme Theme { get; }
    public CancellationToken Stopping { get; }
    public TimeProvider Time => services.Time;

    public DrawnTile? Key(string id)
    {
        lock (gate)
        {
            return keys.GetValueOrDefault(id);
        }
    }

    public IReadOnlyList<DrawnTile>? Page(string id)
    {
        lock (gate)
        {
            return pages.GetValueOrDefault(id);
        }
    }

    public IReadOnlyList<Choice> Choices(string setting)
    {
        lock (gate)
        {
            return choices.GetValueOrDefault(setting) ?? [];
        }
    }

    public string Note(string setting)
    {
        lock (gate)
        {
            return notes.GetValueOrDefault(setting) ?? "";
        }
    }

    /// <summary>The manifest with the defaults that the plugin has replaced.</summary>
    public PluginManifest CurrentManifest()
    {
        lock (gate)
        {
            return defaults.Count == 0 ? manifest : manifest with
            {
                Settings = [.. manifest.Settings.Select(s => defaults.TryGetValue(s.Name, out var value) ? s with { Default = value } : s)],
            };
        }
    }

    public void Press(DrawnTile tile)
    {
        if (tile.Press is { } press)
        {
            Call(press);
        }
    }

    /// <summary>Does what the button of an "action" setting is for. False if the plugin has nothing for it.</summary>
    public bool RunAction(string setting)
    {
        Action? action;
        lock (gate)
        {
            action = Error is null ? actions.GetValueOrDefault(setting) : null;
        }

        if (action is not null)
        {
            Call(action);
        }

        return action is not null;
    }

    /// <summary>Call a few times a second: stops the plugin if it hangs, and starts repeated work that is due.</summary>
    public void Tick(IReadOnlySet<string> visible)
    {
        List<Repeat> due = [];
        lock (gate)
        {
            if (Error is not null)
            {
                return;
            }

            if (!IsHanging())
            {
                foreach (var repeat in repeats)
                {
                    var active = repeat.WhileVisible is null || visible.Contains(repeat.WhileVisible);
                    var appeared = active && !repeat.WasActive;
                    repeat.WasActive = active;
                    if (active && !repeat.Running
                        && (appeared || repeat.LastRun is not { } last || services.Time.GetElapsedTime(last) >= repeat.Interval))
                    {
                        repeat.Running = true;
                        repeat.LastRun = services.Time.GetTimestamp();
                        due.Add(repeat);
                    }
                }
            }
        }

        if (IsHanging())
        {
            Fail($"it did not respond for {CallLimit.TotalSeconds} seconds");
        }

        foreach (var repeat in due)
        {
            Call(() => Run(repeat));
        }
    }

    /// <summary>Ends the session without waiting for the plugin.</summary>
    public void End()
    {
        Call(() => plugin?.Stop());
        calls.CompleteAdding();
        stopping.CancelAsync();
    }

    private bool IsHanging()
    {
        var started = Interlocked.Read(ref callStarted);
        return started != 0 && services.Time.GetElapsedTime(started) > CallLimit;
    }

    private void Call(Action call)
    {
        try
        {
            calls.Add(call);
        }
        catch (InvalidOperationException)
        {
            // The session has ended.
        }
    }

    private void RunCalls()
    {
        SynchronizationContext.SetSynchronizationContext(new Context(this));
        foreach (var call in calls.GetConsumingEnumerable())
        {
            Interlocked.Exchange(ref callStarted, services.Time.GetTimestamp());
            try
            {
                call();
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
            }

            Interlocked.Exchange(ref callStarted, 0);
        }
    }

    private void Run(Repeat repeat)
    {
        var work = repeat.Work();
        if (work.IsCompleted)
        {
            Finished(work);
        }
        else
        {
            work.ContinueWith(Finished, TaskScheduler.Default);
        }

        void Finished(Task finished)
        {
            lock (gate)
            {
                repeat.Running = false;
            }

            if (finished.Exception?.InnerException is { } problem && !Stopping.IsCancellationRequested)
            {
                Fail(problem.Message);
            }
        }
    }

    private void Fail(string reason)
    {
        lock (gate)
        {
            if (Error is not null || calls.IsAddingCompleted)
            {
                return;
            }

            Error = reason;
        }

        services.Log($"Plugin {manifest.Name} stopped: {reason}");
        End();
    }

    private DrawnTile Paint(Tile tile, DrawnTile? before)
    {
        var image = KeyPainter.Paint(KeySize, tile.Background ?? Theme.GridBackground, tile.Draw);
        var same = before is not null && before.Image.Bgr.AsSpan().SequenceEqual(image.Bgr);
        return new DrawnTile(tile.Name, image, tile.Press, same ? before!.Version : Interlocked.Increment(ref versions));
    }

    // ---- IPluginHost

    public void Log(string message) => services.Log($"{manifest.Name}: {message}");

    public void SetKey(string key, Tile tile)
    {
        CheckDeclared(manifest.Keys, key, "key");
        var drawn = Paint(tile, Key(key));
        lock (gate)
        {
            keys[key] = drawn;
        }
    }

    public void SetPage(string page, IReadOnlyList<Tile> tiles)
    {
        CheckDeclared(manifest.Pages, page, "page");
        var before = Page(page);
        var drawn = tiles.Select((tile, i) => Paint(tile, before?.ElementAtOrDefault(i))).ToList();
        lock (gate)
        {
            pages[page] = drawn;
        }
    }

    public Tile CreateShortcut(string target, string label) => new(
        label,
        g => AppKey.DrawShortcut(g, target, label, services.Windows, Theme),
        () => Open(target));

    public void Every(TimeSpan interval, Func<Task> work, string? whileVisible = null)
    {
        lock (gate)
        {
            repeats.Add(new Repeat(interval, work, whileVisible));
        }
    }

    public void ShowPage(string page)
    {
        CheckDeclared(manifest.Pages, page, "page");
        services.Navigate(navigator => navigator.GoTo(PluginManager.PageName(manifest, page)));
    }

    public void ShowHome() => services.Navigate(navigator => navigator.Home());
    public void GoBack() => services.Navigate(navigator => navigator.Back());
    public void Open(string target, string arguments = "", bool newWindow = false) => services.Windows.Open(target, arguments, newWindow);
    public Bitmap? ReadIcon(string target, int size) => services.Windows.ReadIcon(target, size);
    public Task<WeatherReport> GetWeatherAsync(string location, TemperatureUnit unit) => services.Weather.Get(location, unit);

    public void SetChoices(string setting, IReadOnlyList<Choice> offered)
    {
        Declared(setting, SettingKind.Pick, SettingKind.Picks);
        lock (gate)
        {
            choices[setting] = [.. offered];
        }
    }

    public void SetAction(string setting, Action action)
    {
        Declared(setting, SettingKind.Action);
        lock (gate)
        {
            actions[setting] = action;
        }
    }

    public void SetNote(string setting, string text)
    {
        Declared(setting, SettingKind.Note);
        lock (gate)
        {
            notes[setting] = text;
        }
    }

    public void SetDefault(string setting, IReadOnlyList<string> items)
    {
        Declared(setting, SettingKind.Folders, SettingKind.Picks);
        lock (gate)
        {
            defaults[setting] = JsonSerializer.SerializeToElement(items);
        }
    }

    public string DataFolder => Directory.CreateDirectory(Path.Combine(services.DataFolder, manifest.Id)).FullName;
    public bool IsKeyDown => services.IsKeyDown();
    public AppInfo? GetForegroundApp() => services.Windows.ForegroundApp();
    public IReadOnlyList<AppInfo> GetRunningApps() => services.Windows.RunningApps();
    public IReadOnlyList<AppInfo> GetPinnedApps() => services.Windows.PinnedApps();
    public IReadOnlyList<AppInfo> GetInstalledApps() => services.Windows.InstalledApps();

    public string GetText(string setting) =>
        Value(setting, JsonValueKind.String, SettingKind.Text, SettingKind.Choice, SettingKind.Pick)?.GetString() ?? "";

    public double GetNumber(string setting)
    {
        var declared = Declared(setting, SettingKind.Number);
        return Math.Clamp(Value(setting, JsonValueKind.Number, SettingKind.Number)?.GetDouble() ?? declared.Min, declared.Min, declared.Max);
    }

    public bool GetToggle(string setting) => Value(setting, JsonValueKind.True, SettingKind.Toggle)?.GetBoolean() ?? false;

    public IReadOnlyList<string> GetList(string setting) =>
        Value(setting, JsonValueKind.Array, SettingKind.Folders, SettingKind.Picks) is { } list
            ? [.. list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)]
            : [];

    private JsonElement? Value(string setting, JsonValueKind wanted, params SettingKind[] kinds)
    {
        var declared = Declared(setting, kinds);
        if (values.TryGetValue(setting, out var value))
        {
            var kind = value.ValueKind == JsonValueKind.False ? JsonValueKind.True : value.ValueKind;
            if (kind == wanted)
            {
                return value;
            }

            Log($"the setting \"{setting}\" has the wrong kind of value, so the default is used");
        }

        lock (gate)
        {
            return defaults.TryGetValue(setting, out var replaced) ? replaced : declared.Default;
        }
    }

    private PluginSetting Declared(string setting, params SettingKind[] kinds) =>
        manifest.Settings.FirstOrDefault(s => s.Name == setting && kinds.Contains(s.Kind))
        ?? throw new ArgumentException($"{PluginManifest.FileName} does not declare a setting \"{setting}\" of that type");

    private static void CheckDeclared(IReadOnlyList<PluginView> views, string id, string what)
    {
        if (views.All(view => view.Id != id))
        {
            throw new ArgumentException($"{PluginManifest.FileName} does not declare a {what} \"{id}\"");
        }
    }

    /// <summary>Brings the plugin's code back to its thread after an await.</summary>
    private sealed class Context(PluginSession session) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => session.Call(() => callback(state));
        public override void Send(SendOrPostCallback callback, object? state) => throw new NotSupportedException();
        public override SynchronizationContext CreateCopy() => this;
    }

    private sealed class Repeat(TimeSpan interval, Func<Task> work, string? whileVisible)
    {
        public TimeSpan Interval => interval;
        public Func<Task> Work => work;
        public string? WhileVisible => whileVisible;
        public bool Running, WasActive;
        public long? LastRun;
    }
}
