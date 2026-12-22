using System.Text.Json;

namespace PcStats;

/// <param name="Hardware">"cpu", "board" or "drive".</param>
/// <param name="Type">One of <see cref="SensorFeed.Types"/>.</param>
public sealed record SensorValue(string Id, string Hardware, string HardwareName, string Name, string Type, double Value);

/// <param name="Problems">Groups of sensors that could not be read, for the log.</param>
public sealed record SensorMessage(int Format, IReadOnlyList<SensorValue> Sensors, IReadOnlyList<string> Problems);

/// <summary>
/// What the sensor helper sends: lines of JSON, in one direction only. Used by both sides, but the app does not
/// trust what it gets: anything unexpected counts as no reading.
/// </summary>
public static class SensorFeed
{
    public const string ServiceName = "StreamyDeckyDuckSensors";
    public const string PipeName = "StreamyDeckyDuck.Sensors";
    public const string FileName = "StreamyDeckyDuckSensors.exe";
    public const string InstallFolderName = "StreamyDeckyDuck Sensors";

    /// <summary>Raise when the lines change in a way that the other side would not understand.</summary>
    public const int Format = 1;

    public const int MaxLineBytes = 128 * 1024;
    private const int MaxSensors = 400;

    /// <summary>The types that are sent, with the values that are possible.</summary>
    public static readonly IReadOnlyDictionary<string, (double Min, double Max)> Types = new Dictionary<string, (double, double)>
    {
        ["Temperature"] = (-60, 200), ["Fan"] = (0, 30_000), ["Power"] = (0, 5_000), ["Clock"] = (0, 20_000), ["Voltage"] = (-30, 30),
    };

    /// <summary>One line, without its end.</summary>
    public static byte[] Write(IEnumerable<SensorValue> sensors, IEnumerable<string> problems) =>
        JsonSerializer.SerializeToUtf8Bytes(new SensorMessage(Format, [.. sensors.Take(MaxSensors)], [.. problems.Take(10)]));

    /// <summary>Null if the line is not a message in this format. Impossible sensors are left out.</summary>
    public static SensorMessage? Read(ReadOnlySpan<byte> line)
    {
        try
        {
            var message = JsonSerializer.Deserialize<SensorMessage>(line);
            if (message is not { Format: Format, Sensors: not null, Problems: not null } || message.Sensors.Count > MaxSensors)
            {
                return null;
            }

            return message with
            {
                Sensors = [.. message.Sensors.Where(IsPossible).DistinctBy(sensor => sensor.Id)],
                Problems = [.. message.Problems.Where(problem => IsText(problem, 300)).Take(10)],
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsPossible(SensorValue? sensor) =>
        sensor is not null && IsText(sensor.Id, 200) && IsText(sensor.HardwareName, 100) && IsText(sensor.Name, 100)
        && sensor.Hardware is "cpu" or "board" or "drive"
        && sensor.Type is not null && Types.TryGetValue(sensor.Type, out var range) && sensor.Value >= range.Min && sensor.Value <= range.Max;

    private static bool IsText(string? text, int longest) => text is { Length: > 0 } && text.Length <= longest && !text.Any(char.IsControl);
}
