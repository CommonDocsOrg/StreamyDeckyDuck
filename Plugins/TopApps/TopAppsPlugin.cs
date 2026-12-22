using StreamyDeckyDuck.Plugins;

namespace TopApps;

public sealed class TopAppsPlugin : DeckPlugin
{
    private readonly SwitchDetector detector = new();
    private long started;
    private IPluginHost host = null!;
    private string file = "";
    private Usage usage = new();
    private HashSet<string> excluded = [];
    private bool mustChoose = true;
    private bool offered;

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        started = host.Time.GetTimestamp();
        file = Path.Combine(host.DataFolder, "usage.json");
        usage = Usage.Load(file);
        excluded = new HashSet<string>(host.GetList("excluded"), StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Usage.SlotCount; i++)
        {
            ShowSlot(i);
        }

        host.SetAction("clear", Clear);
        host.Every(TimeSpan.FromMilliseconds(500), Update);
    }

    private Task Update()
    {
        if (detector.Observe(host.GetForegroundApp(), host.Time.GetElapsedTime(started)) is { } app && !excluded.Contains(app.Id))
        {
            var isNew = !usage.Apps.ContainsKey(app.Id);
            usage.Count(app, DateOnly.FromDateTime(host.Time.GetLocalNow().Date));
            usage.Save(file);
            mustChoose = true;
            offered &= !isNew;
        }

        var installed = host.GetInstalledApps();
        if (installed.Count == 0)
        {
            return Task.CompletedTask; // still being read
        }

        if (!offered)
        {
            offered = true;
            OfferChoices(installed);
        }

        // A key must not change under the user's finger.
        if (mustChoose && !host.IsKeyDown)
        {
            mustChoose = false;
            Choose(installed);
        }

        return Task.CompletedTask;
    }

    private void Choose(IReadOnlyList<AppInfo> installed)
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
                ShowSlot(i);
            }
        }

        usage.Save(file);
    }

    private void ShowSlot(int i) => host.SetKey(
        $"app{i + 1}", usage.Slots[i] is { } app ? host.CreateShortcut(app.Id, app.Name) : new Tile("No app yet", _ => { }));

    private void OfferChoices(IReadOnlyList<AppInfo> installed)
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

    private void Clear()
    {
        usage = new Usage();
        File.Delete(file);
        offered = false;
        mustChoose = true;
    }
}
