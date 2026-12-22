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

        if (!Send([KeyInput(virtualKey, true, false, 0), KeyInput(virtualKey, true, true, 0)]))
        {
            log($"Windows did not accept the {action} key: {new Win32Exception().Message}");
        }
    }

    public FrontWindow? ReadFront() => Desktop.ReadFront();
    public bool IsOnScreen(nint window) => Desktop.IsOnScreen(window);

    public SendKeysResult SendShortcut(KeyShortcut shortcut, nint window)
    {
        if (Desktop.HasMoreRights(window))
        {
            return SendKeysResult.AppIsAdministrator;
        }

        ushort[] modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C]; // Shift, Ctrl, Alt and both Windows keys
        if (modifiers.Any(key => GetAsyncKeyState(key) < 0))
        {
            return SendKeysResult.KeysHeld;
        }

        if (IsTaken(shortcut))
        {
            return SendKeysResult.Taken;
        }

        Input[] inputs =
        [
            .. shortcut.Modifiers.Select(key => KeyInput(key, false, false)),
            KeyInput(shortcut.Key, shortcut.IsExtended, false),
            KeyInput(shortcut.Key, shortcut.IsExtended, true),
            .. shortcut.Modifiers.Reverse().Select(key => KeyInput(key, false, true)),
        ];
        // Looked at last, so that as little time as possible passes before the keys are sent.
        return Desktop.Front != window ? SendKeysResult.AppNotInFront : Send(inputs) ? SendKeysResult.Sent : SendKeysResult.Refused;
    }

    /// <summary>True if a program has the shortcut for all of Windows. Only one can, so having it for a moment tells.</summary>
    private static bool IsTaken(KeyShortcut shortcut)
    {
        const int id = 1;
        const uint alt = 1, control = 2, shift = 4;
        var held = shortcut.Modifiers.Aggregate(0u, (all, key) => all | key switch { 0x12 => alt, 0x11 => control, _ => shift });
        if (held == 0)
        {
            return false;
        }

        if (!RegisterHotKey(0, id, held, shortcut.Key))
        {
            return true;
        }

        UnregisterHotKey(0, id);
        return false;
    }

    /// <param name="scanCode">Some programs look at it. If null, that of the user's keyboard.</param>
    private static Input KeyInput(ushort virtualKey, bool extended, bool up, ushort? scanCode = null)
    {
        const uint keyboard = 1, extendedKey = 1, keyUp = 2;
        return new Input
        {
            Type = keyboard,
            Data = { Keyboard = { VirtualKey = virtualKey, ScanCode = scanCode ?? (ushort)MapVirtualKey(virtualKey, 0), Flags = (extended ? extendedKey : 0) | (up ? keyUp : 0) } },
        };
    }

    private static bool Send(Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;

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

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint kind);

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
