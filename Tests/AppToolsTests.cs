using System.Text.Json;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Weather;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Tests;

/// <summary>Tools that follow the app in front, the Home key, and pages that replace the bars.</summary>
public sealed class AppToolsTests : IDisposable
{
    private const int Back = 0, FirstTile = 1, OtherPage = 2, Home = 5, Clock = 10, PlayPause = 11;

    private const string Tools = """
        { "contract": 1, "id": "tools", "name": "Tools", "version": "1", "entry": "x.dll", "apps": [ "editor.exe" ], "appPage": "tools",
          "pages": [ { "id": "other", "label": "Other" }, { "id": "tools", "label": "Tools" } ] }
        """;

    private const string Immersive = """
        { "contract": 1, "id": "tools", "name": "Tools", "version": "1", "entry": "x.dll", "apps": [ "editor.exe" ],
          "pages": [ { "id": "tools", "label": "Tools",
            "takeOver": { "bottomRow": true, "back": true, "reason": "A picture on all keys" }, "hideHome": { "reason": "Same" } } ] }
        """;

    private const string Layout = """
        { "version": 3, "leftBar": [ { "type": "back" }, { "type": "home" }, { "type": "clock" } ],
          "bottomBar": [ { "type": "media", "action": "playPause" }, { "type": "media", "action": "next" } ],
          "appTools": { "open": true }, "plugins": { "tools": { } },
          "pages": [ { "name": "home", "keys": [ { "type": "app", "open": "a.exe" }, { "type": "page", "page": "more" } ] },
            { "name": "more", "keys": [ { "type": "app", "open": "b.exe" } ] } ] }
        """;

    private static readonly string Manual = Layout.Replace("\"open\": true", "\"open\": false");

    private readonly string path = Path.GetTempFileName();
    private readonly FakeDeck deck = new();
    private readonly FakeWindows windows = new() { FrontProgram = "browser.exe" };
    private readonly FakeTime time = new();
    private readonly List<string> log = [];
    private readonly DeckController controller;
    private IPluginHost host = null!;

    public AppToolsTests()
    {
        controller = new DeckController(path, windows, new WeatherSource(_ => throw new InvalidOperationException(), time, Log), time, Log);
        controller.Attach(deck);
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

    private void Do(string what)
    {
        lock (windows.Did)
        {
            windows.Did.Add(what);
        }
    }

    private string[] Did()
    {
        lock (windows.Did)
        {
            var did = windows.Did.ToArray();
            windows.Did.Clear();
            return did;
        }
    }

    private static Tile Plain(string name, Action? press = null) => new(name, g => g.Clear(Color.FromArgb(name.Length * 20, 90, 40)), press);

    private InstalledPlugin Install(string manifest, Action<IPluginHost>? start = null)
    {
        var plugin = new InstalledPlugin(PluginManifest.Parse(manifest), () => new Plugin(this, start), controller.PluginServices);
        controller.Plugins.Add(plugin);
        return plugin;
    }

    private sealed class Plugin(AppToolsTests test, Action<IPluginHost>? start) : DeckPlugin
    {
        public override void Start(IPluginHost host)
        {
            host.SetPage("tools", [Plain("tool", () => test.Do("tool"))]);
            start?.Invoke(host);
            test.host = host;
        }
    }

    private void Begin(string settings, params InstalledPlugin[] plugins)
    {
        File.WriteAllText(path, settings);
        controller.Tick();
        for (var tries = 0; (host is null || plugins.Any(p => p.Session?.Page("tools") is null)) && tries < 1000; tries++)
        {
            Thread.Sleep(2);
        }

        Pass(500);
    }

    private void Change(string settings)
    {
        var before = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, settings);
        File.SetLastWriteTimeUtc(path, before.AddSeconds(1));
        Pass(500);
    }

    private void Pass(int milliseconds)
    {
        for (var passed = 0; passed < milliseconds; passed += 25)
        {
            time.Pass(25);
            controller.Tick();
        }
    }

    private void GoTo(string? program, int milliseconds = 400)
    {
        windows.FrontProgram = program;
        Pass(milliseconds);
    }

