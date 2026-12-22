using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using PcStats;
using SensorHelper;

namespace StreamyDeckyDuck.Tests;

/// <summary>The app and the sensor helper over a real pipe, without administrator rights and without installing anything.</summary>
public sealed class SensorHelperTests : IDisposable
{
    private readonly string pipe = "StreamyDeckyDuck.Test." + Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource stop = new();
    private readonly FakeService service = new();
    private readonly List<string> log = [];
    private readonly SensorClient client;
    private int reads;

    private static readonly SensorValue Cpu = new("/cpu/t:Core (Tctl/Tdie)", "cpu", "AMD Ryzen 7 7800X3D", "Core (Tctl/Tdie)", "Temperature", 61.5);

    public SensorHelperTests() => client = new SensorClient(service, pipe, text => { lock (log) { log.Add(text); } })
    {
        KeepFor = TimeSpan.FromMilliseconds(700), StaleAfter = TimeSpan.FromMilliseconds(500), RetryAfter = TimeSpan.FromMilliseconds(50),
    };

    public void Dispose()
    {
        client.Dispose();
        stop.Cancel();
    }

    private Task Serve(TimeSpan? idle = null) => new SensorServer(pipe, SensorServer.SecurityFor(WindowsIdentity.GetCurrent().User!), () =>
    {
        Interlocked.Increment(ref reads);
        return SensorFeed.Write([Cpu], []);
    }, TimeSpan.FromMilliseconds(50), idle ?? TimeSpan.FromMinutes(1)).Run(stop.Token);

