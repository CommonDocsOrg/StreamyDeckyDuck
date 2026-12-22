using System.Security.Principal;
using System.ServiceProcess;
using PcStats;

namespace SensorHelper;

/// <summary>Runs the server as a Windows service. It stops by itself when it is not used, and the app starts it again.</summary>
internal sealed class SensorService(SecurityIdentifier reader) : ServiceBase
{
    private readonly CancellationTokenSource stopping = new();
    private Task work = Task.CompletedTask;

    // What the app passes when it starts the service is ignored.
    protected override void OnStart(string[] args) => work = Task.Run(Work);

    protected override void OnStop()
    {
        stopping.Cancel();
        try
        {
            work.Wait(TimeSpan.FromSeconds(15));
        }
        catch (AggregateException)
        {
            // Already reported by the exit code.
        }
    }

    private async Task Work()
    {
        try
        {
            using var source = new SensorSource();
            await new SensorServer(SensorFeed.PipeName, SensorServer.SecurityFor(reader), () =>
            {
                var (sensors, problems) = source.Read();
                return SensorFeed.Write(sensors, problems);
            }, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(2)).Run(stopping.Token);
        }
        catch (Exception)
        {
            ExitCode = 1064; // ERROR_EXCEPTION_IN_SERVICE
        }

        if (!stopping.IsCancellationRequested)
        {
            _ = Task.Run(Stop); // not from here, because OnStop waits for this
        }
    }
}
