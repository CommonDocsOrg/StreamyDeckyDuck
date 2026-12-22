using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Weather;

namespace StreamyDeckyDuck.Tests;

/// <summary>Runs made-up plugins, good and bad, inside the whole app.</summary>
public sealed class PluginTests : IDisposable
{
    private const int Back = 0, Home = 5, Key = 1, ToPage = 2, App = 3, Last = 9;

    private const string Manifest = """
        { "contract": 1, "id": "fake", "name": "Fake", "version": "1", "entry": "Fake.dll",
          "keys": [ { "id": "key", "label": "Fake key" } ],
          "pages": [ { "id": "page", "label": "Fake page" }, { "id": "second", "label": "Second" } ],
          "settings": [
            { "name": "text", "label": "Text", "type": "text", "default": "abc" },
            { "name": "number", "label": "Number", "type": "number", "min": 1, "max": 10, "default": 5 },
            { "name": "choice", "label": "Choice", "type": "choice", "options": [ "a", "b" ], "default": "b" },
            { "name": "toggle", "label": "Toggle", "type": "toggle", "default": true },
            { "name": "folders", "label": "Folders", "type": "folders" },
            { "name": "picks", "label": "Picks", "type": "picks", "default": [ "x" ] } ] }
        """;

    private const string Layout = """
        { "version": 3, "leftBar": [ { "type": "back" }, { "type": "home" } ], "bottomBar": [],
          "plugins": { "fake": { "enabled": true, "settings": { } } },
          "pages": [ { "name": "home", "keys": [
            { "type": "plugin", "plugin": "fake" }, { "type": "page", "page": "plugin:fake" }, { "type": "app", "open": "a.exe" } ] } ] }
        """;

    private readonly string path = Path.GetTempFileName();
    private readonly FakeDeck deck = new();
    private readonly FakeWindows windows = new();
    private readonly FakeTime time = new();
    private readonly List<string> log = [];
    private readonly DeckController controller;

    public PluginTests()
    {
        controller = new DeckController(path, windows, new WeatherSource(_ => throw new InvalidOperationException(), time, Log), time, Log);
        controller.Attach(deck);
        File.WriteAllText(path, Layout);
    }

    public void Dispose()
    {
        controller.Plugins.End();
        File.Delete(path);
    }

    private void Log(string line)
    {
        lock (log)
        {
            log.Add(line);
        }
    }

    private bool Logged(string part)
    {
        lock (log)
        {
            return log.Any(line => line.Contains(part));
        }
    }

    private InstalledPlugin Install(Action<IPluginHost> start, Action? stop = null)
    {
        var plugin = new InstalledPlugin(PluginManifest.Parse(Manifest), () => new FakePlugin(start, stop), controller.PluginServices);
        controller.Plugins.Add(plugin);
        return plugin;
    }

