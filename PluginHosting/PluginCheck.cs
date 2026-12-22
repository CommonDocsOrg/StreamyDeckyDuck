using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text.Json;
using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Tray;
using StreamyDeckyDuck.Weather;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.PluginHosting;

/// <summary>
/// Runs one plugin without a deck, reports what is wrong with it and saves pictures of what it shows. It uses no settings file,
/// and the plugin's data folder is a temporary one unless one is given. The plugin's own code really runs, but opening things is only reported.
/// </summary>
public static class PluginCheck
{
    public const string Usage =
        "Usage: --check-plugin <folder with plugin.json> [--pictures <folder>] [--press <key id>] [--press <page id>/<number>] [--action <setting>] "
        + "[--set <setting>=<value>] [--data <folder>] [--seconds <1 to 600>] [--refuse]\n"
        + "Bars of a page that takes them over are pressed with <page id>/bottom1 to bottom5 and <page id>/back.";

    private const string SampleWeather = """
        {"current":{"temperature_2m":41,"apparent_temperature":35,"relative_humidity_2m":48,"weather_code":2,"is_day":1,"wind_speed_10m":12,"wind_direction_10m":315},
        "daily":{"weather_code":[3,71],"temperature_2m_max":[52,38],"temperature_2m_min":[27,19],"precipitation_probability_max":[15,60],
        "sunrise":["2026-01-02T07:12","2026-01-03T07:12"],"sunset":["2026-01-02T16:44","2026-01-03T16:44"]}}
        """;

    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(10), AfterPress = TimeSpan.FromSeconds(1);

    /// <summary>Returns 0 if all is well, 1 if the plugin has problems, and 2 if the command is wrong.</summary>
    public static int Run(IReadOnlyList<string> arguments, TextWriter output)
    {
        string? folder = null, pictures = null, data = null;
        var watch = TimeSpan.FromSeconds(3);
        var refuse = false;
        var presses = new List<(bool IsAction, string Name)>();
        var values = new Dictionary<string, JsonElement>();
        for (var i = 0; i < arguments.Count; i++)
        {
            var value = arguments.ElementAtOrDefault(i + 1);
            switch (arguments[i])
            {
                case "--pictures" when value is not null:
                    pictures = value;
                    i++;
                    break;
                case "--press" when value is not null:
                    presses.Add((false, value));
                    i++;
                    break;
                case "--action" when value is not null:
                    presses.Add((true, value));
                    i++;
                    break;
                case "--refuse":
                    refuse = true;
                    break;
                case "--data" when value is not null:
                    data = value;
                    i++;
                    break;
                case "--seconds" when int.TryParse(value, out var seconds) && seconds is >= 1 and <= 600:
                    watch = TimeSpan.FromSeconds(seconds);
                    i++;
                    break;
                case "--set" when value?.IndexOf('=') is > 0 and { } at:
                    values[value[..at]] = ReadValue(value[(at + 1)..]);
                    i++;
                    break;
                case var other when !other.StartsWith("--") && folder is null:
                    folder = other;
                    break;
                default:
                    output.WriteLine($"Cannot use \"{arguments[i]}\". {Usage}");
                    return 2;
            }
        }

        if (folder is null)
        {
            output.WriteLine(Usage);
            return 2;
        }

        var problems = new List<string>();
        var write = TextWriter.Synchronized(output);
        try
        {
            Check(Path.GetFullPath(folder), pictures, data, watch, presses, new PluginSetup(true, values) { MayTakeOver = !refuse, MayHideHome = !refuse }, write, problems);
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            problems.Add(ex.Message);
        }

        foreach (var problem in problems)
        {
            write.WriteLine($"PROBLEM: {problem}");
        }

        write.WriteLine(problems.Count == 0 ? "OK: no problems found" : $"FAILED: {problems.Count} problem{(problems.Count == 1 ? "" : "s")}");
        return problems.Count == 0 ? 0 : 1;
    }

