using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using PcStats;

namespace SensorHelper;

internal static class Program
{
    private static int Main(string[] args)
    {
        // Load Windows libraries only from System32, never from a folder that others may write to.
        const uint system32 = 0x800;
        SetDefaultDllDirectories(system32);
        switch (args)
        {
            case ["service", var account] when ReadAccount(account) is { } reader:
                ServiceBase.Run(new SensorService(reader) { ServiceName = SensorFeed.ServiceName, AutoLog = false });
                return 0;
            case ["install", var account, var sha256] when ReadAccount(account) is { } reader:
                return Installer.Install(reader, sha256);
            case ["remove"]:
                return Installer.Remove();
            case ["print"]: // to see what it would send
                using (var source = new SensorSource())
                {
                    var (sensors, problems) = source.Read();
                    using var output = Console.OpenStandardOutput();
                    output.Write(SensorFeed.Write(sensors, problems));
                }

                return 0;
            default:
                return Installer.BadArguments;
        }
    }

    /// <summary>Only a person's account, not a group such as Everyone.</summary>
    private static SecurityIdentifier? ReadAccount(string text)
    {
        try
        {
            var sid = new SecurityIdentifier(text);
            return sid.IsAccountSid() || text.StartsWith("S-1-12-1-", StringComparison.Ordinal) ? sid : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetDefaultDllDirectories(uint directories);
}
