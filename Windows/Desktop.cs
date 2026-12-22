using System.Runtime.InteropServices;
using System.Text;

namespace StreamyDeckyDuck.Windows;

/// <param name="IsShell">The desktop or the taskbar, which are also windows of explorer.exe.</param>
internal sealed record WindowOwner(int ProcessId, string? WindowAppId, string? ProcessAppId, string? Program, bool IsShell);

public sealed class Desktop : IDesktop
{
    private const string ExplorerWindowClass = "CabinetWClass";

    public nint Foreground => Front;

    internal static nint Front
    {
        get
        {
            const uint rootOwner = 3;
            var window = GetForegroundWindow();
            return window == 0 ? 0 : GetAncestor(window, rootOwner);
        }
    }

    public IReadOnlyList<nint> WindowsOf(string target)
    {
        var item = ShellItem.Read(target.Replace('/', '\\'));
        if (item.Path is not null && Directory.Exists(item.Path))
        {
            var showing = ExplorerWindowsShowing(item.Path);
            return [.. TaskbarWindows().Where(showing.Contains)];
        }

        return [.. TaskbarWindows().Where(window => BelongsTo(window, item))];
    }

    public bool BringToFront(nint window)
    {
        if (IsIconic(window))
        {
            const int restore = 9;
            ShowWindowAsync(window, restore);
        }

        // Windows only lets the program that had the last input take the foreground. An empty mouse
        // movement counts as input and has no other effect.
        var nothing = new EmptyMouseInput();
        _ = SendInput(1, ref nothing, Marshal.SizeOf<EmptyMouseInput>());
        SetForegroundWindow(GetLastActivePopup(window));
        if (WaitUntilInFront(window))
        {
            return true;
        }

        SwitchToThisWindow(window, true);
        return WaitUntilInFront(window);
    }

