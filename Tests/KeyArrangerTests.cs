using System.Text.Json.Nodes;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Tray;

namespace StreamyDeckyDuck.Tests;

public sealed class KeyArrangerTests : IDisposable
{
    private readonly string path = Path.GetTempFileName();
    private readonly SettingsEditor editor;
    private readonly KeyArranger arranger;

    public KeyArrangerTests()
    {
        File.WriteAllText(path, """
            { "version": 3, "unknown": 1, "leftBar": [], "bottomBar": [],
              "pages": [
                { "name": "home", "odd": 2, "keys": [
                  { "type": "app", "open": "a", "label": "A", "mystery": 3 }, { "type": "app", "open": "b", "label": "B" },
                  { "type": "empty" }, { "type": "plugin", "plugin": "top-apps", "key": "app1" } ] },
                { "name": "AI", "keys": [ { "type": "app", "open": "c", "label": "C" } ] } ] }
            """);
        editor = new SettingsEditor(path);
        arranger = new KeyArranger(editor, [PluginManifest.Parse($$"""
            { "contract": 1, "id": "p", "name": "P", "version": "1", "description": "For tests.", "entry": "P.dll",
              "pages": [ { "id": "list", "label": "List", "list": "folders" }, { "id": "picks", "label": "Picks", "list": "picks" }, { "id": "fixed", "label": "Fixed" } ],
              "settings": [
                { "name": "folders", "label": "Folders", "type": "folders", "default": ["shell:One", "shell:Two", "shell:Three"] },
                { "name": "picks", "label": "Picks", "type": "picks", "default": ["x", "y"] } ] }
            """)]);
    }

    public void Dispose() => File.Delete(path);

    private string Shown => string.Join(",", arranger.Keys.Select(key =>
        key is JsonObject o ? (string?)o["label"] ?? (string?)o["key"] : (string?)key ?? "-"));

    private static JsonObject App(string open) => new() { ["type"] = "app", ["open"] = open, ["label"] = open };

    private void Show(string label) => arranger.Show(arranger.Pages.First(page => page.Label == label));

    [Fact]
    public void MovesSwapsReplacesRemovesAndUndoes()
    {
        Assert.Equal("A,B,-,app1,-,-,-,-", Shown);
        Assert.True(arranger.Move(0, 6));
        Assert.Equal("-,B,-,app1,-,-,A,-", Shown);
        Assert.True(arranger.Move(3, 1));
        Assert.Equal("-,app1,-,B,-,-,A,-", Shown);
        Assert.Null(arranger.Put(3, App("N")));
        Assert.Equal("-,app1,-,N,-,-,A,-", Shown);
        Assert.True(arranger.Remove(1));
        Assert.Equal("-,-,-,N,-,-,A,-", Shown);
        Assert.False(arranger.Move(0, 1));
        Assert.False(arranger.Move(3, 3));
        Assert.False(arranger.Remove(0));

        string[] back = ["-,app1,-,N,-,-,A,-", "-,app1,-,B,-,-,A,-", "-,B,-,app1,-,-,A,-", "A,B,-,app1,-,-,-,-"];
        foreach (var expected in back)
        {
            Assert.True(arranger.Undo());
            Assert.Equal(expected, Shown);
        }

        Assert.False(arranger.Undo());
        Assert.False(editor.HasChanges);
    }

    [Fact]
    public void KeepsWhatItDoesNotKnow()
    {
        arranger.Move(0, 7);
        editor.Save();
        var saved = SettingsJson.Read(path)!;
        Assert.Equal((1, 2, 3), ((int)saved["unknown"]!, (int)saved["pages"]![0]!["odd"]!, (int)saved["pages"]![0]!["keys"]![7]!["mystery"]!));
        Assert.Equal("C", (string?)saved["pages"]![1]!["keys"]![0]!["label"]);
    }

    [Fact]
    public void UndoGoesBackToThePageOfTheChange()
    {
        Show("AI");
        arranger.Put(1, App("N"));
        Show("Home");
        arranger.Undo();
        Assert.Equal(("AI", "C,-,-,-,-,-,-,-"), (arranger.Page.Name, Shown));
    }

    [Fact]
    public void TypingALabelIsOneUndo()
    {
        foreach (var text in new[] { "H", "He", "Hey" })
        {
            arranger.SetOption(0, "label", text);
        }

        arranger.SetOption(1, "newWindow", true);
        Assert.StartsWith("Hey,B", Shown);
        arranger.Undo();
        Assert.Null(arranger.Keys[1]!["newWindow"]);
        arranger.Undo();
        Assert.StartsWith("A,B", Shown);
        Assert.False(arranger.CanUndo);
    }

    [Fact]
    public void AddsPages()
    {
        Assert.NotNull(arranger.AddPage("ai"));
        Assert.NotNull(arranger.AddPage(" "));
        Assert.NotNull(arranger.AddPage("plugin:p/x"));
        Assert.Null(arranger.AddPage("Games"));
        Assert.Equal("Games", arranger.Page.Name);
        arranger.Put(0, App("G"));
        Assert.Equal(["AI", "Games"], editor.OtherPages);
        arranger.Undo();
        arranger.Undo();
        Assert.Equal(("home", 1), (arranger.Page.Name, editor.OtherPages.Count));
        Assert.False(editor.HasChanges);

        arranger.AddPage("Games");
        editor.Save();
        arranger.Saved();
        Assert.False(arranger.CanUndo);
        Assert.Equal(["AI", "Games"], new SettingsEditor(path).OtherPages);
    }

    [Fact]
    public void ArrangesTheListOfAPluginsPage()
    {
        Show("List");
        Assert.Equal("shell:One,shell:Two,shell:Three,-,-,-,-,-", Shown);
        arranger.Move(0, 2);
        Assert.StartsWith("shell:Three,shell:Two,shell:One,-", Shown);
        arranger.Move(0, 6); // a list has no gaps
        Assert.StartsWith("shell:Two,shell:One,shell:Three,-", Shown);
        Assert.NotNull(arranger.Put(5, App("notepad.exe")));
        Assert.Null(arranger.Put(5, App(Path.GetTempPath())));
        Assert.Equal(Path.GetTempPath(), (string?)arranger.Keys[3]);
        arranger.Remove(0);
        Assert.StartsWith("shell:One,shell:Three,", Shown);
        while (arranger.Undo())
        {
        }

        Assert.StartsWith("shell:One,shell:Two,shell:Three,-", Shown);

        Show("Picks");
        Assert.True(arranger.Move(0, 1));
        Assert.StartsWith("y,x,-", Shown);
        Assert.NotNull(arranger.Put(2, App("z")));
    }

    [Fact]
    public void LeavesOtherPluginPagesAlone()
    {
        Show("Fixed");
        Assert.False(arranger.Page.IsEditable);
        Assert.False(arranger.Move(0, 1));
        Assert.False(arranger.Remove(0));
        Assert.NotNull(arranger.Put(0, App("a")));
        Assert.False(arranger.CanUndo);
    }

    [Theory]
    [InlineData("youtube.com", "https://youtube.com/", "youtube.com")]
    [InlineData(" https://www.example.com/a?b=1 ", "https://www.example.com/a?b=1", "example.com")]
    [InlineData("just words", null, null)]
    [InlineData("word", null, null)]
    [InlineData("file://server.x/a.exe", null, null)]
    [InlineData("javascript:alert(1.5)", null, null)]
    public void OnlyWebsitesBecomeLinks(string text, string? open, string? label)
    {
        var key = KeysPage.LinkKey(text);
        Assert.Equal((open, label), ((string?)key?["open"], (string?)key?["label"]));
    }
}
