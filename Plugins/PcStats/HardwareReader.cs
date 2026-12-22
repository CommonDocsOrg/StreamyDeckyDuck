using System.Net.NetworkInformation;
using LibreHardwareMonitor.Hardware;

namespace PcStats;

/// <summary>
/// Reads this PC without administrator rights. What needs them (the CPU's temperature, power and clock, the
/// motherboard's sensors and fans, and drive temperatures) comes from the sensor helper instead.
/// </summary>
public sealed class HardwareReader(TimeProvider time) : IDisposable
{
    /// <summary>
    /// The library keeps state for the whole program: opening it while another reader closes breaks the new one. That happens
    /// when the plugin restarts after a change of settings, so only one reader at a time may have it open.
    /// </summary>
    private static readonly SemaphoreSlim LibraryIsFree = new(1, 1);

    private readonly Lock use = new();
    private Computer? computer;
    private bool closed;
    private (long At, long Received, long Sent)? lastTraffic;

    /// <summary>
    /// Everything there is to show, the most useful first, or nothing while the reader before this one is still closing.
    /// Takes about 0.1 seconds, and 0.6 the first time.
    /// </summary>
    public IReadOnlyList<Reading> Read(bool fahrenheit)
    {
        lock (use)
        {
            if (closed)
            {
                return [];
            }

            if (computer is null)
            {
                if (!LibraryIsFree.Wait(TimeSpan.FromSeconds(3)))
                {
                    return [];
                }

                computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true }; // Dispose frees it, also if Open fails
                computer.Open();
            }

            foreach (var hardware in computer.Hardware)
            {
                hardware.Update();
            }

            return [.. Common(fahrenheit).Concat(Others(fahrenheit)).DistinctBy(reading => reading.Id)];
        }
    }

    public void Dispose()
    {
        lock (use)
        {
            closed = true;
            if (computer is not null)
            {
                try
                {
                    computer.Close();
                }
                finally
                {
                    computer = null;
                    LibraryIsFree.Release();
                }
            }
        }
    }

    private IEnumerable<Reading> Common(bool fahrenheit)
    {
        var cpu = computer!.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        // The one with the most memory is the graphics card, not the graphics part of the CPU.
        var gpu = computer.Hardware.Where(IsGpu).MaxBy(h => Value(h, SensorType.SmallData, "GPU Memory Total") ?? 0);
        var memory = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Memory && h.Name == "Total Memory");

        if (cpu is not null && Value(cpu, SensorType.Load, "CPU Total") is { } cpuLoad)
        {
            yield return new("cpu-load", "CPU load", "CPU", Format.Percent(cpuLoad), "", cpuLoad);
        }

        if (gpu is not null)
        {
            if (Value(gpu, SensorType.Load, "GPU Core") is { } load)
            {
                yield return new("gpu-load", "GPU load", "GPU", Format.Percent(load), "", load);
            }

            if (Value(gpu, SensorType.Temperature, "GPU Core") is { } temperature)
            {
                yield return new("gpu-temp", "GPU temperature", "GPU temp", Format.Temperature(temperature, fahrenheit), "", temperature);
            }

            if (gpu.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Fan)?.Value is { } fan)
            {
                yield return new("gpu-fan", "GPU fan", "GPU fan", $"{fan:0}", "rpm");
            }

            if (Value(gpu, SensorType.SmallData, "GPU Memory Used") is { } used && Value(gpu, SensorType.SmallData, "GPU Memory Total") is > 0 and { } total)
            {
                yield return new("gpu-memory", "GPU memory", "GPU mem", $"{used / 1024:0.#}", $"of {total / 1024:0} GB", used / total * 100);
            }

            if (Value(gpu, SensorType.Power, "GPU Package") is { } power)
            {
                yield return new("gpu-power", "GPU power", "GPU power", $"{power:0}", "watts");
            }
        }

        double? installed = null;
        if (memory is not null && Value(memory, SensorType.Data, "Memory Used") is { } inUse && Value(memory, SensorType.Data, "Memory Available") is { } free)
        {
            installed = inUse + free;
            yield return new("memory", "Memory used", "Memory", $"{inUse:0}", $"of {installed:0} GB", inUse / installed * 100);
        }

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            if (Space(drive) is var (available, size) && size > 0)
            {
                var letter = drive.Name[..1];
                yield return new($"drive:{letter}", $"Drive {letter}: space", $"{letter}: free", Format.Bytes(available), "", 100.0 * (size - available) / size);
            }
        }

        var (down, up) = Traffic();
        yield return new("network", "Network speed", "Network", "", Lines: [$"↓ {Format.Bytes(down)}/s", $"↑ {Format.Bytes(up)}/s"]);
        yield return new("specs", "CPU, GPU and memory names", "This PC", "", Lines:
        [
            .. new[] { cpu?.Name, gpu?.Name }.OfType<string>().Select(Format.ShortName),
            .. installed is null ? Array.Empty<string>() : [$"{installed:0} GB"],
        ]);
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        yield return new("uptime", "Time since Windows started", "Up for", uptime.TotalDays >= 1 ? $"{uptime.Days}d {uptime.Hours}h" : $"{uptime.Hours}h {uptime.Minutes}m");
    }

    /// <summary>Everything else the library found, for those who want it.</summary>
    private IEnumerable<Reading> Others(bool fahrenheit) =>
        from hardware in computer!.Hardware
        where IsGpu(hardware) || hardware.HardwareType == HardwareType.Cpu
        from sensor in hardware.Sensors
        // Without administrator rights, all but the load of a CPU reads as zero.
        where hardware.HardwareType != HardwareType.Cpu || sensor.SensorType == SensorType.Load
        where !sensor.Name.StartsWith("D3D") && sensor.Value is { } number && float.IsFinite(number)
        let shown = Format.Show(sensor.SensorType.ToString(), sensor.Value!.Value, fahrenheit)
        where shown.Value is not null
        select new Reading(
            $"sensor:{sensor.Identifier}:{sensor.Name}", // the library gives some sensors the same identifier
            $"{Format.ShortName(hardware.Name)}: {sensor.Name}{(sensor.Name.EndsWith(shown.Kind, StringComparison.OrdinalIgnoreCase) ? "" : " " + shown.Kind)}",
            sensor.Name.Replace("GPU ", "").Replace("CPU ", ""), shown.Value!, shown.Unit, sensor.SensorType == SensorType.Load ? sensor.Value : null);

    private static bool IsGpu(IHardware hardware) => hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    private static double? Value(IHardware hardware, SensorType type, string name) =>
        hardware.Sensors.FirstOrDefault(sensor => sensor.SensorType == type && sensor.Name == name)?.Value;

    private static (long Available, long Size)? Space(DriveInfo drive)
    {
        try
        {
            return (drive.AvailableFreeSpace, drive.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // locked by BitLocker, for example
        }
    }

    /// <summary>
    /// Bytes per second since the last time. Counts only adapters with a way out to the network, because the traffic
    /// of a VPN or virtual machine passes through one of those as well.
    /// </summary>
    private (double Down, double Up) Traffic()
    {
        long received = 0, sent = 0;
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (adapter.OperationalStatus == OperationalStatus.Up
                    && adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211
                    && adapter.GetIPProperties().GatewayAddresses.Count > 0)
                {
                    var counters = adapter.GetIPStatistics();
                    received += counters.BytesReceived;
                    sent += counters.BytesSent;
                }
            }
            catch (NetworkInformationException)
            {
                // It has just been taken out.
            }
        }

        var before = lastTraffic;
        var now = time.GetTimestamp();
        lastTraffic = (now, received, sent);
        var seconds = before is null ? 0 : time.GetElapsedTime(before.Value.At, now).TotalSeconds;
        return seconds <= 0 ? (0, 0) : (Math.Max(0, received - before!.Value.Received) / seconds, Math.Max(0, sent - before.Value.Sent) / seconds);
    }
}
