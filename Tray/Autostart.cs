using Microsoft.Win32;

namespace StreamyDeckyDuck.Tray;

/// <summary>Starts the app when this user signs in, with the same registry entry that Windows Settings > Apps > Startup shows.</summary>
/// <param name="root">HKEY_CURRENT_USER, or another key in tests.</param>
public sealed class Autostart(RegistryKey root, string program)
{
    private const string Name = "StreamyDeckyDuck";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private string Command => $"\"{program}\"";

    /// <summary>False for a copy in a build folder, which the next build replaces.</summary>
    public bool CanTurnOn => !program.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase);

    public bool IsOn
    {
        get
        {
            using var run = root.OpenSubKey(RunKey);
            using var approved = root.OpenSubKey(ApprovedKey);
            // Windows Settings turns an entry off by making this first byte odd.
            var turnedOff = approved?.GetValue(Name) is byte[] { Length: > 0 } state && state[0] % 2 == 1;
            return !turnedOff && string.Equals(run?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void Set(bool on)
    {
        using var run = root.CreateSubKey(RunKey);
        if (on)
        {
            run.SetValue(Name, Command);
            using var approved = root.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(Name, throwOnMissingValue: false);
        }
        else
        {
            run.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}
