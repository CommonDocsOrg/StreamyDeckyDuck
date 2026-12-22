using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Weather;

namespace StreamyDeckyDuck.Tests;

public class SettingsTests
{
    private static Settings Parse(string json)
    {
        var time = new FakeTime();
        var windows = new FakeWindows();
        var weather = new WeatherSource(_ => throw new InvalidOperationException(), time, _ => { });
        var plugins = new PluginManager();
        plugins.Discover(Path.Combine(AppContext.BaseDirectory, "plugins"), new PluginServices(windows, weather, time, (_, _) => { }, _ => { }, () => false, Path.GetTempPath()));
        var navigator = new Navigator();
        return SettingsFile.Parse(json, 5, 3, new KeyServices(windows, navigator, new ClockWeather(weather), plugins, time, () => false,
            new AppTools(plugins, navigator, windows, time), new HomeFade(time)));
    }

    private static Settings ParseHome(string keys, string more = "") => Parse($$"""
        { {{more}} "leftBar": [], "bottomBar": [], "pages": [ { "name": "home", "keys": [ {{keys}} ] } ] }
        """);

    private static string SampleFile([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", SettingsFile.SampleName);

    [Fact]
    public void SampleHasNoProblems() => Assert.Empty(Parse(File.ReadAllText(SampleFile())).Problems);

    [Fact]
    public void FirstStartMakesSettingsFromTheSample()
    {
        var root = Directory.CreateTempSubdirectory("deck-test");
        try
        {
            var program = root.CreateSubdirectory("project").CreateSubdirectory("app").FullName;
            var project = Path.GetDirectoryName(program)!;
            File.WriteAllText(Path.Combine(program, SettingsFile.SampleName), "inner");
            File.WriteAllText(Path.Combine(project, SettingsFile.SampleName), "sample");
            var path = SettingsFile.FindOrCreate(program);
            Assert.Equal(Path.Combine(project, SettingsFile.FileName), path);
            Assert.Equal("sample", File.ReadAllText(path));

            File.WriteAllText(path, "mine");
            Assert.Equal(path, SettingsFile.FindOrCreate(program));
            Assert.Equal("mine", File.ReadAllText(path));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void InstalledCopyKeepsTheUsersThingsApart()
    {
        var root = Directory.CreateTempSubdirectory("deck-test");
        try
        {
            var program = root.CreateSubdirectory("program").FullName;
            File.WriteAllText(Path.Combine(root.FullName, SettingsFile.FileName), "another copy");
            Assert.Null(Installation.Of(program).PluginFolder);
            Assert.Equal(Path.Combine(root.FullName, SettingsFile.FileName), Installation.Of(program).FindSettings());

            File.WriteAllText(Path.Combine(program, Installation.MarkerName), "Deck Test\r\n");
            File.WriteAllText(Path.Combine(program, SettingsFile.SampleName), "sample");
            var copy = Installation.Of(program, Path.Combine(root.FullName, "local"));
            var folder = Path.Combine(root.FullName, "local", "Deck Test");
            Assert.Equal(("Deck Test", folder), (copy.Name, copy.UserFolder));
            Assert.Null(copy.FindSettings()); // never the other copy's without asking
            Assert.Equal(Path.Combine(folder, SettingsFile.FileName), copy.CreateSettings());
            Assert.Equal("sample", File.ReadAllText(copy.FindSettings()!));
            Assert.True(Directory.Exists(copy.PluginFolder));
            Assert.Throws<IOException>(() => copy.CreateSettings()); // never replaced

            File.Delete(copy.FindSettings()!);
            copy.CreateSettings(Path.Combine(root.FullName, SettingsFile.FileName));
            Assert.Equal("another copy", File.ReadAllText(copy.FindSettings()!));

            File.WriteAllText(Path.Combine(program, Installation.MarkerName), @"..\oops");
            Assert.Equal("StreamyDeckyDuck", Installation.Of(program).Name);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private const string BeforePlugins = """
        { // a comment
          "weather": { "location": "Paris", "unit": "celsius" }, "somethingNew": { "a": [1] },
          "leftBar": [ { "type": "back" }, { "type": "clock", "format": "h:mm" } ], "bottomBar": [],
          "pages": [
            { "name": "home", "keys": [
              { "type": "app", "open": "shell:AppsFolder\\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App" },
              { "type": "app", "open": "caf\u00e9 & co.exe", "odd": 1 },
              { "type": "page", "page": "folders" } ] },
            { "name": "folders", "keys": [ { "type": "app", "open": "shell:Downloads", "label": "Downloads" }, { "type": "app", "open": "D:\\work" } ] },
            { "name": "mine", "keys": [] } ] }
        """;

    [Fact]
    public void OldFileIsBackedUpAndBroughtUpToDate()
    {
        var folder = Directory.CreateTempSubdirectory("deck-test");
        try
        {
            var path = Path.Combine(folder.FullName, "deck-settings.json");
            File.WriteAllText(path, BeforePlugins);
            var backup = SettingsMigration.Migrate(path, new FakeTime().GetUtcNow());
            Assert.Equal("deck-settings.backup-2026-01-02-150405.json", backup);
            Assert.Equal(BeforePlugins, File.ReadAllText(Path.Combine(folder.FullName, backup!)));

            var text = File.ReadAllText(path);
            Assert.Contains("café & co.exe", text);
            var settings = Parse(text);
            Assert.Equal(["Weather", "café & co.exe", "Favorite Folders"], settings.Pages["home"].Take(3).Select(k => k!.Name));
            Assert.Contains("mine", settings.Pages.Keys);
            Assert.DoesNotContain("folders", settings.Pages.Keys);
            Assert.Equal(2, settings.Problems.Count); // the two things the app does not know, still there
            Assert.Equal(1, (int)JsonNode.Parse(text)!["somethingNew"]!["a"]![0]!);
            Assert.Equal("Paris", settings.Plugins["weather"].Values["location"].GetString());
            Assert.Equal("celsius", settings.Plugins["weather"].Values["unit"].GetString());
            Assert.Equal("plugin:weather", (string?)JsonNode.Parse(text)!["leftBar"]![1]!["page"]);

            Assert.Null(SettingsMigration.Migrate(path, new FakeTime().GetUtcNow()));
            Assert.Equal(text, File.ReadAllText(path));
            Assert.Equal(2, folder.GetFiles().Length);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void FoldersPageWithOtherKeysIsLeftAlone()
    {
        var old = BeforePlugins.Replace("""{ "type": "app", "open": "D:\\work" }""", """{ "type": "media", "action": "mute" }""");
        var file = SettingsMigration.Update((JsonObject)JsonNode.Parse(old, documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!);
        Assert.Equal(["home", "folders", "mine"], file["pages"]!.AsArray().Select(p => (string)p!["name"]!));
        Assert.False(file["plugins"]!.AsObject().ContainsKey("favorite-folders"));
    }

    [Fact]
    public void PluginSettingsAreRead()
    {
        var settings = ParseHome("""{ "type": "plugin", "plugin": "weather" }, { "type": "page", "page": "plugin:weather" }""",
            """ "brightness": 70, "plugins": { "weather": { "enabled": false, "settings": { "location": "Rome" } }, "gone": {} },""");
        Assert.Contains("\"gone\" has settings but is not installed", Assert.Single(settings.Problems));
        Assert.Equal(70, settings.Brightness);
        Assert.False(settings.Plugins["weather"].Enabled);
        Assert.Equal("Rome", settings.Plugins["weather"].Values["location"].GetString());
        Assert.NotNull(settings.Pages["home"][0]);
        Assert.NotNull(settings.Pages["home"][1]);
    }

    [Theory]
    [InlineData("""{ }""", "\"type\" is missing")]
    [InlineData("""{ "type": "clok" }""", "\"clok\" is not a known type")]
    [InlineData("""{ "type": "clock", "format": "%" }""", "not a valid time format")]
    [InlineData("""{ "type": "media" }""", "\"action\" is missing")]
    [InlineData("""{ "type": "media", "action": "2" }""", "\"action\" is \"2\"")]
    [InlineData("""{ "type": "media", "action": "next", "hold": "jump" }""", "\"hold\" is \"jump\"")]
    [InlineData("""{ "type": "page", "page": "nowhere" }""", "no page named \"nowhere\"")]
    [InlineData("""{ "type": "app" }""", "\"open\" is missing")]
    [InlineData("""{ "type": "app", "open": 5 }""", "must be text")]
    [InlineData("""{ "type": "app", "open": "C:\temp" }""", "single \\")]
    [InlineData("""{ "type": "app", "open": "a.exe", "newWindow": "yes" }""", "true or false")]
    [InlineData("""{ "type": "plugin" }""", "\"plugin\" is missing")]
    [InlineData("""{ "type": "plugin", "plugin": "nope" }""", "not installed")]
    [InlineData("""{ "type": "plugin", "plugin": "weather", "key": "nope" }""", "no key \"nope\"")]
    [InlineData("7", "should look like")]
    public void BadEntryLeavesOnlyItsOwnKeyEmpty(string bad, string message)
    {
        var settings = ParseHome(bad + """, { "type": "media", "action": "mute" }""");
        Assert.Contains(message, Assert.Single(settings.Problems));
        Assert.Null(settings.Pages["home"][0]);
        Assert.NotNull(settings.Pages["home"][1]);
    }

    [Theory]
    [InlineData("""{ "type": "app", "open": "missing.exe" }""", "was not found")]
    [InlineData("""{ "type": "app", "open": "a.exe", "lable": "A" }""", "\"lable\" is not a setting")]
    public void WarningKeepsTheKey(string entry, string message)
    {
        var settings = ParseHome(entry);
        Assert.Contains(message, Assert.Single(settings.Problems));
        Assert.NotNull(settings.Pages["home"][0]);
    }

    [Fact]
    public void NinthKeyIsReportedAndLeftOut()
    {
        var settings = ParseHome(string.Join(",", Enumerable.Repeat("""{ "type": "home" }""", 9)));
        Assert.Contains("room for 8", Assert.Single(settings.Problems));
        Assert.All(settings.Pages["home"], Assert.NotNull);
    }

    [Theory]
    [InlineData("""  "colors": { "barIcon": "pink" },""", "#FF2EC4")]
    [InlineData("""  "colors": { "barIkon": "#123456" },""", "barIkon")]
    [InlineData("""  "gestures": { "holdMs": 5 },""", "100 to 5000")]
    [InlineData("""  "weather": { "unit": "kelvin" },""", "fahrenheit or celsius")]
    [InlineData("""  "weather": "Paris",""", "inside { }")]
    [InlineData("""  "brightness": 0,""", "1 to 100")]
    [InlineData("""  "plugins": { "weather": { "enabled": 1 } },""", "true or false")]
    [InlineData("""  "wheather": {},""", "\"wheather\" is not a setting")]
    public void BadGeneralSettingUsesTheDefault(string setting, string message)
    {
        var settings = ParseHome("", setting);
        Assert.Contains(message, Assert.Single(settings.Problems));
        Assert.Equal(new Theme(), settings.Theme);
        Assert.Equal(TemperatureUnit.Fahrenheit, settings.WeatherUnit);
    }

    [Theory]
    [InlineData("""{ "pages": [ { "name": "home" "keys": [] } ] }""", "line 1")]
    [InlineData("""{ "pages": [ { "open": "C:\Program Files" } ] }""", "write \\\\ instead of \\")]
    [InlineData("""{ "keys": [ { "key": 0, "type": "clock" } ] }""", "\"pages\" list")]
    [InlineData("""{ "pages": [ { "name": "other", "keys": [] } ] }""", "named \"home\"")]
    [InlineData("", "Not valid JSON")]
    [InlineData("[]", "start with {")]
    public void UnusableFileIsExplained(string json, string message) =>
        Assert.Contains(message, Assert.Throws<FormatException>(() => Parse(json)).Message);
}
