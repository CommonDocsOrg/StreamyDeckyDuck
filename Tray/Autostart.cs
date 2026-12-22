using Microsoft.Win32;

namespace StreamyDeckyDuck.Tray;

/// <summary>Starts the app when this user signs in, with the same registry entry that Windows Settings > Apps > Startup shows.</summary>
/// <param name="root">HKEY_CURRENT_USER, or another key in tests.</param>
/// <param name="name">The name of the entry. See <see cref="Installation.Name"/>.</param>
public sealed class Autostart(RegistryKey root, string program, string name = "StreamyDeckyDuck")
{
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
            var turnedOff = approved?.GetValue(name) is byte[] { Length: > 0 } state && state[0] % 2 == 1;
            return !turnedOff && string.Equals(run?.GetValue(name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The program that the entry starts, which can be another copy, or null.</summary>
    public string? Entry
    {
        get
        {
            using var run = root.OpenSubKey(RunKey);
            return (run?.GetValue(name) as string)?.Trim('"');
        }
    }

    public void Set(bool on)
    {
        using var run = root.CreateSubKey(RunKey);
        if (on)
        {
            run.SetValue(name, Command);
            using var approved = root.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(name, throwOnMissingValue: false);
        }
        else
        {
            run.DeleteValue(name, throwOnMissingValue: false);
        }
    }
}
