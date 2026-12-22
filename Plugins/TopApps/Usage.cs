using System.Text.Json;
using StreamyDeckyDuck.Plugins;

namespace TopApps;

/// <summary>Decides when the user has gone to another app.</summary>
public sealed class SwitchDetector
{
    /// <summary>An app in front for less than this was only passed on the way to another.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(1.5);

    private string? front, counted;
    private TimeSpan since;
    private bool started;

    /// <summary>Call often. Returns the app once each time it becomes the one in use.</summary>
    /// <param name="app">The app in front, or null for the desktop, the Start menu and so on.</param>
    public AppInfo? Observe(AppInfo? app, TimeSpan now)
    {
        if (app?.Id != front)
        {
            (front, since) = (app?.Id, now);
            return null;
        }

        // Another window of the same app, or a visit to the Start menu and back, is not a switch.
        if (app is null || front == counted || now - since < Settle)
        {
            return null;
        }

        counted = front;
        if (!started)
        {
            started = true; // it was already in use when counting started
            return null;
        }

        return app;
    }
}

/// <summary>How much each app is used, and which four are shown. This is everything that is kept: no times and no titles.</summary>
public sealed class Usage
{
    public const int SlotCount = 4;
    private const double HalfLifeDays = 7;
    private const double Forget = 0.05;

    public sealed record App(string Name, double Score);

    /// <summary>The day up to which the scores have been lowered.</summary>
    public DateOnly Date { get; set; }

    public Dictionary<string, App> Apps { get; set; } = [];
    public AppInfo?[] Slots { get; set; } = new AppInfo?[SlotCount];

    public static Usage Load(string path)
    {
        try
        {
            var usage = File.Exists(path) ? JsonSerializer.Deserialize<Usage>(File.ReadAllText(path)) : null;
            return usage is { Apps: not null, Slots.Length: SlotCount } ? usage : new Usage();
        }
        catch (JsonException)
        {
            return new Usage();
        }
    }

    public void Save(string path)
    {
        var temporary = path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>One more use. Older uses count for half after a week.</summary>
    public void Count(AppInfo app, DateOnly today)
    {
        var days = today.DayNumber - Date.DayNumber;
        if (days != 0)
        {
            var keep = Math.Pow(0.5, Math.Max(days, 0) / HalfLifeDays);
            Apps = Apps.Select(pair => (pair.Key, App: pair.Value with { Score = pair.Value.Score * keep }))
                .Where(pair => pair.App.Score >= Forget)
                .ToDictionary(pair => pair.Key, pair => pair.App);
            Date = today;
        }

        Apps[app.Id] = new App(app.Name, (Apps.GetValueOrDefault(app.Id)?.Score ?? 0) + 1);
    }

    /// <summary>
    /// Chooses the four apps. One that is shown keeps its key while it is among the most used, and is replaced only
    /// by an app that is clearly ahead of it.
    /// </summary>
    /// <param name="pins">An app that must be on a key, or null, for each key.</param>
    /// <param name="excluded">IDs of apps not to show.</param>
    /// <param name="others">What to show while too few apps have been used.</param>
    public AppInfo?[] Choose(IReadOnlyList<AppInfo?> pins, IReadOnlySet<string> excluded, IEnumerable<AppInfo> others)
    {
        var result = new AppInfo?[SlotCount];
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < SlotCount; i++)
        {
            result[i] = pins[i] is { } pin && taken.Add(pin.Id) ? pin : null;
        }

        var free = Enumerable.Range(0, SlotCount).Where(i => result[i] is null).ToList();
        foreach (var i in free)
        {
            result[i] = Slots[i] is { } shown && !excluded.Contains(shown.Id) && taken.Add(shown.Id) ? shown : null;
        }

        var waiting = new Queue<AppInfo>(Apps.OrderByDescending(pair => pair.Value.Score)
            .Select(pair => new AppInfo(pair.Key, pair.Value.Name))
            .Concat(others)
            .Where(app => !excluded.Contains(app.Id) && !taken.Contains(app.Id))
            .DistinctBy(app => app.Id, StringComparer.OrdinalIgnoreCase));
        foreach (var i in free.Where(i => result[i] is null))
        {
            result[i] = waiting.TryDequeue(out var next) ? next : null;
        }

        while (free.Count > 0 && waiting.TryDequeue(out var challenger))
        {
            var weakest = free.MinBy(i => ScoreOf(result[i]));
            if (ScoreOf(challenger) <= ScoreOf(result[weakest]) * 1.25 + 1)
            {
                break;
            }

            result[weakest] = challenger;
        }

        return result;
    }

    private double ScoreOf(AppInfo? app) => app is null ? -1 : Apps.GetValueOrDefault(app.Id)?.Score ?? 0;
}
