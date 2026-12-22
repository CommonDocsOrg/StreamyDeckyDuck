using System.Globalization;
using StreamyDeckyDuck.Plugins;

namespace Weather;

public sealed class WeatherPlugin : DeckPlugin
{
    private IPluginHost host = null!;

    private Theme Theme => host.Theme;

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        ShowKey(2, true);
        ShowMessage("...");
        // The app keeps readings for 15 minutes, so asking often costs nothing and shows a new one soon.
        host.Every(TimeSpan.FromSeconds(30), Update);
    }

    private async Task Update()
    {
        try
        {
            var unit = host.GetText("unit") == "celsius" ? TemperatureUnit.Celsius : TemperatureUnit.Fahrenheit;
            var report = await host.GetWeatherAsync(host.GetText("location"), unit);
            ShowKey(report.Current.Code, report.Current.IsDay);
            ShowReport(report);
        }
        catch (WeatherException ex)
        {
            ShowMessage(ex.Message);
        }
    }

    private void ShowKey(int code, bool isDay) => host.SetKey("open", new Tile(
        "Weather",
        g => g.DrawIconAndLabel("Weather", Theme.GridText, area => WeatherArt.Draw(g, code, isDay, area, Theme, Theme.GridBackground)),
        () => host.ShowPage("details")));

    private void ShowMessage(string message) => host.SetPage("details", [Text("Weather", message, "")]);

    private void ShowReport(WeatherReport report)
    {
        var (now, today, tomorrow) = (report.Current, report.Today, report.Tomorrow);
        var chanceOf = WeatherArt.SkyFor(today.Code) == Sky.Snow ? "Snow" : "Rain";
        host.SetPage("details",
        [
            new Tile("Now", g =>
            {
                WeatherArt.Draw(g, now.Code, now.IsDay, new RectangleF(2, 5, 32, 32), Theme, Theme.GridBackground);
                g.DrawText($"{now.Temperature}°", new RectangleF(34, 5, 38, 34), 25, FontStyle.Bold, Theme.ClockText, wrap: false);
                if (report.IsStale)
                {
                    g.DrawText("Offline since", new RectangleF(2, 41, 68, 14), 11, FontStyle.Regular, Theme.BarIcon, wrap: false);
                    g.DrawText(Short(TimeOnly.FromDateTime(report.ReadAt.LocalDateTime)), new RectangleF(2, 55, 68, 15), 12, FontStyle.Bold, Theme.BarIcon, wrap: false);
                }
                else
                {
                    g.DrawText(WeatherArt.Describe(now.Code), new RectangleF(2, 41, 68, 28), 13, FontStyle.Regular, Theme.GridText, wrap: true);
                }
            }),
            Text("Feels like", $"{now.FeelsLike}°", ""),
            new Tile("High and low", g =>
            {
                Label(g, "Today");
                Arrow(g, 16, 32, up: true);
                g.DrawText($"{today.High}°", new RectangleF(26, 21, 44, 23), 21, FontStyle.Bold, Theme.ClockText, wrap: false);
                Arrow(g, 16, 57, up: false);
                g.DrawText($"{today.Low}°", new RectangleF(26, 46, 44, 23), 21, FontStyle.Bold, Theme.GridText, wrap: false);
            }),
            Text(chanceOf, today.PrecipitationChance is { } chance ? $"{chance}%" : "?", "today"),
            Text("Wind", $"{now.WindSpeed}", $"{report.WindUnit} {Compass(now.WindDirection)}"),
            Text("Humidity", $"{now.Humidity}%", ""),
            new Tile("Sunrise and sunset", g =>
            {
                Label(g, "Sun");
                Arrow(g, 11, 32, up: true);
                g.DrawText(Short(today.Sunrise), new RectangleF(20, 22, 51, 21), 16, FontStyle.Bold, Theme.ClockText, wrap: false);
                Arrow(g, 11, 57, up: false);
                g.DrawText(Short(today.Sunset), new RectangleF(20, 47, 51, 21), 16, FontStyle.Bold, Theme.GridText, wrap: false);
            }),
            new Tile("Tomorrow", g =>
            {
                Label(g, "Tomorrow");
                WeatherArt.Draw(g, tomorrow.Code, true, new RectangleF(21, 19, 30, 30), Theme, Theme.GridBackground);
                g.DrawText($"{tomorrow.High}° / {tomorrow.Low}°", new RectangleF(1, 51, 70, 19), 15, FontStyle.Bold, Theme.ClockText, wrap: false);
            }),
        ]);
    }

    private Tile Text(string label, string value, string below) => new($"{label} {value}", g =>
    {
        Label(g, label);
        g.DrawText(value, new RectangleF(2, 19, 68, below.Length > 0 ? 34 : 46), 30, FontStyle.Bold, Theme.ClockText, wrap: false);
        if (below.Length > 0)
        {
            g.DrawText(below, new RectangleF(2, 53, 68, 16), 13, FontStyle.Regular, Theme.GridText, wrap: false);
        }
    });

    private void Label(Graphics g, string label) =>
        g.DrawText(label, new RectangleF(1, 2, 70, 17), 13, FontStyle.Regular, Theme.GridText, wrap: false);

    private void Arrow(Graphics g, float x, float y, bool up)
    {
        var tip = up ? -5 : 5;
        using var brush = new SolidBrush(Theme.BarIcon);
        g.FillPolygon(brush, [new PointF(x, y + tip), new PointF(x - 6, y - tip * 0.8f), new PointF(x + 6, y - tip * 0.8f)]);
    }

    private static string Short(TimeOnly? time) => time?.ToString("t", CultureInfo.CurrentCulture) ?? "none";

    private static string Compass(int degrees) => new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" }[(degrees + 22) / 45 % 8];
}
