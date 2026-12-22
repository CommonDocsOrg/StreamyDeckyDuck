using System.Text.Json;
using System.Text.Json.Nodes;
using StreamyDeckyDuck.PluginHosting;

namespace StreamyDeckyDuck.Tray;

/// <summary>Changes the most used settings. Nothing is written until Save.</summary>
internal sealed class SettingsWindow : Form
{
    private readonly DeckController controller;
    private readonly SettingsEditor editor;
    private readonly Autostart autostart;
    private readonly Ui ui;
    private readonly Label message;
    private readonly List<(Button Tab, Control Page)> tabs = [];
    private readonly KeysPage keys;
    private bool startWithWindows;

    public SettingsWindow(DeckController controller, SettingsEditor editor, Autostart autostart, Icon icon)
    {
        this.controller = controller;
        this.editor = editor;
        this.autostart = autostart;
        ui = new Ui(controller.Theme);
        startWithWindows = autostart.IsOn;

        Text = "StreamyDeckyDuck settings";
        Icon = icon;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1010, 640);
        MinimumSize = new Size(960, 600);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        BackColor = ui.Back;
        ForeColor = ui.Text;

        message = new Label { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(480, 0), ForeColor = ui.SoftText, Anchor = AnchorStyles.Left, Margin = new Padding(24, 3, 3, 3) };
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 58, ColumnCount = 2, BackColor = ui.Side, Padding = new Padding(0, 8, 12, 8) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle());
        bottom.Controls.Add(message, 0, 0);
        bottom.Controls.Add(Ui.Row(ui.Button("Save", () => Save(), accent: true), ui.Button("Close", Close)), 1, 0);

        var side = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 170, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = ui.Side, Padding = new Padding(8, 14, 8, 8) };
        var pages = new Panel { Dock = DockStyle.Fill };
        AddTab("General", General());
        AddTab("Keys", keys = new KeysPage(ui, controller, editor, text => message.Text = text));
        AddTab("Plugins", new Panel { Dock = DockStyle.Fill });
        Controls.AddRange([pages, side, bottom]);
        ShowTab(0);

        void AddTab(string name, Control page)
        {
            var index = tabs.Count;
            var tab = ui.Button(name, () => ShowTab(index));
            tab.AutoSize = false;
            tab.Size = new Size(150, 38);
            tab.TextAlign = ContentAlignment.MiddleLeft;
            tab.FlatAppearance.BorderSize = 0;
            tabs.Add((tab, page));
            side.Controls.Add(tab);
            pages.Controls.Add(page);
        }
    }

    internal KeysPage Keys => keys;

    internal void ShowTab(int index)
    {
        // Both tabs can change the same lists, so each shows what the other did.
        if (tabs[index].Page is Panel plugins && index == 2)
        {
            foreach (Control old in plugins.Controls.Cast<Control>().ToList())
            {
                old.Dispose();
            }

            var page = Plugins();
            page.Scale(new SizeF(DeviceDpi / 96f, DeviceDpi / 96f)); // later than the window's own scaling
            plugins.Controls.Add(page);
        }
        else if (tabs[index].Page == keys)
        {
            keys.ShowKeys();
        }

        foreach (var (tab, page) in tabs)
        {
            var current = tab == tabs[index].Tab;
            page.Visible = current;
            tab.BackColor = current ? ui.Accent : ui.Side;
            tab.ForeColor = current ? Color.Black : ui.Text;
        }
    }

    private Control General()
    {
        var page = ui.Stack();
        var startup = ui.Check("Start with Windows", startWithWindows, on => startWithWindows = on);
        startup.Enabled = autostart.CanTurnOn || startWithWindows;
        var brightness = ui.Number(editor.Brightness ?? 70, 1, 100, value => editor.Brightness = (int)value);
        brightness.Enabled = editor.Brightness is not null;
        var setBrightness = ui.Check("Set the deck's brightness (%)", brightness.Enabled, on =>
        {
            brightness.Enabled = on;
            editor.Brightness = on ? (int)brightness.Value : null;
        });
        brightness.AccessibleName = "Brightness";
        page.Controls.AddRange(
        [
            ui.Note($"{Application.ProductVersion}. An early, unofficial test version."),
            ui.Heading("This PC"),
            startup,
            .. autostart.CanTurnOn ? Array.Empty<Control>() : [ui.Note("Only for the copy in the app folder. This one is in a build folder.")],
            ui.Heading("Deck"),
            Ui.Row(setBrightness, brightness),
            ui.Field("Hold a key for (ms)", ui.Number(editor.HoldMs, 100, 5000, value => editor.HoldMs = (int)value)),
            ui.Field("Double tap within (ms)", ui.Number(editor.DoubleTapMs, 100, 5000, value => editor.DoubleTapMs = (int)value)),
            ui.Note("Used by play/pause, volume down and Home. 1000 ms is one second."),
            ui.Heading("Tools for the app you use"),
            ui.Check("Open an app's tools when I switch to it", editor.OpenAppTools, on => editor.OpenAppTools = on),
            ui.Note("For plugins that go with an app. When this is off, the Home key shows the app instead: press it once for the tools. "
                + "Double press or hold always goes Home. Each such plugin can also have its own choice, under Plugins."),
            .. PreferredTools(),
            ui.Heading("Weather on the clock key"),
            ui.Field("ZIP code or city", ui.TextBox(editor.ClockLocation, value => editor.ClockLocation = value.Trim())),
            ui.Field("Unit", ui.Choice(["fahrenheit", "celsius"], editor.ClockUnit, value => editor.ClockUnit = value)),
            ui.Note("For example \"10001, US\" or \"Paris, France\". Leave it blank to turn it off. The Weather page has its own place, under Plugins."),
        ]);
        return page;
    }

    /// <summary>Only needed if there is more than one plugin with tools.</summary>
    private Control[] PreferredTools()
    {
        var withTools = controller.Plugins.Plugins.Select(plugin => plugin.Manifest).Where(manifest => manifest.Apps.Count > 0).ToList();
        if (withTools.Count < 2)
        {
            return [];
        }

        var list = ui.List<ListBox>(90);
        list.Items.AddRange([.. withTools.OrderBy(manifest => editor.PreferredTools.IndexOf(manifest.Id) is >= 0 and var place ? place : int.MaxValue)
            .Select(manifest => new Pick(manifest.Id, manifest.Name))]);
        return
        [
            ListField("If several fit an app, use the first", list, () => editor.PreferredTools = [.. list.Items.Cast<Pick>().Select(pick => pick.Id)], []),
        ];
    }

    /// <summary>What the user decides about a plugin that goes with an app or replaces the bars.</summary>
    private IEnumerable<Control> Permissions(PluginManifest manifest)
    {
        if (manifest.Apps.Count > 0)
        {
            string[] options = ["as set under General", "always", "only when I press Home"];
            yield return ui.Note($"Has tools for {string.Join(", ", manifest.Apps)}.");
            yield return ui.Field("Open with the app", ui.Choice(
                options, options[editor.PluginFlag(manifest.Id, "openWithApp") switch { null => 0, true => 1, false => 2 }],
                picked => editor.SetPluginFlag(manifest.Id, "openWithApp", picked == options[0] ? null : picked == options[1])));
        }

        foreach (var page in manifest.Pages.Where(page => page.TakeOverReason is not null))
        {
            yield return ui.Note($"{page.Label} wants to replace {(page.TakesBottomRow, page.TakesBack) switch { (true, true) => "the bottom row and Back", (true, _) => "the bottom row", _ => "Back" }}: {page.TakeOverReason}");
        }

        if (manifest.Pages.Any(page => page.TakeOverReason is not null))
        {
            yield return ui.Check("Allow it to replace those keys", editor.PluginFlag(manifest.Id, "mayTakeOver") ?? true, on => editor.SetPluginFlag(manifest.Id, "mayTakeOver", on));
        }

        foreach (var page in manifest.Pages.Where(page => page.HideHomeReason is not null))
        {
            yield return ui.Note($"{page.Label} wants to hide the Home key: {page.HideHomeReason}");
        }

        if (manifest.Pages.Any(page => page.HideHomeReason is not null))
        {
            yield return ui.Check("Allow it to hide Home. It still fades in now and then, and always works",
                editor.PluginFlag(manifest.Id, "mayHideHome") ?? true, on => editor.SetPluginFlag(manifest.Id, "mayHideHome", on));
        }
    }

    // ---- Plugins

    private Control Plugins()
    {
        var page = ui.Stack();
        foreach (var plugin in controller.Plugins.Plugins)
        {
            var manifest = plugin.Manifest;
            page.Controls.Add(ui.Heading($"{manifest.Name} {manifest.Version}"));
            page.Controls.Add(ui.Note(manifest.Description));
            if (plugin.Error is { } error)
            {
                var problem = ui.Note($"Stopped: {error}");
                problem.ForeColor = ui.Accent;
                page.Controls.Add(problem);
            }

            page.Controls.Add(ui.Check("On", editor.IsPluginEnabled(manifest.Id), on => editor.SetPluginEnabled(manifest.Id, on)));
            page.Controls.AddRange([.. Permissions(manifest)]);
            foreach (var setting in manifest.Settings)
            {
                page.Controls.Add(PluginSettingControl(plugin, setting));
            }
        }

        page.Controls.Add(ui.Heading("Adding plugins"));
        page.Controls.Add(ui.Note(
            $"Put a plugin's folder in {Path.Combine(AppContext.BaseDirectory, "plugins")} and start the app again. "
            + "A plugin can do anything on this PC that you can, so only add ones you trust."));
        return page;
    }

    private Control PluginSettingControl(InstalledPlugin plugin, PluginSetting setting)
    {
        var id = plugin.Manifest.Id;
        var value = editor.PluginValue(id, setting.Name) ?? (setting.Default is { } standard ? JsonNode.Parse(standard.GetRawText()) : null);
        var kind = value?.GetValueKind();
        return setting.Kind switch
        {
            SettingKind.Text => ui.Field(setting.Label, ui.TextBox(SettingsEditor.Text(value) ?? "", text => Set(text.Trim()))),
            SettingKind.Number => ui.Field(setting.Label, ui.Number(
                kind == JsonValueKind.Number ? value!.GetValue<double>() : setting.Min, setting.Min, setting.Max, number => Set(number))),
            SettingKind.Choice => ui.Field(setting.Label, ui.Choice(setting.Options, SettingsEditor.Text(value) ?? "", text => Set(text))),
            SettingKind.Toggle => ui.Check(setting.Label, kind == JsonValueKind.True, on => Set(on)),
            SettingKind.Folders => FolderList(setting.Label, Strings(value), Set),
            SettingKind.Pick => PickOne(setting.Label, SettingsEditor.Text(value) ?? "", plugin.Choices(setting.Name), id => Set(id)),
            SettingKind.Note => NoteField(plugin, setting),
            SettingKind.Action => ui.Field("", ui.Button(setting.Label, () => RunAction(plugin, setting))),
            SettingKind.Picks => PickList(setting.Label, Strings(value), plugin.Choices(setting.Name), Set),
            _ => throw new ArgumentOutOfRangeException(nameof(setting)),
        };

        void Set(JsonNode newValue) => editor.SetPluginValue(id, setting.Name, newValue);
    }

    private static List<string> Strings(JsonNode? value) => [.. (value as JsonArray ?? []).Select(SettingsEditor.Text).OfType<string>()];

    private static JsonArray ToJson(IEnumerable<string> items) => [.. items.Select(item => JsonValue.Create(item))];

    private Control FolderList(string label, IEnumerable<string> folders, Action<JsonNode> changed)
    {
        var list = ui.List<ListBox>(120);
        list.Items.AddRange([.. folders]);
        return ListField(label, list, () => changed(ToJson(list.Items.Cast<string>())),
        [
            ("Add...", () =>
            {
                using var dialog = new FolderBrowserDialog { Description = "Choose a folder", UseDescriptionForTitle = true };
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    list.SelectedIndex = list.Items.Add(dialog.SelectedPath);
                }
            }),
            ("Remove", () =>
            {
                if (list.SelectedIndex >= 0)
                {
                    list.Items.RemoveAt(list.SelectedIndex);
                }
            }),
        ]);
    }

    private Control NoteField(InstalledPlugin plugin, PluginSetting setting)
    {
        var note = ui.Note(plugin.Note(setting.Name));
        note.MaximumSize = new Size(Ui.InputWidth, 0);
        var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_, _) => note.Text = plugin.Note(setting.Name);
        timer.Start();
        note.Disposed += (_, _) => timer.Dispose();
        return ui.Field(setting.Label, note);
    }

    private void RunAction(InstalledPlugin plugin, PluginSetting setting)
    {
        if (setting.Confirm.Length == 0
            || MessageBox.Show(this, setting.Confirm, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
        {
            // A plugin with a note says there how it goes.
            message.Text = plugin.RunAction(setting.Name) ? plugin.Manifest.Settings.Any(s => s.Kind == SettingKind.Note) ? "" : $"{setting.Label}: done." : $"Turn {plugin.Manifest.Name} on and save first.";
        }
    }

    private Control PickOne(string label, string picked, IReadOnlyList<Plugins.Choice> choices, Action<string> changed)
    {
        var box = ui.Choice([], "", _ => { });
        box.Width = Ui.InputWidth;
        box.Items.Add(new Pick("", "(none)"));
        box.Items.AddRange([.. choices.Select(choice => new Pick(choice.Id, choice.Label))]);
        if (box.Items.Cast<Pick>().All(pick => pick.Id != picked))
        {
            box.Items.Add(new Pick(picked, picked)); // no longer offered, but still what is set
        }

        box.SelectedItem = box.Items.Cast<Pick>().First(pick => pick.Id == picked);
        box.SelectedIndexChanged += (_, _) => changed(((Pick)box.SelectedItem!).Id);
        return ui.Field(label, box);
    }

    private Control PickList(string label, IReadOnlyList<string> picked, IReadOnlyList<Plugins.Choice> choices, Action<JsonNode> changed)
    {
        var list = ui.List<CheckedListBox>(180);
        list.CheckOnClick = true;
        foreach (var id in picked.Concat(choices.Select(choice => choice.Id)).Distinct())
        {
            list.Items.Add(new Pick(id, choices.FirstOrDefault(choice => choice.Id == id)?.Label ?? id), picked.Contains(id));
        }

        list.ItemCheck += (_, _) => BeginInvoke(Changed); // the check changes after this event
        return ListField(label, list, Changed, []);

        void Changed() => changed(ToJson(list.CheckedItems.Cast<Pick>().Select(pick => pick.Id)));
    }

    /// <summary>A list with buttons to change it and to move the selected item.</summary>
    private Control ListField(string label, ListBox list, Action changed, IEnumerable<(string Text, Action Click)> buttons)
    {
        var column = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        foreach (var (text, click) in buttons.Concat([("Move up", () => Move(-1)), ("Move down", () => Move(1))]))
        {
            column.Controls.Add(ui.Button(text, () =>
            {
                click();
                changed();
            }));
        }

        return ui.Field(label, Ui.Row(list, column));

        void Move(int by)
        {
            var (from, to) = (list.SelectedIndex, list.SelectedIndex + by);
            if (from < 0 || to < 0 || to >= list.Items.Count)
            {
                return;
            }

            var item = list.Items[from];
            var isChecked = (list as CheckedListBox)?.GetItemChecked(from);
            list.Items.RemoveAt(from);
            list.Items.Insert(to, item);
            if (isChecked is { } state)
            {
                ((CheckedListBox)list).SetItemChecked(to, state);
            }

            list.SelectedIndex = to;
        }
    }

    // ---- Saving

    private bool HasChanges => editor.HasChanges || startWithWindows != autostart.IsOn;

    private bool Save()
    {
        try
        {
            if (editor.HasChanges)
            {
                editor.Save();
            }

            if (startWithWindows != autostart.IsOn)
            {
                autostart.Set(startWithWindows);
            }

            message.Text = "Saved. The deck updates by itself.";
            keys.Saved();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            message.Text = $"Not saved: {ex.Message}";
            return false;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, System.Windows.Forms.Keys keyData)
    {
        // A text box has an undo of its own.
        if (keyData == (System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Z) && keys.Visible && keys.CanUndoHere)
        {
            keys.Undo();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && HasChanges)
        {
            var answer = MessageBox.Show(this, "Save your changes?", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            e.Cancel = answer == DialogResult.Cancel || (answer == DialogResult.Yes && !Save());
        }

        base.OnFormClosing(e);
    }

    private sealed record Pick(string Id, string Label)
    {
        public override string ToString() => Label;
    }
}
