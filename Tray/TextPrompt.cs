namespace StreamyDeckyDuck.Tray;

/// <summary>Asks for one line of text.</summary>
internal sealed class TextPrompt : Form
{
    private readonly TextBox box;

    private TextPrompt(Ui ui, string title, string question)
    {
        Text = title;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(390, 130);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = MaximizeBox = false;
        Font = new Font("Segoe UI", 10);
        BackColor = ui.Back;
        box = ui.TextBox("", _ => { });
        box.AccessibleName = question;
        var ok = ui.Button("OK", () => DialogResult = DialogResult.OK, accent: true);
        var cancel = ui.Button("Cancel", Close);
        var stack = ui.Stack();
        stack.Padding = new Padding(16, 10, 8, 8);
        stack.Controls.AddRange([ui.Note(question), box, Ui.Row(ok, cancel)]);
        Controls.Add(stack);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    /// <summary>Null if cancelled or left blank.</summary>
    public static string? Ask(IWin32Window owner, Ui ui, string title, string question)
    {
        using var prompt = new TextPrompt(ui, title, question);
        return prompt.ShowDialog(owner) == DialogResult.OK && prompt.box.Text.Trim() is { Length: > 0 } text ? text : null;
    }
}
