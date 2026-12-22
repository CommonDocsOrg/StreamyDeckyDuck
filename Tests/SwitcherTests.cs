using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Tests;

public class SwitcherTests
{
    private const nint Other = 100;

    private readonly FakeDesktop desktop = new();
    private readonly List<string> log = [];
    private readonly AppSwitcher switcher;

    public SwitcherTests() => switcher = new AppSwitcher(desktop, log.Add);

    private nint Press()
    {
        switcher.WatchForeground();
        Assert.True(switcher.TrySwitchTo("app"));
        switcher.WatchForeground();
        return desktop.Foreground;
    }

    private nint[] Press(int times) => [.. Enumerable.Range(0, times).Select(_ => Press())];

    private void UserGoesTo(nint window)
    {
        desktop.BringToFront(window);
        switcher.WatchForeground();
    }

    [Fact]
    public void NoWindowMeansItMustBeOpened()
    {
        desktop.Stack.Add(Other);
        Assert.False(switcher.TrySwitchTo("app"));
    }

    [Fact]
    public void VisitsEveryWindowFromTheMostRecentAndWraps()
    {
        desktop.Stack.AddRange([Other, 1, 2, 3]);
        Assert.Equal([1, 2, 3, 1, 2], Press(5));
    }

    [Fact]
    public void AlreadyInFrontGoesToTheNextWindow()
    {
        desktop.Stack.AddRange([1, 2, 3]);
        Assert.Equal([2, 3, 1], Press(3));
    }

    [Fact]
    public void OnlyWindowStaysInFront()
    {
        desktop.Stack.AddRange([1, Other]);
        Assert.Equal([1, 1], Press(2));
    }

    [Fact]
    public void MinimisedWindowIsRestored()
    {
        desktop.Stack.AddRange([Other, 1]);
        desktop.Minimised.Add(1);
        Assert.Equal(1, Press());
        Assert.Empty(desktop.Minimised);
    }

    [Fact]
    public void GoingToAnotherAppStartsAFreshOrder()
    {
        desktop.Stack.AddRange([Other, 1, 2, 3]);
        Assert.Equal([1, 2], Press(2)); // the most recent are now 2, 1, 3
        UserGoesTo(Other);
        Assert.Equal([2, 1, 3], Press(3));
    }

    [Fact]
    public void LeavingAndComingBackBetweenPressesStartsAFreshOrder()
    {
        desktop.Stack.AddRange([Other, 1, 2, 3]);
        Press(2);
        UserGoesTo(Other);
        UserGoesTo(2);
        Assert.Equal([1, 3], Press(2));
    }

    [Fact]
    public void ClosedOrNewWindowStartsAFreshOrder()
    {
        desktop.Stack.AddRange([Other, 1, 2, 3]);
        Press(2); // 2 in front, 1 next most recent
        desktop.Stack.Remove(3);
        desktop.Stack.Add(4);
        Assert.Equal([1, 4, 2], Press(3));
    }

    [Fact]
    public void RefusalIsReported()
    {
        desktop.Stack.AddRange([Other, 1]);
        desktop.Refuse = true;
        Assert.True(switcher.TrySwitchTo("app"));
        Assert.Contains("did not let", Assert.Single(log));
    }

    [Theory]
    [InlineData(@"C:\A\App.exe", true)]
    [InlineData(@"c:\a\app.EXE", true)]
    [InlineData(@"C:\A\app-1.2\Other.exe", true)]
    [InlineData(@"C:\A\Other.exe", false)]
    [InlineData(@"C:\A\tools\Other.exe", false)]
    [InlineData(@"C:\B\app-1.2\App.exe", false)]
    public void ProgramsAreMatchedByPath(string running, bool expected) =>
        Assert.Equal(expected, Desktop.IsProgram(running, @"C:\A\App.exe"));

    [Theory]
    [InlineData("work - File Explorer", true)]
    [InlineData("work", true)]
    [InlineData(@"D:\work and 1 more tab - File Explorer", true)]
    [InlineData(@"D:\work\Other - File Explorer", false)]
    [InlineData("Downloads and 1 more tab - File Explorer", false)]
    public void OnlyTheVisibleExplorerTabCounts(string title, bool expected) =>
        Assert.Equal(expected, Desktop.IsTitleOf(title, "work", @"D:\work"));
}
