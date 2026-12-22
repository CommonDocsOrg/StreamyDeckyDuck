using System.Text.Json;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.PluginHosting;

public enum SettingKind
{
    Text,
    Number,
    Choice,
    Toggle,

    /// <summary>A list of folders.</summary>
    Folders,

    /// <summary>Items picked and ordered from a list that the plugin supplies while it runs.</summary>
    Picks,

    /// <summary>One item from such a list, or nothing.</summary>
    Pick,

    /// <summary>A button that makes the plugin do something at once. It has no value.</summary>
    Action,

    /// <summary>Text that the plugin can change while it runs. It has no value.</summary>
    Note,
}

public sealed record PluginSetting(
    string Name, string Label, SettingKind Kind, JsonElement? Default, IReadOnlyList<string> Options, double Min, double Max,
    string Confirm);

/// <summary>A key or page the plugin offers.</summary>
/// <param name="List">For a page with one tile for each item of a "folders" or "picks" setting: that setting, so that the user can arrange the page.</param>
public sealed record PluginView(string Id, string Label, string? List = null);

/// <summary>plugin.json: what a plugin is and offers. Reading it runs none of the plugin's code.</summary>
public sealed record PluginManifest(
    string Id, string Name, string Version, string Description, string Entry,
    IReadOnlyList<PluginView> Keys, IReadOnlyList<PluginView> Pages, IReadOnlyList<PluginSetting> Settings)
{
    public const string FileName = "plugin.json";

    private static readonly JsonDocumentOptions Options = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <exception cref="FormatException">The manifest cannot be used.</exception>
    public static PluginManifest Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, Options);
            var root = document.RootElement;
            var contract = root.TryGetProperty("contract", out var number) ? number.GetInt32() : 0;
            if (contract != DeckPlugin.ContractVersion)
            {
                throw new FormatException($"it is made for contract {contract}, but this app has {DeckPlugin.ContractVersion}");
            }

            var id = Text(root, "id");
            if (id.Length == 0 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                throw new FormatException("\"id\" may only have letters, digits and -");
            }

            var entry = Text(root, "entry");
            if (entry != Path.GetFileName(entry))
            {
                throw new FormatException("\"entry\" must be a file in the plugin's own folder");
            }

            var settings = List(root, "settings", Setting);
            var pages = List(root, "pages", View);
            if (pages.FirstOrDefault(page => page.List is not null && !settings.Any(s => s.Name == page.List && s.Kind is SettingKind.Folders or SettingKind.Picks)) is { } odd)
            {
                throw new FormatException($"the \"list\" of page \"{odd.Id}\" must be a folders or picks setting");
            }

            return new PluginManifest(
                id, Text(root, "name"), Text(root, "version"), Text(root, "description", ""), entry,
                List(root, "keys", View), pages, settings);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new FormatException($"{FileName} is not valid: {ex.Message}", ex);
        }
    }

    private static PluginView View(JsonElement view) => new(
        Text(view, "id"), Text(view, "label"), view.TryGetProperty("list", out var list) ? list.GetString() : null);

    private static PluginSetting Setting(JsonElement setting)
    {
        var type = Text(setting, "type");
        if (!Enum.TryParse<SettingKind>(type, ignoreCase: true, out var kind) || int.TryParse(type, out _))
        {
            throw new FormatException($"\"{type}\" is not a type of setting. Use text, number, choice, toggle, folders, pick, picks, action or note");
        }

        return new PluginSetting(
            Text(setting, "name"), Text(setting, "label"), kind,
            setting.TryGetProperty("default", out var value) ? value.Clone() : null,
            List(setting, "options", option => option.GetString()!),
            setting.TryGetProperty("min", out var min) ? min.GetDouble() : 0,
            setting.TryGetProperty("max", out var max) ? max.GetDouble() : 100,
            Text(setting, "confirm", ""));
    }

    private static string Text(JsonElement owner, string name, string? fallback = null) =>
        owner.TryGetProperty(name, out var value) ? value.GetString()! : fallback ?? throw new FormatException($"\"{name}\" is missing");

    private static IReadOnlyList<T> List<T>(JsonElement owner, string name, Func<JsonElement, T> read) =>
        owner.TryGetProperty(name, out var list) ? [.. list.EnumerateArray().Select(read)] : [];
}
