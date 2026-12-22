using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Win32;
using PcStats;

namespace SensorHelper;

/// <summary>
/// Sets the service up, or removes it. The program goes into Program Files, where only administrators can change it:
/// otherwise any program could replace it and get its rights.
/// </summary>
internal static class Installer
{
    /// <summary>Exit codes. The app has a text for each.</summary>
    public const int Done = 0, BadArguments = 2, NotAdministrator = 3, FileChanged = 4, FilesFailed = 5, ServiceFailed = 1000;

    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), SensorFeed.InstallFolderName);
    private static string Installed => Path.Combine(Folder, SensorFeed.FileName);

    /// <param name="reader">The account that may read the sensors.</param>
    /// <param name="sha256">Of the file that the user agreed to. It is checked again, and the file is copied from the same handle.</param>
    public static int Install(SecurityIdentifier reader, string sha256)
    {
        if (!IsAdministrator())
        {
            return NotAdministrator;
        }

        var isNew = !ServiceExists();
        try
        {
            using var self = new FileStream(Environment.ProcessPath!, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!Convert.ToHexString(SHA256.HashData(self)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            {
                return FileChanged;
            }

            PrepareFolder();
            StopService();
            var next = Installed + ".new";
            self.Position = 0;
            using (var copy = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                self.CopyTo(copy);
            }

            var rights = new FileSecurity();
            rights.SetOwner(Administrators); // its other rights come from the folder
            new FileInfo(next).SetAccessControl(rights);
            File.Move(next, Installed, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ServiceProcess.TimeoutException)
        {
            if (isNew)
            {
                DeleteFiles();
            }

            return FilesFailed;
        }

        var problem = SetUpService(reader, isNew);
        if (problem != 0)
        {
            if (isNew)
            {
                Remove();
            }

            return ServiceFailed + problem;
        }

        return Done;
    }

    public static int Remove()
    {
        if (!IsAdministrator())
        {
            return NotAdministrator;
        }

        try
        {
            if (ServiceExists())
            {
                StopService();
                var problem = ServiceControl("delete", SensorFeed.ServiceName);
                if (problem != 0)
                {
                    return ServiceFailed + problem;
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException)
        {
            return ServiceFailed;
        }

        return DeleteFiles() ? Done : FilesFailed;
    }

    private static int SetUpService(SecurityIdentifier reader, bool isNew)
    {
        const string name = SensorFeed.ServiceName;
        var command = $"\"{Installed}\" service {reader.Value}";

        // System and administrators have their normal rights. The user may look at the service and start it, but not change or stop it.
        var rights = $"D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;LCRPLORC;;;{reader.Value})";
        int[] results =
        [
            // It is the only account that the sensor driver accepts and that needs no password. The rights are cut down below.
            ServiceControl(isNew ? "create" : "config", name, "binPath=", command, "start=", "demand", "obj=", "LocalSystem", "DisplayName=", "StreamyDeckyDuck sensor helper"),
            ServiceControl("description", name, "Reads temperatures and fan speeds for StreamyDeckyDuck. Runs only while they are shown."),
            // All it keeps are the two harmless ones that everybody has: it cannot load drivers, act as others or take over files.
            ServiceControl("privs", name, "SeChangeNotifyPrivilege/SeCreateGlobalPrivilege"),
            ServiceControl("sdset", name, rights),
        ];
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}", writable: true);
            // No debugging connection into the service, and no other folders to find libraries in.
            key?.SetValue("Environment", new[] { "DOTNET_EnableDiagnostics=0", $"PATH={Environment.SystemDirectory}" }, RegistryValueKind.MultiString);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 5; // access denied
        }

        return results.FirstOrDefault(result => result != 0);
    }

    private static void PrepareFolder()
    {
        var folder = new DirectoryInfo(Folder);
        if (folder.Exists && folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException("The folder is a link to another place.");
        }

        var rights = new DirectorySecurity();
        rights.SetOwner(Administrators); // an owner could give himself other rights
        rights.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        rights.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        rights.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        rights.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        if (folder.Exists)
        {
            folder.SetAccessControl(rights);
        }
        else
        {
            folder.Create(rights);
        }
    }

    /// <summary>Deletes only what this program put there.</summary>
    private static bool DeleteFiles()
    {
        try
        {
            if (Directory.Exists(Folder))
            {
                File.Delete(Installed);
                File.Delete(Installed + ".new");
                Directory.Delete(Folder);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static bool ServiceExists() =>
        ServiceController.GetServices().Any(service => service.ServiceName.Equals(SensorFeed.ServiceName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Also waits until the process has gone, because until then its file is in use.</summary>
    private static void StopService()
    {
        if (!ServiceExists())
        {
            return;
        }

        using var service = new ServiceController(SensorFeed.ServiceName);
        if (service.Status is not (ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending))
        {
            service.Stop();
        }

        service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(SensorFeed.FileName)).Where(p => p.Id != Environment.ProcessId && p.SessionId == 0))
        {
            process.WaitForExit(10_000);
        }
    }

    /// <summary>Runs Windows' own sc.exe and returns its error code.</summary>
    private static int ServiceControl(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe")) { CreateNoWindow = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode;
    }
}
