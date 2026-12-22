using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Keys;

/// <summary>Opens an app, file, folder, shortcut or link, or brings up its window if it is already open.</summary>
public sealed class AppKey(string target, string arguments, string label, bool newWindow, IWindowsActions windows, Theme theme) : IKey
{
    private KeyImage? image; // reading icons is slow, and pages are redrawn often

    public string Name => label.Length > 0 ? label : target;
    public string Content => Name;

    public void Press() => windows.Open(target, arguments, newWindow);

    public KeyImage Draw(int size) =>
        image ??= KeyPainter.Paint(size, theme.GridBackground, g => DrawShortcut(g, target, label, windows, theme));

    public static void DrawShortcut(Graphics g, string target, string label, IWindowsActions windows, Theme theme)
    {
        using var icon = windows.ReadIcon(target, 48);
        if (icon is null)
        {
            using var edge = new Pen(theme.GridText, 2);
            g.DrawRectangle(edge, 4, 4, 64, 64);
            g.DrawText(label.Length > 0 ? label : target, new RectangleF(7, 7, 58, 58), 18, FontStyle.Bold, theme.GridText, wrap: true);
        }
        else if (label.Length == 0)
        {
            g.DrawImage(icon, new Rectangle(8, 8, 56, 56));
        }
        else
        {
            g.DrawIconAndLabel(label, theme.GridText, area => g.DrawImage(icon, area));
        }
    }
}
