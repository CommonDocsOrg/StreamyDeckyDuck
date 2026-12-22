using System.Globalization;
using System.Text.RegularExpressions;

namespace PcStats;

/// <summary>What one tile shows.</summary>
/// <param name="Name">For the settings window, for example "CPU load".</param>
/// <param name="Label">Short enough for a key.</param>
/// <param name="Percent">Draws a bar if set.</param>
/// <param name="Lines">Shown instead of the value, for tiles with several lines.</param>
public sealed record Reading(
    string Id, string Name, string Label, string Value, string Unit = "", double? Percent = null, IReadOnlyList<string>? Lines = null);

/// <summary>Turns numbers into what fits on a key.</summary>
public static partial class Format
{
    public static string Temperature(double celsius, bool fahrenheit) => $"{Math.Round(fahrenheit ? celsius * 9 / 5 + 32 : celsius)}°";

    public static string Percent(double value) => $"{Math.Round(Math.Clamp(value, 0, 100))}%";

    /// <summary>How a sensor's value is shown. The value is null for types that are not.</summary>
    public static (string? Value, string Unit, string Kind) Show(string type, double value, bool fahrenheit) => type switch
    {
        "Temperature" => (Temperature(value, fahrenheit), "", "temperature"),
        "Load" => (Percent(value), "", "load"),
        "Clock" => ($"{value:0}", "MHz", "clock"),
        "Power" => ($"{value:0}", "watts", "power"),
        "Voltage" => ($"{value:0.00}", "volts", "voltage"),
        "Fan" => ($"{value:0}", "rpm", "speed"),
        _ => (null, "", ""),
    };

    /// <summary>For example "850 KB" or "1.2 GB".</summary>
    public static string Bytes(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        var unit = 0;
        while (bytes >= 999.5 && unit < units.Length - 1)
        {
            bytes /= 1024;
            unit++;
        }

        return $"{bytes.ToString(bytes < 9.95 && unit > 1 ? "0.0" : "0", CultureInfo.CurrentCulture)} {units[unit]}";
    }

    /// <summary>"NVIDIA GeForce RTX 4070" becomes "RTX 4070", and "AMD Ryzen 7 7800X3D 8-Core Processor" becomes "7800X3D".</summary>
    public static string ShortName(string hardware)
    {
        var name = Noise().Replace(hardware, " ");
        name = Regex.Replace(name, @"\s+", " ").Trim();
        return name.Length > 0 ? name : hardware;
    }

    [GeneratedRegex(@"\((R|TM|C)\)|\b(NVIDIA|GeForce|AMD|Intel|Ryzen( Threadripper)?( PRO)?( \d)?|Radeon|Core|Processor|CPU|\d+-Core|with .*|w/ .*)\b|@.*", RegexOptions.IgnoreCase)]
    private static partial Regex Noise();
}
