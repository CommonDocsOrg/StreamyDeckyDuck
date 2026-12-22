using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.PluginHosting;

/// <summary>A key that shows part of a plugin.</summary>
internal interface IPluginKey : IKey
{
    (string Plugin, string View) View { get; }
}

/// <summary>A key supplied by a plugin, placed on a page by the user.</summary>
internal sealed class PluginKey(InstalledPlugin plugin, PluginView view, Theme theme) : IPluginKey
{
    private DrawnTile? Tile => plugin.Error is null ? plugin.Session?.Key(view.Id) : null;

    public (string Plugin, string View) View => (plugin.Manifest.Id, view.Id);
    public string Name => view.Label;

    public string Content => plugin.Session is null ? "off"
        : plugin.Error is not null ? $"error {plugin.WillRetry}"
        : $"{plugin.Session.GetHashCode()}/{Tile?.Version}";

    public void Press()
    {
        if (plugin.Error is not null)
        {
            plugin.Retry();
        }
        else if (Tile is { } tile)
        {
            plugin.Session!.Press(tile);
        }
    }

    public KeyImage Draw(int size) => Tile?.Image ?? PluginPicture.Draw(size, plugin, view.Label, theme);
}

/// <summary>One of the places on a plugin's page. If there are more tiles than places, the last place turns the page.</summary>
internal sealed class PluginPageKey(InstalledPlugin plugin, PluginView page, PluginPageKey.Position position, int place, int places, Theme theme)
    : IPluginKey
{
    /// <summary>Shared by the keys of a page.</summary>
    internal sealed class Position
    {
        public int Part;
    }

    private IReadOnlyList<DrawnTile>? Tiles => plugin.Error is null ? plugin.Session?.Page(page.Id) : null;

    public (string Plugin, string View) View => (plugin.Manifest.Id, page.Id);
    public string Name => IsMoreKey(Tiles) ? "More" : Tile(Tiles)?.Name ?? page.Label;

    public string Content
    {
        get
        {
            var tiles = Tiles;
            return plugin.Error is not null ? $"error {plugin.WillRetry}"
                : tiles is null ? "loading"
                : IsMoreKey(tiles) ? $"more {Part(tiles)}/{Parts(tiles)}"
                : $"{plugin.Session!.GetHashCode()}/{Tile(tiles)?.Version}";
        }
    }

    public void Press()
    {
        var tiles = Tiles;
        if (plugin.Error is not null)
        {
            if (place == 0)
            {
                plugin.Retry();
            }
        }
        else if (IsMoreKey(tiles))
        {
            position.Part = (Part(tiles!) + 1) % Parts(tiles!);
        }
        else if (Tile(tiles) is { } tile)
        {
            plugin.Session!.Press(tile);
        }
    }

    public KeyImage Draw(int size)
    {
        var tiles = Tiles;
        if (tiles is null)
        {
            return place == 0 ? PluginPicture.Draw(size, plugin, page.Label, theme) : KeyPainter.Paint(size, theme.GridBackground, _ => { });
        }

        if (IsMoreKey(tiles))
        {
            return KeyPainter.Paint(size, theme.GridBackground, g =>
            {
                g.DrawText("More", new RectangleF(2, 12, 68, 26), 20, FontStyle.Bold, theme.BarIcon, wrap: false);
                g.DrawText($"{Part(tiles) + 1} of {Parts(tiles)}", new RectangleF(2, 40, 68, 20), 14, FontStyle.Regular, theme.GridText, wrap: false);
            });
        }

        return Tile(tiles)?.Image ?? KeyPainter.Paint(size, theme.GridBackground, _ => { });
    }

    private bool IsMoreKey(IReadOnlyList<DrawnTile>? tiles) => tiles?.Count > places && place == places - 1;
    private int Parts(IReadOnlyList<DrawnTile> tiles) => (tiles.Count + places - 2) / (places - 1);
    private int Part(IReadOnlyList<DrawnTile> tiles) => Math.Min(position.Part, Parts(tiles) - 1);

    private DrawnTile? Tile(IReadOnlyList<DrawnTile>? tiles) => tiles is null ? null
        : tiles.ElementAtOrDefault(tiles.Count > places ? Part(tiles) * (places - 1) + place : place);
}

internal static class PluginPicture
{
    /// <summary>What to show while a plugin has nothing to show itself.</summary>
    public static KeyImage Draw(int size, InstalledPlugin plugin, string label, Theme theme)
    {
        if (plugin.Error is null)
        {
            return KeyPainter.Paint(size, theme.GridBackground, g =>
            {
                if (plugin.Session is not null)
                {
                    g.DrawText($"{label}...", new RectangleF(3, 3, 66, 66), 16, FontStyle.Regular, theme.GridText, wrap: true);
                }
            });
        }

        return KeyPainter.Paint(size, theme.GridBackground, g =>
        {
            using var edge = new Pen(theme.BarIcon, 2);
            g.DrawRectangle(edge, 3, 3, 66, 66);
            g.DrawText(label, new RectangleF(6, 6, 60, 18), 13, FontStyle.Bold, theme.GridText, wrap: false);
            g.DrawText("stopped", new RectangleF(6, 25, 60, 18), 14, FontStyle.Bold, theme.BarIcon, wrap: false);
            g.DrawText(plugin.WillRetry ? "back soon" : "press to retry", new RectangleF(6, 45, 60, 20), 11, FontStyle.Regular, theme.GridText, wrap: false);
        });
    }
}
