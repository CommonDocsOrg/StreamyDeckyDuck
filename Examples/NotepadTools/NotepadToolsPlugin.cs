using System.Drawing.Drawing2D;
using StreamyDeckyDuck.Plugins;

namespace NotepadTools;

public sealed class NotepadToolsPlugin : DeckPlugin
{
    private sealed record Tool(string Name, string Shortcut, Action<Graphics, Theme> Draw);

    private static readonly TimeSpan ShowProblemFor = TimeSpan.FromSeconds(2);

    private readonly List<Tool> tools = [];
    private IPluginHost host = null!;
    private (Tool Tool, string Text)? problem;

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        tools.AddRange(
        [
            Letter("Bold", "Ctrl+B", "B", FontStyle.Bold),
            Letter("Italic", "Ctrl+I", "I", FontStyle.Italic),
            Choose(host.GetText("third")),
            Choose(host.GetText("fourth")),
            new Tool("Save", "Ctrl+S", DrawDisk),
            new Tool("Undo", "Ctrl+Z", (g, theme) => DrawArrow(g, theme, back: true)),
            new Tool("Copy", "Ctrl+C", DrawSheets),
            new Tool("Paste", "Ctrl+V", DrawClipboard),
        ]);
        host.SetNote("help", "Bold, italic, strike, link and clear formatting need formatting to be on in Notepad's settings, and a file that is not "
            + "shown as Markdown syntax. To keep them, save as a Markdown file (.md). The other keys work in any file. Notepad has no underline.");
        Show();
    }

    private static Tool Choose(string choice) => choice switch
    {
        "Strikethrough" => Letter("Strike", "Ctrl+Shift+X", "S", FontStyle.Strikeout),
        "Link" => new Tool("Link", "Ctrl+K", DrawLink),
        "Find" => new Tool("Find", "Ctrl+F", DrawLens),
        "Redo" => new Tool("Redo", "Ctrl+Y", (g, theme) => DrawArrow(g, theme, back: false)),
        "Cut" => new Tool("Cut", "Ctrl+X", DrawScissors),
        "Select all" => new Tool("Select all", "Ctrl+A", DrawSelection),
        _ => new Tool("Clear format", "Ctrl+Space", DrawClear),
    };

    private static Tool Letter(string name, string shortcut, string letter, FontStyle style) => new(name, shortcut,
        (g, theme) => g.DrawText(letter, new RectangleF(8, 0, 56, 52), 46, style, theme.ClockText, wrap: false));

    private void Show() => host.SetPage("tools", [.. tools.Select(tool => new Tile(tool.Name, g => Draw(g, tool), () => Press(tool)))]);

    private async void Press(Tool tool)
    {
        var text = host.SendKeys(tool.Shortcut) switch
        {
            SendKeysResult.Sent => null,
            SendKeysResult.AppNotInFront => "Click in Notepad first",
            SendKeysResult.AppIsAdministrator => "Notepad runs as admin",
            SendKeysResult.KeysHeld => "Let go of Ctrl, Shift, Alt",
            SendKeysResult.Taken => "Other app has this shortcut",
            _ => "Windows said no",
        };
        if (text is null)
        {
            return;
        }

        var shown = problem = (tool, text);
        Show();
        await Task.Delay(ShowProblemFor, host.Time);
        if (problem == shown && !host.Stopping.IsCancellationRequested)
        {
            problem = null;
            Show();
        }
    }

    private void Draw(Graphics g, Tool tool)
    {
        if (problem is { } now && now.Tool == tool)
        {
            g.DrawText(now.Text, new RectangleF(3, 3, 66, 66), 15, FontStyle.Bold, host.Theme.BarIcon, wrap: true);
            return;
        }

        tool.Draw(g, host.Theme);
        g.DrawText(tool.Name, new RectangleF(1, 51, 70, 19), 13, FontStyle.Regular, host.Theme.GridText, wrap: false);
    }

    // ---- Pictures, in the upper 50 of the 72 x 72

    private static Pen Line(Theme theme, float width = 4) => new(theme.BarIcon, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    private static void DrawDisk(Graphics g, Theme theme)
    {
        using var body = new SolidBrush(theme.BarIcon);
        using var parts = new SolidBrush(theme.GridBackground);
        g.FillPolygon(body, [new Point(18, 9), new Point(48, 9), new Point(55, 16), new Point(55, 46), new Point(18, 46)]);
        g.FillRectangle(parts, 26, 9, 18, 12);
        g.FillRectangle(parts, 25, 29, 23, 17);
        g.FillRectangle(body, 37, 11, 4, 8);
    }

    private static void DrawArrow(Graphics g, Theme theme, bool back)
    {
        using var pen = Line(theme, 5);
        var state = g.Save();
        if (!back)
        {
            g.TranslateTransform(72, 0);
            g.ScaleTransform(-1, 1);
        }

        g.DrawArc(pen, 22, 18, 30, 26, -90, 180);
        g.DrawLine(pen, 37, 18, 18, 18);
        g.DrawLine(pen, 37, 44, 26, 44);
        g.DrawLines(pen, [new Point(26, 9), new Point(17, 18), new Point(26, 27)]);
        g.Restore(state);
    }

    private static void DrawSheets(Graphics g, Theme theme)
    {
        using var pen = Line(theme);
        using var paper = new SolidBrush(theme.GridBackground);
        g.DrawRectangle(pen, 18, 8, 25, 30);
        g.FillRectangle(paper, 29, 16, 25, 30);
        g.DrawRectangle(pen, 29, 16, 25, 30);
    }

    private static void DrawClipboard(Graphics g, Theme theme)
    {
        using var pen = Line(theme);
        using var clip = new SolidBrush(theme.BarIcon);
        g.DrawRectangle(pen, 20, 11, 32, 36);
        g.FillRectangle(clip, 28, 6, 16, 10);
        g.DrawLine(pen, 28, 26, 44, 26);
        g.DrawLine(pen, 28, 36, 40, 36);
    }

    private static void DrawClear(Graphics g, Theme theme)
    {
        g.DrawText("A", new RectangleF(8, 0, 44, 50), 40, FontStyle.Regular, theme.ClockText, wrap: false);
        using var pen = Line(theme);
        g.DrawLine(pen, 46, 28, 60, 42);
        g.DrawLine(pen, 60, 28, 46, 42);
    }

    private static void DrawLink(Graphics g, Theme theme)
    {
        using var pen = Line(theme);
        g.DrawEllipse(pen, 13, 18, 26, 18);
        g.DrawEllipse(pen, 33, 18, 26, 18);
    }

    private static void DrawLens(Graphics g, Theme theme)
    {
        using var pen = Line(theme, 5);
        g.DrawEllipse(pen, 19, 7, 25, 25);
        g.DrawLine(pen, 41, 29, 55, 44);
    }

    private static void DrawScissors(Graphics g, Theme theme)
    {
        using var pen = Line(theme);
        g.DrawLine(pen, 26, 8, 43, 34);
        g.DrawLine(pen, 46, 8, 29, 34);
        g.DrawEllipse(pen, 19, 33, 12, 12);
        g.DrawEllipse(pen, 41, 33, 12, 12);
    }

    private static void DrawSelection(Graphics g, Theme theme)
    {
        using var pen = Line(theme, 3);
        using var fill = new SolidBrush(theme.BarIconInactive);
        pen.DashStyle = DashStyle.Dot;
        g.FillRectangle(fill, 22, 15, 28, 24);
        g.DrawRectangle(pen, 14, 8, 44, 38);
    }
}
