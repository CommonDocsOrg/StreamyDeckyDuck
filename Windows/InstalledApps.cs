using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.Windows;

public static class InstalledApps
{
    public const string Folder = @"shell:AppsFolder\";

    /// <summary>Everything in the Start menu's list of apps. Takes a moment.</summary>
    public static IReadOnlyList<AppInfo> Read()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var apps = new List<AppInfo>();
        foreach (var item in shell.NameSpace(Folder.TrimEnd('\\')).Items())
        {
            apps.Add(new AppInfo(Folder + (string)item.Path, (string)item.Name));
        }

        return [.. apps.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
}
