using StreamyDeckyDuck.Plugins;

namespace TopApps;

/// <summary>
/// Asking Windows about apps, reading icons and saving can each take many seconds on a PC that is short of memory. So all of
/// that is done away from the plugin's own thread, one step at a time, and a delay only makes the keys change later.
/// </summary>
public sealed class TopAppsPlugin : DeckPlugin
{
    private readonly SwitchDetector detector = new();
    private long started;
    private IPluginHost host = null!;
    private string file = "";
    private Usage? usage;
    private HashSet<string> excluded = [];
    private bool mustChoose = true;
    private bool mustSave;
    private bool offered;
    private volatile bool mustClear;

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        started = host.Time.GetTimestamp();
        excluded = new HashSet<string>(host.GetList("excluded"), StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i <= Usage.SlotCount; i++)
        {
            host.SetKey($"app{i}", new Tile("...", g => g.DrawText("...", new RectangleF(4, 20, 64, 30), 24, FontStyle.Regular, host.Theme.GridText, wrap: false)));
        }

        host.SetAction("clear", () => mustClear = true);
        host.Every(TimeSpan.FromMilliseconds(500), () => Task.Run(Update));
    }

    private void Update()
    {
        if (usage is null)
        {
            file = Path.Combine(host.DataFolder, "usage.json");
            usage = Usage.Load(file);
            for (var i = 0; i < Usage.SlotCount; i++)
            {
                ShowSlot(usage, i);
            }
        }

        if (mustClear)
        {
            mustClear = false;
            usage = new Usage();
            File.Delete(file);
            (mustSave, offered, mustChoose) = (false, false, true);
        }

        if (detector.Observe(host.GetForegroundApp(), host.Time.GetElapsedTime(started)) is { } app && !excluded.Contains(app.Id))
        {
            offered &= usage.Apps.ContainsKey(app.Id);
            usage.Count(app, DateOnly.FromDateTime(host.Time.GetLocalNow().Date));
            mustSave = mustChoose = true;
        }

        Save(usage); // before anything slow, so that a use that was counted is not lost
        var installed = host.GetInstalledApps();
        if (installed.Count == 0)
        {
            return; // still being read
        }

        if (!offered)
        {
            offered = true;
            OfferChoices(usage, installed);
        }

        // A key must not change under the user's finger.
        if (mustChoose && !host.IsKeyDown)
        {
            mustChoose = false;
            Choose(usage, installed);
            Save(usage);
        }
    }

    private void Save(Usage usage)
    {
        // A run that has been stopped must not write over what the next one saves.
        if (!mustSave || host.Stopping.IsCancellationRequested)
        {
            return;
        }

        try
        {
            usage.Save(file);
            mustSave = false;
        }
        catch (IOException)
        {
            // In use, perhaps by a virus scanner: again in half a second.
        }
    }

    private void Choose(Usage usage, IReadOnlyList<AppInfo> installed)
    {
        var known = installed.Concat(host.GetRunningApps()).ToList();
        var pins = Enumerable.Range(1, Usage.SlotCount).Select(i => host.GetText($"pin{i}")).Select(id =>
            id.Length == 0 ? null : known.FirstOrDefault(app => app.Id == id) ?? new AppInfo(id, Path.GetFileNameWithoutExtension(id))).ToList();
        var others = host.GetPinnedApps().Concat(host.GetRunningApps()).ToList();
        var installedIds = installed.Select(app => app.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gone = usage.Apps.Keys.Concat(usage.Slots.OfType<AppInfo>().Concat(others).Select(app => app.Id))
            .Where(id => Path.IsPathFullyQualified(id) ? !File.Exists(id) : !installedIds.Contains(id));
        var chosen = usage.Choose(pins, excluded.Concat(gone).ToHashSet(StringComparer.OrdinalIgnoreCase), others);
        for (var i = 0; i < Usage.SlotCount; i++)
        {
            if (chosen[i] != usage.Slots[i])
            {
                usage.Slots[i] = chosen[i];
                mustSave = true;
                ShowSlot(usage, i);
            }
        }
    }

    private void ShowSlot(Usage usage, int i) => host.SetKey(
        $"app{i + 1}", usage.Slots[i] is { } app ? host.CreateShortcut(app.Id, app.Name) : new Tile("No app yet", _ => { }));

    private void OfferChoices(Usage usage, IReadOnlyList<AppInfo> installed)
    {
        var running = host.GetRunningApps();
        var used = usage.Apps.Select(pair => new AppInfo(pair.Key, pair.Value.Name));
        var toExclude = used.Concat(running).Concat(host.GetPinnedApps()).Concat(installed.Where(app => excluded.Contains(app.Id)));
        host.SetChoices("excluded", Sorted(toExclude));
        for (var i = 1; i <= Usage.SlotCount; i++)
        {
            host.SetChoices($"pin{i}", Sorted(installed.Concat(running)));
        }

        static List<Choice> Sorted(IEnumerable<AppInfo> apps) =>
            [.. apps.DistinctBy(app => app.Id).OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).Select(app => new Choice(app.Id, app.Name))];
    }
}
