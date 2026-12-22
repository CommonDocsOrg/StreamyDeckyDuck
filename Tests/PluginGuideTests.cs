using System.Runtime.CompilerServices;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.Tests;

/// <summary>Keeps docs/plugin-guide.md true: its examples are built and run, and its error messages are produced.</summary>
public sealed class PluginGuideTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("deck-guide");

    public void Dispose()
    {
        try
        {
            folder.Delete(recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // A plugin that was loaded from it stays in use until the tests end.
        }
    }

    private static string Project([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, ".."));
    private static string Example(string name) => Path.Combine(AppContext.BaseDirectory, "examples", name);
    private static string Plain(string text) => text.ReplaceLineEndings("\n");
    private static readonly string Guide = Plain(File.ReadAllText(Path.Combine(Project(), "docs", "plugin-guide.md")));

    private static (int Code, string Text) Check(params string[] arguments)
    {
        using var output = new StringWriter();
        var code = PluginCheck.Run(arguments, output);
        return (code, output.ToString());
    }

    [Theory]
    [InlineData("Counter", "Counter.csproj")]
    [InlineData("Counter", "plugin.json")]
    [InlineData("Counter", "CounterPlugin.cs")]
    [InlineData("WorldClock", "plugin.json")]
    [InlineData("WorldClock", "WorldClockPlugin.cs")]
    public void GuideShowsTheExamplesAsTheyAre(string example, string file) =>
        Assert.Contains($"\n{Plain(File.ReadAllText(Path.Combine(Project(), "Examples", example, file))).TrimEnd()}\n```", Guide);

    [Fact]
    public void CounterCounts()
    {
        var (code, text) = Check(Example("Counter"), "--pictures", folder.FullName, "--press", "count", "--press", "count");
        Assert.True(code == 0, text);
        Assert.Contains("OK: no problems found", text);
        Assert.True(File.Exists(Path.Combine(folder.FullName, "key-count.png")));
    }

    [Fact]
    public void WorldClockShowsThePlacesInItsSetting()
    {
        var (code, text) = Check(
            Example("WorldClock"), "--set", """zones=["Tokyo Standard Time","UTC"]""", "--set", "hours24=true", "--press", "open", "--press", "clocks/1");
        Assert.True(code == 0, text);
        Assert.Contains("Page \"clocks\": Tokyo, UTC", text);
        Assert.Contains("The deck would now show the page \"plugin:world-clock\"", text);
        Assert.Contains("Pressing \"Tokyo\", which does nothing", text);
    }

    [Theory]
    [InlineData("\"contract\": 1", "\"contract\": 2", "it is made for contract 2, but this app has 1")]
    [InlineData("\"id\": \"counter\"", "\"id\": \"my counter\"", "\"id\" may only have letters, digits and -")]
    [InlineData("\"entry\": \"Counter.dll\",", "", "\"entry\" is missing")]
    [InlineData("Counter.dll", "Other.dll", "the \"entry\" Other.dll is not in")]
    [InlineData("\"id\": \"count\"", "\"id\": \"total\"", "plugin.json does not declare a key \"count\"")]
    [InlineData("\"label\": \"Counter\" }", "\"label\": \"Counter\" }, { \"id\": \"b\", \"label\": \"B\" }", "nothing was shown for the key \"b\". Call SetKey(\"b\", ...) in Start")]
    [InlineData("\"settings\": [", "\"settings\": [ { \"name\": \"a\", \"label\": \"A\", \"type\": \"colour\" },", "\"colour\" is not a type of setting. Use text, number, choice, toggle, folders, pick, picks, action or note")]
    [InlineData("\"settings\": [", "\"settings\": [ { \"name\": \"a\", \"label\": \"A\", \"type\": \"number\", \"default\": \"5\" },", "the \"default\" of the setting \"a\" must be a number")]
    [InlineData("\"keys\"", "\"apps\": [ \"editor\" ], \"keys\"", "\"apps\" has \"editor\". Use a program name such as \"notepad.exe\", without a path, or an app ID from Get-StartApps")]
    [InlineData("\"keys\"", "\"apps\": [ \"editor.exe\" ], \"keys\"", "\"apps\" needs a page to open")]
    [InlineData("\"keys\"", "\"pages\": [ { \"id\": \"p\", \"label\": \"P\", \"takeOver\": { \"back\": true } } ], \"keys\"", "\"takeOver\" of page \"p\" needs a \"reason\", which the user sees")]
    [InlineData("\"keys\"", "\"pages\": [ { \"id\": \"p\", \"label\": \"P\", \"takeOver\": { \"back\": true, \"reason\": \"r\" } } ], \"keys\"", "the page \"p\" declares \"takeOver\" but never calls SetBars(\"p\", ...)")]
    [InlineData("\"keys\"", "\"pages\": [ { \"id\": \"p\", \"label\": \"P\", \"list\": \"a\" } ], \"keys\"", "the \"list\" of page \"p\" must be a folders or picks setting")]
    public void MistakesAreExplained(string good, string bad, string message)
    {
        foreach (var file in Directory.GetFiles(Example("Counter")))
        {
            File.Copy(file, Path.Combine(folder.FullName, Path.GetFileName(file)));
        }

        var manifest = Path.Combine(folder.FullName, "plugin.json");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace(good, bad));

        var (code, text) = Check(folder.FullName);
        Assert.Equal(1, code);
        Assert.Contains(message, text);
        Assert.True(Guide.Contains(message), "The guide does not explain this message");
    }

    [Fact]
    public void CheckRunsActionsShowsNotesAndCanKeepData()
    {
        var data = Path.Combine(folder.FullName, "kept");
        var (code, text) = Check(Example("Counter"), "--data", data, "--seconds", "1", "--press", "count", "--press", "count");
        Assert.Equal(0, code);
        Assert.Contains("Note \"total\": Pressed 2 times.", text);
        Assert.Contains("Pressed 3 times.", Check(Example("Counter"), "--data", data, "--seconds", "1", "--press", "count").Text);
        Assert.Contains("Pressed 0 times.", Check(Example("Counter"), "--data", data, "--seconds", "1", "--action", "reset").Text);
        (code, text) = Check(Example("Counter"), "--seconds", "1", "--action", "clear");
        Assert.Equal(1, code);
        Assert.Contains("the plugin has no action \"clear\"", text);
    }

    [Fact]
    public void NotepadToolsPressesOnlyTheChosenShortcuts()
    {
        var presses = Enumerable.Range(1, 8).SelectMany(place => new[] { "--press", $"tools/{place}" });
        var (code, text) = Check([Example("NotepadTools"), "--seconds", "1", .. presses]);
        Assert.Equal(0, code);
        Assert.Contains("Page \"tools\": Bold, Italic, Link, Clear format, Save, Undo, Copy, Paste", text);
        Assert.Equal(["Ctrl+B", "Ctrl+I", "Ctrl+K", "Ctrl+Space", "Ctrl+S", "Ctrl+Z", "Ctrl+C", "Ctrl+V"],
            text.Split('\n').Where(line => line.Contains("it would press")).Select(line => line.Split("press ")[1].Split(' ')[0]));
        Assert.Contains("Bold, Italic, Strike, Find", Check(Example("NotepadTools"), "--seconds", "1", "--set", "third=Strikethrough", "--set", "fourth=Find").Text);
    }

    [Fact]
    public void AuroraWorksWithAndWithoutTheBars()
    {
        var (code, text) = Check(Example("Aurora"), "--seconds", "1", "--pictures", folder.FullName, "--press", "open", "--press", "sky/1", "--press", "sky/back");
        Assert.Equal(0, code);
        Assert.Contains("The deck would now show the page \"home\"", text);
        Assert.True(File.Exists(Path.Combine(folder.FullName, "deck-sky.png")));
        (code, text) = Check(Example("Aurora"), "--seconds", "1", "--refuse", "--press", "open", "--press", "sky/1");
        Assert.Equal(0, code);
        Assert.Contains("(refused now)", text);
    }

    [Fact]
    public void GuideShowsTheSignaturesAsTheyAre()
    {
        var code = Plain(File.ReadAllText(Path.Combine(Project(), "Contracts", "DeckPlugin.cs")));
        var start = code.IndexOf("public interface IPluginHost", StringComparison.Ordinal);
        var members = code[start..code.IndexOf("\n}", start, StringComparison.Ordinal)].Split('\n').Select(line => line.Trim())
            .Where(line => line.EndsWith(';') || line.EndsWith("{ get; }")).ToList();
        Assert.True(members.Count > 25);
        Assert.Equal([], members.Where(member => !Guide.Contains($"\n{member}\n")));
    }

    [Fact]
    public void WrongCommandsAreExplained()
    {
        Assert.Equal(2, Check().Code);
        Assert.Equal(2, Check(folder.FullName, "--pictures").Code);
        var (code, text) = Check(folder.FullName);
        Assert.Equal(1, code);
        Assert.Contains($"there is no plugin.json in {folder.FullName}", text);
    }

    [Fact]
    public void GuideNamesEverythingAPluginCanUse()
    {
        var members = typeof(IPluginHost).GetMembers().Where(m => !m.Name.StartsWith("get_")).Select(m => m.Name)
            .Concat(typeof(Theme).GetProperties().Where(p => p.PropertyType == typeof(Color)).Select(p => p.Name))
            .Concat(Enum.GetNames<SettingKind>().Select(name => $"`{name.ToLowerInvariant()}`"));
        Assert.Equal([], members.Where(name => !Guide.Contains(name)).Distinct());
    }
}
