using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.Windows;

public sealed partial class WindowsActions(Action<string> log) : IWindowsActions
{
    private readonly AppSwitcher switcher = new(new Desktop(), log);
    private readonly AppDirectory apps = new(log);

    public AudioState? ReadAudio()
    {
        try
        {
            return Audio.Read();
        }
        catch (COMException)
        {
            return null; // for example while the speakers are being changed
        }
    }

    public void SetAudio(AudioState state) => Audio.Set(state);

    public void WatchForeground() => switcher.WatchForeground();

    public AppInfo? ForegroundApp() => apps.Foreground();
    public IReadOnlyList<AppInfo> RunningApps() => apps.Running();
    public IReadOnlyList<AppInfo> PinnedApps() => apps.Pinned();
    public IReadOnlyList<AppInfo> InstalledApps() => apps.Installed();

    public void SendMediaKey(MediaAction action)
    {
        ushort virtualKey = action switch
        {
            MediaAction.Mute => 0xAD, // MuteOn has no key of its own
            MediaAction.VolumeDown => 0xAE,
            MediaAction.VolumeUp => 0xAF,
            MediaAction.Next => 0xB0,
            MediaAction.Previous => 0xB1,
            MediaAction.PlayPause => 0xB3,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        const uint keyboard = 1, extendedKey = 1, keyUp = 2;
        Input[] inputs =
        [
            new() { Type = keyboard, Data = { Keyboard = { VirtualKey = virtualKey, Flags = extendedKey } } },
            new() { Type = keyboard, Data = { Keyboard = { VirtualKey = virtualKey, Flags = extendedKey | keyUp } } },
        ];
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
        {
            log($"Windows did not accept the {action} key: {new Win32Exception().Message}");
        }
    }

    public void Open(string target, string arguments, bool newWindow)
    {
        // Opening can be slow and wants an STA thread, so it must not run on the deck's thread.
        var thread = new Thread(() =>
        {
            try
            {
                var found = Find(target) ?? throw new FileNotFoundException($"\"{target}\" was not found");
                if (!newWindow && CanHaveWindows(found) && switcher.TrySwitchTo(found))
                {
                    return;
                }

                var start = new ProcessStartInfo(found, arguments) { UseShellExecute = true };
                if (File.Exists(found))
                {
                    start.WorkingDirectory = Path.GetDirectoryName(found);
                }

                Process.Start(start)?.Dispose();
            }
            catch (Exception ex)
            {
                log($"Could not open {target}: {ex.Message}");
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public string? Find(string target)
    {
        target = Environment.ExpandEnvironmentVariables(target);
        if (LinkPattern().IsMatch(target))
        {
            return target;
        }

        if (Path.IsPathFullyQualified(target))
        {
            return Path.Exists(target) ? target : null;
        }

        if (target.AsSpan().ContainsAny('\\', '/'))
        {
            return null; // relative paths would depend on where the app was started
        }

        string[] names = Path.HasExtension(target) ? [target] : [target, target + ".exe"];
        foreach (var name in names)
        {
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                using var key = hive.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\App Paths\{name}");
                if (key?.GetValue(null) is string registered && File.Exists(registered.Trim('"')))
                {
                    return registered.Trim('"');
                }
            }

            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var path = Path.Combine(folder.Trim('"'), name);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }

        return null;
    }

    public Bitmap? ReadIcon(string target, int size)
    {
        var found = Find(target);
        if (found is null || IsWebOrSettingsLink(found))
        {
            return null;
        }

        try
        {
            return ShellIcon.Read(found.Replace('/', '\\'), size);
        }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException or InvalidCastException or UnauthorizedAccessException)
        {
            log($"Could not read the icon of {target}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Programs, shortcuts, folders and installed apps. A document's window cannot be recognised.</summary>
    private static bool CanHaveWindows(string found) =>
        !IsWebOrSettingsLink(found)
        && (!File.Exists(found) || Path.GetExtension(found).ToLowerInvariant() is ".exe" or ".lnk");

    private static bool IsWebOrSettingsLink(string found) =>
        LinkPattern().IsMatch(found) && !found.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);

    // Two or more letters before the colon, so that C:\ is not a link.
    [GeneratedRegex("^[a-z][a-z0-9+.-]+:", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public MouseInput Mouse; // the largest member; sets the size Windows expects
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public nint ExtraInfo;
    }
}
