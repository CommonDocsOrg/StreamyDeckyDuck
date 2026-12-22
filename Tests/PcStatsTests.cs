using PcStats;

namespace StreamyDeckyDuck.Tests;

public sealed class PcStatsTests
{
    [Theory]
    [InlineData("AMD Ryzen 7 7800X3D", "7800X3D")]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", "7800X3D")]
    [InlineData("NVIDIA GeForce RTX 4070", "RTX 4070")]
    [InlineData("AMD Radeon RX 7900 XTX", "RX 7900 XTX")]
    [InlineData("AMD Radeon(TM) Graphics", "Graphics")]
    [InlineData("Intel(R) Core(TM) i9-14900K CPU @ 3.20GHz", "i9-14900K")]
    [InlineData("Intel Core i7-8700", "i7-8700")]
    [InlineData("AMD", "AMD")]
    public void ShortensHardwareNames(string name, string expected) => Assert.Equal(expected, Format.ShortName(name));

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(999, "999 B")]
    [InlineData(1000, "1 KB")]
    [InlineData(870_400, "850 KB")]
    [InlineData(1_572_864, "1.5 MB")]
    [InlineData(26_214_400, "25 MB")]
    [InlineData(2_199_023_255_552, "2.0 TB")]
    public void ShortensAmounts(double bytes, string expected) => Assert.Equal(expected, Format.Bytes(bytes));

    [Fact]
    public void FormatsTemperaturesAndPercentages()
    {
        Assert.Equal("50°", Format.Temperature(49.6, false));
        Assert.Equal("121°", Format.Temperature(49.6, true));
        Assert.Equal("100%", Format.Percent(104));
    }
}
