using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.Windows;

/// <param name="Volume">0 to 1</param>
public readonly record struct AudioState(float Volume, bool Muted);

/// <summary>Everything keys do to the PC, so tests can replace it.</summary>
public interface IWindowsActions
{
    void SendMediaKey(MediaAction action);

    /// <summary>The volume and mute of the default speakers, or null if there are none.</summary>
    AudioState? ReadAudio();

    void SetAudio(AudioState state);

    /// <summary>
    /// Brings up the target's window, or the next one if it is already in front, or opens it if it has none.
    /// Returns at once. Failures are logged, not thrown.
    /// </summary>
    /// <param name="newWindow">Always open, without looking for a window.</param>
    void Open(string target, string arguments, bool newWindow);

    /// <summary>Call a few times a second, so that switching windows by hand is noticed.</summary>
    void WatchForeground();

    /// <summary>
    /// The full path of a file, folder or program name, a link unchanged, or null if nothing is there.
    /// </summary>
    string? Find(string target);

    /// <summary>The icon Windows shows for the target, or null if it cannot be read.</summary>
    Bitmap? ReadIcon(string target, int size);

    /// <summary>The window in front, or null if there is none or it cannot be told. Can be called many times a second.</summary>
    FrontWindow? ReadFront();

    /// <summary>False once the window is closed or minimised.</summary>
    bool IsOnScreen(nint window);

    /// <summary>Presses the shortcut, but only if that window is still in front.</summary>
    SendKeysResult SendShortcut(KeyShortcut shortcut, nint window);

    /// <inheritdoc cref="IPluginHost.GetForegroundApp"/>
    AppInfo? ForegroundApp();

    /// <inheritdoc cref="IPluginHost.GetRunningApps"/>
    IReadOnlyList<AppInfo> RunningApps();

    /// <inheritdoc cref="IPluginHost.GetPinnedApps"/>
    IReadOnlyList<AppInfo> PinnedApps();

    /// <inheritdoc cref="IPluginHost.GetInstalledApps"/>
    IReadOnlyList<AppInfo> InstalledApps();
}
