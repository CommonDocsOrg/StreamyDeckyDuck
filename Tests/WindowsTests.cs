using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Tests;

/// <summary>Only the parts that read from Windows. Nothing is opened and no keys are sent.</summary>
public class WindowsTests
{
    private readonly WindowsActions windows = new(_ => { });

    [Fact]
    public void InstalledAppsCanBeOpenedByTheirTarget()
    {
        var apps = InstalledApps.Read();
        Assert.True(apps.Count > 10);
        var calculator = apps.First(app => app.Id.Contains("WindowsCalculator"));
        Assert.StartsWith(@"shell:AppsFolder\", calculator.Id);
        Assert.NotNull(windows.Find(calculator.Id));
        using var icon = windows.ReadIcon(calculator.Id, 48);
        Assert.NotNull(icon);
    }

    [Theory]
    [InlineData("notepad.exe")]
    [InlineData("calc")]
    [InlineData("%WINDIR%\\explorer.exe")]
    [InlineData("C:/Windows")]
    public void ProgramsAndFoldersAreFoundAndHaveIcons(string target)
    {
        Assert.True(Path.Exists(windows.Find(target)));
        using var icon = windows.ReadIcon(target, 48);
        Assert.NotNull(icon);
    }

    [Theory]
    [InlineData("no-such-program.exe")]
    [InlineData("C:\\no\\such\\file.exe")]
    [InlineData("folder\\relative.exe")]
    public void MissingTargetsAreNotFound(string target)
    {
        Assert.Null(windows.Find(target));
        Assert.Null(windows.ReadIcon(target, 48));
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("ms-settings:sound")]
    public void LinksAreKeptAsTheyAre(string target) => Assert.Equal(target, windows.Find(target));

    [Theory]
    [InlineData("shell:Downloads")]
    [InlineData("shell:AppsFolder\\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")]
    public void ShellLinksHaveIcons(string target)
    {
        using var icon = windows.ReadIcon(target, 48);
        Assert.NotNull(icon);
    }

    [Fact]
    public void WindowsCanBeListedForEveryKindOfTarget()
    {
        var desktop = new Desktop();
        foreach (var target in new[] { "shell:Downloads", "C:\\Windows\\explorer.exe", "shell:AppsFolder\\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" })
        {
            _ = desktop.WindowsOf(target);
        }
    }
}
