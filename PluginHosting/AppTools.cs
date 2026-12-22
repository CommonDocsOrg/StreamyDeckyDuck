using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.PluginHosting;

/// <summary>What the settings say about opening the tools of the app in front.</summary>
/// <param name="Open">Open them without a press. Plugins can have their own setting, which wins.</param>
/// <param name="Prefer">Plugin ids. If several plugins have tools for an app, the first of these is used.</param>
public sealed record AppToolsSetup(bool Open, IReadOnlyList<string> Prefer)
{
    public static readonly AppToolsSetup Default = new(false, []);
}

/// <summary>
/// Follows which app is in front, and either opens the page of the plugin that has tools for it or offers it on the Home key.
/// It also is the only way Home is reached by the user, so that no plugin can get in between.
/// </summary>
public sealed class AppTools(PluginManager plugins, Navigator navigator, IWindowsActions windows, TimeProvider time)
{
    /// <summary>An app must stay in front this long, so that switching through windows does not flip pages.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);

    private sealed record Match(InstalledPlugin Plugin, FrontWindow Front);

    private readonly HashSet<string> quiet = [];
    private Match? settled, candidate;
    private long candidateSince;
    private (InstalledPlugin Plugin, Navigator.Place Before)? opened;

    public AppToolsSetup Setup { get; set; } = AppToolsSetup.Default;

    /// <summary>Call many times a second.</summary>
    /// <param name="busy">A key is held, so nothing may move now.</param>
    internal void Tick(bool busy)
    {
        var now = Current();
        if (now?.Plugin != candidate?.Plugin)
        {
            candidateSince = time.GetTimestamp();
        }

        candidate = now;
        if (candidate?.Plugin == settled?.Plugin)
        {
            settled = candidate;
        }
        else if (!busy && time.GetElapsedTime(candidateSince) >= Settle)
        {
            settled = candidate;
            Restore();
            if (settled is { } match && OpensByItself(match.Plugin))
            {
                opened = (match.Plugin, navigator.Here);
                Open(match.Plugin);
            }
        }
    }

    /// <summary>The app whose tools the Home key opens now, or null if it is just the Home key.</summary>
    internal FrontWindow? Offered =>
        settled is { } match && IsUsable(match.Plugin) && !OpensByItself(match.Plugin) && !IsOn(match.Plugin) ? match.Front : null;

    /// <summary>False if there are none to open.</summary>
    internal bool OpenOffered()
    {
        if (Offered is null)
        {
            return false;
        }

        Open(settled!.Plugin);
        return true;
    }

    /// <summary>The user wants to go Home. Plugins cannot leave it again until one of their keys is pressed.</summary>
    public void GoHome()
    {
        navigator.Home();
        opened = null;
        quiet.UnionWith(plugins.Plugins.Select(plugin => plugin.Manifest.Id));
    }

    internal void PluginKeyPressed(string plugin) => quiet.Remove(plugin);

    internal bool MayNavigate(string plugin) => !quiet.Contains(plugin);

    private void Open(InstalledPlugin plugin)
    {
        quiet.Remove(plugin.Manifest.Id);
        navigator.GoTo(PageOf(plugin));
    }

    /// <summary>Goes back to where the deck was, unless the user has gone elsewhere since.</summary>
    private void Restore()
    {
        if (opened is { } was && IsOn(was.Plugin))
        {
            navigator.Return(was.Before);
        }

        opened = null;
    }

    private Match? Current()
    {
        var front = windows.ReadFront();
        if (front is null || front.IsPassing)
        {
            // Still in the app, unless its window was closed or minimised.
            return candidate is { } last && IsUsable(last.Plugin) && windows.IsOnScreen(last.Front.Window) ? last : null;
        }

        var fitting = plugins.Plugins.Where(plugin => IsUsable(plugin) && plugin.Manifest.Apps.Any(front.Is)).ToList();
        return fitting.Count == 0 ? null
            : new Match(fitting.MinBy(plugin => Setup.Prefer.IndexOf(plugin.Manifest.Id) is >= 0 and var place ? place : int.MaxValue)!, front);
    }

    private static bool IsUsable(InstalledPlugin plugin) => plugin.Session is not null && plugin.Error is null;
    private bool OpensByItself(InstalledPlugin plugin) => plugin.Setup.OpenWithApp ?? Setup.Open;
    private bool IsOn(InstalledPlugin plugin) => plugin.Manifest.Pages.Any(page => PluginManager.PageName(plugin.Manifest, page.Id) == navigator.Current);
    private static string PageOf(InstalledPlugin plugin) => PluginManager.PageName(plugin.Manifest, plugin.Manifest.AppPage!);
}

internal static class ListExtensions
{
    public static int IndexOf(this IReadOnlyList<string> list, string item)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == item)
            {
                return i;
            }
        }

        return -1;
    }
}
