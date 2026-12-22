using LibreHardwareMonitor.Hardware;
using PcStats;
using SensorValue = PcStats.SensorValue;

namespace SensorHelper;

/// <summary>Reads the sensors that need administrator rights. It never sets anything, such as a fan's speed.</summary>
internal sealed class SensorSource : IDisposable
{
    // Drives change slowly, and asking them is slower than the rest.
    private static readonly TimeSpan DriveInterval = TimeSpan.FromSeconds(30);

    private readonly List<Group> groups =
    [
        new("cpu", TimeSpan.Zero, new Computer { IsCpuEnabled = true }),
        new("board", TimeSpan.Zero, new Computer { IsMotherboardEnabled = true }),
        new("drive", DriveInterval, new Computer { IsStorageEnabled = true }),
    ];

    public (IReadOnlyList<SensorValue> Sensors, IReadOnlyList<string> Problems) Read()
    {
        foreach (var group in groups)
        {
            group.Read();
        }

        return ([.. groups.SelectMany(group => group.Sensors)], [.. groups.Select(group => group.Problem).OfType<string>()]);
    }

    public void Dispose() => groups.ForEach(group => group.Close());

    /// <summary>Each kind of hardware is read on its own, so trouble with one leaves the others.</summary>
    private sealed class Group(string kind, TimeSpan interval, Computer computer)
    {
        private bool isOpen;
        private long? readAt;

        public IReadOnlyList<SensorValue> Sensors { get; private set; } = [];
        public string? Problem { get; private set; }

        public void Read()
        {
            if (readAt is { } last && Environment.TickCount64 - last < interval.TotalMilliseconds)
            {
                return;
            }

            readAt = Environment.TickCount64;
            try
            {
                if (!isOpen)
                {
                    computer.Open();
                    isOpen = true;
                }

                var hardware = computer.Hardware.SelectMany(h => h.SubHardware.Prepend(h)).ToList();
                hardware.ForEach(h => h.Update());
                Sensors = [.. hardware.SelectMany(h => h.Sensors.Select(sensor => ToValue(h, sensor))).OfType<SensorValue>()];
                Problem = Sensors.Count == 0 ? $"{kind}: no sensors found" : null;
            }
            catch (Exception ex) // whatever a driver or the library throws
            {
                Sensors = [];
                Problem = $"{kind}: {ex.GetType().Name}: {ex.Message.ReplaceLineEndings(" ")}";
                Problem = Problem[..Math.Min(Problem.Length, 300)];
            }
        }

        public void Close()
        {
            try
            {
                computer.Close();
            }
            catch (Exception)
            {
                // The service is stopping anyway.
            }
        }

        private SensorValue? ToValue(IHardware hardware, ISensor sensor)
        {
            var type = sensor.SensorType.ToString();
            if (!SensorFeed.Types.ContainsKey(type) || sensor.Value is not { } value || !float.IsFinite(value))
            {
                return null;
            }

            // Zero means "could not be read", except for a fan or a voltage.
            return value == 0 && type is not ("Fan" or "Voltage")
                ? null
                : new SensorValue($"{sensor.Identifier}:{sensor.Name}", kind, hardware.Name, sensor.Name, type, Math.Round(value, 3));
        }
    }
}