    private static void Check(
        string folder, string? pictures, string? dataFolder, TimeSpan watch, List<(bool IsAction, string Name)> presses,
        PluginSetup setup, TextWriter output, List<string> problems)
    {
        var file = Path.Combine(folder, PluginManifest.FileName);
        if (!File.Exists(file))
        {
            throw new FormatException($"there is no {PluginManifest.FileName} in {folder}");
        }

        var manifest = PluginManifest.Parse(File.ReadAllText(file));
        output.WriteLine($"Plugin: {manifest.Name} {manifest.Version} ({manifest.Id})");
        problems.AddRange(ProblemsIn(manifest));
        problems.AddRange(setup.Values.Keys.Where(name => manifest.Settings.All(s => s.Name != name)).Select(name => $"--set: there is no setting \"{name}\""));
        var dll = Path.Combine(folder, manifest.Entry);
        if (!File.Exists(dll))
        {
            throw new FormatException($"the \"entry\" {manifest.Entry} is not in {folder}. Build the plugin and check its output folder");
        }

        var data = dataFolder is null ? Directory.CreateTempSubdirectory("deck-plugin-check") : Directory.CreateDirectory(dataFolder);
        try
        {
            var navigator = new Navigator();
            navigator.SetPages([SettingsFile.HomePage, .. manifest.Pages.Select(page => PluginManager.PageName(manifest, page.Id))], SettingsFile.HomePage);
            void Log(string line) => output.WriteLine($"Log: {line}");
            var weather = new WeatherSource(
                address => Task.FromResult(address.Contains("geocoding") ? """{"results":[{"name":"Sample place","latitude":1,"longitude":2}]}""" : SampleWeather),
                TimeProvider.System, _ => { });
            var services = new PluginServices(
                new WindowsWithoutActions(new WindowsActions(Log), manifest.Apps, Log), weather, TimeProvider.System,
                (_, navigate) =>
                {
                    lock (navigator)
                    {
                        navigate(navigator);
                        output.WriteLine($"The deck would now show the page \"{navigator.Current}\"");
                    }
                },
                Log, () => false, data.FullName);
            var loader = new PluginLoader(dll);
            var session = new PluginSession(manifest, loader.Create, setup, new Theme(), services);
            var views = manifest.Keys.Concat(manifest.Pages).Select(view => view.Id).ToHashSet();

            // Everything counts as being on the deck, so that all repeated work runs.
            void RunFor(TimeSpan time, Func<bool>? until = null)
            {
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed < time && session.Error is null && until?.Invoke() != true)
                {
                    session.Tick(views);
                    Thread.Sleep(50);
                }
            }

            RunFor(StartLimit, () => manifest.Keys.All(key => session.Key(key.Id) is not null) && manifest.Pages.All(page => session.Page(page.Id) is not null));
            RunFor(watch);
            foreach (var (isAction, press) in presses)
            {
                if (session.Error is not null)
                {
                    break;
                }

                if (isAction)
                {
                    if (session.RunAction(press))
                    {
                        output.WriteLine($"Running the action \"{press}\"");
                        RunFor(AfterPress);
                    }
                    else
                    {
                        problems.Add($"--action: the plugin has no action \"{press}\". Call SetAction(\"{press}\", ...) in Start");
                    }

                    continue;
                }

                if (TileFor(session, press) is not { } tile)
                {
                    problems.Add($"--press: there is no tile \"{press}\"");
                    continue;
                }

                output.WriteLine($"Pressing \"{tile.Name}\"{(tile.Press is null ? ", which does nothing" : "")}");
                session.Press(tile);
                RunFor(AfterPress);
            }

            if (session.Error is { } error)
            {
                problems.Add($"the plugin stopped: {error}");
            }

            foreach (var key in manifest.Keys)
            {
                Show("key", key, session.Key(key.Id) is { } tile ? [tile] : null, "SetKey");
            }

            foreach (var page in manifest.Pages)
            {
                Show("page", page, session.Page(page.Id), "SetPage");
            }

            foreach (var page in manifest.Pages.Where(page => page.TakeOverReason is not null || page.HideHomeReason is not null))
            {
                ShowDeck(page);
            }

            foreach (var note in manifest.Settings.Where(setting => setting.Kind == SettingKind.Note))
            {
                output.WriteLine($"Note \"{note.Name}\": {session.Note(note.Name)}");
            }

            session.End();

            void ShowDeck(PluginView page)
            {
                foreach (var (what, reason) in new[] { ("replaces the user's bars", page.TakeOverReason), ("hides the Home key", page.HideHomeReason) })
                {
                    if (reason is not null)
                    {
                        output.WriteLine($"Page \"{page.Id}\" {what}{(setup.MayTakeOver ? "" : " (refused now)")}. The user sees this reason: {reason}");
                    }
                }

                var bars = session.Bars(page.Id);
                if (page.TakeOverReason is not null && setup.MayTakeOver && bars is not { BottomRow.Count: > 0 } and not { Back: not null })
                {
                    problems.Add($"the page \"{page.Id}\" declares \"takeOver\" but never calls SetBars(\"{page.Id}\", ...)");
                }

                if (pictures is null || session.Page(page.Id) is not { } tiles)
                {
                    return;
                }

                // All 15 keys. Places of the user's own keys are left empty.
                const int columns = 5, rows = 3;
                var deck = new DrawnTile?[columns * rows];
                for (var place = 0; place < (columns - 1) * (rows - 1); place++)
                {
                    deck[place / (columns - 1) * columns + 1 + place % (columns - 1)] = tiles.ElementAtOrDefault(place);
                }

                if (setup.MayTakeOver)
                {
                    deck[0] = bars?.Back;
                    deck[columns] = page.HideHomeReason is not null ? bars?.Home : null;
                    for (var place = 0; place < columns; place++)
                    {
                        deck[(rows - 1) * columns + place] = bars?.BottomRow.ElementAtOrDefault(place);
                    }
                }

                var picture = Path.Combine(Directory.CreateDirectory(pictures).FullName, $"deck-{page.Id}.png");
                Save(picture, deck, columns);
                output.WriteLine($"Picture: {picture}");
            }

            void Show(string kind, PluginView view, IReadOnlyList<DrawnTile>? tiles, string method)
            {
                if (tiles is null)
                {
                    problems.Add($"nothing was shown for the {kind} \"{view.Id}\". Call {method}(\"{view.Id}\", ...) in Start");
                    return;
                }

                const int places = 8;
                output.WriteLine($"{(kind == "key" ? "Key" : "Page")} \"{view.Id}\": {(tiles.Count == 0 ? "empty" : string.Join(", ", tiles.Select(tile => tile.Name)))}"
                    + (tiles.Count > places ? $" (more than {places}, so the last place turns the page)" : ""));
                if (pictures is not null && tiles.Count > 0)
                {
                    var picture = Path.Combine(Directory.CreateDirectory(pictures).FullName, $"{kind}-{view.Id}.png");
                    Save(picture, tiles, kind == "key" ? 1 : 4);
                    output.WriteLine($"Picture: {picture}");
                }
            }
        }
        finally
        {
            try
            {
                if (dataFolder is null)
                {
                    data.Delete(recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                output.WriteLine($"The temporary data folder could not be deleted: {data.FullName}");
            }
        }
    }

    /// <summary>Mistakes that the app itself would not stop at.</summary>
    private static IEnumerable<string> ProblemsIn(PluginManifest manifest)
    {
        if (manifest.Keys.Count == 0 && manifest.Apps.Count == 0)
        {
            yield return "\"keys\" is empty and there are no \"apps\", so the user cannot get to the plugin";
        }

        foreach (var (what, names) in new[]
        {
            ("key", manifest.Keys.Select(k => k.Id)), ("page", manifest.Pages.Select(p => p.Id)), ("setting", manifest.Settings.Select(s => s.Name)),
        })
        {
            foreach (var twice in names.GroupBy(name => name).Where(group => group.Count() > 1))
            {
                yield return $"there is more than one {what} \"{twice.Key}\"";
            }
        }

        foreach (var setting in manifest.Settings)
        {
            if (setting.Kind == SettingKind.Choice && setting.Options.Count == 0)
            {
                yield return $"the choice setting \"{setting.Name}\" has no \"options\"";
            }

            var wanted = setting.Kind switch
            {
                SettingKind.Number => "a number",
                SettingKind.Toggle => "true or false",
                SettingKind.Folders or SettingKind.Picks => "a list of texts",
                SettingKind.Action or SettingKind.Note => "left out",
                _ => "a text",
            };
            var fits = setting.Default is not { } value || (value.ValueKind, setting.Kind) switch
            {
                (JsonValueKind.Number, SettingKind.Number) => true,
                (JsonValueKind.True or JsonValueKind.False, SettingKind.Toggle) => true,
                (JsonValueKind.Array, SettingKind.Folders or SettingKind.Picks) => value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String),
                (JsonValueKind.String, SettingKind.Text or SettingKind.Pick) => true,
                (JsonValueKind.String, SettingKind.Choice) => setting.Options.Contains(value.GetString()!),
                _ => false,
            };
            if (!fits)
            {
                yield return $"the \"default\" of the setting \"{setting.Name}\" must be {wanted}{(setting.Kind == SettingKind.Choice ? " from its \"options\"" : "")}";
            }
        }
    }

    private static JsonElement ReadValue(string text)
    {
        try
        {
            return JsonDocument.Parse(text).RootElement.Clone();
        }
        catch (JsonException)
        {
            return JsonSerializer.SerializeToElement(text);
        }
    }

    private static DrawnTile? TileFor(PluginSession session, string press) => press.Split('/') is not [var page, var place] ? session.Key(press)
        : int.TryParse(place, out var at) ? session.Page(page)?.ElementAtOrDefault(at - 1)
        : place == "back" ? session.Bars(page)?.Back
        : place.StartsWith("bottom") && int.TryParse(place["bottom".Length..], out at) ? session.Bars(page)?.BottomRow.ElementAtOrDefault(at - 1)
        : null;

    private static void Save(string path, IReadOnlyList<DrawnTile?> tiles, int columns)
    {
        const int size = 144, gap = 16;
        var rows = columns == 1 ? 1 : Math.Max(2, (tiles.Count + columns - 1) / columns);
        using var sheet = new Bitmap(columns * (size + gap), rows * (size + gap));
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.DimGray);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            for (var i = 0; i < columns * rows; i++)
            {
                var place = new Rectangle(i % columns * (size + gap) + gap / 2, i / columns * (size + gap) + gap / 2, size, size);
                g.FillRectangle(Brushes.Black, place);
                if (i < tiles.Count && tiles[i] is { } tile)
                {
                    using var picture = Ui.ToBitmap(tile.Image);
                    g.DrawImage(picture, place);
                }
            }
        }

        sheet.Save(path);
    }

    /// <summary>Reads apps and icons from this PC, but only reports what would have been opened or pressed.</summary>
    private sealed class WindowsWithoutActions(IWindowsActions real, IReadOnlyList<string> apps, Action<string> log) : IWindowsActions
    {
        /// <summary>The plugin's first app counts as being in front all the time.</summary>
        public FrontWindow? ReadFront() => apps.Count == 0 ? null
            : FrontWindow.IsProgramName(apps[0]) ? new FrontWindow(1, apps[0], [], false)
            : new FrontWindow(1, null, [apps[0].Contains('!') ? apps[0] : apps[0] + "!App"], false);

        public bool IsOnScreen(nint window) => true;

        public SendKeysResult SendShortcut(KeyShortcut shortcut, nint window)
        {
            log($"it would press {shortcut.Text} in {apps[0]}");
            return SendKeysResult.Sent;
        }

        public void Open(string target, string arguments, bool newWindow) =>
            log($"it would open {target}{(arguments.Length > 0 ? $" {arguments}" : "")}{(newWindow ? " in a new window" : "")}");

        public void SendMediaKey(MediaAction action) => log($"it would press {action}");
        public AudioState? ReadAudio() => null;
        public void SetAudio(AudioState state) => log("it would change the volume");
        public void WatchForeground() => real.WatchForeground();
        public string? Find(string target) => real.Find(target);
        public Bitmap? ReadIcon(string target, int size) => real.ReadIcon(target, size);
        public AppInfo? ForegroundApp() => real.ForegroundApp();
        public IReadOnlyList<AppInfo> RunningApps() => real.RunningApps();
        public IReadOnlyList<AppInfo> PinnedApps() => real.PinnedApps();
        public IReadOnlyList<AppInfo> InstalledApps() => real.InstalledApps();
    }
}
