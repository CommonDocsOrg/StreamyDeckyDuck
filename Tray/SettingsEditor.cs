using System.Text.Json;
using System.Text.Json.Nodes;
using StreamyDeckyDuck.Keys;

namespace StreamyDeckyDuck.Tray;

/// <summary>
/// The settings file as the settings window changes it. Saving reads the file again and makes only the changes
/// made here, so everything else in it stays, including what this app does not know.
/// </summary>
public sealed class SettingsEditor
{
    public const int KeysPerPage = 8;

    private readonly string path;
    private readonly JsonObject file;
    private JsonNode saved;
    private readonly Dictionary<string, Action<JsonObject>> changes = [];

    /// <exception cref="FormatException">The file cannot be used.</exception>
    public SettingsEditor(string path)
    {
        this.path = path;
        file = Read();
        saved = file.DeepClone();
    }

    /// <summary>False again when everything has been undone.</summary>
    public bool HasChanges => changes.Count > 0 && !JsonNode.DeepEquals(file, saved);

    /// <summary>The settings as they would be saved.</summary>
    public string Json => file.ToJsonString();

    /// <summary>Null leaves the deck's brightness alone.</summary>
    public int? Brightness
    {
        get => Whole(file["brightness"]);
        set => Change("brightness", f => f["brightness"] = value, f => f.Remove("brightness"), value is null);
    }

    public int HoldMs
    {
        get => Whole(file["gestures"]?["holdMs"]) ?? (int)GestureTimes.Default.Hold.TotalMilliseconds;
        set => Change("holdMs", f => Section(f, "gestures")["holdMs"] = value);
    }

    public int DoubleTapMs
    {
        get => Whole(file["gestures"]?["doubleTapMs"]) ?? (int)GestureTimes.Default.DoubleTap.TotalMilliseconds;
        set => Change("doubleTapMs", f => Section(f, "gestures")["doubleTapMs"] = value);
    }

    public string ClockLocation
    {
        get => Text(file["weather"]?["location"]) ?? "";
        set => Change("location", f => Section(f, "weather")["location"] = value);
    }

    /// <summary>fahrenheit or celsius</summary>
    public string ClockUnit
    {
        get => Text(file["weather"]?["unit"]) ?? "fahrenheit";
        set => Change("unit", f => Section(f, "weather")["unit"] = value);
    }

    /// <summary>Names of the user's own pages, without Home.</summary>
    public IReadOnlyList<string> OtherPages =>
        [.. Pages(file).Select(page => Text(page["name"])).OfType<string>().Where(name => name != SettingsFile.HomePage)];

    /// <summary>The keys of a page. Always 8, null where there is no key.</summary>
    public IReadOnlyList<JsonNode?> Keys(string page)
    {
        var keys = FindPage(file, page)?["keys"] as JsonArray ?? [];
        return [.. Enumerable.Range(0, KeysPerPage).Select(i => i < keys.Count && !IsEmpty(keys[i]) ? keys[i]?.DeepClone() : null)];
    }

    /// <summary>Also adds the page if there is none with that name.</summary>
    public void SetKeys(string page, IReadOnlyList<JsonNode?> value) => Change(PageChange(page), f =>
    {
        if (FindPage(f, page) is not { } owner)
        {
            owner = new JsonObject { ["name"] = page };
            ((JsonArray)f["pages"]!).Add(owner);
        }

        var extra = (owner["keys"] as JsonArray ?? []).Skip(KeysPerPage).Select(key => key?.DeepClone()).ToList(); // ignored by the deck, but not ours to delete
        var used = extra.Count > 0 ? KeysPerPage : value.ToList().FindLastIndex(key => key is not null) + 1;
        owner["keys"] = new JsonArray([.. value.Take(used).Select(key => key?.DeepClone() ?? new JsonObject { ["type"] = "empty" }), .. extra]);
    });

