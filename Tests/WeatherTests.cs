using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Weather;

namespace StreamyDeckyDuck.Tests;

/// <summary>Uses saved answers only; nothing is requested.</summary>
public class WeatherTests
{
    private const string Place = """
        {"results":[{"name":"Springfield","latitude":39.80,"longitude":-89.64,"country_code":"US","admin1":"Illinois"}]}
        """;

    private readonly FakeTime time = new();
    private readonly List<string> asked = [];
    private readonly List<string> log = [];
    private readonly WeatherSource weather;
    private string place = Place;
    private string? forecast = Forecast("71.5");

    public WeatherTests() => weather = new WeatherSource(Download, time, log.Add);

    private static string Forecast(string temperature) => $$"""
        { "current": { "time": "2026-01-02T15:00", "interval": 900, "temperature_2m": {{temperature}}, "apparent_temperature": 68.2,
            "relative_humidity_2m": 41, "weather_code": 2, "is_day": 1, "wind_speed_10m": 7.6, "wind_direction_10m": 290 },
          "daily": { "time": ["2026-01-02", "2026-01-03"], "weather_code": [3, 71], "temperature_2m_max": [74.4, 30.5],
            "temperature_2m_min": [50.1, -3.5], "precipitation_probability_max": [15, null],
            "sunrise": ["2026-01-02T07:12", "2026-01-03T07:13"], "sunset": ["2026-01-02T16:44", ""] } }
        """;

    private Task<string> Download(string url)
    {
        lock (asked)
        {
            asked.Add(url);
        }

        return Task.FromResult(url.Contains("geocoding") ? place : forecast ?? throw new HttpRequestException("no network"));
    }

    private Task<WeatherReport> Get(string location = "Springfield, US", TemperatureUnit unit = TemperatureUnit.Fahrenheit) =>
        weather.Get(location, unit);

    [Fact]
    public async Task BlankPlaceAsksNothing()
    {
        Assert.Equal("set city", (await Assert.ThrowsAsync<WeatherException>(() => Get(" "))).Message);
        Assert.Empty(asked);
    }

    [Fact]
    public async Task ReadsEverything()
    {
        var report = await Get();
        Assert.Equal("Springfield, Illinois, US", report.Place);
        Assert.Equal(new CurrentWeather(72, 68, 41, 2, true, 8, 290), report.Current);
        Assert.Equal(new DayWeather(74, 50, 3, 15, new TimeOnly(7, 12), new TimeOnly(16, 44)), report.Today);
        Assert.Equal(new DayWeather(31, -4, 71, null, new TimeOnly(7, 13), null), report.Tomorrow);
        Assert.False(report.IsStale);
        Assert.Contains("name=Springfield%2C%20US&", asked[0]);
        Assert.Contains("latitude=39.80&longitude=-89.64&", asked[1]);
        Assert.Contains("temperature_unit=fahrenheit&wind_speed_unit=mph", asked[1]);
    }

    [Fact]
    public async Task ManyCallersShareOneRequestEvery15Minutes()
    {
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Get()));
        time.Pass(14 * 60_000);
        await Get();
        Assert.Equal(2, asked.Count);
        time.Pass(60_000);
        await Get();
        Assert.Equal(3, asked.Count);
        Assert.DoesNotContain("geocoding", asked[2]);
    }

    [Fact]
    public async Task OfflineKeepsTheLastReportMarkedAsStaleAndRetries()
    {
        var readAt = (await Get()).ReadAt;
        forecast = null;
        time.Pass(15 * 60_000);
        var stale = await Get();
        Assert.True(stale.IsStale);
        Assert.Equal((72, readAt), (stale.Current.Temperature, stale.ReadAt));
        time.Pass(2 * 60_000);
        await Get();
        forecast = Forecast("-0.4");
        time.Pass(2 * 60_000);
        var fresh = await Get();
        Assert.False(fresh.IsStale);
        Assert.Equal(0, fresh.Current.Temperature);
        Assert.Single(log, line => line.Contains("not available"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"current":{"temperature_2m":null}}""")]
    public async Task OddAnswerCountsAsOffline(string answer)
    {
        forecast = answer;
        Assert.Equal("offline", (await Assert.ThrowsAsync<WeatherException>(() => Get())).Message);
    }

    [Theory]
    [InlineData("""{"generationtime_ms":0.04}""")]
    [InlineData("""{"results":[]}""")]
    public async Task UnknownPlaceIsSaid(string answer)
    {
        place = answer;
        Assert.Equal("city?", (await Assert.ThrowsAsync<WeatherException>(() => Get("zzqq"))).Message);
        Assert.Single(asked);
    }

    [Fact]
    public async Task AnotherUnitAsksAgainWithoutLookingUpThePlace()
    {
        await Get();
        await Get(unit: TemperatureUnit.Celsius);
        Assert.Equal(3, asked.Count);
        Assert.Contains("temperature_unit=celsius&wind_speed_unit=kmh", asked[2]);
    }

    [Fact]
    public async Task ClockKeepsItsReadingWhileOffline()
    {
        var clock = new ClockWeather(weather);
        Assert.Equal("set city", clock.Hint);
        clock.Configure("Springfield, US", TemperatureUnit.Fahrenheit);
        await Tick();
        Assert.Equal(72, clock.Reading!.Temperature);
        forecast = null;
        time.Pass(15 * 60_000);
        await Tick();
        Assert.Equal(72, clock.Reading!.Temperature);
        clock.Configure("Springfield, US", TemperatureUnit.Celsius);
        Assert.Null(clock.Reading);
        await Tick();
        Assert.Equal("offline", clock.Hint);

        async Task Tick()
        {
            clock.Tick();
            await Task.WhenAny(weather.Get("Springfield, US", clock.Unit));
            clock.Tick();
        }
    }

    [Theory]
    [InlineData(0, Sky.Clear)]
    [InlineData(2, Sky.PartlyCloudy)]
    [InlineData(3, Sky.Cloudy)]
    [InlineData(48, Sky.Fog)]
    [InlineData(57, Sky.Rain)]
    [InlineData(67, Sky.Rain)]
    [InlineData(82, Sky.Rain)]
    [InlineData(77, Sky.Snow)]
    [InlineData(86, Sky.Snow)]
    [InlineData(99, Sky.Thunder)]
    [InlineData(1000, Sky.Cloudy)]
    public void CodesHaveIcons(int code, Sky expected) => Assert.Equal(expected, WeatherArt.SkyFor(code));
}
