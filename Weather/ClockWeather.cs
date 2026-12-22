using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.Weather;

/// <summary>The weather shown on the clock key.</summary>
public sealed class ClockWeather(WeatherSource source)
{
    private string location = "";
    private Task<WeatherReport>? answer;

    public TemperatureUnit Unit { get; private set; }

    /// <summary>The last reading, kept while offline. Null until there is one.</summary>
    public CurrentWeather? Reading { get; private set; }

    /// <summary>What to show instead of a reading.</summary>
    public string Hint { get; private set; } = "set city";

    public void Configure(string newLocation, TemperatureUnit newUnit)
    {
        if (newLocation != location || newUnit != Unit)
        {
            (location, Unit) = (newLocation, newUnit);
            Reading = null;
            Hint = location.Length == 0 ? "set city" : "...";
            answer = null;
        }
    }

    /// <summary>Call a few times a second. Never waits.</summary>
    public void Tick()
    {
        if (location.Length == 0)
        {
            return;
        }

        if (answer is { IsCompletedSuccessfully: true })
        {
            Reading = answer.Result.Current;
        }
        else if (answer is { IsFaulted: true })
        {
            Hint = answer.Exception.InnerException!.Message;
        }

        answer = source.Get(location, Unit);
    }
}
