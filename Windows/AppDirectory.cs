using System.Diagnostics;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.Windows;

/// <summary>An app in the Start menu, with the ID its windows have and the program it starts.</summary>
internal sealed record IndexedApp(AppInfo App, string? AppId, string? Program);

/// <summary>Finds the app that a window belongs to, in the form that opening and switching understand.</summary>
internal sealed class AppIndex
{
    private readonly Dictionary<string, AppInfo> byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Program, AppInfo App)> byProgram;

    public AppIndex(IReadOnlyList<IndexedApp> apps)
    {
        Apps = [.. apps.Select(app => app.App)];
        foreach (var app in apps.Where(app => app.AppId is not null))
        {
            byId.TryAdd(app.AppId!, app.App);
        }

        // Programs with several entries, such as command prompts, cannot be told apart by their program.
        byProgram = [.. apps
            .Where(app => app.Program?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true)
            .GroupBy(app => app.Program!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .Select(group => (group.Key, group.First().App))];
    }

    public IReadOnlyList<AppInfo> Apps { get; }

    /// <summary>Null for things that are not apps with a taskbar button of their own.</summary>
    public AppInfo? Find(WindowOwner owner)
    {
        if (owner.IsShell || owner.ProcessId == Environment.ProcessId
            || owner.Program?.Contains(@"\Windows\SystemApps\", StringComparison.OrdinalIgnoreCase) == true)
        {
            return null;
        }

        if (owner.WindowAppId is not null && byId.TryGetValue(owner.WindowAppId, out var app))
        {
            return app;
        }

        if (owner.WindowAppId is null && owner.ProcessAppId is not null)
        {
            return byId.GetValueOrDefault(owner.ProcessAppId);
        }

        if (owner.Program is null)
        {
            return null;
        }

        var listed = byProgram.FirstOrDefault(entry => Desktop.IsProgram(owner.Program, entry.Program)).App;
        // A window with an ID that is not in the Start menu would not be found through its Start menu entry.
        return owner.WindowAppId is null && listed is not null ? listed : new AppInfo(owner.Program, listed?.Name ?? NameOf(owner.Program));
    }

    private static string NameOf(string program)
    {
        try
        {
            var name = FileVersionInfo.GetVersionInfo(program).FileDescription;
            return string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(program) : name.Trim();
        }
        catch (IOException)
        {
            return Path.GetFileNameWithoutExtension(program);
        }
    }
}

/// <summary>Knows the installed apps and which of them are in use. Only reads, and keeps no record.</summary>
internal sealed class AppDirectory(Action<string> log)
{
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromMinutes(30); // for newly installed apps

    private readonly Lock gate = new();
    private Task<AppIndex>? reading;
    private AppIndex? index;
    private long readAt;
    private (nint Window, AppIndex Index, AppInfo? App) last;

    public AppInfo? Foreground()
    {
        var window = Desktop.Front;
        if (window == 0 || Current() is not { } current)
        {
            return null;
        }

        if (last.Window != window || last.Index != current)
        {
            last = (window, current, Desktop.TaskbarWindows().Contains(window) ? current.Find(Desktop.Identify(window)) : null);
        }

        return last.App;
    }

    public IReadOnlyList<AppInfo> Running() => Current() is { } current
        ? [.. Desktop.TaskbarWindows().Select(window => current.Find(Desktop.Identify(window))).OfType<AppInfo>().DistinctBy(app => app.Id)]
        : [];

    public IReadOnlyList<AppInfo> Installed() => Current()?.Apps ?? [];

    public IReadOnlyList<AppInfo> Pinned()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        if (Current() is not { } current || !Directory.Exists(folder))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(folder, "*.lnk").Order().Select(link =>
        {
            var item = ShellItem.Read(link);
            return current.Find(new WindowOwner(0, item.AppId, null, item.Path, false));
        }).OfType<AppInfo>().DistinctBy(app => app.Id)];
    }

    /// <summary>Reading everything takes a second or two, so it is done on the side. Null until the first time is done.</summary>
    private AppIndex? Current()
    {
        lock (gate)
        {
            if (reading is { IsCompleted: true })
            {
                if (reading.IsCompletedSuccessfully)
                {
                    index = reading.Result;
                }
                else
                {
                    log($"Could not read the installed apps: {reading.Exception!.InnerException!.Message}");
                }

                reading = null;
            }

            if (reading is null && (readAt == 0 || Stopwatch.GetElapsedTime(readAt) > RefreshAfter))
            {
                readAt = Stopwatch.GetTimestamp();
                reading = Task.Run(() => new AppIndex([.. InstalledApps.Read().Select(Details)]));
            }

            return index;
        }
    }

    private static IndexedApp Details(AppInfo app)
    {
        try
        {
            var item = ShellItem.Read(app.Id);
            return new IndexedApp(app, item.AppId, item.Path);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or ArgumentException)
        {
            return new IndexedApp(app, null, null);
        }
    }
}
