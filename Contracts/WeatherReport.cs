namespace StreamyDeckyDuck.Plugins;

public enum TemperatureUnit
{
    Fahrenheit,
    Celsius,
}

/// <param name="IsStale">The last update failed, so this is an older reading.</param>
/// <param name="WindUnit">mph or km/h</param>
public sealed record WeatherReport(
    string Place, DateTimeOffset ReadAt, bool IsStale, string WindUnit, CurrentWeather Current, DayWeather Today, DayWeather Tomorrow);

/// <param name="Code">WMO weather code, see <see cref="WeatherArt"/>.</param>
/// <param name="WindDirection">Where the wind comes from, in degrees: 0 is north, 90 is east.</param>
public sealed record CurrentWeather(
    int Temperature, int FeelsLike, int Humidity, int Code, bool IsDay, int WindSpeed, int WindDirection);

/// <param name="PrecipitationChance">0 to 100, or null if unknown.</param>
/// <param name="Sunrise">In the place's own time, like Sunset.</param>
public sealed record DayWeather(int High, int Low, int Code, int? PrecipitationChance, TimeOnly? Sunrise, TimeOnly? Sunset);

/// <summary>There is no weather to show. The message is short enough for a key.</summary>
public sealed class WeatherException(string message) : Exception(message);
