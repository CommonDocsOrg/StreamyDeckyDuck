using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamyDeckyDuck;

/// <summary>Reads and writes the settings file as plain JSON, so that anything the app does not know stays in it.</summary>
public static class SettingsJson
{
    private static readonly JsonDocumentOptions ReadOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keeps "Café" and "&" readable
    };

    /// <summary>Null if the file is not a JSON object.</summary>
    public static JsonObject? Read(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path), documentOptions: ReadOptions) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Replaces the file in one step, so that it is never half written. Comments are lost.</summary>
    public static void Write(string path, JsonObject settings)
    {
        var temporary = path + ".new";
        File.WriteAllText(temporary, settings.ToJsonString(WriteOptions));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Copies the file beside itself and returns the name of the copy.</summary>
    public static string BackUp(string path, DateTimeOffset now)
    {
        var backup = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(path))!,
            $"{Path.GetFileNameWithoutExtension(path)}.backup-{now:yyyy-MM-dd-HHmmss}.json");
        File.Copy(path, backup, overwrite: false);
        return Path.GetFileName(backup);
    }
}

/// <summary>Brings a settings file from before plugins up to date.</summary>
public static class SettingsMigration
{
    /// <summary>Returns the name of the backup, or null if there was nothing to do.</summary>
    public static string? Migrate(string path, DateTimeOffset now)
    {
        if (SettingsJson.Read(path) is not { } file || file.ContainsKey("version") || file["pages"] is not JsonArray)
        {
            return null; // current, or something the parser will explain
        }

        var updated = Update(file);
        var backup = SettingsJson.BackUp(path, now);
        SettingsJson.Write(path, updated);
        return backup;
    }

    /// <summary>
    /// The "folders" page becomes the Favorite Folders plugin, the Notepad placeholder becomes the Weather plugin,
    /// and the clock opens the weather. Everything else stays as it is.
    /// </summary>
    public static JsonObject Update(JsonObject old)
    {
        var file = new JsonObject { ["version"] = SettingsFile.Version };
        foreach (var (name, value) in old)
        {
            file[name] = value?.DeepClone();
        }

        var plugins = file["plugins"] as JsonObject ?? [];
        file["plugins"] = plugins;
        var pages = (JsonArray)file["pages"]!;

        if (pages.OfType<JsonObject>().FirstOrDefault(p => Text(p, "name") == "folders") is { } folders
            && folders["keys"] is JsonArray places
            && places.All(k => k is JsonObject key && Text(key, "type") == "app" && Text(key, "open") is not null))
        {
            plugins["favorite-folders"] = new JsonObject
            {
                ["enabled"] = true,
                ["settings"] = new JsonObject { ["folders"] = new JsonArray([.. places.Select(k => JsonValue.Create(Text(k!, "open")))]) },
            };
            pages.Remove(folders);
            ReplaceKeys(pages, key => Text(key, "type") == "page" && Text(key, "page") == "folders", "favorite-folders");
        }

        var weather = new JsonObject
        {
            ["location"] = file["weather"]?["location"]?.DeepClone() ?? "",
            ["unit"] = file["weather"]?["unit"]?.DeepClone() ?? "fahrenheit",
        };
        plugins["weather"] = new JsonObject { ["enabled"] = true, ["settings"] = weather };
        ReplaceKeys(pages, key => Text(key, "open")?.Contains("Microsoft.WindowsNotepad") == true, "weather");
        foreach (var clock in (file["leftBar"] as JsonArray ?? []).OfType<JsonObject>().Where(key => Text(key, "type") == "clock"))
        {
            clock["page"] ??= "plugin:weather";
        }

        return file;
    }

    private static void ReplaceKeys(JsonArray pages, Func<JsonObject, bool> matches, string plugin)
    {
        foreach (var keys in pages.OfType<JsonObject>().Select(page => page["keys"]).OfType<JsonArray>())
        {
            for (var i = 0; i < keys.Count; i++)
            {
                if (keys[i] is JsonObject key && matches(key))
                {
                    keys[i] = new JsonObject { ["type"] = "plugin", ["plugin"] = plugin, ["key"] = "open" };
                }
            }
        }
    }

    private static string? Text(JsonNode owner, string name) =>
        owner[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
