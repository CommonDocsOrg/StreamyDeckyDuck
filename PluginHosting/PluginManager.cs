using System.Text.Json;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.PluginHosting;

/// <summary>What the settings file says about one plugin.</summary>
public sealed record PluginSetup(bool Enabled, IReadOnlyDictionary<string, JsonElement> Values)
{
    public static readonly PluginSetup Default = new(true, new Dictionary<string, JsonElement>());

    /// <summary>Open its tools when the user goes to its app. Null to do what the general setting says.</summary>
    public bool? OpenWithApp { get; init; }

    /// <summary>Its pages may replace the bottom row and Back, if its manifest says so.</summary>
    public bool MayTakeOver { get; init; } = true;

    /// <summary>Its pages may hide the Home key, if its manifest says so.</summary>
    public bool MayHideHome { get; init; } = true;

    internal bool SameAs(PluginSetup other) =>
        Enabled == other.Enabled && MayTakeOver == other.MayTakeOver && MayHideHome == other.MayHideHome && Values.Count == other.Values.Count
        && Values.All(pair => other.Values.TryGetValue(pair.Key, out var value) && JsonElement.DeepEquals(pair.Value, value));
}

/// <summary>An installed plugin, running or not.</summary>
public sealed class InstalledPlugin(PluginManifest manifest, Func<DeckPlugin> create, PluginServices services)
{
    /// <summary>How long to wait before each new try after a stall. After the last, only the user can start the plugin again.</summary>
    internal static readonly IReadOnlyList<TimeSpan> RetryAfter = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    /// <summary>After running this long, a new stall counts as the first again.</summary>
    internal static readonly TimeSpan IsWellAfter = TimeSpan.FromMinutes(10);

    /// <summary>A call that never returns keeps its thread, and nothing can end that. So this many are the limit.</summary>
    internal const int MostStuck = 3;

    private readonly List<PluginSession> ending = [];
    private Theme theme = new();
    private int retries;
    private long since; // when the session started, or when it had ended after a stall
    private bool isWaiting;

    internal PluginSetup Setup { get; private set; } = PluginSetup.Default;

    public PluginManifest Manifest => Session?.CurrentManifest() ?? manifest;

    /// <summary>Null while the plugin is turned off.</summary>
    internal PluginSession? Session { get; private set; }

    /// <summary>Why the plugin stopped, or null.</summary>
    public string? Error => Session?.Error;

    /// <summary>It has stopped, but will be started again without the user.</summary>
    internal bool WillRetry => Session is { Error: not null, MayRecover: true } && retries < RetryAfter.Count;

    public IReadOnlyList<Choice> Choices(string setting) => Session?.Choices(setting) ?? [];

    /// <summary>The text of a "note" setting now.</summary>
    public string Note(string setting) => Session?.Note(setting) ?? "";

    /// <summary>What one of its keys shows now, or null.</summary>
    public KeyImage? KeyImage(string key) => Session?.Key(key)?.Image;

    /// <summary>Does what the button of an "action" setting is for. False if the plugin is off or stopped.</summary>
    public bool RunAction(string setting) => Session?.RunAction(setting) == true;

    internal void Apply(PluginSetup newSetup, Theme newTheme)
    {
        if (newSetup.Enabled == (Session is not null) && newSetup.SameAs(Setup) && newTheme == theme)
        {
            Setup = newSetup; // the rest needs no restart
            return;
        }

        (Setup, theme) = (newSetup, newTheme);
        Restart();
    }

    /// <summary>The user wants to try it again.</summary>
    internal void Retry()
    {
        ending.RemoveAll(session => session.HasEnded);
        if (ending.Count + (Session is { HasEnded: false } ? 1 : 0) >= MostStuck)
        {
            services.Log($"Plugin {manifest.Name} is not started again, because {MostStuck} earlier runs of it are still stuck. Restart the app");
            return;
        }

        Restart();
    }

