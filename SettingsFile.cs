using System.Text.Json;
using System.Text.RegularExpressions;
using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Weather;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck;

/// <summary>What keys need from the rest of the app.</summary>
public sealed record KeyServices(
    IWindowsActions Windows, Navigator Navigator, ClockWeather Weather, PluginManager Plugins, TimeProvider Time, Func<bool> IsMuted,
    AppTools Tools, HomeFade Fade);

/// <summary>The keys that could be set up, and a message for everything that was wrong. Empty keys are null.</summary>
public sealed record Settings(
    Theme Theme,
    string WeatherLocation,
    TemperatureUnit WeatherUnit,
    int? Brightness,
    IReadOnlyDictionary<string, PluginSetup> Plugins,
    IReadOnlyList<IKey?> LeftBar,
    IReadOnlyList<IKey?> BottomBar,
    IReadOnlyDictionary<string, IReadOnlyList<IKey?>> Pages,
    AppToolsSetup AppTools,
    IReadOnlyList<string> Problems)
{
    /// <summary>For pages of plugins that may replace the bars.</summary>
    internal IReadOnlyDictionary<string, Takeover> Takeovers { get; init; } = new Dictionary<string, Takeover>();
}

/// <summary>Turns the JSON settings into keys. A bad entry is reported and left empty; the rest still work.</summary>
public static partial class SettingsFile
{
    public const string FileName = "deck-settings.json";
    public const string SampleName = "deck-settings.sample.json";
    public const string HomePage = "home";
    public const int Version = 3;

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>
    /// Looks beside the program, then in the folders above it, so it works from the project folder too. Null if there is none.
    /// </summary>
    public static string? Find(string programFolder) =>
        FoldersFrom(programFolder).Select(folder => Path.Combine(folder, FileName)).FirstOrDefault(File.Exists);

    /// <summary>If there is no settings file yet, it is made from the sample, beside the outermost one.</summary>
    public static string FindOrCreate(string programFolder)
    {
        if (Find(programFolder) is { } existing)
        {
            return existing;
        }

        var place = FoldersFrom(programFolder).LastOrDefault(folder => File.Exists(Path.Combine(folder, SampleName)));
        var path = Path.Combine(place ?? programFolder, FileName);
        if (place is not null)
        {
            File.Copy(Path.Combine(place, SampleName), path, overwrite: false);
        }

        return path;
    }

    private static IEnumerable<string> FoldersFrom(string programFolder)
    {
        for (var folder = new DirectoryInfo(programFolder); folder is not null; folder = folder.Parent)
        {
            yield return folder.FullName;
        }
    }

    /// <exception cref="FormatException">The file as a whole cannot be used.</exception>
    public static Settings Parse(string json, int columns, int rows, KeyServices services)
    {
        using var document = ParseJson(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("The file must start with { and end with }");
        }

        return new Reader(columns, rows, services).Read(new Entry(document.RootElement));
    }

