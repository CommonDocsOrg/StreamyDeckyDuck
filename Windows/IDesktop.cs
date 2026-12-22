namespace StreamyDeckyDuck.Windows;

/// <summary>The open windows, so tests can replace them.</summary>
public interface IDesktop
{
    /// <summary>The window in front. A dialog counts as the window it belongs to.</summary>
    nint Foreground { get; }

    /// <summary>The target's taskbar windows on this desktop, most recently used first.</summary>
    /// <param name="target">A result of <see cref="IWindowsActions.Find"/>.</param>
    IReadOnlyList<nint> WindowsOf(string target);

    /// <summary>Restores the window if it is minimised and brings it to the front. False if Windows refuses.</summary>
    bool BringToFront(nint window);
}

/// <summary>Decides between bringing up a window and opening the target.</summary>
public sealed class AppSwitcher(IDesktop desktop, Action<string> log)
{
    private readonly Lock gate = new();
    private readonly WindowCycler cycler = new();

    /// <summary>Brings up one of the target's windows. False if it has none, so it must be opened.</summary>
    public bool TrySwitchTo(string target)
    {
        lock (gate)
        {
            var windows = desktop.WindowsOf(target);
            if (windows.Count == 0)
            {
                return false;
            }

            var foreground = desktop.Foreground;
            var window = cycler.Next(target, windows, foreground);
            if (window != foreground && !desktop.BringToFront(window))
            {
                log($"Windows did not let {target} come to the front");
            }

            return true;
        }
    }

    public void WatchForeground()
    {
        // While a switch is under way the foreground is not the user's doing.
        if (gate.TryEnter())
        {
            try
            {
                cycler.Watch(desktop.Foreground);
            }
            finally
            {
                gate.Exit();
            }
        }
    }
}
