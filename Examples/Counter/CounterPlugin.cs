using StreamyDeckyDuck.Plugins;

namespace Counter;

public sealed class CounterPlugin : DeckPlugin
{
    private IPluginHost host = null!;
    private int count;

    public override void Start(IPluginHost pluginHost)
    {
        host = pluginHost;
        count = Load();
        host.SetAction("reset", () => Change(0));
        Show();
    }

    // Saved at every change, because the next object of this class may read it before this one has stopped.
    private void Change(int to)
    {
        count = to;
        File.WriteAllText(SaveFile, $"{count}");
        Show();
    }

    private string SaveFile => Path.Combine(host.DataFolder, "count.txt");

    // A missing or damaged file counts as 0.
    private int Load() => File.Exists(SaveFile) && int.TryParse(File.ReadAllText(SaveFile), out var saved) ? saved : 0;

    private void Show()
    {
        host.SetKey("count", new Tile("Counter", Draw, Press: () => Change(count + 1)));
        host.SetNote("total", $"Pressed {count} times.");
    }

    private void Draw(Graphics g)
    {
        g.DrawText("Counter", new RectangleF(2, 4, 68, 18), 13, FontStyle.Regular, host.Theme.GridText, wrap: false);
        g.DrawText($"{count}", new RectangleF(2, 24, 68, 42), 34, FontStyle.Bold, host.Theme.ClockText, wrap: false);
    }
}
