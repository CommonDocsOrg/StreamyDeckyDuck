using System.Globalization;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Weather;

namespace StreamyDeckyDuck.Keys;

/// <summary>The time, with the weather below it.</summary>
public sealed class ClockKey : IKey
{
    public const string DefaultFormat = "h:mm";

    private readonly string format;
    private readonly TimeProvider time;
    private readonly ClockWeather weather;
    private readonly string? page;
    private readonly Navigator navigator;
    private readonly Theme theme;

    /// <param name="page">The page a press opens, or null.</param>
    /// <exception cref="FormatException">The format is not a valid .NET date and time format.</exception>
    public ClockKey(string format, TimeProvider time, ClockWeather weather, string? page, Navigator navigator, Theme theme)
    {
        // .NET reads a single letter as a preset name; here "h" should just mean the hour.
        this.format = format.Length == 1 ? "%" + format : format;
        this.time = time;
        this.weather = weather;
        this.page = page;
        this.navigator = navigator;
        this.theme = theme;
        _ = TimeText;
    }

    public string Name => "Clock";
    public string Content => $"{TimeText}|{weather.Reading}|{weather.Hint}";
    private string TimeText => time.GetLocalNow().ToString(format, CultureInfo.CurrentCulture);

    public void Press()
    {
        if (page is not null)
        {
            navigator.GoTo(page);
        }
    }

    public KeyImage Draw(int size) => KeyPainter.Paint(size, theme.BarBackground, g =>
    {
        g.DrawText(TimeText, new RectangleF(1, 1, 70, 37), 32, FontStyle.Bold, theme.ClockText, wrap: false);
        if (weather.Reading is { } reading)
        {
            WeatherArt.Draw(g, reading.Code, reading.IsDay, new RectangleF(1, 39, 32, 32), theme, theme.BarBackground);
            g.DrawText($"{reading.Temperature}°", new RectangleF(34, 40, 38, 30), 23, FontStyle.Bold, theme.ClockText, wrap: false);
        }
        else
        {
            g.DrawText(weather.Hint, new RectangleF(3, 44, 66, 22), 13, FontStyle.Regular, theme.GridText, wrap: false);
        }
    });
}
