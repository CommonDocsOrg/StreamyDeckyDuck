using System.Text.Json.Nodes;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Tray;

/// <summary>A page the user can look at in the settings window.</summary>
/// <param name="Name">The page's name in the settings file.</param>
/// <param name="Plugin">Null for the user's own pages.</param>
/// <param name="List">The setting that a plugin's page shows, or null if the page cannot be arranged.</param>
public sealed record ArrangedPage(string Name, string Label, PluginManifest? Plugin = null, PluginSetting? List = null)
{
    public bool IsEditable => Plugin is null || List is not null;

    public override string ToString() => Plugin is null ? Label : IsEditable ? $"{Label} (plugin)" : $"{Label} (plugin, only to look at)";
}

/// <summary>Moves, adds and removes the keys of a page, with undo. The settings window shows it; nothing is saved here.</summary>
public sealed class KeyArranger(SettingsEditor editor, IReadOnlyList<PluginManifest> plugins)
{
    public const int Spots = SettingsEditor.KeysPerPage;

    private static readonly ArrangedPage Home = new(SettingsFile.HomePage, "Home");

    private readonly Stack<(ArrangedPage Page, Action Restore)> undo = new();
    private (ArrangedPage Page, int Spot)? typing; // one undo for a whole label, not for each letter

    public ArrangedPage Page { get; private set; } = Home;

    public IReadOnlyList<ArrangedPage> Pages =>
    [
        Home,
        .. editor.OtherPages.Select(name => new ArrangedPage(name, name)),
        .. plugins.SelectMany(plugin => plugin.Pages.Select(page => new ArrangedPage(
            PluginManager.PageName(plugin, page.Id), page.Label, plugin, plugin.Settings.FirstOrDefault(s => s.Name == page.List)))),
    ];

    /// <summary>What is on the page. Always 8, null where there is nothing. On a plugin's page these are items of its list.</summary>
    public IReadOnlyList<JsonNode?> Keys
    {
        get
        {
            if (Page.Plugin is null)
            {
                return editor.Keys(Page.Name);
            }

            var items = Items();
            return [.. Enumerable.Range(0, Spots).Select(i => items.ElementAtOrDefault(i))];
        }
    }

    public bool CanUndo => undo.Count > 0;

    public void Show(ArrangedPage page)
    {
        Page = page;
        typing = null;
    }

    /// <summary>Onto an empty spot the key moves, onto another key they swap. False if there is nothing to move.</summary>
    public bool Move(int from, int to)
    {
        var keys = Keys.ToList();
        if (!Page.IsEditable || from == to || keys[from] is not { } moved)
        {
            return false;
        }

        if (Page.Plugin is not null && keys[to] is null)
        {
            keys.RemoveAt(from); // a list has no gaps, so this goes to the end
            keys.Insert(keys.FindLastIndex(key => key is not null) + 1, moved);
        }
        else
        {
            (keys[from], keys[to]) = (keys[to], keys[from]);
        }

        Change(keys);
        return true;
    }

    /// <summary>Puts a key on a spot, in place of what is there. Returns why that cannot be done, or null.</summary>
    public string? Put(int spot, JsonObject key)
    {
        if (!Page.IsEditable)
        {
            return "The plugin decides what is on this page.";
        }

        JsonNode item = key;
        if (Page.List is { Kind: SettingKind.Picks })
        {
            return $"Choose what this page shows under Plugins > {Page.Plugin!.Name}.";
        }

        if (Page.List is not null)
        {
            var target = SettingsEditor.Text(key["open"]) ?? "";
            var isFolder = Directory.Exists(target)
                || (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && !target.StartsWith(InstalledApps.Folder, StringComparison.OrdinalIgnoreCase));
            if (!isFolder)
            {
                return "Only folders can go on this page.";
            }

            item = JsonValue.Create(target);
        }

        var keys = Keys.ToList();
        keys[spot] = item;
        Change(keys);
        return null;
    }

    public bool Remove(int spot)
    {
        var keys = Keys.ToList();
        if (!Page.IsEditable || keys[spot] is null)
        {
            return false;
        }

        keys[spot] = null;
        Change(keys);
        return true;
    }

    /// <summary>Sets an option such as "label" of the key on a spot. Null removes the option.</summary>
    public void SetOption(int spot, string name, JsonNode? value)
    {
        var keys = Keys.ToList();
        if (Page.Plugin is not null || keys[spot] is not JsonObject key)
        {
            return;
        }

        if (value is null)
        {
            key.Remove(name);
        }
        else
        {
            key[name] = value;
        }

        var stillTyping = name == "label" && typing == (Page, spot);
        Change(keys, remember: !stillTyping);
        typing = name == "label" ? (Page, spot) : null;
    }

    /// <summary>Adds an empty page and shows it. Returns why that cannot be done, or null.</summary>
    public string? AddPage(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.StartsWith(PluginManager.PagePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return "That name cannot be used.";
        }

        if (Pages.Any(page => page.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"There is already a page named {name}.";
        }

        var before = Page;
        editor.SetKeys(name, new JsonNode?[Spots]);
        undo.Push((before, () => editor.ForgetNewPage(name)));
        Show(new ArrangedPage(name, name));
        return null;
    }

    /// <summary>Takes back the last change, and shows the page it was on.</summary>
    public bool Undo()
    {
        if (!undo.TryPop(out var last))
        {
            return false;
        }

        last.Restore();
        Show(last.Page);
        return true;
    }

    /// <summary>After saving, a page that was added can no longer be taken back.</summary>
    public void Saved()
    {
        undo.Clear();
        typing = null;
    }

    private void Change(IReadOnlyList<JsonNode?> keys, bool remember = true)
    {
        var page = Page;
        typing = null;
        if (page.Plugin is null)
        {
            var before = editor.Keys(page.Name);
            editor.SetKeys(page.Name, keys);
            Remember(() => editor.SetKeys(page.Name, before));
        }
        else
        {
            var before = Items();
            SetItems(page, [.. keys.OfType<JsonNode>(), .. before.Skip(Spots)]);
            Remember(() => SetItems(page, before));
        }

        void Remember(Action restore)
        {
            if (remember)
            {
                undo.Push((page, restore));
            }
        }
    }

    private List<JsonNode?> Items()
    {
        if (Page.List is null)
        {
            return [];
        }

        var value = editor.PluginValue(Page.Plugin!.Id, Page.List.Name)
            ?? (Page.List.Default is { } standard ? JsonNode.Parse(standard.GetRawText()) : null);
        return [.. (value as JsonArray ?? []).Select(item => item?.DeepClone())];
    }

    private void SetItems(ArrangedPage page, IEnumerable<JsonNode?> items) =>
        editor.SetPluginValue(page.Plugin!.Id, page.List!.Name, new JsonArray([.. items.Select(item => item?.DeepClone())]));
}