    private static JsonDocument ParseJson(string json)
    {
        try
        {
            return JsonDocument.Parse(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            var hint = ex.Message.Contains("escapable") ? @" In paths, write \\ instead of \." : "";
            throw new FormatException($"Not valid JSON near line {ex.LineNumber + 1}.{hint}", ex);
        }
    }

    private sealed class Reader(int columns, int rows, KeyServices services)
    {
        private readonly List<string> problems = [];
        private Theme theme = new();
        private GestureTimes gestures = GestureTimes.Default;
        private HashSet<string> pageNames = [];

        public Settings Read(Entry file)
        {
            if (file.Element("pages") is not { ValueKind: JsonValueKind.Array } pageList)
            {
                throw new FormatException("The file needs a \"pages\" list. See readme.md for the layout");
            }

            theme = ReadTheme(file.Section("colors", problems));
            gestures = ReadGestures(file.Section("gestures", problems));
            var (location, unit) = ReadWeather(file.Section("weather", problems));
            int? brightness = null;
            Try("The file", () => brightness = file.Whole("brightness", 1, 100));
            _ = file.Element("version");
            var plugins = ReadPlugins(file.Section("plugins", problems));

            // Names first, so that pages can link to pages further down.
            var pages = new List<(string Name, Entry Page)>();
            foreach (var element in pageList.EnumerateArray())
            {
                var where = $"Page {pages.Count + 1}";
                try
                {
                    var page = new Entry(element);
                    var name = page.Text("name") ?? throw new FormatException("\"name\" is missing");
                    if (name.StartsWith(PluginManager.PagePrefix))
                    {
                        throw new FormatException($"names starting with \"{PluginManager.PagePrefix}\" are for plugins");
                    }

                    if (!pageNames.Add(name))
                    {
                        throw new FormatException($"there is already a page named \"{name}\"");
                    }

                    pages.Add((name, page));
                }
                catch (FormatException ex)
                {
                    problems.Add($"{where} skipped: {ex.Message}");
                }
            }

            if (!pageNames.Contains(HomePage))
            {
                throw new FormatException($"There must be a page named \"{HomePage}\"");
            }

            pageNames.UnionWith(services.Plugins.Plugins.SelectMany(p => p.Manifest.Pages.Select(page => PluginManager.PageName(p.Manifest, page.Id))));
            var left = ReadKeys(file, "leftBar", "leftBar", rows);
            var bottom = ReadKeys(file, "bottomBar", "bottomBar", columns - 1);
            var grids = pages.ToDictionary(
                p => p.Name,
                IReadOnlyList<IKey?> (p) => ReadKeys(p.Page, "keys", $"Page \"{p.Name}\"", (columns - 1) * (rows - 1)));
            foreach (var (name, page) in pages)
            {
                ReportUnused(page, $"Page \"{name}\"");
            }

            var tools = ReadAppTools(file.Section("appTools", problems));
            if (!left.Concat(bottom).OfType<HomeKey>().Any())
            {
                // There must always be a way out of a page.
                foreach (var plugin in services.Plugins.Plugins.Where(p => p.Manifest.Pages.Any(page => page.TakeOverReason is not null || page.HideHomeReason is not null)))
                {
                    problems.Add($"There is no Home key on the bars, so {plugin.Manifest.Name} may not replace any of their keys");
                    plugins[plugin.Manifest.Id] = (plugins.GetValueOrDefault(plugin.Manifest.Id) ?? PluginSetup.Default) with { MayTakeOver = false, MayHideHome = false };
                }
            }

            var takeovers = new Dictionary<string, Takeover>();
            foreach (var plugin in services.Plugins.Plugins)
            {
                foreach (var page in plugin.Manifest.Pages)
                {
                    if (page.TakeOverReason is not null || page.HideHomeReason is not null)
                    {
                        takeovers[PluginManager.PageName(plugin.Manifest, page.Id)] = new Takeover(plugin, page, columns);
                    }

                    var position = new PluginPageKey.Position();
                    var places = (columns - 1) * (rows - 1);
                    grids[PluginManager.PageName(plugin.Manifest, page.Id)] =
                        [.. Enumerable.Range(0, places).Select(place => new PluginPageKey(plugin, page, position, place, places, theme))];
                }
            }

            ReportUnused(file, "The file");
            return new Settings(theme, location, unit, brightness, plugins, left, bottom, grids, tools, problems) { Takeovers = takeovers };
        }

        private IReadOnlyList<IKey?> ReadKeys(Entry owner, string property, string where, int places)
        {
            var keys = new IKey?[places];
            if (owner.Element(property) is not { ValueKind: JsonValueKind.Array } list)
            {
                problems.Add($"{where}: the \"{property}\" list is missing, so these keys are empty");
                return keys;
            }

            if (list.GetArrayLength() > places)
            {
                problems.Add($"{where} has {list.GetArrayLength()} keys but there is room for {places}, so the last ones are left out");
            }

            var place = 0;
            foreach (var element in list.EnumerateArray().Take(places))
            {
                var key = $"{where}, key {place + 1}";
                try
                {
                    var entry = new Entry(element);
                    keys[place] = CreateKey(entry, warning => problems.Add($"{key}: {warning}"));
                    ReportUnused(entry, key);
                }
                catch (FormatException ex)
                {
                    problems.Add($"{key} is left empty: {ex.Message}");
                }

                place++;
            }

            return keys;
        }

        private void ReportUnused(Entry entry, string where)
        {
            foreach (var name in entry.UnusedNames())
            {
                problems.Add($"{where}: \"{name}\" is not a setting here, so it is ignored");
            }
        }

        private Theme ReadTheme(Entry colours)
        {
            var result = new Theme();
            foreach (var property in typeof(Theme).GetProperties().Where(p => p.PropertyType == typeof(Color)))
            {
                var name = char.ToLowerInvariant(property.Name[0]) + property.Name[1..];
                Try("colors", () =>
                {
                    if (colours.Text(name) is { } text)
                    {
                        property.SetValue(result, ColourPattern().IsMatch(text)
                            ? ColorTranslator.FromHtml(text)
                            : throw new FormatException($"\"{name}\" must look like \"#FF2EC4\""));
                    }
                });
            }

            ReportUnused(colours, "colors");
            return result;
        }

        private GestureTimes ReadGestures(Entry entry)
        {
            var result = GestureTimes.Default;
            Try("gestures", () => result = result with { Hold = entry.Milliseconds("holdMs") ?? result.Hold });
            Try("gestures", () => result = result with { DoubleTap = entry.Milliseconds("doubleTapMs") ?? result.DoubleTap });
            ReportUnused(entry, "gestures");
            return result;
        }

        private (string Location, TemperatureUnit Unit) ReadWeather(Entry entry)
        {
            var location = "";
            var unit = TemperatureUnit.Fahrenheit;
            Try("weather", () => location = entry.Text("location")?.Trim() ?? "");
            Try("weather", () =>
            {
                unit = entry.Text("unit")?.ToLowerInvariant() switch
                {
                    null or "fahrenheit" => TemperatureUnit.Fahrenheit,
                    "celsius" => TemperatureUnit.Celsius,
                    _ => throw new FormatException("\"unit\" must be fahrenheit or celsius"),
                };
            });
            ReportUnused(entry, "weather");
            return (location, unit);
        }

        private Dictionary<string, PluginSetup> ReadPlugins(Entry entry)
        {
            var result = new Dictionary<string, PluginSetup>();
            foreach (var plugin in services.Plugins.Plugins)
            {
                var where = $"plugins, {plugin.Manifest.Id}";
                try
                {
                    var setup = entry.Section(plugin.Manifest.Id, problems);
                    result[plugin.Manifest.Id] = new PluginSetup(setup.Flag("enabled", true), setup.Section("settings", problems).Values())
                    {
                        OpenWithApp = setup.Element("openWithApp") is null ? null : setup.Flag("openWithApp"),
                        MayTakeOver = setup.Flag("mayTakeOver", true),
                        MayHideHome = setup.Flag("mayHideHome", true),
                    };
                    ReportUnused(setup, where);
                }
                catch (FormatException ex)
                {
                    problems.Add($"{where}: {ex.Message}. Using the default");
                }
            }

            foreach (var id in entry.UnusedNames())
            {
                problems.Add($"The plugin \"{id}\" has settings but is not installed");
            }

            return result;
        }

        private AppToolsSetup ReadAppTools(Entry entry)
        {
            var result = AppToolsSetup.Default;
            Try("appTools", () => result = result with { Open = entry.Flag("open") });
            Try("appTools", () => result = result with { Prefer = entry.Texts("prefer") });
            ReportUnused(entry, "appTools");
            return result;
        }

        private void Try(string where, Action read)
        {
            try
            {
                read();
            }
            catch (FormatException ex)
            {
                problems.Add($"{where}: {ex.Message}. Using the default");
            }
        }

        private IKey? CreateKey(Entry entry, Action<string> warn)
        {
            const string types = "app, page, plugin, media, clock, back, home or empty";
            var type = entry.Text("type") ?? throw new FormatException($"\"type\" is missing. Use {types}");
            switch (type.ToLowerInvariant())
            {
                case "empty":
                    return null;

                case "back":
                    return new BackKey(services.Navigator, theme);

                case "home":
                    return new HomeKey(services.Tools, services.Fade, gestures, services.Windows, services.Time, theme);

                case "clock":
                    var format = entry.Text("format") ?? ClockKey.DefaultFormat;
                    var opens = entry.Text("page");
                    if (opens is not null && !pageNames.Contains(opens))
                    {
                        warn($"there is no page named \"{opens}\", so pressing the clock does nothing");
                        opens = null;
                    }

                    try
                    {
                        return new ClockKey(format, services.Time, services.Weather, opens, services.Navigator, theme);
                    }
                    catch (FormatException)
                    {
                        throw new FormatException($"\"{format}\" is not a valid time format");
                    }

                case "media":
                    return new MediaKey(
                        Action(entry, "action") ?? throw new FormatException("\"action\" is missing"),
                        Action(entry, "hold"),
                        Action(entry, "doubleTap"),
                        gestures, services.Windows, services.Time, services.IsMuted, theme);

                case "page":
                    var page = entry.Text("page") ?? throw new FormatException("\"page\" is missing. Give the name of the page to open");
                    if (!pageNames.Contains(page))
                    {
                        throw new FormatException($"there is no page named \"{page}\"");
                    }

                    return new PageKey(page, entry.Text("label") ?? page, entry.Text("icon"), services.Navigator, services.Windows, theme);

                case "plugin":
                    var id = entry.Text("plugin") ?? throw new FormatException("\"plugin\" is missing. Give the id of the plugin");
                    var plugin = services.Plugins.Find(id) ?? throw new FormatException($"the plugin \"{id}\" is not installed");
                    var name = entry.Text("key") ?? plugin.Manifest.Keys.FirstOrDefault()?.Id;
                    var view = plugin.Manifest.Keys.FirstOrDefault(k => k.Id == name)
                        ?? throw new FormatException($"the plugin \"{id}\" has no key \"{name}\"");
                    return new PluginKey(plugin, view, theme);

                case "app":
                    var target = entry.Text("open");
                    if (string.IsNullOrWhiteSpace(target))
                    {
                        throw new FormatException("\"open\" is missing. Give the app, file, folder or link to open");
                    }

                    if (target.Any(char.IsControl))
                    {
                        // "C:\temp" is valid JSON, but means C:<tab>emp.
                        throw new FormatException(@"""open"" has a single \ in it. In paths, write \\ instead of \");
                    }

                    if (services.Windows.Find(target) is null)
                    {
                        warn($"\"{target}\" was not found, so pressing the key will do nothing until it exists");
                    }

                    return new AppKey(
                        target, entry.Text("arguments") ?? "", entry.Text("label") ?? "", entry.Flag("newWindow"), services.Windows, theme);

                default:
                    throw new FormatException($"\"{type}\" is not a known type. Use {types}");
            }
        }

        private static MediaAction? Action(Entry entry, string property)
        {
            if (entry.Text(property) is not { } text)
            {
                return null;
            }

            // Enum.TryParse would also accept numbers.
            foreach (var action in Enum.GetValues<MediaAction>())
            {
                if (string.Equals(action.ToString(), text, StringComparison.OrdinalIgnoreCase))
                {
                    return action;
                }
            }

            throw new FormatException(
                $"\"{property}\" is \"{text}\". Use playPause, next, previous, volumeUp, volumeDown, mute or muteOn");
        }
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColourPattern();

    /// <summary>One { } of the file. Names are matched in any case, and it remembers which were read.</summary>
    private sealed class Entry
    {
        private readonly Dictionary<string, JsonElement> values = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);

        public Entry(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("it should look like { \"type\": \"clock\" }");
            }

            foreach (var property in element.EnumerateObject())
            {
                values[property.Name] = property.Value;
            }
        }

        public JsonElement? Element(string name)
        {
            used.Add(name);
            return values.TryGetValue(name, out var value) ? value : null;
        }

        /// <summary>A nested { }, or an empty one if it is missing.</summary>
        public Entry Section(string name, List<string> problems)
        {
            if (Element(name) is { } value)
            {
                if (value.ValueKind == JsonValueKind.Object)
                {
                    return new Entry(value);
                }

                problems.Add($"\"{name}\" must be inside {{ }}, so the defaults are used");
            }

            return new Entry(JsonElement.Parse("{}"));
        }

        /// <summary>Everything in it, still usable after the file is closed.</summary>
        public IReadOnlyDictionary<string, JsonElement> Values()
        {
            used.UnionWith(values.Keys);
            return values.ToDictionary(pair => pair.Key, pair => pair.Value.Clone());
        }

        public bool Flag(string name, bool fallback = false) => Element(name) switch
        {
            null => fallback,
            { ValueKind: JsonValueKind.False } => false,
            { ValueKind: JsonValueKind.True } => true,
            _ => throw new FormatException($"\"{name}\" must be true or false, without quotes"),
        };

        public int? Whole(string name, int min, int max) => Element(name) switch
        {
            null => null,
            { ValueKind: JsonValueKind.Number } value when value.TryGetInt32(out var number) && number >= min && number <= max => number,
            _ => throw new FormatException($"\"{name}\" must be a whole number from {min} to {max}"),
        };

        public TimeSpan? Milliseconds(string name) => Whole(name, 100, 5000) is { } ms ? TimeSpan.FromMilliseconds(ms) : null;

        public string? Text(string name)
        {
            used.Add(name);
            if (!values.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            return value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : throw new FormatException($"\"{name}\" must be text in quotes");
        }

        public IReadOnlyList<string> Texts(string name) => Element(name) switch
        {
            null => [],
            { ValueKind: JsonValueKind.Array } list when list.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String) =>
                [.. list.EnumerateArray().Select(item => item.GetString()!)],
            _ => throw new FormatException($"\"{name}\" must be a list of texts"),
        };

        public IEnumerable<string> UnusedNames() => values.Keys.Where(name => !used.Contains(name));
    }
}
