using System.IO.Pipes;

namespace PcStats;

/// <summary>What the client needs to know about the installed helper. Tests replace it.</summary>
public interface IHelperService
{
    bool IsInstalled { get; }

    /// <summary>The installed copy is older or newer than the one that came with the app.</summary>
    bool IsOutdated { get; }

    /// <summary>False if Windows refused.</summary>
    bool Start();

    /// <summary>Whether the program at the other end really is the installed service.</summary>
    bool IsGenuine(NamedPipeClientStream pipe);
}

/// <summary>
/// Gets readings from the sensor helper while somebody asks for them, and lets it rest otherwise. Trouble of any kind
/// just means that there are no readings.
/// </summary>
public sealed class SensorClient(IHelperService service, string pipeName, Action<string> log) : IDisposable
{
    private readonly CancellationTokenSource stopping = new();
    private readonly Lock gate = new();
    private Task? work;
    private long wantedAt;
    private long readAt;
    private IReadOnlyList<SensorValue> latest = [];
    private string? problem;
    private string logged = "";

    /// <summary>How long after the last question the helper is let go. Tests make these short.</summary>
    public TimeSpan KeepFor { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>A reading older than this is not shown.</summary>
    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan RetryAfter { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>For the settings window.</summary>
    public string Status
    {
        get
        {
            if (!service.IsInstalled)
            {
                return "Off.";
            }

            lock (gate)
            {
                var update = service.IsOutdated ? " It is not the version that came with this app: press \"Turn on\" again to update it." : "";
                return (problem is null ? "On." : $"On, but there are no readings: {problem}.") + update;
            }
        }
    }

    /// <summary>The newest readings, or none. Returns at once; asking is what keeps them coming.</summary>
    public IReadOnlyList<SensorValue> Latest()
    {
        lock (gate)
        {
            wantedAt = Environment.TickCount64;
            if (!stopping.IsCancellationRequested && work is null or { IsCompleted: true })
            {
                work = Task.Run(Work);
            }

            return Environment.TickCount64 - readAt <= StaleAfter.TotalMilliseconds ? latest : [];
        }
    }

    public void Dispose() => stopping.Cancel();

    private bool IsWanted()
    {
        lock (gate)
        {
            return Environment.TickCount64 - wantedAt <= KeepFor.TotalMilliseconds;
        }
    }

    private async Task Work()
    {
        try
        {
            while (IsWanted())
            {
                if (service.IsInstalled)
                {
                    await ReadFromHelper();
                }
                else
                {
                    Report(null);
                }

                await Task.Delay(IsWanted() ? RetryAfter : TimeSpan.Zero, stopping.Token);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The plugin has stopped.
        }
    }

    private async Task ReadFromHelper()
    {
        try
        {
            if (!service.Start())
            {
                Report("Windows could not start the helper");
                return;
            }

            // Anonymous: the other end learns nothing about, and cannot act as, this user.
            await using var pipe = new NamedPipeClientStream(
                ".", pipeName, PipeDirection.In, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Anonymous);
            await pipe.ConnectAsync(5000, stopping.Token);
            if (!service.IsGenuine(pipe))
            {
                Report("another program answered instead of the helper");
                return;
            }

            await ReadLines(pipe);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            Report("the helper did not answer");
        }
    }

    private async Task ReadLines(NamedPipeClientStream pipe)
    {
        var buffer = new byte[SensorFeed.MaxLineBytes];
        var length = 0;
        while (IsWanted())
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
            limit.CancelAfter(StaleAfter);
            int count;
            try
            {
                count = await pipe.ReadAsync(buffer.AsMemory(length), limit.Token);
            }
            catch (OperationCanceledException) when (!stopping.IsCancellationRequested)
            {
                Report("the helper stopped sending");
                return;
            }

            if (count == 0)
            {
                Report("the helper stopped");
                return;
            }

            length += count;
            while (buffer.AsSpan(0, length).IndexOf((byte)'\n') is >= 0 and var end)
            {
                if (SensorFeed.Read(buffer.AsSpan(0, end)) is not { } message)
                {
                    Report("the helper sent something that this version does not understand");
                    return;
                }

                Accept(message);
                buffer.AsSpan(end + 1, length - end - 1).CopyTo(buffer);
                length -= end + 1;
            }

            if (length == buffer.Length)
            {
                Report("the helper sent something that this version does not understand");
                return;
            }
        }
    }

    private void Accept(SensorMessage message)
    {
        lock (gate)
        {
            latest = message.Sensors;
            readAt = Environment.TickCount64;
            problem = message.Sensors.Count == 0 ? "the helper found no sensors" : null;
        }

        LogOnce(message.Problems.Count > 0 ? $"The sensor helper is on, but: {string.Join("; ", message.Problems)}" : "The sensor helper is on");
    }

    private void Report(string? reason)
    {
        lock (gate)
        {
            problem = reason;
            latest = [];
        }

        LogOnce(reason is null ? "" : $"No readings from the sensor helper: {reason}");
    }

    private void LogOnce(string text)
    {
        if (text != logged)
        {
            logged = text;
            if (text.Length > 0)
            {
                log(text);
            }
        }
    }
}
