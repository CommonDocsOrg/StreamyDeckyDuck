using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Tray;
using StreamyDeckyDuck.Weather;

namespace StreamyDeckyDuck.Tests;

/// <summary>Everything around the deck: connecting, starting with Windows, the log, and changing settings.</summary>
public sealed class TrayTests : IDisposable
{
    private const string File3 = """
        { // comment
          "version": 3, "unknown": [1, 2], "colors": { "barIcon": "#FF0000" },
          "leftBar": [], "bottomBar": [],
          "pages": [
            { "name": "home", "keys": [ { "type": "app", "open": "a.exe", "label": "A", "newWindow": true }, { "type": "empty" }, { "type": "plugin", "plugin": "fake" } ] },
            { "name": "mine", "keys": [] } ],
          "plugins": { "gone": { "settings": { "x": 1 } } } }
        """;

    private const string FakeManifest = """
        { "contract": 1, "id": "fake", "name": "Fake", "version": "1", "description": "For tests.", "entry": "Fake.dll",
          "keys": [ { "id": "key", "label": "Fake key" } ], "apps": [ "editor.exe" ],
          "pages": [ { "id": "art", "label": "Art", "takeOver": { "bottomRow": true, "back": true, "reason": "One picture on all keys." },
            "hideHome": { "reason": "It covers this key too." } } ],
          "settings": [
            { "name": "text", "label": "Text", "type": "text", "default": "abc" },
            { "name": "number", "label": "Number", "type": "number", "min": 1, "max": 10, "default": 5 },
            { "name": "choice", "label": "Choice", "type": "choice", "options": [ "a", "b" ], "default": "b" },
            { "name": "toggle", "label": "Toggle", "type": "toggle", "default": true },
            { "name": "folders", "label": "Folders", "type": "folders", "default": [ "C:\\one", "C:\\two" ] },
            { "name": "picks", "label": "Picks", "type": "picks", "default": [ "y" ] } ] }
        """;

    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("deck-tray");
    private readonly FakeTime time = new();
    private readonly FakeWindows windows = new();
    private readonly List<string> log = [];
    private readonly string path;
    private readonly DeckController controller;

    public TrayTests()
    {
        path = Path.Combine(folder.FullName, "deck-settings.json");
        File.WriteAllText(path, File3);
        controller = new DeckController(path, windows, new WeatherSource(_ => throw new InvalidOperationException(), time, Log), time, Log);
    }

    public void Dispose()
    {
        controller.Plugins.End();
        folder.Delete(recursive: true);
    }

    private void Log(string line)
    {
        lock (log)
        {
            log.Add(line);
        }
    }

    // ---- Connecting

    private sealed class DeckThatCloses(Action closed) : IDeck
    {
        public readonly FakeDeck Inner = new();
        public string Name => "Test deck";
        public int Columns => 5;
        public int Rows => 3;
        public int KeySize => 72;
        public event Action<KeyChange>? KeyChanged { add => Inner.KeyChanged += value; remove => Inner.KeyChanged -= value; }
        public event Action<bool>? ConnectionChanged { add => Inner.ConnectionChanged += value; remove => Inner.ConnectionChanged -= value; }
        public void SetBrightness(int percent) => Inner.SetBrightness(percent);
        public void SetKeyImage(int key, KeyImage? image) => Inner.SetKeyImage(key, image);
        public void Dispose() => closed();
    }

    [Fact]
    public void WaitsForTheDeckGivesItUpToElgatoAndReconnects()
    {
        bool elgato = true, present = false, busy = false;
        int opened = 0, closed = 0;
        DeckThatCloses? deck = null;
        var runner = new DeckRunner(
            controller,
            () =>
            {
                opened++;
                return busy ? throw new IOException("in use") : present ? deck = new DeckThatCloses(() => closed++) : null;
            },
            () => elgato, time, Log);

        runner.Step();
        Assert.Contains("Elgato", runner.Status);
        Assert.Equal(0, opened); // never touched while Elgato's app has it
        elgato = false;
        Check("no 15-key");
        busy = true;
        Check("in use");
        (busy, present) = (false, true);
        Check("Connected to Test deck");
        var tries = opened;
        Check("Connected");
        Assert.Equal((tries, 0), (opened, closed));
        Assert.NotNull(deck!.Inner.Images[1]);

        deck.Inner.Connect(false); // unplugged
        present = false;
        Check("no 15-key");
        Assert.Equal(1, closed);
        present = true;
        Check("Connected");

        elgato = true;
        Check("Elgato");
        Assert.Equal(2, closed);
        elgato = false;
        Check("Connected");
        runner.Close();
        Assert.Equal(3, closed);
        lock (log)
        {
            Assert.Equal(3, log.Count(line => line.Contains("Connected to")));
        }

        void Check(string status)
        {
            for (var i = 0; i < 100; i++)
            {
                time.Pass(25);
                runner.Step();
            }

            Assert.Contains(status, runner.Status);
        }
    }