    private void Save(string text)
    {
        var before = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, before.AddSeconds(1));
    }

    /// <summary>Plugins have their own threads, so give them real time; the app's clock moves only a little.</summary>
    private void Until(Func<bool> happened)
    {
        for (var tries = 0; tries < 1000; tries++)
        {
            time.Pass(20);
            controller.Tick();
            if (happened())
            {
                return;
            }

            Thread.Sleep(2);
        }

        lock (log)
        {
            Assert.Fail("It did not happen. Log: " + string.Join("; ", log));
        }
    }

    private void Pass(int milliseconds)
    {
        for (var passed = 0; passed < milliseconds; passed += 250)
        {
            time.Pass(250);
            controller.Tick();
        }
    }

    private static Tile Plain(Color color, Action? press = null) => new("tile", _ => { }, press, color);

    private bool Shows(int key, Color color)
    {
        controller.Tick();
        var bgr = deck.Images[key]?.Bgr;
        return bgr is not null && bgr[0] == color.B && bgr[1] == color.G && bgr[2] == color.R;
    }

    [Fact]
    public void LiveKeyIsShownPressedAndRedrawnOnlyWhenItChanges()
    {
        IPluginHost? host = null;
        var presses = 0;
        Install(h => (host = h).SetKey("key", Plain(Color.Red, () => presses++)));
        Until(() => Shows(Key, Color.Red));
        deck.Tap(Key);
        Until(() => presses == 1);

        deck.Drawn.Clear();
        host!.SetKey("key", Plain(Color.Red, () => presses += 10));
        controller.Tick();
        Assert.Empty(deck.Drawn);
        deck.Tap(Key); // the new action counts even though the picture is the same
        Until(() => presses == 11);

        host.SetKey("key", Plain(Color.Lime));
        controller.Tick();
        Assert.Equal([Key], deck.Drawn);
        Assert.True(Shows(Key, Color.Lime));
    }

    [Fact]
    public void PluginCanOpenAppsAndPages()
    {
        Install(h =>
        {
            h.SetKey("key", Plain(Color.Red, () => h.ShowPage("second")));
            h.SetPage("page", [Plain(Color.Blue)]);
            h.SetPage("second", [Plain(Color.Lime, () => h.Open("b.exe", "-y")), h.CreateShortcut("c.exe", "C"), Plain(Color.Red, h.GoBack)]);
        });
        Until(() => Shows(Key, Color.Red));
        deck.Tap(Key);
        Until(() => Shows(Key, Color.Lime));
        deck.Tap(Key);
        deck.Tap(ToPage);
        Until(() => windows.Did.Count == 2);
        Assert.Equal(["open b.exe [-y]", "open c.exe []"], windows.Did);
        deck.Tap(App);
        Until(() => Shows(Key, Color.Red));
        deck.Tap(ToPage);
        Assert.True(Shows(Key, Color.Blue));
        deck.Tap(Back);
        Assert.True(Shows(Key, Color.Red));
    }

    [Fact]
    public void LongPageIsSplit()
    {
        Install(h => h.SetPage("page", [.. Enumerable.Range(0, 10).Select(i => new Tile($"{i}", _ => { }, () => h.Open($"{i}"), Color.FromArgb(10 * i + 5, 0, 0)))]));
        Until(() => controller.Plugins.Find("fake")!.Session?.Page("page") is not null);
        deck.Tap(ToPage);
        Assert.True(Shows(8, Color.FromArgb(65, 0, 0))); // the seventh
        deck.Tap(Last);
        Assert.True(Shows(Key, Color.FromArgb(75, 0, 0))); // the eighth
        deck.Tap(ToPage);
        Until(() => windows.Did.Count == 1);
        Assert.Equal("open 8 []", windows.Did[0]);
        deck.Tap(Last);
        Assert.True(Shows(Key, Color.FromArgb(5, 0, 0)));
    }

    [Theory]
    [InlineData("start")]
    [InlineData("draw")]
    [InlineData("press")]
    [InlineData("repeat")]
    [InlineData("later")]
    [InlineData("undeclared")]
    public void ThrowingPluginShowsAnErrorAndTheRestGoesOn(string when)
    {
        var starts = 0;
        var plugin = Install(h =>
        {
            starts++;
            Throw("start");
            h.SetKey("key", new Tile("key", _ => Throw("draw"), () => Throw("press"), Color.Red));
            if (when == "undeclared")
            {
                h.SetKey("other", Plain(Color.Red));
            }

            h.Every(TimeSpan.FromSeconds(1), async () =>
            {
                Throw("repeat");
                await Task.Delay(1);
                Throw("later");
            });
        });
        if (when == "press")
        {
            Until(() => Shows(Key, Color.Red));
            deck.Tap(Key);
        }

        Until(() => plugin.Error is not null);
        Assert.True(Logged("Plugin Fake stopped: "));
        Assert.False(Shows(Key, Color.Red));
        deck.Tap(App);
        Assert.Equal(["open a.exe []"], windows.Did);

        deck.Tap(Key); // press to retry
        Until(() => starts == 2);

        void Throw(string place)
        {
            if (place == when)
            {
                throw new InvalidOperationException("boom");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HangingPluginIsStoppedAndTheRestGoesOn(bool duringPress)
    {
        using var never = new ManualResetEventSlim();
        using var hanging = new ManualResetEventSlim();
        var plugin = Install(h =>
        {
            h.SetKey("key", Plain(Color.Red, Hang));
            if (!duringPress)
            {
                Hang();
            }
        });
        Until(() => Shows(Key, Color.Red));
        if (duringPress)
        {
            deck.Tap(Key);
        }

        Assert.True(hanging.Wait(5000));
        Pass(4000);
        Assert.Null(plugin.Error);
        Pass(2000);
        Assert.Contains("did not respond", plugin.Error);
        Assert.False(Shows(Key, Color.Red));
        deck.Tap(App);
        Assert.Single(windows.Did);
        deck.Tap(ToPage);
        deck.Tap(Home);
        never.Set();

        void Hang()
        {
            hanging.Set();
            never.Wait();
        }
    }

    /// <summary>A plugin that stalls in Start as long as the test wants, and counts its runs.</summary>
    private sealed class Stalling : IDisposable
    {
        public readonly ManualResetEventSlim MayGoOn = new();
        public int Starts, Stops, Running;

        public void Start(IPluginHost host)
        {
            Interlocked.Increment(ref Starts);
            Interlocked.Increment(ref Running);
            host.SetKey("key", Plain(Color.Red));
            MayGoOn.Wait();
            Interlocked.Decrement(ref Running);
        }

        public void Dispose() => MayGoOn.Set();
    }

    [Fact]
    public void AfterAStallThePluginComesBackButOnlyWhenTheOldRunIsOver()
    {
        using var stalling = new Stalling();
        var plugin = Install(stalling.Start, () => stalling.Stops++);
        Until(() => stalling.Running == 1);
        Pass(6000);
        Assert.Contains("did not respond for 5 seconds while starting", plugin.Error);
        Assert.True(plugin.WillRetry);
        Pass(600_000); // stuck for ten minutes: no second run beside it
        Assert.Equal(1, stalling.Starts);
        stalling.MayGoOn.Set();
        Until(() => plugin.Session!.HasEnded);
        Assert.True(Logged("starting did end, after"));
        Pass(4500);
        Assert.Equal(1, stalling.Starts);
        Pass(1000);
        Until(() => stalling.Starts == 2 && Shows(Key, Color.Red));
        Assert.Null(plugin.Error);
        Assert.Equal(1, stalling.Stops);
    }

    [Fact]
    public void RetriesTakeLongerAndEndButThePressStillWorks()
    {
        var starts = 0;
        var plugin = Install(_ =>
        {
            starts++;
            throw new OutOfMemoryException("no memory");
        });
        Until(() => plugin.Session?.HasEnded == true);
        foreach (var (wait, expected) in new[] { (5000, 2), (30_000, 3), (120_000, 4) })
        {
            Pass(wait - 2500);
            Assert.Equal(expected - 1, starts);
            Pass(3000);
            Until(() => starts == expected && plugin.Session!.HasEnded);
        }

        Assert.False(plugin.WillRetry);
        Pass(3_600_000);
        Assert.Equal(4, starts);
        deck.Tap(Key);
        Until(() => starts == 5);
    }

    [Fact]
    public void AMistakeInThePluginIsNotRetried()
    {
        var starts = 0;
        var plugin = Install(_ =>
        {
            starts++;
            throw new InvalidOperationException("oh");
        });
        Until(() => plugin.Error is not null);
        Pass(600_000);
        Assert.Equal(1, starts);
    }

    [Fact]
    public void PressingAgainAndAgainDoesNotCollectStuckRuns()
    {
        using var stalling = new Stalling();
        var plugin = Install(stalling.Start);
        for (var i = 0; i < 8; i++)
        {
            var expected = Math.Min(i + 1, InstalledPlugin.MostStuck);
            Until(() => stalling.Running == expected);
            Pass(6000);
            Assert.NotNull(plugin.Error);
            deck.Tap(Key);
        }

        Assert.Equal(InstalledPlugin.MostStuck, stalling.Starts);
        Assert.True(Logged("still stuck"));
        stalling.MayGoOn.Set();
        Until(() => stalling.Running == 0);
    }

    [Fact]
    public void TimeInWhichTheAppItselfStoodStillIsNotBlamedOnThePlugin()
    {
        using var stalling = new Stalling();
        var plugin = Install(stalling.Start);
        Until(() => stalling.Running == 1);
        for (var i = 0; i < 4; i++)
        {
            time.Pass(3_600_000); // the PC slept
            controller.Tick();
        }

        Assert.Null(plugin.Error);
        Pass(6000);
        Assert.NotNull(plugin.Error);
    }

    [Fact]
    public void RepeatedWorkPausesWhileItsPageIsNotVisible()
    {
        int always = 0, onPage = 0;
        Install(h =>
        {
            h.SetKey("key", Plain(Color.Red));
            h.Every(TimeSpan.FromSeconds(1), () => Count(ref always));
            h.Every(TimeSpan.FromSeconds(1), () => Count(ref onPage), whileVisible: "page");
        });
        Until(() => always == 1);
        for (var i = 2; i < 5; i++)
        {
            Pass(1000);
            Until(() => always == i);
        }

        Assert.Equal(0, onPage);
        deck.Tap(ToPage);
        Pass(250);
        Until(() => onPage == 1); // at once
        deck.Tap(Home);
        Pass(250);
        var before = onPage;
        Pass(3000);
        Thread.Sleep(50);
        Assert.Equal(before, onPage);

        static Task Count(ref int counter)
        {
            Interlocked.Increment(ref counter);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void CodeAfterAnAwaitIsOnThePluginThread()
    {
        int? started = null, resumed = null;
        Install(h =>
        {
            started = Environment.CurrentManagedThreadId;
            h.Every(TimeSpan.FromHours(1), async () =>
            {
                await Task.Delay(5);
                resumed = Environment.CurrentManagedThreadId;
            });
        });
        Until(() => resumed is not null);
        Assert.Equal(started, resumed);
    }

    [Fact]
    public void SettingsReachThePluginAndAChangeRestartsIt()
    {
        List<string> seen = [];
        var stops = 0;
        var token = CancellationToken.None;
        var plugin = Install(
            h =>
            {
                token = h.Stopping;
                h.SetChoices("picks", [new Choice("x", "The X"), new Choice("y", "The Y")]);
                seen.Add($"{h.GetText("text")} {h.GetNumber("number")} {h.GetText("choice")} {h.GetToggle("toggle")} "
                    + $"[{string.Join(",", h.GetList("folders"))}] [{string.Join(",", h.GetList("picks"))}]");
            },
            () => stops++);
        Until(() => seen.Count == 1);
        Assert.Equal("abc 5 b True [] [x]", seen[0]);
        Assert.Equal(["The X", "The Y"], plugin.Choices("picks").Select(c => c.Label));

        var first = token;
        Save(Layout.Replace("\"settings\": { }", """
            "settings": { "text": "new", "number": 99, "choice": "a", "toggle": false, "folders": ["C:\\a", "C:\\b"], "picks": ["y", "x"] }
            """));
        Pass(500);
        Until(() => seen.Count == 2 && stops == 1 && first.IsCancellationRequested);
        Assert.Equal(@"new 10 a False [C:\a,C:\b] [y,x]", seen[1]);

        Save(File.ReadAllText(path) + " "); // nothing about the plugin changed
        Pass(500);
        Save(File.ReadAllText(path).Replace("\"enabled\": true", "\"enabled\": false"));
        Pass(500);
        Until(() => stops == 2);
        Assert.Equal(2, seen.Count);
        deck.Tap(Key);
        controller.Tick();
    }

    [Theory]
    [InlineData("\"contract\": 1", "\"contract\": 2", "contract 2")]
    [InlineData("\"id\": \"fake\"", "\"id\": \"../x\"", "\"id\" may only")]
    [InlineData("Fake.dll", "..\\\\Fake.dll", "own folder")]
    [InlineData("\"type\": \"toggle\"", "\"type\": \"slider\"", "not a type of setting")]
    [InlineData("\"name\": \"Fake\",", "", "\"name\" is missing")]
    [InlineData("\"entry\"", "entry", "not valid")]
    public void BadManifestIsExplained(string good, string bad, string message) =>
        Assert.Contains(message, Assert.Throws<FormatException>(() => PluginManifest.Parse(Manifest.Replace(good, bad))).Message);

    [Fact]
    public void BrokenPluginFoldersAreSkippedOrShownAsErrors()
    {
        var folder = Directory.CreateTempSubdirectory("deck-plugins");
        try
        {
            Add("a-bad-manifest", "{");
            Add("b-no-dll", Manifest);
            Add("c-same-id", Manifest);
            folder.CreateSubdirectory("d-empty");
            controller.Plugins.Discover(folder.FullName, controller.PluginServices);
            Assert.Equal("fake", Assert.Single(controller.Plugins.Plugins).Manifest.Id);
            Assert.True(Logged("a-bad-manifest skipped"));
            Assert.True(Logged("already a plugin with the id"));
            Until(() => controller.Plugins.Find("fake")!.Error is not null);
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        void Add(string name, string manifest) =>
            File.WriteAllText(Path.Combine(folder.CreateSubdirectory(name).FullName, PluginManifest.FileName), manifest);
    }

    /// <summary>Plugins that come with the app, loaded from their DLLs.</summary>
    [Fact]
    public void ShippedPluginsWork()
    {
        controller.Plugins.Discover(Path.Combine(AppContext.BaseDirectory, "plugins"), controller.PluginServices);
        File.WriteAllText(path, """
            { "version": 3, "leftBar": [], "bottomBar": [],
              "plugins": { "favorite-folders": { "settings": { "folders": [ "shell:Downloads", "D:\\work" ] } } },
              "pages": [ { "name": "home", "keys": [
                { "type": "plugin", "plugin": "favorite-folders" }, { "type": "plugin", "plugin": "weather" } ] } ] }
            """);
        Until(() => controller.Plugins.Plugins.Where(p => p.Manifest.Keys.Any(key => key.Id == "open")).All(p => p.Session is { } s && s.Key("open") is not null && s.Page(p.Manifest.Pages[0].Id) is not null));
        Assert.Equal(["Downloads", "work"], controller.Plugins.Find("favorite-folders")!.Session!.Page("folders")!.Select(t => t.Name));
        Until(() => controller.Plugins.Find("weather")!.Session!.Page("details")!.Single().Name == "Weather set city");

        var weatherKey = deck.Images[ToPage];
        deck.Tap(Key);
        Until(() => deck.Images[ToPage] != weatherKey);
        deck.Tap(ToPage);
        Until(() => windows.Did.Count > 0);
        Assert.Equal(@"open D:\work []", windows.Did[0]);
    }

    [Fact]
    public void ACopyThatTheUserAddedOfAPluginThatComesWithTheAppIsSkipped()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "plugins");
        Assert.Equal(["FavoriteFolders", "NotepadTools", "PcStats", "TopApps", "Weather"], Directory.GetDirectories(shipped).Select(own => Path.GetFileName(own)).Order());
        controller.Plugins.Discover(shipped, controller.PluginServices);
        controller.Plugins.Discover(shipped, controller.PluginServices);
        Assert.Equal(5, controller.Plugins.Plugins.Count);
        Assert.True(Logged("there is already a plugin with the id \"notepad-tools\""));
    }

    [Fact]
    public void PluginCanReplaceADefaultAndWriteANote()
    {
        IReadOnlyList<string> list = [];
        var plugin = new InstalledPlugin(PluginManifest.Parse("""
            { "contract": 1, "id": "p", "name": "P", "version": "1", "description": "", "entry": "P.dll",
              "settings": [ { "name": "show", "label": "Show", "type": "picks", "default": [ "a" ] }, { "name": "say", "label": "Say", "type": "note" } ] }
            """), () => new FakePlugin(h =>
        {
            h.SetDefault("show", ["a", "b"]);
            h.SetNote("say", "hello");
            list = h.GetList("show");
        }, null), controller.PluginServices);
        controller.Plugins.Add(plugin);
        Until(() => list.Count == 2);
        Assert.Equal("hello", plugin.Note("say"));
        Assert.Equal("""["a","b"]""", plugin.Manifest.Settings[0].Default!.Value.GetRawText());

        Save("""{ "version": 3, "leftBar": [], "bottomBar": [], "pages": [ { "name": "home", "keys": [] } ], "plugins": { "p": { "settings": { "show": [ "c" ] } } } }""");
        Until(() => list.SequenceEqual(["c"]));
    }

    [Fact]
    public void PcStatsAreRead()
    {
        controller.Plugins.Discover(Path.Combine(AppContext.BaseDirectory, "plugins"), controller.PluginServices);
        File.WriteAllText(path, """
            { "version": 3, "leftBar": [], "bottomBar": [],
              "pages": [ { "name": "home", "keys": [ { "type": "plugin", "plugin": "pc-stats" } ] } ] }
            """);
        var stats = controller.Plugins.Find("pc-stats")!;
        Until(() => stats.Choices("show").Count > 0);
        deck.Tap(Key);

        // It reads the real PC, so only what every PC has can be checked.
        Until(() => stats.Session!.Page("stats")!.Count >= 8);
        Assert.Contains("This PC", stats.Session!.Page("stats")!.Select(tile => tile.Name));
        Assert.Null(stats.Error);
    }

    /// <summary>That is what happens when saving settings restarts the plugin. The sensor library cannot do both at once.</summary>
    [Fact]
    public async Task PcStatsCanOpenWhileTheOneBeforeCloses()
    {
        var plugin = new PluginLoader(Path.Combine(AppContext.BaseDirectory, "plugins", "PcStats", "PcStats.dll")).Create();
        var type = plugin.GetType().Assembly.GetType("PcStats.HardwareReader")!;
        IDisposable Open() => (IDisposable)Activator.CreateInstance(type, TimeProvider.System)!;
        int Read(IDisposable reader) => ((System.Collections.ICollection)type.GetMethod("Read")!.Invoke(reader, [false])!).Count;

        var reader = Open();
        Assert.True(Read(reader) >= 8);
        for (var i = 0; i < 6; i++)
        {
            var closing = Task.Run(reader.Dispose);
            reader = Open();
            Assert.True(Read(reader) >= 8);
            await closing;
        }

        reader.Dispose();
    }

    private sealed class FakePlugin(Action<IPluginHost> start, Action? stop) : DeckPlugin
    {
        public override void Start(IPluginHost host) => start(host);
        public override void Stop() => stop?.Invoke();
    }
}
