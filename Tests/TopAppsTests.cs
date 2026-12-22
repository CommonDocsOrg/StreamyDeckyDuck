using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Weather;
using StreamyDeckyDuck.Windows;
using TopApps;

namespace StreamyDeckyDuck.Tests;

/// <summary>Counting which apps are used, and choosing the four to show.</summary>
public sealed class TopAppsTests
{
    private static readonly DateOnly Today = new(2026, 1, 10);
    private static readonly IReadOnlySet<string> None = new HashSet<string>();
    private static readonly AppInfo?[] NoPins = new AppInfo?[4];

    private static AppInfo App(string id) => new(id, id.ToUpperInvariant());

    private static Usage Used(string ids)
    {
        var usage = new Usage();
        foreach (var id in ids)
        {
            usage.Count(App(id.ToString()), Today);
        }

        return usage;
    }

    private static string Show(AppInfo?[] slots) => string.Concat(slots.Select(app => app?.Id ?? "-"));

    private static AppInfo?[] Slots(string ids) => [.. ids.Select(id => id == '-' ? null : App(id.ToString()))];

    // ---- Counting

    /// <summary>Each letter is the app in front for half a second; "-" is the desktop or the Start menu.</summary>
    [Theory]
    [InlineData("aaaaaaaa", "")] // already open at the start
    [InlineData("aaaabbbbaaaa", "ba")]
    [InlineData("aaaabbaaaa", "")] // b was only passed
    [InlineData("aaaabbccddddd", "d")]
    [InlineData("aaaa--aaaa----aaaa", "")]
    [InlineData("aaaa--bbbb", "b")]
    [InlineData("----aaaabbbb", "b")]
    public void OnlyRealSwitchesCount(string front, string expected)
    {
        var detector = new SwitchDetector();
        var counted = front.Select((app, i) => detector.Observe(app == '-' ? null : App(app.ToString()), TimeSpan.FromSeconds(i / 2.0)));
        Assert.Equal(expected, string.Concat(counted.Select(app => app?.Id)));
    }

    [Fact]
    public void OldUseFades()
    {
        var usage = Used("aaaaaaaa");
        usage.Count(App("b"), Today.AddDays(7));
        Assert.Equal(4, usage.Apps["a"].Score, 3);
        usage.Count(App("b"), Today.AddDays(70));
        Assert.DoesNotContain("a", usage.Apps.Keys);
        usage.Count(App("b"), Today); // the PC's clock was wrong
        Assert.Equal(Today, usage.Date);
    }

    // ---- Choosing

    [Fact]
    public void FillsUpWithOtherAppsUntilThereIsEnoughUse()
    {
        Assert.Equal("wxyz", Show(new Usage().Choose(NoPins, None, "wxyzv".Select(c => App(c.ToString())))));
        Assert.Equal("bawx", Show(Used("abb").Choose(NoPins, None, "wxyz".Select(c => App(c.ToString())))));
        Assert.Equal("a---", Show(Used("a").Choose(NoPins, None, [])));
    }

    [Fact]
    public void ShownAppsKeepTheirKeysUntilAnotherIsClearlyAhead()
    {
        var usage = Used("aaaaabbbbbcccccdddd" + "eeeee"); // e is one ahead of d
        usage.Slots = Slots("dcba");
        Assert.Equal("dcba", Show(usage.Choose(NoPins, None, [])));
        usage.Count(App("e"), Today);
        usage.Count(App("e"), Today); // 7 against 4
        Assert.Equal("ecba", Show(usage.Choose(NoPins, None, [])));
    }

    [Fact]
    public void AppsThatWereOnlyFillersGiveWaySoon()
    {
        var usage = Used("a");
        usage.Slots = Slots("wxyz");
        Assert.Equal("wxyz", Show(usage.Choose(NoPins, None, [])));
        usage.Count(App("a"), Today);
        Assert.Equal("axyz", Show(usage.Choose(NoPins, None, [])));
    }

