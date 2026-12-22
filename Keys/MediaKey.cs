using System.Drawing.Drawing2D;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Keys;

public enum MediaAction
{
    PlayPause,
    Next,
    Previous,
    VolumeUp,
    VolumeDown,

    /// <summary>Mutes, or unmutes if already muted.</summary>
    Mute,

    /// <summary>Mutes, and stays muted if already muted.</summary>
    MuteOn,
}

/// <summary>How long a press must last to be a hold, and how close two presses must be to be a double tap.</summary>
public sealed record GestureTimes(TimeSpan Hold, TimeSpan DoubleTap)
{
    public static readonly GestureTimes Default = new(TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(300));
}

/// <summary>
/// A media key with an optional second action for a hold and for a double tap.
/// Volume acts as soon as the key goes down, and a hold or double tap then puts the volume back.
/// Other actions wait for release if there is a hold action, so that a hold does not do both.
/// </summary>
public sealed class MediaKey(
    MediaAction tap,
    MediaAction? hold,
    MediaAction? doubleTap,
    GestureTimes times,
    IWindowsActions windows,
    TimeProvider time,
    Func<bool> isMuted,
    Theme theme) : IKey
{
    private long? downSince; // null once this press has done all it is going to do
    private long? lastTap;
    private AudioState? audioBeforeTap;

    private bool ChangesVolume => tap is MediaAction.VolumeUp or MediaAction.VolumeDown;
    private bool ActsAtOnce => hold is null || ChangesVolume;
    private bool ShowsMuted => isMuted() && new[] { tap, hold, doubleTap }.Any(a => a is MediaAction.Mute or MediaAction.MuteOn);

    public string Name => tap.ToString();
    public string Content => ShowsMuted ? "muted" : "";

    public void Press()
    {
        if (doubleTap is { } second && lastTap is { } first && time.GetElapsedTime(first) <= times.DoubleTap)
        {
            lastTap = null;
            downSince = null;
            Do(second, audioBeforeTap);
            return;
        }

        lastTap = downSince = time.GetTimestamp();
        audioBeforeTap = ChangesVolume && (hold ?? doubleTap) is not null ? windows.ReadAudio() : null;
        if (ActsAtOnce)
        {
            Do(tap, null);
        }
    }

    public void WhileDown()
    {
        if (hold is { } action && downSince is { } start && time.GetElapsedTime(start) >= times.Hold)
        {
            downSince = null;
            lastTap = null;
            Do(action, audioBeforeTap);
        }
    }

    public void Release()
    {
        WhileDown(); // in case the hold ended before it was noticed
        if (downSince is not null && !ActsAtOnce)
        {
            Do(tap, null);
        }

        downSince = null;
    }

    /// <param name="before">The sound settings to put back first, if the first tap changed them.</param>
    private void Do(MediaAction action, AudioState? before)
    {
        if (action == MediaAction.MuteOn)
        {
            if ((before ?? windows.ReadAudio()) is { } state)
            {
                windows.SetAudio(state with { Muted = true });
            }
        }
        else if (action == MediaAction.Mute && before is { } state)
        {
            windows.SetAudio(state with { Muted = !state.Muted });
        }
        else
        {
            if (before is { } earlier)
            {
                windows.SetAudio(earlier);
            }

            windows.SendMediaKey(action);
        }
    }

    public KeyImage Draw(int size)
    {
        var muted = ShowsMuted;
        var colour = muted ? theme.MutedIcon : theme.BarIcon;
        return KeyPainter.Paint(size, muted ? theme.MutedBackground : theme.BarBackground, g =>
        {
            using var brush = new SolidBrush(colour);
            using var pen = new Pen(colour, 6) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            switch (tap)
            {
                case MediaAction.PlayPause:
                    Fill(g, brush, (12, 20), (12, 52), (36, 36));
                    g.FillRectangle(brush, 42, 20, 7, 32);
                    g.FillRectangle(brush, 54, 20, 7, 32);
                    break;
                case MediaAction.Next:
                    Fill(g, brush, (14, 20), (14, 52), (34, 36));
                    Fill(g, brush, (32, 20), (32, 52), (52, 36));
                    g.FillRectangle(brush, 53, 20, 6, 32);
                    break;
                case MediaAction.Previous:
                    Fill(g, brush, (58, 20), (58, 52), (38, 36));
                    Fill(g, brush, (40, 20), (40, 52), (20, 36));
                    g.FillRectangle(brush, 13, 20, 6, 32);
                    break;
                default:
                    Fill(g, brush, (8, 29), (18, 29), (36, 16), (36, 56), (18, 43), (8, 43));
                    if (muted || tap is MediaAction.Mute or MediaAction.MuteOn)
                    {
                        g.DrawLine(pen, 47, 28, 63, 44);
                        g.DrawLine(pen, 63, 28, 47, 44);
                    }
                    else
                    {
                        g.DrawLine(pen, 46, 36, 64, 36);
                        if (tap == MediaAction.VolumeUp)
                        {
                            g.DrawLine(pen, 55, 27, 55, 45);
                        }
                    }

                    break;
            }
        });
    }

    private static void Fill(Graphics g, Brush brush, params (int X, int Y)[] points) =>
        g.FillPolygon(brush, points.Select(p => new Point(p.X, p.Y)).ToArray());
}
