using System.Drawing.Drawing2D;
using StreamyDeckyDuck.Plugins;

namespace FavoriteFolders;

public sealed class FavoriteFoldersPlugin : DeckPlugin
{
    public override void Start(IPluginHost host)
    {
        host.SetKey("open", new Tile(
            "Favorite Folders",
            g => g.DrawIconAndLabel("Favorite Folders", host.Theme.GridText, area => DrawFolderWithStar(g, area, host.Theme)),
            () => host.ShowPage("folders")));
        host.SetPage("folders", [.. host.GetList("folders").Select(folder => host.CreateShortcut(folder, NameOf(folder)))]);
    }

    private static string NameOf(string folder)
    {
        if (folder.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return folder["shell:".Length..];
        }

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        return name.Length > 0 ? name : folder;
    }

    private static void DrawFolderWithStar(Graphics g, RectangleF area, Theme theme)
    {
        using var folder = new SolidBrush(theme.GridText);
        using var star = new SolidBrush(theme.BarIcon);
        using var edge = new Pen(theme.GridBackground, 2.5f) { LineJoin = LineJoin.Round };
        var u = area.Width / 44;
        g.FillRectangle(folder, area.X + 2 * u, area.Y + 6 * u, 17 * u, 8 * u);
        g.FillRectangle(folder, area.X + 2 * u, area.Y + 11 * u, 40 * u, 28 * u);
        var points = Enumerable.Range(0, 10).Select(i =>
        {
            var radius = (i % 2 == 0 ? 13 : 5.5) * u;
            var angle = Math.PI * (i / 5.0 - 0.5);
            return new PointF(
                area.X + 27 * u + (float)(radius * Math.Cos(angle)),
                area.Y + 27 * u + (float)(radius * Math.Sin(angle)));
        }).ToArray();
        g.FillPolygon(star, points);
        g.DrawPolygon(edge, points);
    }
}