    [Fact]
    public void PinnedAppsHaveTheirKeyAndExcludedAppsNone()
    {
        var usage = Used("aaaabbbccd");
        usage.Slots = Slots("abcd");
        Assert.Equal("dbac", Show(usage.Choose([App("d"), null, App("a"), App("d")], None, [])));
        Assert.Equal("-bcd", Show(usage.Choose(NoPins, new HashSet<string> { "a" }, [])));
        Assert.Equal("pqrs", Show(usage.Choose([App("p"), App("q"), App("r"), App("s")], None, [])));
    }

    [Fact]
    public void FileKeepsEverythingAndABrokenOneStartsAgain()
    {
        var path = Path.GetTempFileName();
        try
        {
            var usage = Used("aab");
            usage.Slots = Slots("ab--");
            usage.Save(path);
            var loaded = Usage.Load(path);
            Assert.Equal(("ab--", Today, 2.0), (Show(loaded.Slots), loaded.Date, loaded.Apps["a"].Score));
            File.WriteAllText(path, "{ oops");
            Assert.Empty(Usage.Load(path).Apps);
            File.WriteAllText(path, """{ "Slots": [], "Apps": null }""");
            Assert.Equal(4, Usage.Load(path).Slots.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- Which app a window belongs to

    [Fact]
    public void WindowsAreMatchedToTheirApps()
    {
        AppInfo web = new(@"shell:AppsFolder\web", "Web app"), browser = new(@"shell:AppsFolder\Browser", "Browser"),
            store = new(@"shell:AppsFolder\Store!App", "Store app"), chat = new(@"shell:AppsFolder\chat", "Chat");
        var index = new AppIndex(
        [
            new(web, "web", @"C:\b\proxy.exe"), new(browser, "Browser", @"C:\b\browser.exe"), new(store, "Store!App", null),
            new(chat, "chat", @"C:\chat\Update.exe"), new(new("p1", "Prompt 1"), "p1", @"C:\cmd.exe"), new(new("p2", "Prompt 2"), "p2", @"C:\cmd.exe"),
        ]);
        Assert.Equal(web, Find("WEB", null, @"C:\b\browser.exe"));
        Assert.Equal(browser, Find(null, null, @"c:\B\browser.exe"));
        Assert.Equal(new AppInfo(@"C:\b\browser.exe", "Browser"), Find("Browser.Other", null, @"C:\b\browser.exe"));
        Assert.Equal(store, Find(null, "Store!App", @"C:\x\host.exe"));
        Assert.Null(Find(null, "Hidden!App", @"C:\x\host.exe"));
        Assert.Equal(chat, Find(null, null, @"C:\chat\app-1.2\Chat.exe"));
        Assert.Equal(new AppInfo(@"C:\cmd.exe", "cmd"), Find(null, null, @"C:\cmd.exe"));
        Assert.Null(Find(null, null, @"C:\Windows\SystemApps\Start\Start.exe"));
        Assert.Null(Find(null, null, null));
        Assert.Null(index.Find(new WindowOwner(Environment.ProcessId, null, null, @"C:\b\browser.exe", false)));
        Assert.Null(index.Find(new WindowOwner(-1, null, null, @"C:\Windows\explorer.exe", IsShell: true)));

        AppInfo? Find(string? window, string? process, string? program) => index.Find(new WindowOwner(-1, window, process, program, false));
    }

    // ---- The plugin in the app

    [Fact]
    public void PluginShowsCountsAndClears()
    {
        var folder = Directory.CreateTempSubdirectory("deck-top");
        var path = Path.Combine(folder.FullName, "deck-settings.json");
        var data = Path.Combine(folder.FullName, "data", "top-apps", "usage.json");
        File.WriteAllText(path, """
            { "version": 3, "leftBar": [], "bottomBar": [], "plugins": { "top-apps": { "settings": { "pin4": "p.exe", "excluded": [ "x" ] } } },
              "pages": [ { "name": "home", "keys": [
                { "type": "plugin", "plugin": "top-apps", "key": "app1" }, { "type": "plugin", "plugin": "top-apps", "key": "app2" },
                { "type": "plugin", "plugin": "top-apps", "key": "app3" }, { "type": "plugin", "plugin": "top-apps", "key": "app4" } ] } ] }
            """);
        FakeTime time = new();
        FakeWindows windows = new() { Front = App("a"), Running = [App("a"), App("b"), App("x")], Pinned = [new(@"C:\gone\gone.exe", "Gone"), App("t")], Installed = [App("c")] };
        FakeDeck deck = new();
        List<string> log = [];
        DeckController controller = new(path, windows, new WeatherSource(_ => throw new InvalidOperationException(), time, _ => { }), time, line =>
        {
            lock (log)
            {
                log.Add(line);
            }
        });
        try
        {
            controller.Plugins.Discover(Path.Combine(AppContext.BaseDirectory, "plugins"), controller.PluginServices);
            controller.Attach(deck);
            var plugin = controller.Plugins.Find("top-apps")!;
            Until(() => Names() == "T,A,B,p"); // the taskbar's app first, then the open ones; never x
            Assert.DoesNotContain(windows.Did, did => did.StartsWith("open"));
            deck.Tap(3);
            Until(() => windows.Did.Contains("open b []"));

            // Two real switches to c put it in place of a filler, but not while a key is held.
            Use("a"); // the app that is open at the start
            deck.Down(1);
            Use("c");
            Use("a");
            Use("c");
            Until(() => File.ReadAllText(data).Contains("\"c\""));
            Assert.DoesNotContain("C", Names());
            deck.Up(1);
            Until(() => Names().Contains('C'), () => Names() + plugin.Error + File.ReadAllText(data));
            Use("x");
            Assert.DoesNotContain("\"x\"", File.ReadAllText(data));
            Assert.Contains(plugin.Choices("excluded"), choice => choice.Label == "C");

            // Windows does not answer for a long time, as when the app in front hangs or memory is short. Nothing may stop or be lost.
            var counted = File.ReadAllText(data);
            using (var answers = new ManualResetEventSlim())
            using (var asked = new ManualResetEventSlim())
            {
                windows.Stall = () =>
                {
                    asked.Set();
                    answers.Wait();
                };
                Until(() => asked.IsSet);
                for (var i = 0; i < 60_000 / 20; i++)
                {
                    time.Pass(20);
                    controller.Tick();
                }

                Assert.Null(plugin.Error);
                Assert.Contains("C", Names());
                Assert.Equal(counted, File.ReadAllText(data));
                windows.Stall = () => { };
                answers.Set();
                Use("t");
                Use("b");
                Until(() => File.ReadAllText(data).Contains("\"t\""));
                Assert.Null(plugin.Error);
            }

            Assert.True(plugin.RunAction("clear"));
            Until(() => plugin.Choices("excluded").All(choice => choice.Label != "C")); // offered again without what was counted
            lock (log)
            {
                Assert.DoesNotContain(log, line => line.Contains("Top apps stopped")); // others may: a minute passed in no time
            }

            string Names() => string.Join(",", Enumerable.Range(1, 4).Select(i => plugin.Session?.Key($"app{i}")?.Name ?? "?"));
        }
        finally
        {
            controller.Plugins.End();
            folder.Delete(recursive: true);
        }

        void Use(string id)
        {
            windows.Front = App(id);
            for (var i = 0; i < 150; i++)
            {
                Step();
            }
        }

        void Until(Func<bool> happened, Func<string>? describe = null)
        {
            for (var i = 0; i < 1000 && !happened(); i++)
            {
                Step();
            }

            Assert.True(happened(), describe?.Invoke());
        }

        void Step()
        {
            time.Pass(20);
            controller.Tick();
            Thread.Sleep(1);
        }
    }
}
