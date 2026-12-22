namespace StreamyDeckyDuck.Plugins;

/// <summary>Every colour the app draws with. Each property is a name in the "colors" setting.</summary>
public sealed record Theme
{
    public Color BarBackground { get; init; } = Color.FromArgb(0x2D, 0x0B, 0x4E);
    public Color BarIcon { get; init; } = Color.FromArgb(0xFF, 0x2E, 0xC4);
    public Color BarIconInactive { get; init; } = Color.FromArgb(0x5A, 0x35, 0x80);
    public Color GridBackground { get; init; } = Color.FromArgb(0, 0, 0);
    public Color GridText { get; init; } = Color.FromArgb(0xC9, 0xA0, 0xFF);
    public Color ClockText { get; init; } = Color.FromArgb(0xEB, 0xDC, 0xFF);
    public Color WeatherIcon { get; init; } = Color.FromArgb(0xFF, 0x2E, 0xC4);
    public Color MutedBackground { get; init; } = Color.FromArgb(0xFF, 0x2E, 0xC4);
    public Color MutedIcon { get; init; } = Color.FromArgb(0, 0, 0);
}
