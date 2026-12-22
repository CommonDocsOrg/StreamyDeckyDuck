namespace StreamyDeckyDuck.Windows;

/// <summary>
/// Chooses which window of an app a press brings up: the most recent one, and on further presses each older one in turn.
/// </summary>
public sealed class WindowCycler
{
    private string? app;
    private List<nint> order = [];
    private nint shown;

    /// <param name="windows">The app's windows, most recently used first. Not empty.</param>
    /// <param name="foreground">The window in front now, of any app.</param>
    public nint Next(string forApp, IReadOnlyList<nint> windows, nint foreground)
    {
        var continuing = app == forApp && foreground == shown && order.Count == windows.Count && !order.Except(windows).Any();
        if (!continuing)
        {
            // Bringing a window up makes it the most recent, so the order is fixed when a run of presses starts.
            // Otherwise presses would only flip between two windows.
            app = forApp;
            order = [.. windows];
            if (order.Remove(foreground))
            {
                order.Insert(0, foreground);
                shown = foreground;
            }
            else
            {
                shown = order[0];
                return shown;
            }
        }

        shown = order[(order.IndexOf(shown) + 1) % order.Count];
        return shown;
    }

    /// <summary>Call with the window in front. Going to another window by hand ends the run of presses.</summary>
    public void Watch(nint foreground)
    {
        // There is briefly no window in front while Windows switches.
        if (foreground != 0 && foreground != shown)
        {
            app = null;
        }
    }
}
