using StreamyDeckyDuck.Weather;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Tests;

/// <summary>Whole-app tests: settings file in, key presses in, images and PC actions out.</summary>
public sealed class ControllerTests : IDisposable
{
    private const int Back = 0, Home = 5, Clock = 10, PlayPause = 11, VolumeDown = 13;
    private const int ToFolders = 1, App = 2;

    private const string Layout = """
        { "version": 3, "leftBar": [ { "type": "back" }, { "type": "home" }, { "type": "clock", "format": "h:mm" } ],
          "bottomBar": [
            { "type": "media", "action": "playPause", "hold": "previous" },
            { "type": "media", "action": "next" },
            { "type": "media", "action": "volumeDown", "doubleTap": "mute", "hold": "muteOn" },
            { "type": "media", "action": "volumeUp" } ],
          "pages": [
            { "name": "home", "keys": [ { "type": "page", "page": "folders" }, { "type": "app", "open": "a.exe", "arguments": "-x" } ] },
            { "name": "folders", "keys": [ { "type": "page", "page": "deeper" }, { "type": "app", "open": "folder", "newWindow": true } ] },
            { "name": "deeper", "keys": [] } ] }
        """;

    private readonly string path = Path.GetTempFileName();
    private readonly FakeDeck deck = new();
    private readonly FakeWindows windows = new();
    private readonly FakeTime time = new();
    private readonly List<string> log = [];
    private readonly DeckController controller;

    public ControllerTests()
    {
        var weather = new WeatherSource(_ => throw new InvalidOperationException("no request expected"), time, log.Add);
        controller = new DeckController(path, windows, weather, time, log.Add);
        controller.Attach(deck);
        Save(Layout);
        controller.Tick();
        deck.Drawn.Clear();
    }

    public void Dispose() => File.Delete(path);

