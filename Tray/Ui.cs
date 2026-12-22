using System.Runtime.InteropServices;
using StreamyDeckyDuck.Devices;
using StreamyDeckyDuck.Plugins;

namespace StreamyDeckyDuck.Tray;

/// <summary>Makes controls in the deck's colours.</summary>
internal sealed class Ui(Theme theme)
{
    public const int InputWidth = 340;

    public Color Back { get; } = Mix(theme.BarBackground, Color.Black, 0.45);
    public Color Side => theme.BarBackground;
    public Color Input { get; } = Mix(theme.BarBackground, Color.Black, 0.75);
    public Color Edge => theme.BarIconInactive;
    public Color Text => theme.ClockText;
    public Color SoftText => theme.GridText;
    public Color Accent => theme.BarIcon;

    private static Color Mix(Color a, Color b, double partOfB) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * partOfB), (int)(a.G + (b.G - a.G) * partOfB), (int)(a.B + (b.B - a.B) * partOfB));

    public static Bitmap ToBitmap(KeyImage image)
    {
        var bitmap = new Bitmap(image.Size, image.Size, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, image.Size, image.Size), System.Drawing.Imaging.ImageLockMode.WriteOnly, bitmap.PixelFormat);
        for (var y = 0; y < image.Size; y++)
        {
            Marshal.Copy(image.Bgr, y * image.Size * 3, data.Scan0 + y * data.Stride, image.Size * 3);
        }

        bitmap.UnlockBits(data);
        return bitmap;
    }

    public FlowLayoutPanel Stack() => new()
    {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
        Padding = new Padding(24, 12, 12, 12), BackColor = Back,
    };

    public static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        row.Controls.AddRange(controls);
        return row;
    }

    public Label Heading(string text) => new()
    {
        Text = text, AutoSize = true, UseMnemonic = false, ForeColor = Accent, Font = new Font("Segoe UI Semibold", 13), Margin = new Padding(3, 14, 3, 6),
    };

    public Label Note(string text) => new()
    {
        Text = text, AutoSize = true, UseMnemonic = false, ForeColor = SoftText, MaximumSize = new Size(560, 0), Margin = new Padding(3, 2, 3, 8),
    };

    /// <summary>A label with its control to the right.</summary>
    public Control Field(string label, Control control)
    {
        if (label.Length > 0)
        {
            control.AccessibleName = label;
        }

        return Row(new Label { Text = label, UseMnemonic = false, ForeColor = Text, AutoSize = false, Size = new Size(190, 29), TextAlign = ContentAlignment.MiddleLeft }, control);
    }

    public Button Button(string text, Action click, bool accent = false)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(3, 3, 6, 3),
            ForeColor = accent ? Color.Black : Text, BackColor = accent ? Accent : Side,
        };
        button.FlatAppearance.BorderColor = accent ? Accent : Edge;
        button.Click += (_, _) => click();
        return button;
    }

    public TextBox TextBox(string value, Action<string> changed)
    {
        var box = new TextBox { Text = value, Width = InputWidth, BackColor = Input, ForeColor = Text, BorderStyle = BorderStyle.FixedSingle };
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }

    public NumericUpDown Number(double value, double min, double max, Action<double> changed)
    {
        var whole = min % 1 == 0 && max % 1 == 0 && value % 1 == 0;
        var box = new NumericUpDown
        {
            Minimum = (decimal)min, Maximum = (decimal)max, Value = (decimal)Math.Clamp(value, min, max), DecimalPlaces = whole ? 0 : 2,
            Width = 110, BackColor = Input, ForeColor = Text, BorderStyle = BorderStyle.FixedSingle,
        };
        box.ValueChanged += (_, _) => changed((double)box.Value);
        return box;
    }

    public ComboBox Choice(IReadOnlyList<string> options, string value, Action<string> changed)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 160, BackColor = Input, ForeColor = Text };
        box.Items.AddRange([.. options]);
        box.SelectedItem = value;
        box.SelectedIndexChanged += (_, _) => changed(box.SelectedItem as string ?? "");
        return box;
    }

    public CheckBox Check(string text, bool value, Action<bool> changed)
    {
        var box = new CheckBox { Text = text, UseMnemonic = false, Checked = value, AutoSize = true, ForeColor = Text, Margin = new Padding(3, 6, 3, 6) };
        box.CheckedChanged += (_, _) => changed(box.Checked);
        return box;
    }

    public T List<T>(int height) where T : ListBox, new() => new()
    {
        Size = new Size(260, height), IntegralHeight = false, BackColor = Input, ForeColor = Text, BorderStyle = BorderStyle.FixedSingle,
    };
}