    [Fact]
    public void KeyPressesAreNotLogged()
    {
        var deck = new FakeDeck();
        controller.Attach(deck);
        controller.Tick();
        deck.Tap(1);
        Assert.Single(windows.Did);
        Assert.DoesNotContain(log, line => line.Contains("a.exe") || line.Contains("ressed"));
    }

    [Fact]
    public void LogStartsAgainWhenFull()
    {
        var file = new FileLog(Path.Combine(folder.FullName, "logs", "deck.log"), time, maxLength: 100);
        for (var i = 0; i < 10; i++)
        {
            file.Write($"line {i} with some text");
        }

        Assert.Contains("line 9", File.ReadAllText(file.Path));
        Assert.Contains("line 8", File.ReadAllText(Path.Combine(folder.FullName, "logs", "deck.old.log")));
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(file.Path)!).Length);
    }

    // ---- Starting with Windows

    [Fact]
    public void AutostartFollowsTheRegistry()
    {
        const string test = @"Software\StreamyDeckyDuck.Tests";
        const string approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        using var root = Registry.CurrentUser.CreateSubKey(test);
        try
        {
            var autostart = new Autostart(root, @"E:\x y\app\Deck.exe");
            Assert.True(autostart.CanTurnOn);
            Assert.False(autostart.IsOn);
            autostart.Set(true);
            Assert.True(autostart.IsOn);
            using (var run = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")!)
            {
                Assert.Equal("\"E:\\x y\\app\\Deck.exe\"", run.GetValue("StreamyDeckyDuck"));
            }

            using (var state = root.CreateSubKey(approved))
            {
                state.SetValue("StreamyDeckyDuck", new byte[] { 3, 0, 0, 0 }); // turned off in Windows Settings
            }

            Assert.False(autostart.IsOn);
            autostart.Set(true);
            Assert.True(autostart.IsOn);
            Assert.False(new Autostart(root, @"E:\x\bin\Debug\Deck.exe").IsOn);
            Assert.False(new Autostart(root, @"E:\x y\app\Deck.exe", "Another name").IsOn);
            Assert.False(new Autostart(root, @"E:\x\bin\Debug\Deck.exe").CanTurnOn);
            autostart.Set(false);
            autostart.Set(false);
            Assert.False(autostart.IsOn);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(test);
        }
    }

    [Fact]
    public void ShortageOfMemoryDoesNotDisconnectTheDeck()
    {
        var isShort = false;
        var deck = new FakeDeck();
        var runner = new DeckRunner(controller, () => deck, () => isShort ? throw new OutOfMemoryException() : false, time, Log);
        runner.Step();
        isShort = true;
        for (var i = 0; i < 5; i++)
        {
            time.Pass(3000);
            runner.Step();
        }

        Assert.Contains("Connected", runner.Status);
        runner.Close();
    }

    // ---- Changing settings

    [Fact]
    public void SavingChangesOnlyWhatWasChanged()
    {
        var editor = new SettingsEditor(path);
        Assert.False(editor.HasChanges);
        Assert.Equal((null, 500, 300, "", "fahrenheit"), (editor.Brightness, editor.HoldMs, editor.DoubleTapMs, editor.ClockLocation, editor.ClockUnit));
        editor.Brightness = 40;
        editor.HoldMs = 700;
        editor.ClockLocation = "Rome";
        editor.SetPluginEnabled("fake", false);
        editor.SetPluginValue("fake", "folders", new JsonArray("C:\\a"));

        // Someone edits the file meanwhile.
        File.WriteAllText(path, File3.Replace("#FF0000", "#00FF00").Replace("\"leftBar\"", "\"brightness\": 90, \"leftBar\""));
        editor.Save();
        Assert.False(editor.HasChanges);
        var saved = SettingsJson.Read(path)!;
        Assert.Equal("#00FF00", (string?)saved["colors"]!["barIcon"]);
        Assert.Equal("[1,2]", saved["unknown"]!.ToJsonString());
        Assert.Equal(1, (int)saved["plugins"]!["gone"]!["settings"]!["x"]!);
        Assert.Equal(40, (int)saved["brightness"]!);
        Assert.Equal(700, (int)saved["gestures"]!["holdMs"]!);
        Assert.Equal("Rome", (string?)saved["weather"]!["location"]);
        Assert.False(new SettingsEditor(path).IsPluginEnabled("fake"));
        Assert.Equal("""["C:\\a"]""", new SettingsEditor(path).PluginValue("fake", "folders")!.ToJsonString());

        editor.Brightness = null;
        editor.Save();
        Assert.False(SettingsJson.Read(path)!.ContainsKey("brightness"));
        Assert.Single(folder.GetFiles());
    }

    [Fact]
    public void AppToolChoicesAreSavedAndTakenBack()
    {
        var editor = new SettingsEditor(path);
        Assert.False(editor.OpenAppTools);
        Assert.Empty(editor.PreferredTools);
        Assert.Null(editor.PluginFlag("fake", "openWithApp"));
        editor.OpenAppTools = true;
        editor.PreferredTools = ["b", "a"];
        editor.SetPluginFlag("fake", "openWithApp", false);
        editor.SetPluginFlag("fake", "mayHideHome", false);
        editor.Save();
        editor = new SettingsEditor(path);
        Assert.True(editor.OpenAppTools);
        Assert.Equal(["b", "a"], editor.PreferredTools);
        Assert.Equal((false, false), (editor.PluginFlag("fake", "openWithApp"), editor.PluginFlag("fake", "mayHideHome")));
        editor.SetPluginFlag("fake", "openWithApp", null);
        editor.Save();
        Assert.Null(new SettingsEditor(path).PluginFlag("fake", "openWithApp"));
        Assert.Equal(1, (int)SettingsJson.Read(path)!["plugins"]!["gone"]!["settings"]!["x"]!);
    }

    [Fact]
    public void HomeKeysKeepGapsAndUnknownSettings()
    {
        var editor = new SettingsEditor(path);
        var keys = editor.Keys("home").ToList();
        Assert.Equal(8, keys.Count);
        Assert.Null(keys[1]);
        (keys[0], keys[4]) = (keys[4], keys[0]);
        keys[2] = null;
        editor.SetKeys("home", keys);
        editor.Save();
        var home = SettingsJson.Read(path)!["pages"]![0]!["keys"]!.AsArray();
        Assert.Equal(["empty", "empty", "empty", "empty", "app"], home.Select(key => (string)key!["type"]!));
        Assert.True((bool)home[4]!["newWindow"]!);
        Assert.Equal(["mine"], editor.OtherPages);
    }

    [Fact]
    public void BrokenFileIsNeverOverwritten()
    {
        var editor = new SettingsEditor(path) { HoldMs = 700 };
        File.WriteAllText(path, "{ oops");
        Assert.Throws<FormatException>(editor.Save);
        Assert.Equal("{ oops", File.ReadAllText(path));
        Assert.True(editor.HasChanges);
        Assert.Throws<FormatException>(() => new SettingsEditor(path));
    }

    /// <summary>Set DECK_PICTURES to a folder to look at the window.</summary>
    [Fact]
    public void WindowShowsAndChangesSettings()
    {
        controller.Plugins.Add(new InstalledPlugin(PluginManifest.Parse(FakeManifest), () => new ChoicePlugin(), controller.PluginServices));
        controller.Plugins.Add(new InstalledPlugin(
            PluginManifest.Parse(FakeManifest.Replace("\"fake\"", "\"other\"").Replace("\"Fake\"", "\"Other\"")), () => new ChoicePlugin(), controller.PluginServices));
        controller.Plugins.Discover(Path.Combine(AppContext.BaseDirectory, "plugins"), controller.PluginServices);
        controller.Tick();
        Assert.True(SpinWait.SpinUntil(() => controller.Plugins.Find("fake")!.Choices("picks").Count == 3, 5000));
        Exception? problem = null;
        var thread = new Thread(() =>
        {
            try
            {
                UseWindow();
            }
            catch (Exception ex)
            {
                problem = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(problem);
    }

    private void UseWindow()
    {
        Application.SetColorMode(SystemColorMode.Dark);
        var editor = new SettingsEditor(path);
        using var root = Registry.CurrentUser.CreateSubKey(@"Software\StreamyDeckyDuck.WindowTest", RegistryKeyPermissionCheck.Default, RegistryOptions.Volatile);
        using var window = new SettingsWindow(controller, editor, new Autostart(root, @"C:\app\Deck.exe"), SystemIcons.Application);
        for (var tab = 0; tab < 3; tab++)
        {
            window.ShowTab(tab);
            Picture(window, $"settings-{tab}");
        }

        Assert.False(editor.HasChanges); // looking changes nothing
        window.ShowTab(1);
        var page = window.Keys;
        string[] Shown() => [.. page.Arranger.Keys.Select(key => (string?)key?["label"] ?? (key is null ? "" : "?"))];
        page.SetApps([new("x", "Calculator"), new("y", "Paint")]);

        // Hovering shows what a drop would do; dropping an app adds it.
        page.StartFakeDrag(new PaletteEntry("Paint", "app", () => KeysPage.NewAppKey("y", "Paint")));
        Hover(page.Deck, 3);
        Picture(window, "settings-drag");
        Drop(page.Deck, 3);
        Application.DoEvents();
        Assert.Equal(["A", "", "?", "Paint", "", "", "", ""], Shown());
        Assert.True(editor.HasChanges);

        page.StartFakeDrag(3); // the key on spot 3
        Drop(page.Deck, 0);
        Assert.Equal(["Paint", "", "?", "A", "", "", "", ""], Shown());
        Drop(page.Deck, 5);
        Assert.Equal(["Paint", "", "?", "", "", "A", "", ""], Shown());

        page.StartFakeDrag(null!);
        var files = new DataObject(DataFormats.FileDrop, new[] { Environment.SystemDirectory });
        Drop(page.Deck, 1, files);
        Assert.Equal("System32", Shown()[1], ignoreCase: true);
        Drop(page.Deck, 1, new DataObject(DataFormats.UnicodeText, "https://www.example.com/a"));
        Assert.Equal("example.com", Shown()[1]);
        Drop(page.Deck, 1, new DataObject(DataFormats.UnicodeText, "just some text"));
        Assert.Equal("example.com", Shown()[1]);
        Assert.Null(page.Deck.SpotAt(new Point(5, 5))); // the bars take nothing
        Assert.Null(page.Deck.SpotAt(new Point(300, page.Deck.Height - 5)));

        for (var i = 0; i < 5; i++)
        {
            Assert.True(editor.HasChanges);
            page.Undo();
        }

        Assert.False(editor.HasChanges);
        Assert.Equal(["A", "", "?", "", "", "", "", ""], Shown());

        page.Arranger.Show(page.Arranger.Pages.First(p => p.Plugin?.Id == "weather"));
        page.ShowKeys();
        Picture(window, "settings-locked");
        page.StartFakeDrag(0);
        Assert.Equal(DragDropEffects.None, Hover(page.Deck, 1).Effect);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\StreamyDeckyDuck.WindowTest");
    }

    private static DragEventArgs Hover(DeckView deck, int spot, IDataObject? data = null)
    {
        var number = DeckView.NumberOf(spot);
        var at = deck.PointToScreen(new Point((int)((number % 5 + 0.5) * deck.Width / 5), (int)((number / 5 + 0.5) * deck.Height / 3)));
        var e = new DragEventArgs(data ?? new DataObject(), 0, at.X, at.Y, DragDropEffects.Move | DragDropEffects.Copy, DragDropEffects.None);
        ((IDropTarget)deck).OnDragOver(e);
        return e;
    }

    private static void Drop(DeckView deck, int spot, IDataObject? data = null) => ((IDropTarget)deck).OnDragDrop(Hover(deck, spot, data));

    private static void Picture(Form window, string name)
    {
        _ = window.Handle;
        if (Environment.GetEnvironmentVariable("DECK_PICTURES") is not { } to)
        {
            return;
        }

        // Only a visible window draws its controls, so show it beyond the screen, without taking the focus.
        const int showWithoutActivating = 4;
        window.StartPosition = FormStartPosition.Manual;
        window.Location = new Point(-9000, -9000);
        ShowWindow(window.Handle, showWithoutActivating);
        window.Show();
        Application.DoEvents();
        using var bitmap = new Bitmap(window.Width, window.Height);
        window.DrawToBitmap(bitmap, new Rectangle(Point.Empty, window.Size));
        bitmap.Save(Path.Combine(to, name + ".png"));
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int how);

    private sealed class ChoicePlugin : DeckPlugin
    {
        public override void Start(IPluginHost host) => host.SetChoices("picks", [new("x", "The X"), new("y", "The Y"), new("z", "The Z")]);
    }
}
