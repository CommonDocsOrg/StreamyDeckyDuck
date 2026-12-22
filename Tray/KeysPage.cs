using System.Text.Json.Nodes;
using StreamyDeckyDuck.Keys;
using StreamyDeckyDuck.PluginHosting;
using StreamyDeckyDuck.Plugins;
using StreamyDeckyDuck.Windows;

namespace StreamyDeckyDuck.Tray;

/// <summary>Something in the list of what can be added. Making the key may ask the user for more.</summary>
internal sealed record PaletteEntry(string Name, string Kind, Func<JsonObject?> CreateKey, Func<int, Bitmap?>? Picture = null);

/// <summary>The settings tab with the picture of the deck, what can be added to it, and the options of the selected key.</summary>
internal sealed class KeysPage : Panel
{
    private readonly Ui ui;
    private readonly DeckController controller;
    private readonly SettingsEditor editor;
    private readonly Action<string> say;
    private readonly KeyArranger arranger;
    private readonly DeckView deck;
    private readonly ComboBox pages;
    private readonly Label note;
    private readonly Label selectedName;
    private readonly TextBox label;
    private readonly CheckBox newWindow;
    private readonly Button undo;
    private readonly TextBox search;
    private readonly ListBox palette;
    private readonly Dictionary<PaletteEntry, Bitmap?> pictures = [];
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 1000 };
    private IReadOnlyList<PaletteEntry> apps = [];
    private IReadOnlyList<IKey?> shown = [];
    private string[] shownContent = [];
    private bool showing; // while filling in controls, their events are not the user's
    private object? dragged; // an int for a spot, or a PaletteEntry
    private bool escaped;

    public KeysPage(Ui ui, DeckController controller, SettingsEditor editor, Action<string> say)
    {
        this.ui = ui;
        this.controller = controller;
        this.editor = editor;
        this.say = say;
        arranger = new KeyArranger(editor, [.. controller.Plugins.Plugins.Select(plugin => plugin.Manifest)]);
        Dock = DockStyle.Fill;
        BackColor = ui.Back;

        deck = new DeckView(ui)
        {
            DragStarted = spot =>
            {
                if (arranger.Keys[spot] is not null)
                {
                    DragSpot(spot);
                }
            },
            DescribeDrop = DescribeDrop,
            Dropped = Drop,
            SelectionChanged = ShowSelected,
            MoveWanted = Move,
            RemoveWanted = Remove,
        };

        pages = ui.Choice([], "", _ => { });
        pages.Width = 260;
        pages.AccessibleName = "Page";
        pages.SelectedIndexChanged += (_, _) =>
        {
            if (!showing)
            {
                arranger.Show((ArrangedPage)pages.SelectedItem!);
                ShowKeys();
                deck.Select(0);
            }
        };
        note = ui.Note("");
        note.MaximumSize = new Size(470, 0);
        note.MinimumSize = new Size(470, 40);
        selectedName = ui.Note("");
        label = ui.TextBox("", text => SetOption("label", text));
        label.Width = 270;
        newWindow = ui.Check("Always open a new window", false, on => SetOption("newWindow", on ? true : null));
        undo = ui.Button("Undo", Undo);

        var left = ui.Stack();
        left.Controls.AddRange(
        [
            Ui.Row(new Label { Text = "Page", AutoSize = false, Size = new Size(50, 32), TextAlign = ContentAlignment.MiddleLeft, ForeColor = ui.Text }, pages, ui.Button("New page...", NewPage)),
            note,
            deck,
            Ui.Row(undo, ui.Button("Remove", () => Remove(deck.Selected))),
            selectedName,
            ui.Field("Label", label),
            newWindow,
        ]);

        search = ui.TextBox("", _ => FillPalette());
        search.PlaceholderText = "Search";
        search.AccessibleName = "Search what can be added";
        search.Dock = DockStyle.Top;
        palette = ui.List<ListBox>(100);
        palette.Dock = DockStyle.Fill;
        palette.AccessibleName = "What can be added";
        palette.DrawMode = DrawMode.OwnerDrawFixed;
        palette.ItemHeight = 36;
        palette.DrawItem += DrawEntry;
        palette.KeyDown += (_, e) =>
        {
            if (e.KeyCode == System.Windows.Forms.Keys.Enter)
            {
                AddSelected();
            }
        };
        HandlePaletteMouse();
        var add = ui.Button("Put on the selected spot", AddSelected);
        add.Dock = DockStyle.Bottom;
        var heading = ui.Note("Drag one onto the deck:");
        heading.Dock = DockStyle.Top;
        var right = new Panel { Dock = DockStyle.Right, Width = 290, Padding = new Padding(4, 14, 14, 12), BackColor = ui.Back };
        right.Controls.AddRange([palette, search, heading, add]);
        Controls.AddRange([left, right]);

        FillPalette();
        ShowKeys();
        deck.Select(0);
        refresh.Tick += (_, _) => RefreshLiveKeys();
        refresh.Start();
        HandleCreated += async (_, _) =>
        {
            if (apps.Count == 0)
            {
                var installed = await Task.Run(InstalledApps.Read);
                if (!IsDisposed)
                {
                    SetApps(installed);
                }
            }
        };
    }

    internal KeyArranger Arranger => arranger;
    internal DeckView Deck => deck;

    /// <summary>False while typing, where Ctrl+Z belongs to the text box.</summary>
    public bool CanUndoHere => !label.Focused && !search.Focused;

    public void Saved()
    {
        arranger.Saved();
        undo.Enabled = false;
    }

    public void Undo()
    {
        if (arranger.Undo())
        {
            ShowKeys();
            say("Undone.");
        }
    }

    // ---- Showing

    public void ShowKeys()
    {
        showing = true;
        pages.Items.Clear();
        pages.Items.AddRange([.. arranger.Pages]);
        pages.SelectedItem = pages.Items.Cast<ArrangedPage>().First(page => page.Name == arranger.Page.Name);
        showing = false;

        var editable = arranger.Page.IsEditable;
        note.Text = !editable ? "The plugin decides what is on this page, so it cannot be changed here."
            : arranger.Page.Plugin is not null ? "Drag to change the order, or drag a key off the deck to remove it. Folders can be added."
            : "Drag keys to move or swap them. Drag one off the deck, or press Delete, to remove it. The keys with a lock stay the same on every page.";
        undo.Enabled = arranger.CanUndo;
        deck.SetEditable(editable);

        shown = controller.PreviewKeys(editor.Json, arranger.Page.Name);
        if (arranger.Page.List is { } list)
        {
            shown = [.. shown.Select((key, number) => SpotOf(number) is { } spot ? KeyForItem(list, arranger.Keys[spot]) : key)];
        }

        shownContent = new string[shown.Count];
        RefreshLiveKeys();
        ShowSelected();
    }

    private static int? SpotOf(int number) =>
        Enumerable.Range(0, KeyArranger.Spots).Where(spot => DeckView.NumberOf(spot) == number).Select(spot => (int?)spot).FirstOrDefault();

    /// <summary>The running plugin still has the saved order, so its page is put together here from the items.</summary>
    private IKey? KeyForItem(PluginSetting list, JsonNode? item)
    {
        if (SettingsEditor.Text(item) is not { } text)
        {
            return null;
        }

        var name = list.Kind == SettingKind.Folders
            ? FolderName(text)
            : controller.Plugins.Find(arranger.Page.Plugin!.Id)?.Choices(list.Name).FirstOrDefault(choice => choice.Id == text)?.Label ?? text;
        return new AppKey(list.Kind == SettingKind.Folders ? text : "", "", name, false, controller.PluginServices.Windows, controller.Theme);
    }

    /// <summary>Draws the keys whose picture changed, such as a widget.</summary>
    private void RefreshLiveKeys()
    {
        for (var number = 0; number < shown.Count; number++)
        {
            var key = shown[number];
            var content = key?.Content ?? "";
            if (shownContent[number] != content)
            {
                shownContent[number] = content;
                const int size = 72;
                var background = SpotOf(number) is null ? controller.Theme.BarBackground : controller.Theme.GridBackground;
                deck.SetImage(number, Ui.ToBitmap(key?.Draw(size) ?? KeyPainter.Paint(size, background, _ => { })), key?.Name ?? "empty");
            }
        }
    }

    private void ShowSelected()
    {
        if (shown.Count == 0)
        {
            return;
        }

        var key = arranger.Keys[deck.Selected] as JsonObject;
        var type = SettingsEditor.Text(key?["type"]);
        var name = shown[DeckView.NumberOf(deck.Selected)]?.Name;
        showing = true;
        selectedName.Text = name is null ? "Selected: empty spot" : $"Selected: {name}{(type == "plugin" ? " (widget)" : "")}";
        label.Enabled = type is "app" or "page";
        var text = SettingsEditor.Text(key?["label"]) ?? "";
        if (label.Text != text)
        {
            label.Text = text;
        }

        newWindow.Enabled = type == "app";
        newWindow.Checked = key?["newWindow"] is JsonValue value && value.TryGetValue<bool>(out var on) && on;
        showing = false;
    }

    // ---- Changing

    private void SetOption(string name, JsonNode? value)
    {
        if (!showing)
        {
            arranger.SetOption(deck.Selected, name, value);
            ShowKeys();
        }
    }

    private new void Move(int from, int to)
    {
        if (arranger.Move(from, to))
        {
            ShowKeys();
            // On a plugin's page the key may have gone to the end of the list instead.
            deck.Select(arranger.Keys[to] is not null ? to : arranger.Keys.ToList().FindLastIndex(key => key is not null));
            say("");
        }
    }

    private void Remove(int spot)
    {
        var name = shown[DeckView.NumberOf(spot)]?.Name;
        if (arranger.Remove(spot))
        {
            ShowKeys();
            say($"Removed {name}. Undo brings it back.");
        }
    }

    private void Put(int spot, JsonObject? key)
    {
        if (key is null)
        {
            return;
        }

        var replaced = arranger.Keys[spot] is null ? null : shown[DeckView.NumberOf(spot)]?.Name;
        if (arranger.Put(spot, key) is { } problem)
        {
            say(problem);
            return;
        }

        ShowKeys();
        deck.Select(spot);
        say(replaced is null ? "" : $"Replaced {replaced}. Undo brings it back.");
    }

    private void AddSelected()
    {
        if (palette.SelectedItem is PaletteEntry entry)
        {
            Put(deck.Selected, entry.CreateKey());
        }
    }

    private void NewPage()
    {
        if (TextPrompt.Ask(this, ui, "New page", "Name of the page:") is not { } name)
        {
            return;
        }

        if (arranger.AddPage(name) is { } problem)
        {
            say(problem);
            return;
        }

        ShowKeys();
        deck.Select(0);
        FillPalette();
        say($"To open it from Home, go back to Home and drag \"{name}\" from the list onto the deck.");
    }

    // ---- Drag and drop

    private const string DragMarker = "StreamyDeckyDuck.Key";

    private void DragSpot(int spot)
    {
        var effect = Drag(spot, deck.ImageOf(spot), deck);
        // Dropped somewhere that does not take keys. Escape, and letting go on the locked keys, leave it where it was.
        if (effect == DragDropEffects.None && !escaped && !deck.ClientRectangle.Contains(deck.PointToClient(Cursor.Position)))
        {
            Remove(spot);
        }
        else
        {
            say("");
        }
    }

    private DragDropEffects Drag(object what, Bitmap? picture, Control source)
    {
        dragged = what;
        escaped = false;
        var data = new DataObject(DragMarker, "");
        source.QueryContinueDrag += Watch;
        source.GiveFeedback += Explain;
        try
        {
            using var image = picture is null ? new Bitmap(1, 1) : new Bitmap(picture, 64, 64);
            return source.DoDragDrop(data, DragDropEffects.Move | DragDropEffects.Copy, image, new Point(32, 32), useDefaultDragImage: false);
        }
        finally
        {
            source.QueryContinueDrag -= Watch;
            source.GiveFeedback -= Explain;
            dragged = null;
        }

        void Watch(object? sender, QueryContinueDragEventArgs e) => escaped |= e.EscapePressed;

        void Explain(object? sender, GiveFeedbackEventArgs e)
        {
            if (what is int)
            {
                var overDeck = deck.ClientRectangle.Contains(deck.PointToClient(Cursor.Position));
                say(overDeck ? "" : "Let go to remove the key. Esc cancels.");
            }
        }
    }

    internal void StartFakeDrag(object what) => dragged = what; // for tests, which must not move the real mouse

    private string? DescribeDrop(DragEventArgs e, int spot)
    {
        if (!arranger.Page.IsEditable)
        {
            return null;
        }

        var isFree = arranger.Keys[spot] is null;
        if (dragged is int from)
        {
            return from == spot ? null : isFree ? "Move here" : "Swap";
        }

        return dragged is PaletteEntry || FromOutside(e.Data) is not null ? isFree ? "Add" : "Replace" : null;
    }

    private void Drop(DragEventArgs e, int spot)
    {
        switch (dragged)
        {
            case int from:
                Move(from, spot);
                break;
            case PaletteEntry entry:
                BeginInvoke(() => Put(spot, entry.CreateKey())); // it may open a window, which must wait until the drag is over
                break;
            default:
                Put(spot, FromOutside(e.Data));
                break;
        }
    }

    /// <summary>A file or folder from File Explorer, or a link from a browser.</summary>
    internal static JsonObject? FromOutside(IDataObject? data)
    {
        if (data?.GetDataPresent(DataFormats.FileDrop) == true && data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            return AppKeyFor(files[0]);
        }

        return data?.GetDataPresent(DataFormats.UnicodeText) == true && data.GetData(DataFormats.UnicodeText) is string text ? LinkKey(text) : null;
    }

    // ---- What can be added

    internal static JsonObject NewAppKey(string target, string label) => new() { ["type"] = "app", ["open"] = target, ["label"] = label };

    private static JsonObject AppKeyFor(string path) =>
        NewAppKey(path, Directory.Exists(path) ? FolderName(path) : Path.GetFileNameWithoutExtension(path));

    private static string FolderName(string path)
    {
        if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return path["shell:".Length..];
        }

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return name.Length > 0 ? name : path;
    }

    /// <summary>Null if the text is not the address of a website.</summary>
    internal static JsonObject? LinkKey(string text)
    {
        text = text.Trim();
        var address = text.Contains("://") ? text : "https://" + text;
        return !text.Any(char.IsWhiteSpace) && Uri.TryCreate(address, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" && uri.Host.Contains('.')
            ? NewAppKey(uri.AbsoluteUri, uri.Host.StartsWith("www.") ? uri.Host[4..] : uri.Host)
            : null;
    }

    internal void SetApps(IEnumerable<AppInfo> installed)
    {
        apps = [.. installed.Select(app => new PaletteEntry(
            app.Name, "app", () => NewAppKey(app.Id, app.Name), size => controller.PluginServices.Windows.ReadIcon(app.Id, size)))];
        FillPalette();
    }

    private void FillPalette()
    {
        IEnumerable<PaletteEntry> entries =
        [
            .. controller.Plugins.Plugins.SelectMany(plugin => plugin.Manifest.Keys.Select(key => new PaletteEntry(
                key.Label, "widget",
                () => new JsonObject { ["type"] = "plugin", ["plugin"] = plugin.Manifest.Id, ["key"] = key.Id },
                _ => plugin.KeyImage(key.Id) is { } image ? Ui.ToBitmap(image) : null))),
            .. editor.OtherPages.Select(page => new PaletteEntry(
                page, "page", () => new JsonObject { ["type"] = "page", ["page"] = page, ["label"] = page })),
            new PaletteEntry("Folder...", "choose one", BrowseFolder),
            new PaletteEntry("Website link...", "type it", AskLink),
            new PaletteEntry("Program or file...", "choose one", BrowseFile),
            .. apps,
        ];
        palette.BeginUpdate();
        palette.Items.Clear();
        palette.Items.AddRange([.. entries.Where(entry => $"{entry.Name} {entry.Kind}".Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))]);
        palette.EndUpdate();
        if (palette.Items.Count > 0)
        {
            palette.SelectedIndex = 0;
        }
    }

    private void HandlePaletteMouse()
    {
        Point? pressedAt = null;
        palette.MouseDown += (_, e) => pressedAt = e.Button == MouseButtons.Left && palette.IndexFromPoint(e.Location) >= 0 ? e.Location : null;
        palette.MouseUp += (_, _) => pressedAt = null;
        palette.MouseDoubleClick += (_, _) => AddSelected();
        palette.MouseMove += (_, e) =>
        {
            if (pressedAt is { } start && palette.SelectedItem is PaletteEntry entry
                && (Math.Abs(e.X - start.X) > SystemInformation.DragSize.Width || Math.Abs(e.Y - start.Y) > SystemInformation.DragSize.Height))
            {
                pressedAt = null;
                Drag(entry, PictureOf(entry), palette);
            }
        };
    }

    private Bitmap? PictureOf(PaletteEntry entry)
    {
        // Only for the entries that are looked at, because reading hundreds of icons is slow.
        if (!pictures.TryGetValue(entry, out var picture))
        {
            pictures[entry] = picture = entry.Picture?.Invoke(48);
        }

        return picture;
    }

    private void DrawEntry(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0)
        {
            return;
        }

        var entry = (PaletteEntry)palette.Items[e.Index];
        var isSelected = e.State.HasFlag(DrawItemState.Selected);
        using var back = new SolidBrush(isSelected ? ui.Side : ui.Input);
        e.Graphics.FillRectangle(back, e.Bounds);
        var side = e.Bounds.Height - 8;
        if (PictureOf(entry) is { } picture)
        {
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(picture, e.Bounds.X + 4, e.Bounds.Y + 4, side, side);
        }

        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        var kindWidth = entry.Kind == "app" ? 0 : TextRenderer.MeasureText(entry.Kind, palette.Font).Width + 4;
        var text = Rectangle.FromLTRB(e.Bounds.X + side + 10, e.Bounds.Y, e.Bounds.Right - kindWidth, e.Bounds.Bottom);
        TextRenderer.DrawText(e.Graphics, entry.Name, palette.Font, text, isSelected ? ui.Accent : ui.Text, flags);
        if (kindWidth > 0)
        {
            TextRenderer.DrawText(e.Graphics, entry.Kind, palette.Font, Rectangle.FromLTRB(text.Right, e.Bounds.Y, e.Bounds.Right, e.Bounds.Bottom), ui.SoftText, flags);
        }
    }

    private JsonObject? BrowseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Choose a folder", UseDescriptionForTitle = true };
        return dialog.ShowDialog(this) == DialogResult.OK ? AppKeyFor(dialog.SelectedPath) : null;
    }

    private JsonObject? BrowseFile()
    {
        using var dialog = new OpenFileDialog { Title = "Choose a program or file", DereferenceLinks = false, Filter = "All files|*.*" };
        return dialog.ShowDialog(this) == DialogResult.OK ? AppKeyFor(dialog.FileName) : null;
    }

    private JsonObject? AskLink()
    {
        if (TextPrompt.Ask(this, ui, "Website link", "Address, for example youtube.com:") is not { } address)
        {
            return null;
        }

        var key = LinkKey(address);
        if (key is null)
        {
            say($"\"{address}\" is not a website address.");
        }

        return key;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refresh.Dispose();
            foreach (var picture in pictures.Values)
            {
                picture?.Dispose();
            }
        }

        base.Dispose(disposing);
    }
}
