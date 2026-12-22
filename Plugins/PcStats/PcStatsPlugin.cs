using StreamyDeckyDuck.Plugins;

namespace PcStats;

public sealed class PcStatsPlugin : DeckPlugin
{
    private IPluginHost host = null!;
    private HardwareReader reader = null!;
    private SensorClient client = null!;
    private volatile string? setup; // what the last button press did
    private Task<IReadOnlyList<Reading>>? reading;
    private long readAt;
    private readonly Dictionary<string, Reading> offered = [];

    private Theme Theme => host.Theme;

    /// <summary>Tests replace it.</summary>
    internal IHelperService? Service { get; init; }

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        reader = new HardwareReader(host.Time);
        var helper = new HelperService(Path.Combine(Path.GetDirectoryName(typeof(PcStatsPlugin).Assembly.Location)!, "helper", SensorFeed.FileName));
        client = new SensorClient(Service ?? helper, SensorFeed.PipeName, host.Log);
        host.SetAction("turnOn", () => ChangeHelper(helper.Install));
        host.SetAction("remove", () => ChangeHelper(helper.Remove));
        ShowKey([]);
        host.SetPage("stats", [new Tile("PC stats", g => Label(g, "Reading..."))]);

        // Nothing is read while neither is on the deck, except once for the list in the settings window.
        var interval = TimeSpan.FromSeconds(2);
        host.Every(interval, async () => ShowPage(await Read()), whileVisible: "stats");
        host.Every(interval, async () => ShowKey(await Read()), whileVisible: "open");
        host.Every(TimeSpan.FromHours(1), async () => Offer(await Read()));
        host.Every(TimeSpan.FromSeconds(1), async () =>
        {
            // This asks Windows and reads files, which takes seconds on a PC that is short of memory.
            var status = await Task.Run(() => client.Status);
            host.SetNote("helper", string.Join(" ", new[] { setup, status }.OfType<string>()));
        });
    }

    public override void Stop()
    {
        // A slow driver must not hold up the app.
        client.Dispose();
        var old = reader;
        Task.Run(old.Dispose);
    }

    /// <summary>The page and the key share a reading when both want one.</summary>
    private Task<IReadOnlyList<Reading>> Read()
    {
        if (reading is null || reading.IsFaulted || (reading.IsCompleted && host.Time.GetElapsedTime(readAt) > TimeSpan.FromSeconds(1)))
        {
            readAt = host.Time.GetTimestamp();
            var fahrenheit = host.GetText("unit") == "fahrenheit";
            reading = Task.Run<IReadOnlyList<Reading>>(() =>
                [.. HelperReadings.From(client.Latest(), fahrenheit).Concat(reader.Read(fahrenheit)).DistinctBy(r => r.Id)]);
        }

        return reading;
    }

    /// <summary>The user answers Windows' prompt meanwhile, so it must not be waited for here.</summary>
    private void ChangeHelper(Func<string> change)
    {
        if (setup == Waiting)
        {
            return;
        }

        setup = Waiting;
        Task.Run(() =>
        {
            try
            {
                setup = change();
            }
            catch (Exception ex)
            {
                setup = $"It did not work: {ex.Message}";
            }

            host.Log($"Sensor helper: {setup}");
        });
    }

    private const string Waiting = "Waiting for your answer to Windows...";

    /// <summary>Keeps offering what was there before, so that a sensor without a reading does not vanish from the list.</summary>
    private void Offer(IReadOnlyList<Reading> readings)
    {
        var before = offered.Count;
        foreach (var reading in readings)
        {
            offered[reading.Id] = reading;
        }

        if (offered.Count != before)
        {
            host.SetChoices("show", [.. offered.Values.OrderBy(r => r.Id.Contains(':') && !r.Id.StartsWith("drive:")).Select(r => new Choice(r.Id, r.Name))]);
            var found = offered.Keys.ToHashSet();
            if (found.Contains(HelperReadings.CpuTemperature) || found.Contains(HelperReadings.CaseFan))
            {
                host.SetDefault("show", HelperReadings.DefaultPage(found));
            }
        }
    }

    private void ShowPage(IReadOnlyList<Reading> readings)
    {
        if (readings.Count == 0)
        {
            return; // just restarted: the next reading is soon
        }

        Offer(readings);
        var byId = readings.ToDictionary(r => r.Id);
        host.SetPage("stats", [.. host.GetList("show").Select(id => ToTile(byId.GetValueOrDefault(id) ?? Missing(id)))]);
    }

    private Reading Missing(string id) => new(id, id, id switch
    {
        HelperReadings.CpuTemperature => "CPU temp",
        HelperReadings.CaseFan => "Case fan",
        _ => offered.GetValueOrDefault(id)?.Label ?? "Not found",
    }, "?");

    private void ShowKey(IReadOnlyList<Reading> readings)
    {
        Offer(readings);
        var cpu = Find(HelperReadings.CpuTemperature) ?? Find("cpu-load") ?? "...";
        var gpu = Find("gpu-temp") ?? "...";
        host.SetKey("open", new Tile("PC stats", g =>
        {
            Label(g, "PC stats");
            Line(g, 24, "CPU", cpu);
            Line(g, 47, "GPU", gpu);
        }, () => host.ShowPage("stats")));

        string? Find(string id) => readings.FirstOrDefault(r => r.Id == id)?.Value;

        void Line(Graphics g, float y, string name, string value)
        {
            g.DrawText(name, new RectangleF(2, y, 29, 20), 12, FontStyle.Regular, Theme.BarIcon, wrap: false);
            g.DrawText(value, new RectangleF(31, y, 40, 20), 18, FontStyle.Bold, Theme.ClockText, wrap: false);
        }
    }

    private Tile ToTile(Reading reading) => new(reading.Label, g =>
    {
        Label(g, reading.Label);
        if (reading.Lines is { } lines)
        {
            var height = 52f / Math.Max(1, lines.Count);
            for (var i = 0; i < lines.Count; i++)
            {
                g.DrawText(lines[i], new RectangleF(1, 19 + i * height, 70, height), lines.Count > 2 ? 14 : 15, FontStyle.Bold, Theme.ClockText, wrap: false);
            }

            return;
        }

        var hasUnit = reading.Unit.Length > 0;
        g.DrawText(reading.Value, new RectangleF(2, 18, 68, hasUnit ? 28 : 40), 27, FontStyle.Bold, Theme.ClockText, wrap: false);
        if (hasUnit)
        {
            g.DrawText(reading.Unit, new RectangleF(2, 45, 68, 15), 12, FontStyle.Regular, Theme.GridText, wrap: false);
        }

        if (reading.Percent is { } percent)
        {
            using var track = new SolidBrush(Theme.BarBackground);
            using var bar = new SolidBrush(Theme.BarIcon);
            g.FillRectangle(track, 6, 62, 60, 5);
            g.FillRectangle(bar, 6, 62, (float)(60 * Math.Clamp(percent, 0, 100) / 100), 5);
        }
    });

    private void Label(Graphics g, string label) => g.DrawText(label, new RectangleF(1, 2, 70, 17), 13, FontStyle.Regular, Theme.GridText, wrap: false);
}
