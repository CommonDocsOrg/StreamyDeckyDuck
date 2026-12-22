using System.Drawing.Drawing2D;

namespace StreamyDeckyDuck.Plugins;

public enum Sky
{
    Clear,
    PartlyCloudy,
    Cloudy,
    Fog,
    Rain,
    Snow,
    Thunder,
}

public static class WeatherArt
{
    /// <summary>Groups the WMO codes that Open-Meteo uses.</summary>
    public static Sky SkyFor(int code) => code switch
    {
        0 or 1 => Sky.Clear,
        2 => Sky.PartlyCloudy,
        45 or 48 => Sky.Fog,
        >= 51 and <= 67 or >= 80 and <= 82 => Sky.Rain,
        >= 71 and <= 77 or 85 or 86 => Sky.Snow,
        >= 95 and <= 99 => Sky.Thunder,
        _ => Sky.Cloudy,
    };

    public static string Describe(int code) => code switch
    {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 or 48 => "Fog",
        >= 51 and <= 55 => "Drizzle",
        56 or 57 or 66 or 67 => "Icy rain",
        61 => "Light rain",
        63 => "Rain",
        65 => "Heavy rain",
        71 => "Light snow",
        73 or 77 => "Snow",
        75 => "Heavy snow",
        >= 80 and <= 82 => "Showers",
        85 or 86 => "Snow showers",
        >= 95 and <= 99 => "Storms",
        _ => "Cloudy",
    };

    /// <summary>Drawn on a 32x32 grid inside the area.</summary>
    public static void Draw(Graphics g, int code, bool isDay, RectangleF area, Theme theme, Color background)
    {
        var saved = g.Save();
        g.TranslateTransform(area.X, area.Y);
        g.ScaleTransform(area.Width / 32, area.Height / 32);
        using var brush = new SolidBrush(theme.WeatherIcon);
        using var pen = new Pen(theme.WeatherIcon, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round };

        var sky = SkyFor(code);
        switch (sky)
        {
            case Sky.Clear:
                SunOrMoon(g, brush, pen, isDay, 16, 16, 1, background);
                break;
            case Sky.PartlyCloudy:
                SunOrMoon(g, brush, pen, isDay, 20, 11, 0.75f, background);
                using (var edge = new SolidBrush(background))
                {
                    Cloud(g, edge, 7, 2.5f);
                }

                using (var cloud = new SolidBrush(theme.ClockText))
                {
                    Cloud(g, cloud, 7, 0);
                }

                break;
            case Sky.Cloudy:
                Cloud(g, brush, 3, 0);
                break;
            case Sky.Fog:
                g.DrawLine(pen, 5, 9, 25, 9);
                g.DrawLine(pen, 8, 16, 28, 16);
                g.DrawLine(pen, 4, 23, 23, 23);
                break;
            default:
                Cloud(g, brush, -3, 0);
                if (sky == Sky.Rain)
                {
                    for (var x = 9; x <= 23; x += 7)
                    {
                        g.DrawLine(pen, x + 1, 24, x - 1, 29);
                    }
                }
                else if (sky == Sky.Snow)
                {
                    foreach (var (x, y) in new[] { (8, 25), (16, 28), (24, 25) })
                    {
                        g.FillEllipse(brush, x - 2.3f, y - 2.3f, 4.6f, 4.6f);
                    }
                }
                else
                {
                    using var bolt = new SolidBrush(theme.ClockText);
                    g.FillPolygon(bolt, [new PointF(18, 17), new PointF(10, 26), new PointF(15, 26), new PointF(12, 32), new PointF(22, 23), new PointF(17, 23)]);
                }

                break;
        }

        g.Restore(saved);
    }

    private static void SunOrMoon(Graphics g, Brush brush, Pen pen, bool sun, float x, float y, float scale, Color background)
    {
        if (!sun)
        {
            using var shadow = new SolidBrush(background);
            g.FillEllipse(brush, x - 11 * scale, y - 11 * scale, 22 * scale, 22 * scale);
            g.FillEllipse(shadow, x - 4 * scale, y - 13 * scale, 19 * scale, 19 * scale);
            return;
        }

        g.FillEllipse(brush, x - 7 * scale, y - 7 * scale, 14 * scale, 14 * scale);
        for (var i = 0; i < 8; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.PI / 4);
            g.DrawLine(pen, x + cos * 11 * scale, y + sin * 11 * scale, x + cos * 13.5f * scale, y + sin * 13.5f * scale);
        }
    }

    private static void Cloud(Graphics g, Brush brush, float down, float grow)
    {
        g.FillEllipse(brush, 2 - grow, 10 + down - grow, 12 + 2 * grow, 12 + 2 * grow);
        g.FillEllipse(brush, 8 - grow, 4 + down - grow, 15 + 2 * grow, 15 + 2 * grow);
        g.FillEllipse(brush, 18 - grow, 10 + down - grow, 12 + 2 * grow, 12 + 2 * grow);
        g.FillRectangle(brush, 8 - grow, 12 + down, 16 + 2 * grow, 10 + grow);
    }
}