    /// <summary>A helper that sends whatever it is given.</summary>
    private void ServeRaw(byte[] data) => Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            await using var server = new NamedPipeServerStream(pipe, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            await server.WaitForConnectionAsync(stop.Token);
            try
            {
                await server.WriteAsync(data, stop.Token);
                await Task.Delay(2000, stop.Token);
            }
            catch (IOException)
            {
                // The client hung up, as it should.
            }
        }
    });

    private static void Until(Func<bool> happened) => Assert.True(SpinWait.SpinUntil(happened, 8000));

    private void UntilStatus(string part) => Until(() => client.Latest().Count == 0 && client.Status.Contains(part));

    [Fact]
    public void ReadsOnlyWhileAsked()
    {
        var server = Serve();
        Thread.Sleep(200);
        Assert.Equal(0, reads);
        Until(() => client.Latest().Count == 1);
        Assert.Equal(Cpu, client.Latest()[0]);
        Assert.Equal("On.", client.Status);

        // Nobody asks any more, so the sensors rest.
        Thread.Sleep(1200);
        var after = reads;
        Thread.Sleep(300);
        Assert.Equal(after, reads);
        Until(() => client.Latest().Count == 1);
        Assert.False(server.IsCompleted);
    }

    [Fact]
    public async Task HelperStopsWhenItIsNotUsed() => await Serve(TimeSpan.FromMilliseconds(200)).WaitAsync(TimeSpan.FromSeconds(5));

    [Fact]
    public void MissingHelperIsJustOff()
    {
        service.IsInstalled = false;
        Assert.Empty(client.Latest());
        Thread.Sleep(300);
        Assert.Empty(client.Latest());
        Assert.Equal("Off.", client.Status);
        Assert.Equal(0, service.Starts);
        Assert.Empty(log);
    }

    [Fact]
    public void HelperThatStopsIsStartedAgain()
    {
        _ = Serve();
        Until(() => client.Latest().Count == 1);
        stop.Cancel();
        Until(() => client.Latest().Count == 0);
        var starts = service.Starts;
        Until(() => { client.Latest(); return service.Starts > starts; });
        ServeAgain();
        Until(() => client.Latest().Count == 1);

        void ServeAgain() => _ = new SensorServer(pipe, SensorServer.SecurityFor(WindowsIdentity.GetCurrent().User!), () => SensorFeed.Write([Cpu], []),
            TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(5)).Run(CancellationToken.None);
    }

    [Fact]
    public void ReportsWhenItCannotStart()
    {
        service.CanStart = false;
        UntilStatus("could not start");
        Thread.Sleep(300);
        client.Latest();
        Assert.Single(log); // not again at every try
    }

    [Fact]
    public void OutdatedHelperStillWorksAndSaysSo()
    {
        service.IsOutdated = true;
        _ = Serve();
        Until(() => client.Latest().Count == 1);
        Assert.Contains("press \"Turn on\" again", client.Status);
    }

    [Fact]
    public void AnotherProgramIsNotBelieved()
    {
        service.Genuine = _ => false;
        _ = Serve();
        UntilStatus("another program");
    }

    /// <summary>With the real check, a pipe with the right name but made by this test does not pass.</summary>
    [Fact]
    public void RealCheckRefusesAPipeOfThisUser()
    {
        var asked = 0;
        service.Genuine = stream =>
        {
            asked++;
            return new HelperService("none").IsGenuine(stream);
        };
        _ = Serve();
        UntilStatus("another program");
        Assert.True(asked > 0);
    }

    [Theory]
    [InlineData("hello\n")]
    [InlineData("null\n")]
    [InlineData("[]\n")]
    [InlineData("{}\n")]
    [InlineData("{\"Format\":2,\"Sensors\":[],\"Problems\":[]}\n")]
    [InlineData("{\"Format\":1,\"Sensors\":null,\"Problems\":[]}\n")]
    [InlineData("{\"Format\":1,\"Sensors\":\"x\",\"Problems\":[]}\n")]
    public void BadDataCountsAsNoReading(string line)
    {
        ServeRaw(Encoding.UTF8.GetBytes(line));
        UntilStatus("does not understand");
    }

    [Fact]
    public void EndlessLineIsCutOff()
    {
        ServeRaw(new byte[SensorFeed.MaxLineBytes + 1000]);
        UntilStatus("does not understand");
    }

    [Fact]
    public void SilentHelperIsNoticed()
    {
        ServeRaw([.. SensorFeed.Write([Cpu], []), (byte)'\n']);
        Until(() => client.Latest().Count == 1);
        UntilStatus("stopped sending"); // the old reading is not kept
    }

    [Fact]
    public void ImpossibleSensorsAreLeftOut()
    {
        SensorValue[] bad =
        [
            Cpu with { Value = 5000 }, Cpu with { Value = -273 }, Cpu with { Type = "Control" }, Cpu with { Hardware = "door" },
            Cpu with { Name = "" }, Cpu with { Name = new string('x', 101) }, Cpu with { Name = "a\nb" }, Cpu with { HardwareName = null! },
        ];
        var message = SensorFeed.Read(SensorFeed.Write([.. bad, Cpu, Cpu with { Value = 1 }, null!], ["fine", "not\nfine"]))!;
        Assert.Equal([Cpu], message.Sensors);
        Assert.Equal(["fine"], message.Problems);
        Assert.Null(SensorFeed.Read("{\"Format\":1,\"Sensors\":[{\"Value\":1e999}],\"Problems\":[]}"u8)?.Sensors.FirstOrDefault());
    }

    [Fact]
    public async Task NothingCanBeSentToTheHelper()
    {
        _ = Serve();
        await using var writer = new NamedPipeClientStream(".", pipe, PipeDirection.Out);
        await Assert.ThrowsAnyAsync<Exception>(() => writer.ConnectAsync(300));
        Assert.False(writer.IsConnected);
        // The name cannot be shared with another server either.
        Assert.ThrowsAny<Exception>(() => new NamedPipeServerStream(pipe, PipeDirection.Out, 1).Dispose());
    }

    [Fact]
    public void OnlyTheReaderMayReadAndNotFromTheNetwork()
    {
        var reader = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
        var rules = SensorServer.SecurityFor(reader).GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        Assert.Equal(3, rules.Count);
        Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Deny && ((SecurityIdentifier)r.IdentityReference).IsWellKnown(WellKnownSidType.NetworkSid));
        var own = Assert.Single(rules, r => r.IdentityReference == reader);
        Assert.Equal(PipeAccessRights.Read | PipeAccessRights.Synchronize, own.PipeAccessRights);
    }

    [Fact]
    public void PicksTheUsefulReadings()
    {
        SensorValue[] sensors =
        [
            new("1", "cpu", "AMD Ryzen 7 7800X3D", "CCD1 (Tdie)", "Temperature", 55), Cpu,
            new("2", "cpu", "AMD Ryzen 7 7800X3D", "Package", "Power", 88.4),
            new("3", "board", "Nuvoton NCT6799D", "CPU Fan", "Fan", 1500), new("4", "board", "Nuvoton NCT6799D", "Chassis Fan #1", "Fan", 0),
            new("5", "board", "Nuvoton NCT6799D", "Chassis Fan #2", "Fan", 820), new("6", "drive", "Samsung SSD 990 PRO", "Temperature", "Temperature", 44),
        ];
        var readings = HelperReadings.From(sensors, false).ToDictionary(r => r.Id);
        Assert.Equal(("62°", "88", "820"), (readings["cpu-temp"].Value, readings["cpu-power"].Value, readings["case-fan"].Value));
        Assert.Equal(("Samsung SSD 990 PRO", "44°"), (readings["helper:6"].Label, readings["helper:6"].Value));
        Assert.Equal(3 + sensors.Length, readings.Count);
        Assert.Empty(HelperReadings.From([], false));

        Assert.Equal("cpu-load,cpu-temp,gpu-load,gpu-temp,case-fan,memory,network,drive:C,gpu-fan,specs", string.Join(",", HelperReadings.DefaultPage(new HashSet<string> { "cpu-temp", "case-fan" })));
        Assert.Equal(9, HelperReadings.DefaultPage(new HashSet<string> { "cpu-temp" }).Count);
    }

    [Theory]
    [InlineData(0, "Done")]
    [InlineData(3, "nothing was changed")]
    [InlineData(1005, "error 5")]
    [InlineData(-532462766, "code")]
    public void ExplainsHowSetupWent(int code, string expected) => Assert.Contains(expected, HelperService.Explain(code, "Done"));

    private sealed class FakeService : IHelperService
    {
        public bool IsInstalled { get; set; } = true;
        public bool IsOutdated { get; set; }
        public bool CanStart = true;
        public int Starts;
        public Func<NamedPipeClientStream, bool> Genuine = _ => true;

        public bool Start()
        {
            Starts++;
            return CanStart;
        }

        public bool IsGenuine(NamedPipeClientStream pipe) => Genuine(pipe);
    }
}