    private bool WaitUntilInFront(nint window)
    {
        for (var i = 0; i < 25; i++)
        {
            if (Foreground == window && !IsIconic(window))
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return false;
    }

    /// <summary>Windows that have a taskbar button, front to back.</summary>
    internal static List<nint> TaskbarWindows()
    {
        var windows = new List<nint>();
        EnumWindows((window, _) =>
        {
            const int extendedStyle = -20, cloaked = 14;
            const long toolWindow = 0x80, appWindow = 0x40000, neverActive = 0x08000000;
            const uint owner = 4;
            var style = GetWindowLongPtr(window, extendedStyle);
            var hasButton = IsWindowVisible(window)
                && ((style & appWindow) != 0 || ((style & (toolWindow | neverActive)) == 0 && GetWindow(window, owner) == 0))
                && !(DwmGetWindowAttribute(window, cloaked, out var hidden, sizeof(int)) == 0 && hidden != 0);
            if (hasButton)
            {
                windows.Add(window);
            }

            return true;
        }, 0);
        return windows;
    }

    private static bool BelongsTo(nint window, ShellItem app)
    {
        var owner = Identify(window);
        if (owner.WindowAppId is not null && app.AppId is not null)
        {
            return SameText(owner.WindowAppId, app.AppId);
        }

        return (app.AppId is not null && SameText(owner.ProcessAppId, app.AppId))
            || (app.Path is not null && owner.Program is not null && !owner.IsShell && IsProgram(owner.Program, app.Path));
    }

    /// <summary>What Windows says about the app a window belongs to. Unknown parts are null.</summary>
    internal static WindowOwner Identify(nint window)
    {
        GetWindowThreadProcessId(window, out var processId);
        string? processAppId = null, program = null;
        const int limitedInformation = 0x1000;
        var process = OpenProcess(limitedInformation, false, processId);
        if (process != 0)
        {
            try
            {
                var text = new StringBuilder(1024);
                var length = text.Capacity;
                processAppId = GetApplicationUserModelId(process, ref length, text) == 0 ? text.ToString() : null;
                length = text.Capacity;
                program = QueryFullProcessImageName(process, 0, text, ref length) ? text.ToString() : null;
            }
            finally
            {
                CloseHandle(process);
            }
        }

        var isShell = SameText(Path.GetFileName(program), "explorer.exe") && ClassOf(window) != ExplorerWindowClass;
        return new WindowOwner((int)processId, ShellItem.AppIdOfWindow(window), processAppId, program, isShell);
    }

    private static volatile Tuple<FrontWindow, long>? lastFront;

    /// <summary>The window in front. Who it belongs to is looked up when it changes, and once a second, as new windows get their app ID late.</summary>
    internal static FrontWindow? ReadFront()
    {
        var window = Front;
        if (window == 0)
        {
            return null;
        }

        if (lastFront is { } last && last.Item1.Window == window && Environment.TickCount64 - last.Item2 < 1000)
        {
            return last.Item1;
        }

        var owner = Identify(window);
        var passing = owner.IsShell || owner.ProcessId == Environment.ProcessId
            || owner.Program?.Contains(@"\Windows\SystemApps\", StringComparison.OrdinalIgnoreCase) == true;
        var front = new FrontWindow(window, owner.Program, [.. new[] { owner.WindowAppId, owner.ProcessAppId }.OfType<string>().Distinct()], passing);
        lastFront = Tuple.Create(front, Environment.TickCount64);
        return front;
    }

    internal static bool IsOnScreen(nint window) => IsWindowVisible(window) && !IsIconic(window);

    /// <summary>True if Windows would silently drop keys sent to the window, because its program has more rights than this one.</summary>
    internal static bool HasMoreRights(nint window)
    {
        if (Environment.IsPrivilegedProcess)
        {
            return false;
        }

        GetWindowThreadProcessId(window, out var processId);
        const int limitedInformation = 0x1000, query = 8, elevation = 20, accessDenied = 5;
        var process = OpenProcess(limitedInformation, false, processId);
        if (process == 0)
        {
            return Marshal.GetLastPInvokeError() == accessDenied;
        }

        try
        {
            if (!OpenProcessToken(process, query, out var token))
            {
                return Marshal.GetLastPInvokeError() == accessDenied;
            }

            var known = GetTokenInformation(token, elevation, out var elevated, sizeof(int), out _);
            CloseHandle(token);
            return known && elevated != 0;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Also accepts updater layouts, where App\App.exe starts App\app-1.2.3\Something.exe.</summary>
    internal static bool IsProgram(string running, string expected)
    {
        if (SameText(running, expected))
        {
            return true;
        }

        var folder = Path.GetDirectoryName(running);
        return Path.GetFileName(folder)?.StartsWith("app-", StringComparison.OrdinalIgnoreCase) == true
            && SameText(Path.GetDirectoryName(folder), Path.GetDirectoryName(expected));
    }

    private static HashSet<nint> ExplorerWindowsShowing(string folder)
    {
        var found = new HashSet<nint>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        foreach (var tab in shell.Windows())
        {
            try
            {
                // Each tab is listed with the same window. Only the visible one matches the window's title.
                nint window = (nint)(long)tab.HWND;
                string path = tab.Document.Folder.Self.Path;
                if (SameText(Path.TrimEndingDirectorySeparator(path), Path.TrimEndingDirectorySeparator(folder))
                    && IsTitleOf(TitleOf(window), (string)tab.LocationName, path))
                {
                    found.Add(window);
                }
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
            {
                // A tab that is closing, or that shows something other than a folder.
            }
        }

        return found;
    }

    /// <summary>Titles look like "repos - File Explorer" or "repos and 1 more tab", with the full path if Explorer is set to show it.</summary>
    internal static bool IsTitleOf(string title, string name, string path) => new[] { name, path }.Any(start =>
        title.StartsWith(start, StringComparison.CurrentCultureIgnoreCase)
        && (title.Length == start.Length || title[start.Length] == ' '));

    private static bool SameText(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string ClassOf(nint window)
    {
        var text = new StringBuilder(256);
        _ = GetClassName(window, text, text.Capacity);
        return text.ToString();
    }

    private static string TitleOf(nint window)
    {
        var text = new StringBuilder(512);
        _ = GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    // An INPUT structure whose type is 0 (mouse) and whose other fields are all zero.
    [StructLayout(LayoutKind.Sequential, Size = 40)]
    private struct EmptyMouseInput;

    private delegate bool WindowCallback(nint window, nint parameter);

    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint kind);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint kind);
    [DllImport("user32.dll")] private static extern nint GetLastActivePopup(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern void SwitchToThisWindow(nint window, bool altTab);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, ref EmptyMouseInput input, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int length);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int needed);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(int access, bool inherit, uint processId);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(nint process, ref int length, StringBuilder id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder path, ref int length);
}
