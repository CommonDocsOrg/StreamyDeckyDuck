using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace PcStats;

/// <summary>The helper as a Windows service on this PC.</summary>
/// <param name="shipped">The helper's program that came with the app. The service runs a copy of it in Program Files.</param>
internal sealed class HelperService(string shipped) : IHelperService
{
    private readonly Lazy<string?> shippedVersion = new(() => VersionOf(shipped)); // it cannot change while the app runs

    private const uint QueryStatus = 0x4, StartRight = 0x10;

    private static readonly string Installed = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), SensorFeed.InstallFolderName, SensorFeed.FileName);

    public bool IsInstalled
    {
        get
        {
            using var service = Open(QueryStatus);
            return !service.IsInvalid;
        }
    }

    public bool IsOutdated => VersionOf(Installed) != shippedVersion.Value;

    public bool Start()
    {
        const int alreadyRunning = 1056;
        using var service = Open(QueryStatus | StartRight);
        return !service.IsInvalid && (StartServiceW(service, 0, 0) || Marshal.GetLastPInvokeError() == alreadyRunning);
    }

    /// <summary>
    /// Only administrators can make a service or a pipe that belongs to Windows itself, so a program that merely uses the same
    /// pipe name fails both checks.
    /// </summary>
    public bool IsGenuine(NamedPipeClientStream pipe)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var other))
        {
            return false;
        }

        using var service = Open(QueryStatus);
        return !service.IsInvalid
            && QueryServiceStatusEx(service, 0, out var status, Marshal.SizeOf<Status>(), out _)
            && status.ProcessId != 0 && status.ProcessId == other
            && pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && owner.IsWellKnown(WellKnownSidType.LocalSystemSid);
    }

    /// <summary>Shows Windows' permission prompt and waits until it is done. Returns what to tell the user.</summary>
    public string Install()
    {
        using var identity = WindowsIdentity.GetCurrent();
        // The handle keeps the file as it is until the end, and the helper checks that it is the file that was agreed to.
        using var file = new FileStream(shipped, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Run($"install {identity.User!.Value} {Convert.ToHexString(SHA256.HashData(file))}", "CPU temperature and fans are on.");
    }

    public string Remove() => IsInstalled || File.Exists(Installed) ? Run("remove", "Removed.") : "There is nothing to remove.";

    private string Run(string arguments, string done)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(shipped, arguments) { UseShellExecute = true, Verb = "runas" })!;
            process.WaitForExit();
            return Explain(process.ExitCode, done);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return "Cancelled, so nothing was changed.";
        }
        catch (Win32Exception ex)
        {
            return $"Windows could not start it: {ex.Message}";
        }
    }

    internal static string Explain(int code, string done) => code switch
    {
        0 => done,
        3 => "It did not get administrator rights, so nothing was changed.",
        4 => "The helper's file changed in the meantime, so nothing was changed.",
        5 => "Its files in Program Files could not be changed.",
        >= 1000 => $"Windows could not set up the service (error {code - 1000}).",
        _ => $"It did not work (code {code}).",
    };

    private static string? VersionOf(string file) => File.Exists(file) ? FileVersionInfo.GetVersionInfo(file).FileVersion : null;

    private static ServiceHandle Open(uint rights)
    {
        const uint connect = 1;
        using var manager = OpenSCManagerW(null, null, connect);
        return manager.IsInvalid ? new ServiceHandle() : OpenServiceW(manager, SensorFeed.ServiceName, rights);
    }

    private sealed class ServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Status
    {
        public uint Type, State, Accepted, ExitCode, SpecificExitCode, CheckPoint, WaitHint, ProcessId, Flags;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ServiceHandle OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ServiceHandle OpenServiceW(ServiceHandle manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool StartServiceW(ServiceHandle service, uint count, nint arguments);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool QueryServiceStatusEx(ServiceHandle service, int level, out Status status, int size, out int needed);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint process);
}
