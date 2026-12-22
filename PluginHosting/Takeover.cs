using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Keys;

namespace StreamyDeckyDuck.PluginHosting;

/// <summary>
/// What a plugin's page has in place of the bars. It counts only while the plugin runs, so the user's own keys are back
/// by themselves when the page is left or the plugin stops.
/// </summary>
internal sealed class Takeover
{
    private readonly InstalledPlugin plugin;
    private readonly PluginView page;
    private readonly IReadOnlyList<BarKey> bottomRow;
    private readonly BarKey back;

    public Takeover(InstalledPlugin plugin, PluginView page, int columns)
    {
        this.plugin = plugin;
        this.page = page;
        bottomRow = [.. Enumerable.Range(0, columns).Select(place => new BarKey(this, () => Bars?.BottomRow.ElementAtOrDefault(place)))];
        back = new BarKey(this, () => Bars?.Back);
    }

    private DrawnBars? Bars => plugin.Error is null && plugin.Setup.MayTakeOver ? plugin.Session?.Bars(page.Id) : null;

    /// <summary>The page's key for a place, or null to leave the user's own.</summary>
    public IKey? Replace(IKey? own, bool isBottomRow, int column) =>
        own is HomeKey ? null
        : own is BackKey && Bars?.Back is not null ? back
        : isBottomRow && Bars?.BottomRow.ElementAtOrDefault(column) is not null ? bottomRow[column]
        : null;

    public bool HidesHome => page.HideHomeReason is not null && plugin.Setup.MayHideHome && plugin.Error is null && plugin.Session?.Page(page.Id) is not null;

    public DrawnTile? HomePicture => plugin.Error is null ? plugin.Session?.Bars(page.Id)?.Home : null;

    private sealed class BarKey(Takeover owner, Func<DrawnTile?> tile) : IPluginKey
    {
        public (string Plugin, string View) View => (owner.plugin.Manifest.Id, owner.page.Id);
        public string Name => tile()?.Name ?? owner.page.Label;
        public string Content => $"{owner.plugin.Session?.GetHashCode()}/{tile()?.Version}";
        public KeyImage Draw(int size) => tile()?.Image ?? KeyPainter.Paint(size, Color.Black, _ => { });

        public void Press()
        {
            if (tile() is { } pressed)
            {
                owner.plugin.Session?.Press(pressed);
            }
        }
    }
}