    /// <summary>What the first tile of the grid does tells which page shows.</summary>
    private string Showing()
    {
        Did();
        deck.Tap(FirstTile);
        for (var tries = 0; tries < 500; tries++)
        {
            if (Did() is [var what, ..])
            {
                return what switch { "open a.exe []" => "home", "open b.exe []" => "more", _ => what };
            }

            Thread.Sleep(2);
        }

        return "nothing";
    }

    // ---- The one that comes with the app

    [Fact]
    public void NotepadToolsWaitOnTheHomeKeyForNewUsers()
    {
        var folder = Directory.CreateTempSubdirectory("deck-notepad");
        try
        {
            var own = folder.CreateSubdirectory("NotepadTools").FullName;
            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "plugins", "NotepadTools"), "*.*"))
            {
                File.Copy(file, Path.Combine(own, Path.GetFileName(file)));
            }

            controller.Plugins.Discover(folder.FullName, controller.PluginServices);
            File.Copy(Path.Combine(AppContext.BaseDirectory, SettingsFile.SampleName), path, overwrite: true); // what a new user starts with
            controller.Tick();
            var tools = controller.Plugins.Find("notepad-tools")!;
            for (var tries = 0; tools.Session?.Page("tools") is null && tries < 1000; tries++)
            {
                Thread.Sleep(2);
            }

            GoTo("notepad.exe", 3000);
            deck.Tap(FirstTile);
            Pass(1000);
            Thread.Sleep(100);
            Assert.Empty(Did());
            deck.Tap(Home);
            Pass(1000);
            Assert.StartsWith("keys Ctrl+B", Showing());
        }
        finally
        {
            controller.Plugins.End();
            try
            {
                folder.Delete(recursive: true);
            }
            catch (UnauthorizedAccessException)
            {
                // Its DLL stays in use until the tests end.
            }
        }
    }

    // ---- Opening by itself

    [Fact]
    public void ToolsOpenWithTheAppAndTheDeckGoesBackAfterwards()
    {
        Begin(Layout, Install(Tools));
        deck.Tap(OtherPage);
        Assert.Equal("more", Showing());
        GoTo("EDITOR.exe");
        Assert.Equal("tool", Showing());
        GoTo("browser.exe");
        Assert.Equal("more", Showing());
        deck.Tap(Back); // the way back is still there
        Assert.Equal("home", Showing());
    }

    [Fact]
    public void PassingThroughAnAppChangesNothing()
    {
        Begin(Layout, Install(Tools));
        GoTo("editor.exe", 200);
        GoTo("browser.exe", 1000);
        Assert.Equal("home", Showing());
        GoTo("editor.exe");
        GoTo("browser.exe", 200);
        GoTo("editor.exe");
        Assert.Equal("tool", Showing());
    }

    [Fact]
    public void GoingHomeInTheAppIsRespectedUntilItComesBack()
    {
        Begin(Layout, Install(Tools));
        GoTo("editor.exe");
        deck.Tap(Home);
        Pass(3000);
        Assert.Equal("home", Showing());
        deck.Tap(OtherPage);
        Pass(3000);
        GoTo("browser.exe");
        Assert.Equal("more", Showing()); // not taken back either
        GoTo("editor.exe");
        Assert.Equal("tool", Showing());
    }

    [Fact]
    public void TheDesktopAndOurOwnWindowsDoNotCountAsLeaving()
    {
        Begin(Layout, Install(Tools));
        GoTo("editor.exe");
        GoTo("desktop", 2000);
        Assert.Equal("tool", Showing());
        GoTo(null, 2000);
        Assert.Equal("tool", Showing());
        windows.AppIsOpen = false; // closed or minimised
        Pass(400);
        Assert.Equal("home", Showing());
    }

    [Fact]
    public void NothingMovesWhileAKeyIsHeld()
    {
        Begin(Layout, Install(Tools));
        deck.Down(PlayPause);
        GoTo("editor.exe", 1000);
        Assert.Equal("home", Showing());
        deck.Up(PlayPause);
        Pass(50);
        Assert.Equal("tool", Showing());
    }

    [Theory]
    [InlineData(true, "true", "tool")]
    [InlineData(true, "false", "home")]
    [InlineData(false, "true", "tool")]
    [InlineData(false, null, "home")]
    [InlineData(true, null, "tool")]
    public void APluginsOwnChoiceWins(bool general, string? own, string shows)
    {
        Begin((general ? Layout : Manual).Replace("\"tools\": { }", own is null ? "\"tools\": { }" : $"\"tools\": {{ \"openWithApp\": {own} }}"), Install(Tools));
        GoTo("editor.exe");
        Assert.Equal(shows, Showing());
    }

    [Theory]
    [InlineData("\"open\": true", "tool")]
    [InlineData("\"open\": true, \"prefer\": [ \"second\", \"tools\" ]", "second")]
    [InlineData("\"open\": true, \"prefer\": [ \"tools\" ]", "tool")]
    public void TheUserChoosesBetweenPlugins(string setting, string shows)
    {
        var first = Install(Tools);
        var second = Install(Tools.Replace("\"id\": \"tools\", \"name\"", "\"id\": \"second\", \"name\""),
            h => h.SetPage("tools", [Plain("tool", () => Do("second"))]));
        Begin(Layout.Replace("\"open\": true", setting), first, second);
        GoTo("editor.exe");
        Assert.Equal(shows, Showing());
    }

    [Fact]
    public void TurningThePluginOffTakesItsToolsAway()
    {
        Begin(Layout, Install(Tools));
        GoTo("editor.exe");
        Change(Layout.Replace("\"tools\": { }", "\"tools\": { \"enabled\": false }"));
        Pass(400);
        Assert.Equal("home", Showing());
    }

    // ---- The Home key

    [Fact]
    public void HomeOffersTheToolsWhenTheyDoNotOpenByThemselves()
    {
        Begin(Manual, Install(Tools));
        var house = deck.Images[Home]!.Bgr;
        GoTo("editor.exe");
        Assert.Equal("home", Showing());
        Assert.NotEqual(house, deck.Images[Home]!.Bgr);
        deck.Tap(Home);
        Assert.Equal("tool", Showing());
        Assert.Equal(house, deck.Images[Home]!.Bgr); // in the tools it is just Home again
        Pass(1000);
        deck.Tap(Home);
        Assert.Equal("home", Showing());
        GoTo("browser.exe");
        Assert.Equal(house, deck.Images[Home]!.Bgr);
        Pass(1000);
        deck.Tap(Home);
        Assert.Equal("home", Showing());
    }

    [Fact]
    public void DoublePressAndHoldAlwaysGoHome()
    {
        Begin(Manual, Install(Tools));
        GoTo("editor.exe");
        deck.Tap(Home);
        Pass(100);
        deck.Tap(Home);
        Assert.Equal("home", Showing());
        Pass(1000);
        deck.Down(Home);
        Pass(600);
        Assert.Equal("home", Showing());
        deck.Up(Home);
        Assert.Equal("home", Showing());
        Pass(1000);

        // From the tools: the first press goes home, and the second must not enter them again.
        deck.Tap(Home);
        Pass(1000);
        deck.Tap(Home);
        Pass(100);
        deck.Tap(Home);
        Assert.Equal("home", Showing());
    }

    [Fact]
    public void APluginCannotPullTheUserBackFromHome()
    {
        Begin(Layout, Install(Tools));
        GoTo("editor.exe");
        deck.Tap(Home);
        for (var i = 0; i < 20; i++)
        {
            host.ShowPage("tools");
            Pass(100);
        }

        Assert.Equal("home", Showing());
        GoTo("browser.exe");
        GoTo("editor.exe"); // opened by the app, so the plugin may move again
        host.ShowPage("other");
        Pass(50);
        GoTo("browser.exe");
        Assert.Equal("home", Showing());
    }

    [Fact]
    public void HomeWorksWhileThePluginHangs()
    {
        using var never = new ManualResetEventSlim();
        Begin(Layout, Install(Immersive, h =>
        {
            h.SetPage("tools", [Plain("hang", never.Wait)]);
            h.SetBars("tools", new Bars([Plain("bar")], Plain("back")));
        }));
        GoTo("editor.exe");
        deck.Tap(FirstTile);
        Pass(200);
        deck.Down(Home);
        Pass(550);
        deck.Up(Home);
        Assert.Equal("home", Showing());
        never.Set();
    }

    // ---- Replacing the bars

    private void InstallImmersive(string settings, Action<IPluginHost>? start = null) => Begin(settings, Install(Immersive, h =>
    {
        h.SetBars("tools", new Bars([Plain("one", () => Do("bar 1")), Plain("three", () => Do("bar 2"))], Plain("backwards", () => Do("own back")), Plain("picture", () => Do("own home"))));
        start?.Invoke(h);
    }));

    private void TapAndWait(int key, string expected)
    {
        Did();
        deck.Tap(key);
        for (var tries = 0; tries < 500; tries++)
        {
            if (Did() is [var what, ..])
            {
                Assert.Equal(expected, what);
                return;
            }

            Thread.Sleep(2);
        }

        Assert.Fail($"Nothing happened instead of {expected}");
    }

    [Fact]
    public void AnAllowedPageHasTheBarsOnlyWhileItShows()
    {
        InstallImmersive(Layout);
        var before = deck.Images.Select(image => image!.Bgr).ToArray();
        TapAndWait(PlayPause, "media PlayPause");
        GoTo("editor.exe");
        TapAndWait(Clock, "bar 1");
        TapAndWait(PlayPause, "bar 2");
        TapAndWait(PlayPause + 1, "media Next"); // the plugin has nothing for this place
        TapAndWait(Back, "own back");
        Did();
        deck.Tap(Home);
        Thread.Sleep(20);
        Assert.Empty(Did()); // the plugin never hears of it
        Assert.Equal("home", Showing());
        Pass(50);
        Assert.All(new[] { Back, Home, PlayPause }, key => Assert.Equal(before[key], deck.Images[key]!.Bgr));
        TapAndWait(PlayPause, "media PlayPause");
    }

    [Fact]
    public void ARefusedPageKeepsWorkingWithTheUsersBars()
    {
        InstallImmersive(Layout.Replace("\"tools\": { }", "\"tools\": { \"mayTakeOver\": false, \"mayHideHome\": false }"));
        var house = deck.Images[Home]!.Bgr;
        GoTo("editor.exe");
        Assert.False(host.CanTakeOver("tools"));
        Assert.Equal("tool", Showing());
        TapAndWait(PlayPause, "media PlayPause");
        Assert.Equal(house, deck.Images[Home]!.Bgr);
        deck.Tap(Back);
        Assert.Equal("home", Showing());
    }

    [Fact]
    public void WithoutAHomeKeyNothingIsReplaced()
    {
        InstallImmersive(Layout.Replace("{ \"type\": \"home\" }", "{ \"type\": \"empty\" }"));
        GoTo("editor.exe");
        TapAndWait(PlayPause, "media PlayPause");
        Assert.Contains(log, line => line.Contains("no Home key"));
    }

    [Fact]
    public void AStoppedPluginGivesTheBarsBack()
    {
        InstallImmersive(Layout, h => h.SetPage("tools", [Plain("bad", () => throw new InvalidOperationException("oh"))]));
        GoTo("editor.exe");
        deck.Tap(FirstTile);
        for (var tries = 0; !log.ToArray().Any(line => line.Contains("stopped: oh")) && tries < 500; tries++)
        {
            Thread.Sleep(2);
        }

        Pass(50);
        TapAndWait(PlayPause, "media PlayPause");
        Pass(400);
        Assert.Equal("home", Showing());
    }

    [Fact]
    public void ReplacingMustBeDeclared()
    {
        Begin(Layout, Install(Tools));
        Assert.Throws<ArgumentException>(() => host.SetBars("tools", new Bars([Plain("a")])));
        Assert.Throws<ArgumentException>(() => host.SetBars("tools", new Bars(Back: Plain("a"))));
        Assert.Throws<ArgumentException>(() => host.SetBars("tools", new Bars(Home: Plain("a"))));
        Assert.False(host.CanTakeOver("tools"));
    }

    // ---- The hidden Home key

    [Fact]
    public void AHiddenHomeKeyFadesInAndOutNowAndThen()
    {
        InstallImmersive(Layout);
        var house = deck.Images[Home]!.Bgr;
        GoTo("editor.exe", 325); // it has just opened
        var hidden = 0;
        var images = new List<byte[]>();
        for (var step = 0; step < 21000 / 25; step++)
        {
            deck.Drawn.Clear();
            Pass(25);
            Assert.True(deck.Drawn.Count(key => key == Home) <= 1);
            hidden = deck.Drawn.Contains(Home) ? 0 : hidden + 25;
            if (deck.Drawn.Contains(Home))
            {
                images.Add(deck.Images[Home]!.Bgr);
            }

            if (step == 2000 / 25)
            {
                Assert.InRange(images.Count, 8, 14);
                Assert.Contains(images, image => image.AsSpan().SequenceEqual(house)); // fully there in the middle
                Assert.NotEqual(house, deck.Images[Home]!.Bgr);
                images.Clear();
            }
        }

        Assert.InRange(images.Count, 5, 14); // the second time, after 20 seconds
        deck.Tap(Home);
        Assert.Equal(house, deck.Images[Home]!.Bgr);
    }

    // ---- Shortcuts

    [Fact]
    public void KeysGoOnlyToTheAppInFront()
    {
        Begin(Layout, Install(Tools));
        Assert.False(host.IsLinkedAppInFront);
        Assert.Equal(SendKeysResult.AppNotInFront, host.SendKeys("Ctrl+B"));
        GoTo("editor.exe");
        Assert.True(host.IsLinkedAppInFront);
        Assert.Equal(SendKeysResult.Sent, host.SendKeys("Ctrl+B"));
        Assert.Equal(["keys Ctrl+B"], Did());
        windows.Accepts = SendKeysResult.AppIsAdministrator;
        Assert.Equal(SendKeysResult.AppIsAdministrator, host.SendKeys("Ctrl+B"));
        Assert.Contains(log, line => line.Contains("runs as administrator"));
        GoTo("desktop", 0);
        Assert.Equal(SendKeysResult.AppNotInFront, host.SendKeys("Ctrl+B"));
    }

    [Theory]
    [InlineData("Ctrl+B", 0x42, 1)]
    [InlineData("ctrl + shift + x", 0x58, 2)]
    [InlineData("F5", 0x74, 0)]
    [InlineData("Alt+Left", 0x25, 1)]
    [InlineData("Ctrl+Plus", 0xBB, 1)]
    public void ShortcutsAreRead(string text, int key, int modifiers)
    {
        var shortcut = KeyShortcut.Parse(text);
        Assert.Equal((key, modifiers), (shortcut.Key, shortcut.Modifiers.Count));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Win+R")]
    [InlineData("Ctrl+Ctrl+B")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+F25")]
    [InlineData("B+Ctrl")]
    public void WrongShortcutsAreRefused(string text) => Assert.Throws<ArgumentException>(() => KeyShortcut.Parse(text));

    // ---- plugin.json

    [Theory]
    [InlineData("notepad.exe", true)]
    [InlineData("NOTEPAD.EXE", true)]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwe", true)]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", true)]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwe!Other", false)]
    [InlineData("pad.exe", false)]
    public void AppsAreRecognisedByProgramOrId(string app, bool expected) => Assert.Equal(expected,
        new FrontWindow(1, @"C:\Program Files\X\Notepad.exe", ["Microsoft.WindowsNotepad_8wekyb3d8bbwe!App"], false).Is(app));

    [Theory]
    [InlineData("\"editor.exe\"", "\"C:/x/editor.exe\"", "without a path")]
    [InlineData("\"editor.exe\"", "\"editor\"", "without a path")]
    [InlineData("\"appPage\": \"tools\"", "\"appPage\": \"none\"", "needs a page to open")]
    [InlineData("\"label\": \"Tools\"", "\"label\": \"Tools\", \"takeOver\": { \"bottomRow\": true }", "needs a \"reason\"")]
    [InlineData("\"label\": \"Tools\"", "\"label\": \"Tools\", \"takeOver\": { \"reason\": \"r\" }", "needs \"bottomRow\": true or \"back\": true")]
    [InlineData("\"label\": \"Tools\"", "\"label\": \"Tools\", \"hideHome\": { }", "needs a \"reason\"")]
    public void ManifestMistakesAreExplained(string good, string bad, string message) =>
        Assert.Contains(message, Assert.Throws<FormatException>(() => PluginManifest.Parse(Tools.Replace(good, bad))).Message);
}