    private void Save(string text)
    {
        var before = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, before.AddSeconds(1));
    }

    private void Pass(int milliseconds)
    {
        for (var passed = 0; passed < milliseconds; passed += 25)
        {
            time.Pass(25);
            controller.Tick();
        }
    }

    // ---- Pages

    [Fact]
    public void PageBackAndHome()
    {
        deck.Tap(ToFolders);
        deck.Tap(App);
        deck.Tap(ToFolders); // to "deeper"
        deck.Tap(App); // nothing there
        deck.Tap(Back);
        deck.Tap(App);
        deck.Tap(Back);
        deck.Tap(App);
        Assert.Equal(["open folder [] new", "open folder [] new", "open a.exe [-x]"], windows.Did);
    }

    [Fact]
    public void HomeForgetsTheHistory()
    {
        deck.Tap(ToFolders);
        deck.Tap(ToFolders);
        deck.Tap(Home);
        deck.Drawn.Clear();
        deck.Tap(Back);
        Assert.Empty(deck.Drawn);
        deck.Tap(App);
        Assert.Equal(["open a.exe [-x]"], windows.Did);
    }

    [Fact]
    public void BackIsRedrawnWhenItBecomesUsable()
    {
        var dim = deck.Images[Back]!.Bgr;
        deck.Tap(ToFolders);
        Assert.NotEqual(dim, deck.Images[Back]!.Bgr);
        deck.Tap(Back);
        Assert.Equal(dim, deck.Images[Back]!.Bgr);
    }

    [Fact]
    public void ChangingPageLeavesTheOtherBarKeysAlone()
    {
        deck.Tap(ToFolders);
        Assert.Subset(new HashSet<int> { 0, 1, 2, 3, 4, 6, 7, 8, 9 }, deck.Drawn.ToHashSet());
    }

    [Fact]
    public void ReloadKeepsThePageUnlessItIsGone()
    {
        deck.Tap(ToFolders);
        Save(Layout + " ");
        Pass(500);
        deck.Tap(App);
        Save(Layout.Replace("folders", "renamed"));
        Pass(500);
        deck.Tap(App);
        Assert.Equal(["open folder [] new", "open a.exe [-x]"], windows.Did);
    }

    // ---- Gestures

    [Fact]
    public void PlayPauseActsOnRelease()
    {
        deck.Down(PlayPause);
        Pass(200);
        Assert.Empty(windows.Did);
        deck.Up(PlayPause);
        Assert.Equal(["media PlayPause"], windows.Did);
    }

    [Fact]
    public void HoldingPlayPauseOnlyGoesToThePreviousTrack()
    {
        deck.Down(PlayPause);
        Pass(475);
        Assert.Empty(windows.Did);
        Pass(50);
        Assert.Equal(["media Previous"], windows.Did);
        Pass(2000);
        deck.Up(PlayPause);
        Assert.Single(windows.Did);
    }

    [Fact]
    public void OneVolumeDownTapActsAtOnce()
    {
        deck.Down(VolumeDown);
        Assert.Equal(["media VolumeDown"], windows.Did);
        deck.Up(VolumeDown);
        Assert.Single(windows.Did);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DoubleTapTogglesMuteAndKeepsTheVolume(bool mutedBefore)
    {
        windows.Audio = new AudioState(0.5f, mutedBefore);
        deck.Tap(VolumeDown);
        Pass(150);
        deck.Tap(VolumeDown);
        Pass(1000);
        Assert.Equal(new AudioState(0.5f, !mutedBefore), windows.Audio);
    }

    [Fact]
    public void SlowTapsEachLowerTheVolume()
    {
        for (var i = 0; i < 3; i++)
        {
            deck.Tap(VolumeDown);
            Pass(350);
        }

        Assert.Equal(["media VolumeDown", "media VolumeDown", "media VolumeDown"], windows.Did);
        Assert.False(windows.Audio!.Value.Muted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HoldingVolumeDownMutesBeforeReleaseAndNeverUnmutes(bool mutedBefore)
    {
        windows.Audio = new AudioState(0.5f, mutedBefore);
        deck.Down(VolumeDown);
        Pass(525);
        Assert.Equal(new AudioState(0.5f, true), windows.Audio);
        Pass(1000);
        deck.Up(VolumeDown);
        Assert.Equal(new AudioState(0.5f, true), windows.Audio);
    }

    [Fact]
    public void ThirdQuickTapStartsAgain()
    {
        for (var i = 0; i < 3; i++)
        {
            deck.Tap(VolumeDown);
            Pass(100);
        }

        Assert.True(windows.Audio!.Value.Muted);
        Assert.Equal(["media VolumeDown", "media VolumeDown"], windows.Did);
    }

    [Fact]
    public void GesturesWorkWithoutSpeakers()
    {
        windows.Audio = null;
        deck.Tap(VolumeDown);
        deck.Tap(VolumeDown);
        deck.Down(VolumeDown);
        Pass(1000);
        deck.Up(VolumeDown);
        Assert.Equal(["media VolumeDown", "media Mute", "media VolumeDown"], windows.Did);
        Assert.DoesNotContain(log, line => line.Contains("failed"));
    }

    [Fact]
    public void UnpluggingDuringAPressIsNotAHold()
    {
        deck.Down(VolumeDown);
        deck.Connect(false);
        Pass(2000);
        Assert.False(windows.Audio!.Value.Muted);
    }

    [Fact]
    public void VolumeDownShowsWhenTheSoundIsMuted()
    {
        windows.Audio = new AudioState(0.5f, true);
        Pass(500);
        Assert.Equal([VolumeDown], deck.Drawn);
    }

    // ---- The rest

    [Fact]
    public void DuckIsShownOnTheMiddleKeyAtStartup()
    {
        var second = new FakeDeck();
        controller.Detach();
        controller.Attach(second);
        Assert.Equal(7, Assert.Single(Enumerable.Range(0, 15), k => second.Images[k] is not null));
    }

    [Fact]
    public void AnotherDeckTakesOverAndTheOldOneIsLeftAlone()
    {
        var second = new FakeDeck();
        controller.Detach();
        Pass(500);
        controller.Attach(second);
        Pass(25);
        deck.Tap(App);
        Assert.Empty(windows.Did);
        Assert.Empty(deck.Drawn);
        second.Tap(App);
        Assert.Single(windows.Did);
        Assert.NotNull(second.Images[Clock]);
    }

    [Fact]
    public void BrightnessIsSetWhenItIsInTheFile()
    {
        Assert.Null(deck.Brightness);
        Save(Layout.Replace("{ \"version\": 3,", "{ \"version\": 3, \"brightness\": 40,"));
        Pass(500);
        Assert.Equal(40, deck.Brightness);
    }

    [Fact]
    public void ClockIsRedrawnOnlyWhenItsTextChanges()
    {
        Pass(50_000);
        Assert.Empty(deck.Drawn);
        Pass(5_000);
        Assert.Equal([Clock], deck.Drawn);
    }

    [Fact]
    public void FailingKeyIsLoggedAndTheRestGoOn()
    {
        windows.Fail = true;
        deck.Tap(12);
        windows.Fail = false;
        deck.Tap(App);
        Assert.Contains(log, line => line.Contains("boom"));
        Assert.Single(windows.Did);
    }

    [Fact]
    public void BrokenFileKeepsThePreviousKeysAndIsReportedOnce()
    {
        Save("{ oops");
        Pass(2000);
        Assert.Single(log, line => line.Contains("not loaded"));
        deck.Tap(App);
        Assert.Single(windows.Did);
    }

    [Fact]
    public void FileThatIsLockedOrMissingIsPickedUpLater()
    {
        Save(Layout.Replace("a.exe", "b.exe"));
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Pass(1000);
        }

        File.Move(path, path + ".away");
        Pass(1000);
        File.Move(path + ".away", path);
        Pass(1000);
        deck.Tap(App);
        Assert.Equal(["open b.exe [-x]"], windows.Did);
    }

    [Fact]
    public void ReconnectingRedrawsEveryKey()
    {
        deck.Connect(false);
        deck.Connect(true);
        Assert.Equal(Enumerable.Range(0, 15), deck.Drawn);
    }
}