    internal void Tick(IReadOnlySet<string> visible)
    {
        if (Session is not { } session)
        {
            return;
        }

        session.Tick(visible);
        if (session.Error is null)
        {
            if (retries > 0 && services.Time.GetElapsedTime(since) >= IsWellAfter)
            {
                retries = 0;
            }

            return;
        }

        // Only when the old run is really over: so no try can add a stuck thread, or save something older over something newer.
        if (!WillRetry || !session.HasEnded)
        {
            return;
        }

        if (!isWaiting)
        {
            isWaiting = true;
            since = services.Time.GetTimestamp();
        }
        else if (services.Time.GetElapsedTime(since) >= RetryAfter[retries])
        {
            var retry = retries + 1;
            services.Log($"Plugin {manifest.Name} is started again (try {retry} of {RetryAfter.Count})");
            Restart();
            retries = retry;
        }
    }

    internal void Restart()
    {
        if (Session is { } old)
        {
            old.End();
            ending.Add(old);
            ending.RemoveAll(session => session.HasEnded);
        }

        (retries, isWaiting, since) = (0, false, services.Time.GetTimestamp());
        Session = Setup.Enabled ? new PluginSession(manifest, create, Setup, theme, services) : null;
    }

    internal void End() => Session?.End();
}

/// <summary>Finds the plugins beside the app and keeps them running.</summary>
public sealed class PluginManager
{
    public const string PagePrefix = "plugin:";

    private readonly Dictionary<string, InstalledPlugin> plugins = [];

    public IReadOnlyCollection<InstalledPlugin> Plugins => plugins.Values;

    public InstalledPlugin? Find(string id) => plugins.GetValueOrDefault(id);

    public void Add(InstalledPlugin plugin) => plugins.Add(plugin.Manifest.Id, plugin);

    /// <summary>The name pages of plugins have in the settings and the navigator. The first page is just "plugin:id".</summary>
    public static string PageName(PluginManifest manifest, string page) =>
        PagePrefix + manifest.Id + (manifest.Pages[0].Id == page ? "" : "/" + page);

    /// <summary>Reads the manifests of all plugins in a folder, each in a folder of its own. Bad ones are logged and skipped.</summary>
    public void Discover(string folder, PluginServices services)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var own in Directory.EnumerateDirectories(folder).Order())
        {
            try
            {
                var file = Path.Combine(own, PluginManifest.FileName);
                if (!File.Exists(file))
                {
                    continue;
                }

                var manifest = PluginManifest.Parse(File.ReadAllText(file));
                var dll = Path.Combine(own, manifest.Entry);
                if (plugins.ContainsKey(manifest.Id))
                {
                    throw new FormatException($"there is already a plugin with the id \"{manifest.Id}\"");
                }

                PluginLoader? loader = null;
                Add(new InstalledPlugin(manifest, () => (loader ??= new PluginLoader(dll)).Create(), services));
                services.Log($"Plugin found: {manifest.Name} {manifest.Version}");
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                services.Log($"Plugin in {own} skipped: {ex.Message}");
            }
        }
    }

    public void Apply(IReadOnlyDictionary<string, PluginSetup> setups, Theme theme)
    {
        foreach (var plugin in plugins.Values)
        {
            plugin.Apply(setups.GetValueOrDefault(plugin.Manifest.Id) ?? PluginSetup.Default, theme);
        }
    }

    public void RestartAll()
    {
        foreach (var plugin in plugins.Values)
        {
            plugin.Restart();
        }
    }

    /// <param name="visible">The plugin id and the key or page id of everything on the deck.</param>
    internal void Tick(IReadOnlyCollection<(string Plugin, string View)> visible)
    {
        foreach (var plugin in plugins.Values)
        {
            plugin.Tick(visible.Where(v => v.Plugin == plugin.Manifest.Id).Select(v => v.View).ToHashSet());
        }
    }

    public void End()
    {
        foreach (var plugin in plugins.Values)
        {
            plugin.End();
        }
    }
}
