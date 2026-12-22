using System.IO.Pipes;
using PcStats;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Weather;

namespace StreamyDeckyDuck.Tests;

public sealed class PcStatsStallTests
{
    /// <summary>Windows takes as long to tell whether the helper is installed as the test wants.</summary>
    private sealed class SlowService(ManualResetEventSlim asked, ManualResetEventSlim answers) : IHelperService
    {
        public bool IsInstalled
        {
            get
            {
                asked.Set();
                answers.Wait();
                return false;
            }
        }

        public bool IsOutdated => false;
        public bool Start() => false;
        public bool IsGenuine(NamedPipeClientStream pipe) => false;
    }

    [Fact]
    public void ASlowAnswerAboutTheHelperDoesNotStopThePlugin()
    {
        using ManualResetEventSlim asked = new(), answers = new();
        FakeTime time = new();
        var path = Path.GetTempFileName();
        DeckController controller = new(path, new FakeWindows(), new WeatherSource(_ => throw new InvalidOperationException(), time, _ => { }), time, _ => { });
        var manifest = PluginManifest.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "plugins", "PcStats", "plugin.json")));
        var plugin = new InstalledPlugin(manifest, () => new PcStatsPlugin { Service = new SlowService(asked, answers) }, controller.PluginServices);
        controller.Plugins.Add(plugin);
        try
        {
            File.WriteAllText(path, """{ "version": 3, "leftBar": [], "bottomBar": [], "pages": [ { "name": "home", "keys": [] } ] }""");
            for (var i = 0; i < 1000 && !asked.IsSet; i++)
            {
                Step();
                Thread.Sleep(2);
            }

            Assert.True(asked.IsSet);
            for (var i = 0; i < 600; i++)
            {
                Step();
            }

            Assert.Null(plugin.Error);
            answers.Set();
            for (var i = 0; i < 1000 && plugin.Note("helper") != "Off."; i++)
            {
                Step();
                Thread.Sleep(2);
            }

            Assert.Equal("Off.", plugin.Note("helper"));
        }
        finally
        {
            answers.Set();
            controller.Plugins.End();
            File.Delete(path);
        }

        void Step()
        {
            time.Pass(100);
            controller.Tick();
        }
    }
}