    /// <summary>Takes back adding a page that has not been saved.</summary>
    public void ForgetNewPage(string page)
    {
        ((JsonArray)file["pages"]!).Remove(FindPage(file, page));
        changes.Remove(PageChange(page));
    }

    private static string PageChange(string page) => $"page {page}";

    public bool IsPluginEnabled(string id) => file["plugins"]?[id]?["enabled"] is not JsonValue value || !value.TryGetValue<bool>(out var on) || on;

    public void SetPluginEnabled(string id, bool enabled) =>
        Change($"plugin {id}", f => Section(Section(f, "plugins"), id)["enabled"] = enabled);

    /// <summary>Open the tools of the app in front without a press.</summary>
    public bool OpenAppTools
    {
        get => Flag(file["appTools"]?["open"]) ?? false;
        set => Change("open app tools", f => Section(f, "appTools")["open"] = value);
    }

    /// <summary>Plugin ids: which is used first if several have tools for an app.</summary>
    public IReadOnlyList<string> PreferredTools
    {
        get => [.. (file["appTools"]?["prefer"] as JsonArray ?? []).Select(Text).OfType<string>()];
        set => Change("preferred app tools", f => Section(f, "appTools")["prefer"] = new JsonArray([.. value.Select(id => JsonValue.Create(id))]));
    }

    /// <summary>"openWithApp", "mayTakeOver" or "mayHideHome" of a plugin. Null if it is not set.</summary>
    public bool? PluginFlag(string id, string name) => Flag(file["plugins"]?[id]?[name]);

    public void SetPluginFlag(string id, string name, bool? value) =>
        Change($"plugin {id} {name}", f => Section(Section(f, "plugins"), id)[name] = value, f => (f["plugins"]?[id] as JsonObject)?.Remove(name), value is null);

    private static bool? Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var on) ? on : null;

    /// <summary>What the user set, or null.</summary>
    public JsonNode? PluginValue(string id, string setting) => file["plugins"]?[id]?["settings"]?[setting];

    public void SetPluginValue(string id, string setting, JsonNode value) =>
        Change($"plugin {id} {setting}", f => Section(Section(Section(f, "plugins"), id), "settings")[setting] = value.DeepClone());

    /// <exception cref="FormatException">The file has been broken since it was opened.</exception>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public void Save()
    {
        var latest = Read();
        foreach (var change in changes.Values)
        {
            change(latest);
        }

        SettingsJson.Write(path, latest);
        changes.Clear();
        saved = file.DeepClone();
    }

    private JsonObject Read()
    {
        if (SettingsJson.Read(path) is not { } read)
        {
            throw new FormatException($"{path} is not valid JSON. Fix it in a text editor first; the log says where the mistake is.");
        }

        if (Pages(read).All(page => Text(page["name"]) != SettingsFile.HomePage))
        {
            throw new FormatException($"{path} has no page named \"{SettingsFile.HomePage}\".");
        }

        return read;
    }

    private void Change(string what, Action<JsonObject> change)
    {
        change(file);
        changes[what] = change; // the last change of a setting is enough
    }

    private void Change(string what, Action<JsonObject> set, Action<JsonObject> remove, bool useRemove) => Change(what, useRemove ? remove : set);

    private static IEnumerable<JsonObject> Pages(JsonObject owner) => (owner["pages"] as JsonArray ?? []).OfType<JsonObject>();

    private static JsonObject? FindPage(JsonObject owner, string name) => Pages(owner).FirstOrDefault(page => Text(page["name"]) == name);

    private static JsonObject Section(JsonObject owner, string name)
    {
        if (owner[name] is not JsonObject section)
        {
            owner[name] = section = [];
        }

        return section;
    }

    private static bool IsEmpty(JsonNode? key) => key is null || (key is JsonObject entry && Text(entry["type"]) == "empty");

    internal static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int? Whole(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<int>(out var number) ? number : null;
}
