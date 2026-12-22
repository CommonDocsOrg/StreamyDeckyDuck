using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using StreamyDeckyDuck.Devices;

namespace StreamyDeckyDuck.Keys;

/// <summary>Turns drawing code into a key image. Everything is drawn on a 72x72 grid and scaled to the deck's key size.</summary>
public static class KeyPainter
{
    private const float Grid = 72;

    public static KeyImage Paint(int size, Color background, Action<Graphics> draw)
    {
        using var bitmap = new Bitmap(size, size, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.ScaleTransform(size / Grid, size / Grid);
            draw(g);
        }

        var pixels = new byte[size * size * 3];
        var data = bitmap.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        for (var y = 0; y < size; y++)
        {
            Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * size * 3, size * 3);
        }

        bitmap.UnlockBits(data);
        return new KeyImage(size, pixels);
    }
}
