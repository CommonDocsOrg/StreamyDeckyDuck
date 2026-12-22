using StreamyDeckyDuck.Devices;

namespace StreamyDeckyDuck.Keys;

/// <summary>Draws the startup duck in the deck's purple and pink.</summary>
public static class DuckImage
{
    private const int SamplesPerAxis = 4; // smooths the edges

    public static KeyImage Create(int size)
    {
        var pixels = new byte[size * size * 3];

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                int r = 0, g = 0, b = 0;
                for (var s = 0; s < SamplesPerAxis * SamplesPerAxis; s++)
                {
                    var sampleX = (x + (s % SamplesPerAxis + 0.5) / SamplesPerAxis) / size;
                    var sampleY = (y + (s / SamplesPerAxis + 0.5) / SamplesPerAxis) / size;
                    var colour = ColourAt(sampleX, sampleY);
                    r += colour.R;
                    g += colour.G;
                    b += colour.B;
                }

                const int samples = SamplesPerAxis * SamplesPerAxis;
                var i = (y * size + x) * 3;
                pixels[i] = (byte)(b / samples);
                pixels[i + 1] = (byte)(g / samples);
                pixels[i + 2] = (byte)(r / samples);
            }
        }

        return new KeyImage(size, pixels);
    }

    // x and y run from 0 to 1, from the top-left corner. Front-most shapes come first.
    private static (int R, int G, int B) ColourAt(double x, double y)
    {
        if (InEllipse(x, y, 0.66, 0.29, 0.035, 0.035)) return (0, 0, 0);         // eye
        if (y > 0.76) return (90, 45, 150);                                      // water
        if (InEllipse(x, y, 0.40, 0.60, 0.17, 0.09)) return (160, 110, 230);     // wing
        if (InEllipse(x, y, 0.60, 0.33, 0.17, 0.17)) return (201, 160, 255);       // head
        if (InEllipse(x, y, 0.80, 0.37, 0.12, 0.05)) return (255, 46, 196);      // beak
        if (InEllipse(x, y, 0.45, 0.63, 0.32, 0.20)) return (201, 160, 255);       // body
        if (x is > 0.08 and < 0.30 && y > 0.42 && y < 0.42 + (x - 0.08) * 1.2 + 0.05)
        {
            return (201, 160, 255);                                                // tail
        }

        return (45, 11, 78);                                                     // sky
    }

    private static bool InEllipse(double x, double y, double centreX, double centreY, double radiusX, double radiusY)
    {
        var dx = (x - centreX) / radiusX;
        var dy = (y - centreY) / radiusY;
        return dx * dx + dy * dy <= 1;
    }
}
