using System.Globalization;
using System.Text.Json;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.Weather;

/// <summary>
/// Weather from Open-Meteo (free for non-commercial use, no key; https://open-meteo.com/en/docs), shared by the clock
/// and the plugins. It is sent only the place and the unit, and nothing at all if the place is blank.
/// </summary>
public sealed class WeatherSource(Func<string, Task<string>> download, TimeProvider time, Action<string> log)
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(2);

    private readonly Lock gate = new();
    private readonly Dictionary<(string Location, TemperatureUnit Unit), Entry> entries = [];
    private readonly Dictionary<string, Place> places = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc cref="IPluginHost.GetWeatherAsync"/>
    public Task<WeatherReport> Get(string location, TemperatureUnit unit)
    {
        location = location.Trim();
        if (location.Length == 0)
        {
            return Task.FromException<WeatherReport>(new WeatherException("set city"));
        }

        lock (gate)
        {
            if (!entries.TryGetValue((location, unit), out var entry))
            {
                entries[(location, unit)] = entry = new Entry();
            }

            if (entry.Answer is null || (entry.Answer.IsCompleted && time.GetUtcNow() >= entry.NextUpdate))
            {
                entry.Answer = Task.Run(() => Update(entry, location, unit));
            }

            return entry.Answer;
        }
    }

    private async Task<WeatherReport> Update(Entry entry, string location, TemperatureUnit unit)
    {
        try
        {
            var place = await FindPlace(location);
            var report = ParseForecast(await download(ForecastAddress(place, unit)), place.Name, unit, time.GetUtcNow());
            if (entry.Report is null or { IsStale: true })
            {
                log($"Weather for {place.Name}: {report.Current.Temperature} degrees {unit}, {WeatherArt.Describe(report.Current.Code)}");
            }

            entry.Report = report;
            entry.NextUpdate = time.GetUtcNow() + RefreshEvery;
            return report;
        }
        catch (WeatherException)
        {
            entry.NextUpdate = time.GetUtcNow() + RefreshEvery;
            throw;
        }
        catch (Exception ex)
        {
            if (entry.Report is null or { IsStale: false })
            {
                log($"Weather is not available, trying again every {RetryAfter.TotalMinutes} minutes: {ex.Message}");
            }

            entry.NextUpdate = time.GetUtcNow() + RetryAfter;
            entry.Report = entry.Report is null ? null : entry.Report with { IsStale = true };
            return entry.Report ?? throw new WeatherException("offline");
        }
    }

    private async Task<Place> FindPlace(string location)
    {
        lock (gate)
        {
            if (places.TryGetValue(location, out var known))
            {
                return known;
            }
        }

        var place = ParsePlace(await download(
            $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(location)}&count=1&language=en&format=json"));
        if (place is null)
        {
            log($"Weather: no place found for \"{location}\"");
            throw new WeatherException("city?");
        }

        lock (gate)
        {
            places[location] = place;
        }

        return place;
    }

    private static string ForecastAddress(Place place, TemperatureUnit unit) =>
        $"https://api.open-meteo.com/v1/forecast?latitude={place.Latitude}&longitude={place.Longitude}"
        + "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day,wind_speed_10m,wind_direction_10m"
        + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset"
        + "&timezone=auto&forecast_days=2"
        + (unit == TemperatureUnit.Fahrenheit ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : "&temperature_unit=celsius&wind_speed_unit=kmh");

    public static Place? ParsePlace(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
        {
            return null;
        }

        var first = results[0];
        var name = new[] { "name", "admin1", "country_code" }
            .Select(part => first.TryGetProperty(part, out var value) ? value.GetString() : null)
            .Where(part => !string.IsNullOrEmpty(part));
        // The numbers go straight into the next address, so keep them exactly as written.
        return new Place(string.Join(", ", name), Number("latitude"), Number("longitude"));

        string Number(string property)
        {
            var value = first.GetProperty(property);
            _ = value.GetDouble();
            return value.GetRawText();
        }
    }

    public static WeatherReport ParseForecast(string json, string place, TemperatureUnit unit, DateTimeOffset readAt)
    {
        using var document = JsonDocument.Parse(json);
        var current = document.RootElement.GetProperty("current");
        var daily = document.RootElement.GetProperty("daily");
        return new WeatherReport(
            place, readAt, IsStale: false, unit == TemperatureUnit.Fahrenheit ? "mph" : "km/h",
            new CurrentWeather(
                Now("temperature_2m"), Now("apparent_temperature"), Now("relative_humidity_2m"),
                Now("weather_code"), Now("is_day") == 1, Now("wind_speed_10m"), Now("wind_direction_10m")),
            Day(0), Day(1));

        int Now(string name) => Round(current.GetProperty(name));

        DayWeather Day(int day)
        {
            var chance = Value("precipitation_probability_max");
            return new DayWeather(
                Round(Value("temperature_2m_max")), Round(Value("temperature_2m_min")), Round(Value("weather_code")),
                chance.ValueKind == JsonValueKind.Null ? null : Round(chance), Time("sunrise"), Time("sunset"));

            JsonElement Value(string name) => daily.GetProperty(name)[day];

            // Near the poles there may be no sunrise.
            TimeOnly? Time(string name) =>
                DateTime.TryParse(Value(name).GetString(), CultureInfo.InvariantCulture, out var moment) ? TimeOnly.FromDateTime(moment) : null;
        }

        static int Round(JsonElement value) => (int)Math.Round(value.GetDouble(), MidpointRounding.AwayFromZero);
    }

    /// <summary>A place as Open-Meteo knows it, with its coordinates as written there.</summary>
    public sealed record Place(string Name, string Latitude, string Longitude);

    private sealed class Entry
    {
        public Task<WeatherReport>? Answer;
        public WeatherReport? Report;
        public DateTimeOffset NextUpdate;
    }
}
