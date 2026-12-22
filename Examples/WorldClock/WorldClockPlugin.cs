using System.Globalization;
using StreamyDeckyDuck.Plugins;

namespace WorldClock;

public sealed class WorldClockPlugin : DeckPlugin
{
    private IPluginHost host = null!;
    private IReadOnlyList<TimeZoneInfo> zones = [];
    private string format = "";

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        format = host.GetToggle("hours24") ? "HH:mm" : "h:mm";
        host.SetChoices("zones", [.. TimeZoneInfo.GetSystemTimeZones().Select(zone => new Choice(zone.Id, zone.DisplayName))]);
        zones = [.. host.GetList("zones").Select(Find).OfType<TimeZoneInfo>()];

        // Show something at once, then keep it up to date while it is on the deck.
        ShowKey();
        ShowPage();
        host.Every(TimeSpan.FromSeconds(1), () => { ShowKey(); return Task.CompletedTask; }, whileVisible: "open");
        host.Every(TimeSpan.FromSeconds(1), () => { ShowPage(); return Task.CompletedTask; }, whileVisible: "clocks");
    }

    private TimeZoneInfo? Find(string id)
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
        {
            return zone;
        }

        host.Log($"there is no time zone \"{id}\"");
        return null;
    }

    private void ShowKey() => host.SetKey("open", zones.Count > 0
        ? Clock(zones[0], () => host.ShowPage("clocks"))
        : new Tile("World clock", g => g.DrawText("Pick places in Settings", new RectangleF(3, 3, 66, 66), 15, FontStyle.Regular, host.Theme.GridText, wrap: true)));

    private void ShowPage() => host.SetPage("clocks", [.. zones.Select(zone => Clock(zone, null))]);

    private Tile Clock(TimeZoneInfo zone, Action? press)
    {
        var name = zone.Id.Replace(" Standard Time", "");
        var now = TimeZoneInfo.ConvertTime(host.Time.GetUtcNow(), zone);
        return new Tile(name, g =>
        {
            g.DrawText(name, new RectangleF(2, 3, 68, 18), 13, FontStyle.Regular, host.Theme.GridText, wrap: false);
            g.DrawText(now.ToString(format, CultureInfo.CurrentCulture), new RectangleF(1, 21, 70, 30), 26, FontStyle.Bold, host.Theme.ClockText, wrap: false);
            g.DrawText(now.ToString("ddd", CultureInfo.CurrentCulture), new RectangleF(2, 51, 68, 18), 13, FontStyle.Regular, host.Theme.BarIcon, wrap: false);
        }, press);
    }
}
