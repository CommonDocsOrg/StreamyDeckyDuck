using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Keys;

/// <summary>
/// Goes Home. While the app in front has tools, one press opens those instead. A double press or a hold always goes Home,
/// which happens here and never waits for a plugin.
/// </summary>
public sealed class HomeKey(AppTools tools, HomeFade fade, GestureTimes times, IWindowsActions windows, TimeProvider time, Theme theme) : IKey
{
    private long? downSince; // null once this press has done all it is going to do
    private long? lastPress;

    public string Name => "Home";

    public string Content => fade.IsHiding ? $"hidden {fade.Content}" : tools.Offered is { } app ? $"tools {app.IconTarget}" : Name;

    public void Press()
    {
        if (lastPress is { } first && time.GetElapsedTime(first) <= times.DoubleTap)
        {
            lastPress = downSince = null;
            tools.GoHome();
            return;
        }

        lastPress = downSince = time.GetTimestamp();
        if (!tools.OpenOffered())
        {
            tools.GoHome();
        }
    }

    public void WhileDown()
    {
        if (downSince is { } start && time.GetElapsedTime(start) >= times.Hold)
        {
            downSince = lastPress = null;
            tools.GoHome();
        }
    }

    public void Release()
    {
        WhileDown(); // in case the hold ended before it was noticed
        downSince = null;
    }

    public KeyImage Draw(int size)
    {
        if (fade.IsHiding)
        {
            return fade.Blend(KeyPainter.Paint(size, theme.BarBackground, g => DrawHouse(g, theme)), KeyPainter.Paint(size, theme.GridBackground, _ => { }));
        }

        if (tools.Offered is not { } app)
        {
            return KeyPainter.Paint(size, theme.BarBackground, g => DrawHouse(g, theme));
        }

        using var icon = app.IconTarget is { } target ? windows.ReadIcon(target, 48) : null;
        return KeyPainter.Paint(size, theme.BarBackground, g =>
        {
            if (icon is not null)
            {
                g.DrawImage(icon, 8, 5, 46, 46);
            }
            else
            {
                g.DrawText("Tools", new RectangleF(4, 8, 64, 34), 22, FontStyle.Bold, theme.ClockText, wrap: false);
            }

            // A small house in the corner: this is still the Home key.
            using var edge = new SolidBrush(theme.BarBackground);
            g.FillEllipse(edge, 40, 40, 32, 32);
            var state = g.Save();
            g.TranslateTransform(43, 43);
            g.ScaleTransform(0.37f, 0.37f);
            DrawHouse(g, theme);
            g.Restore(state);
        });
    }

    private static void DrawHouse(Graphics g, Theme theme)
    {
        using var icon = new SolidBrush(theme.BarIcon);
        using var door = new SolidBrush(theme.BarBackground);
        g.FillPolygon(icon, [new Point(36, 13), new Point(63, 38), new Point(9, 38)]);
        g.FillRectangle(icon, 18, 36, 36, 23);
        g.FillRectangle(door, 31, 43, 10, 16);
    }
}

/// <summary>
/// While a page hides the Home key, brings its picture back for a moment now and then: in, a short stay, and out again.
/// The pictures change at most 12 times a second and only on this one key, which is little for the deck.
/// </summary>
public sealed class HomeFade(TimeProvider time)
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(20);

    private const int FrameMs = 85, FadeFrames = 5, StayFrames = 3;
    internal const int Frames = 2 * FadeFrames + StayFrames; // just over a second

    private Takeover? page;
    private long since;
    private int frame;

    public bool IsHiding => page is not null;
    internal string Content => $"{frame}/{page?.HomePicture?.Version}";

    /// <summary>Call many times a second.</summary>
    /// <param name="hiding">The page that hides the Home key now, or null.</param>
    internal void Tick(Takeover? hiding)
    {
        if (page != hiding)
        {
            page = hiding;
            since = time.GetTimestamp();
        }

        var passed = time.GetElapsedTime(since).TotalMilliseconds % Every.TotalMilliseconds;
        frame = page is null ? 0 : Math.Min((int)(passed / FrameMs) + 1, Frames + 1) % (Frames + 1);
    }

    /// <summary>How much of the Home key can be seen, from 0 to 1.</summary>
    internal double Strength => frame == 0 ? 0 : Math.Min(1, Math.Min(frame, Frames + 1 - frame) / (double)FadeFrames);

    internal KeyImage Blend(KeyImage home, KeyImage empty)
    {
        var under = page?.HomePicture?.Image is { } picture && picture.Size == home.Size ? picture : empty;
        var strength = Strength;
        return new KeyImage(home.Size, [.. home.Bgr.Zip(under.Bgr, (h, u) => (byte)Math.Round(u + (h - u) * strength))]);
    }
}
