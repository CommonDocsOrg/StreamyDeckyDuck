using System.Diagnostics;

namespace StreamyDeckyDuck;

/// <summary>
/// Where this copy of the app keeps its things. A copy that the setup program installed has a file beside it that names it,
/// and keeps everything of the user's in %LOCALAPPDATA%\(name), so that updating or removing the program leaves it alone.
/// Any other copy, such as one in the project folder, uses the settings file beside or above it.
/// </summary>
/// <param name="Name">Copies with the same name share the deck, so only one of them can run at a time.</param>
/// <param name="UserFolder">Null for a copy that was not installed.</param>
public sealed record Installation(string Name, string ProgramFolder, string? UserFolder)
{
    public const string MarkerName = "installed.txt";
    private const string DefaultName = "StreamyDeckyDuck";

    public static Installation Of(string programFolder, string? localAppData = null)
    {
        var marker = Path.Combine(programFolder, MarkerName);
        if (!File.Exists(marker))
        {
            return new Installation(DefaultName, programFolder, null);
        }

        var name = File.ReadAllText(marker).Trim();
        if (name.Length == 0 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == ' '))
        {
            name = DefaultName;
        }

        localAppData ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new Installation(name, programFolder, Path.Combine(localAppData, name));
    }

    /// <summary>For plugins that the user adds, or null if they go beside the program.</summary>
    public string? PluginFolder => UserFolder is null ? null : Path.Combine(UserFolder, "plugins");

    /// <summary>The settings file, or null if there is none yet.</summary>
    public string? FindSettings()
    {
        if (UserFolder is null)
        {
            return SettingsFile.Find(ProgramFolder);
        }

        var path = Path.Combine(UserFolder, SettingsFile.FileName);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Makes the settings file from the sample, or from another copy's settings, which stay as they are.</summary>
    public string CreateSettings(string? from = null)
    {
        if (UserFolder is null)
        {
            return SettingsFile.FindOrCreate(ProgramFolder);
        }

        Directory.CreateDirectory(PluginFolder!);
        var path = Path.Combine(UserFolder, SettingsFile.FileName);
        File.Copy(from ?? Path.Combine(ProgramFolder, SettingsFile.SampleName), path, overwrite: false);
        return path;
    }

    /// <summary>The program of the running copy with the same name, or null if that cannot be found out.</summary>
    public string? FindRunning()
    {
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath)))
        {
            using (process)
            {
                try
                {
                    if (process.Id != Environment.ProcessId && process.MainModule?.FileName is { } program
                        && Of(Path.GetDirectoryName(program)!).Name == Name)
                    {
                        return program;
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // Another user's, or it has just closed.
                }
            }
        }

        return null;
    }
}
