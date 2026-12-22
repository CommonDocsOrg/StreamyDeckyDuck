using System.Drawing.Drawing2D;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Keys;

public sealed class BackKey(Navigator navigator, Theme theme) : IKey
{
    public string Name => "Back";
    public string Content => navigator.CanGoBack ? "active" : "inactive";
    public void Press() => navigator.Back();

    public KeyImage Draw(int size) => KeyPainter.Paint(size, theme.BarBackground, g =>
    {
        using var pen = new Pen(navigator.CanGoBack ? theme.BarIcon : theme.BarIconInactive, 8)
        {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round,
        };
        g.DrawLines(pen, [new Point(34, 18), new Point(16, 36), new Point(34, 54)]);
        g.DrawLine(pen, 18, 36, 57, 36);
    });
}

public sealed class HomeKey(Navigator navigator, Theme theme) : IKey
{
    public string Name => "Home";
    public string Content => Name;
    public void Press() => navigator.Home();

    public KeyImage Draw(int size) => KeyPainter.Paint(size, theme.BarBackground, g =>
    {
        using var icon = new SolidBrush(theme.BarIcon);
        using var door = new SolidBrush(theme.BarBackground);
        g.FillPolygon(icon, [new Point(36, 13), new Point(63, 38), new Point(9, 38)]);
        g.FillRectangle(icon, 18, 36, 36, 23);
        g.FillRectangle(door, 31, 43, 10, 16);
    });
}

/// <summary>Opens another page of the grid.</summary>
/// <param name="icon">"sparkle", a file to take the icon from, or null for four squares.</param>
public sealed class PageKey(string page, string label, string? icon, Navigator navigator, IWindowsActions windows, Theme theme) : IKey
{
    private const string Sparkle = "sparkle";

    public string Name => label;
    public string Content => label;
    public void Press() => navigator.GoTo(page);

    public KeyImage Draw(int size)
    {
        using var picture = icon is null or Sparkle ? null : windows.ReadIcon(icon, 48);
        return KeyPainter.Paint(size, theme.GridBackground, g => g.DrawIconAndLabel(label, theme.GridText, area =>
        {
            if (picture is not null)
            {
                g.DrawImage(picture, area);
            }
            else if (icon == Sparkle)
            {
                Star(g, area, 0.42f, 0.56f, 0.42f, theme.GridText);
                Star(g, area, 0.82f, 0.2f, 0.2f, theme.BarIcon);
            }
            else
            {
                Tiles(g, area);
            }
        }));
    }

    /// <summary>A star with four points. Position and size are parts of the area.</summary>
    private static void Star(Graphics g, RectangleF area, float x, float y, float size, Color colour)
    {
        using var brush = new SolidBrush(colour);
        g.FillPolygon(brush, [.. Enumerable.Range(0, 8).Select(i =>
        {
            var reach = size * (i % 2 == 0 ? 1 : 0.3f);
            return new PointF(
                area.X + area.Width * (x + reach * MathF.Sin(i * MathF.PI / 4)),
                area.Y + area.Height * (y - reach * MathF.Cos(i * MathF.PI / 4)));
        })]);
    }

    private void Tiles(Graphics g, RectangleF area)
    {
        using var tile = new SolidBrush(theme.GridText);
        var side = area.Width * 0.38f;
        for (var i = 0; i < 4; i++)
        {
            g.FillRectangle(tile, area.X + area.Width * (0.08f + 0.46f * (i % 2)), area.Y + area.Height * (0.08f + 0.46f * (i / 2)), side, side);
        }
    }
}
