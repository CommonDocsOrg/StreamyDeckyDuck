namespace StreamyDeckyDuck.Windows;

/// <summary>The window in front and the program it belongs to. Its title is deliberately not here.</summary>
/// <param name="Program">Full path of the .exe, if known.</param>
/// <param name="AppIds">The app IDs that Windows gives for the window and its process.</param>
/// <param name="IsPassing">This app itself, the desktop, the taskbar or the Start menu: the user has not really gone to another app.</param>
public sealed record FrontWindow(nint Window, string? Program, IReadOnlyList<string> AppIds, bool IsPassing)
{
    /// <param name="app">A program name such as "notepad.exe", an app ID, or a package family name, which is the part before the "!".</param>
    public bool Is(string app) =>
        IsProgramName(app) ? string.Equals(Path.GetFileName(Program), app, StringComparison.OrdinalIgnoreCase)
        : AppIds.Any(id => id.Equals(app, StringComparison.OrdinalIgnoreCase)
            || (!app.Contains('!') && id.StartsWith(app + "!", StringComparison.OrdinalIgnoreCase)));

    public static bool IsProgramName(string app) => app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>What to take the app's icon from.</summary>
    public string? IconTarget => AppIds.FirstOrDefault(id => id.Contains('!')) is { } id ? InstalledApps.Folder + id : Program;
}
