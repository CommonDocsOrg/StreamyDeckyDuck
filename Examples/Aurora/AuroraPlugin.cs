using System.Drawing.Drawing2D;
using StreamyDeckyDuck.Plugins;

namespace Aurora;

/// <summary>One picture on 5 x 3 keys. It moves slowly, because every key that changes is sent to the deck.</summary>
public sealed class AuroraPlugin : DeckPlugin
{
    private const int Columns = 5, Rows = 3, Key = 72, Gap = 18; // the picture goes on behind the gaps between the keys

    private IPluginHost host = null!;
    private double phase;
    private bool still;

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        host.SetKey("open", new Tile("Aurora", g =>
        {
            Paint(g, 2, 0);
            g.DrawText("Aurora", new RectangleF(2, 48, 68, 20), 14, FontStyle.Bold, host.Theme.ClockText, wrap: false);
        }, () => host.ShowPage("sky")));
        Show();
        host.Every(TimeSpan.FromSeconds(1), () =>
        {
            if (!still && !host.IsKeyDown)
            {
                phase += 0.12;
                Show();
            }

            return Task.CompletedTask;
        }, whileVisible: "sky");
    }

    private void Show()
    {
        // The 8 places in the middle always belong to the page, so its one control is there. It works without the other keys too.
        host.SetPage("sky", [.. Enumerable.Range(0, 8).Select(place => Sky(place % 4 + 1, place / 4, place == 0 ? TogglePause : null))]);
        if (host.CanTakeOver("sky"))
        {
            host.SetBars("sky", new Bars(
                BottomRow: [.. Enumerable.Range(0, Columns).Select(column => Sky(column, Rows - 1))],
                Back: Sky(0, 0, host.GoBack),
                Home: Sky(0, 1)));
        }
    }

    private Tile Sky(int column, int row, Action? press = null) => new($"Sky {column + 1},{row + 1}", g => Paint(g, column, row), press);

    private void TogglePause()
    {
        still = !still;
        Show();
    }

    private void Paint(Graphics g, int column, int row)
    {
        var (left, top) = (column * (Key + Gap), row * (Key + Gap));
        g.Clear(Color.FromArgb(8, 4, 24));
        g.SmoothingMode = SmoothingMode.None; // or the edges of the small rectangles would show
        for (var x = 0; x < Key; x += 3)
        {
            foreach (var (colour, speed, height) in new[] { (host.Theme.GridText, 1.0, 95.0), (host.Theme.BarIcon, 1.7, 130.0) })
            {
                var at = (left + x) / 60.0;
                var middle = height + 38 * Math.Sin(at * 0.9 + phase * speed) + 18 * Math.Sin(at * 2.3 - phase);
                for (var y = 0; y < Key; y += 4)
                {
                    var strength = Math.Exp(-Math.Pow((top + y - middle) / 42, 2));
                    using var brush = new SolidBrush(Color.FromArgb((int)(150 * strength), colour));
                    g.FillRectangle(brush, x, y, 3, 4);
                }
            }
        }

        if (still && (column, row) == (1, 0))
        {
            g.DrawText("Paused", new RectangleF(4, 26, 64, 20), 15, FontStyle.Bold, host.Theme.ClockText, wrap: false);
        }
    }
}
