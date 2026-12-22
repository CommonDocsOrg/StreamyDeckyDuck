namespace PcStats;

/// <summary>Turns what the sensor helper sends into tiles.</summary>
public static class HelperReadings
{
    public const string CpuTemperature = "cpu-temp", CaseFan = "case-fan";

    /// <summary>The useful ones first, under names that stay the same, then every sensor.</summary>
    public static IEnumerable<Reading> From(IReadOnlyList<SensorValue> sensors, bool fahrenheit)
    {
        var temperatures = sensors.Where(s => s is { Hardware: "cpu", Type: "Temperature" }).ToList();
        if ((temperatures.Find(s => s.Name.Contains("Tctl")) ?? temperatures.Find(s => s.Name.Contains("Package")) ?? temperatures.FirstOrDefault()) is { } hot)
        {
            yield return new(CpuTemperature, "CPU temperature", "CPU temp", Format.Temperature(hot.Value, fahrenheit), "", hot.Value);
        }

        if (sensors.FirstOrDefault(s => s is { Hardware: "cpu", Type: "Power" } && s.Name.Contains("Package")) is { } power)
        {
            yield return new("cpu-power", "CPU power", "CPU power", $"{power.Value:0}", "watts");
        }

        if (sensors.Where(s => s is { Hardware: "board", Type: "Fan", Value: > 0 }).MinBy(Rank) is { } fan)
        {
            yield return new(CaseFan, $"Case fan ({fan.Name})", "Case fan", $"{fan.Value:0}", "rpm");
        }

        foreach (var sensor in sensors)
        {
            var (value, unit, kind) = Format.Show(sensor.Type, sensor.Value, fahrenheit);
            var hardware = Format.ShortName(sensor.HardwareName);
            yield return new(
                $"helper:{sensor.Id}", $"{hardware}: {sensor.Name} {kind}", sensor.Hardware == "drive" ? hardware : sensor.Name, value!, unit,
                sensor.Type == "Temperature" ? sensor.Value : null);
        }

        // Boards name their fans differently, or just number them. A fan of the CPU's cooler is the last choice.
        static int Rank(SensorValue fan) =>
            Has(fan, "chassis", "case", "system") ? 0 : Has(fan, "cpu", "pump", "aio", "opt") ? 2 : 1;

        static bool Has(SensorValue fan, params string[] words) => words.Any(word => fan.Name.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What the page shows if the user has not chosen, with what the helper can add. The usual ones go last, not away.</summary>
    public static IReadOnlyList<string> DefaultPage(IReadOnlySet<string> found) =>
    [
        .. new[] { "cpu-load", CpuTemperature, "gpu-load", "gpu-temp", CaseFan, "memory", "network", "drive:C", "gpu-fan", "specs" }
            .Where(id => id is not (CpuTemperature or CaseFan) || found.Contains(id)),
    ];
}
