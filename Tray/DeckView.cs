using System.Drawing.Drawing2D;
using KeyCodes = System.Windows.Forms.Keys;

namespace StreamyDeckyDuck.Tray;

/// <summary>
/// A picture of the deck. The 8 spots of the page can be selected, dragged and dropped on; the bars are locked.
/// It only reports what the user did: whoever uses it changes the keys and gives it new pictures.
/// </summary>
internal sealed class DeckView : Control
{
    private const int Columns = 5, Rows = 3, SpotColumns = 4, SpotCount = 8;
    private const float Gap = 0.08f; // part of a cell

    private readonly Ui ui;
    private readonly Bitmap?[] images = new Bitmap?[Columns * Rows];
    private readonly string[] names = new string[Columns * Rows];
    private Point? pressedAt;
    private int? target;
    private string targetText = "";
    private bool dragging;
    private bool editable = true;

    /// <summary>The user dragged a spot. Must start the drag and drop, and return when it is over.</summary>
    public Action<int>? DragStarted;

    /// <summary>What dropping on a spot would do, such as "Swap", or null if it is not possible.</summary>
    public Func<DragEventArgs, int, string?>? DescribeDrop;

    public Action<DragEventArgs, int>? Dropped;
    public Action? SelectionChanged;
    public Action<int, int>? MoveWanted;
    public Action<int>? RemoveWanted;

    public DeckView(Ui ui)
    {
        this.ui = ui;
        Size = new Size(470, 282);
        DoubleBuffered = true;
        AllowDrop = true;
        TabStop = true;
        BackColor = ui.Back;
        SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.Table;
    }

    /// <summary>The spot that buttons and the keyboard act on.</summary>
    public int Selected { get; private set; }

    /// <summary>The key's number on the deck.</summary>
    public static int NumberOf(int spot) => spot / SpotColumns * Columns + spot % SpotColumns + 1;

    public void SetEditable(bool value)
    {
        editable = value;
        Invalidate();
    }

    public void SetImage(int number, Bitmap image, string name)
    {
        images[number]?.Dispose();
        images[number] = image;
        names[number] = name;
        Invalidate();
        Describe();
    }

    public Bitmap? ImageOf(int spot) => images[NumberOf(spot)];

    public void Select(int spot)
    {
        Selected = spot;
        Invalidate();
        Describe();
        SelectionChanged?.Invoke();
    }

    /// <summary>The spot at a point of this control, or null for the bars and the space around.</summary>
    public int? SpotAt(Point point)
    {
        if (!ClientRectangle.Contains(point))
        {
            return null;
        }

        var (column, row) = (point.X * Columns / Width, point.Y * Rows / Height);
        return column >= 1 && row < Rows - 1 ? row * SpotColumns + column - 1 : null;
    }

    private void Describe() =>
        AccessibleName = $"Deck, key {Selected / SpotColumns + 1} row, {Selected % SpotColumns + 1} across: {names[NumberOf(Selected)] ?? "empty"}";

    private RectangleF CellOf(int number)
    {
        var (width, height) = ((float)Width / Columns, (float)Height / Rows);
        return RectangleF.Inflate(
            new RectangleF(number % Columns * width, number / Columns * height, width, height), -width * Gap / 2, -height * Gap / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        using var locked = new SolidBrush(Color.FromArgb(120, ui.Back));
        for (var number = 0; number < images.Length; number++)
        {
            var cell = CellOf(number);
            if (images[number] is { } image)
            {
                g.DrawImage(image, cell);
            }

            if (number % Columns == 0 || number / Columns == Rows - 1)
            {
                g.FillRectangle(locked, cell);
                DrawLock(g, cell);
            }
        }

        for (var spot = 0; spot < SpotCount; spot++)
        {
            var cell = CellOf(NumberOf(spot));
            if (spot == target)
            {
                using var glow = new SolidBrush(Color.FromArgb(150, ui.Accent));
                using var frame = new Pen(ui.Accent, 5) { Alignment = PenAlignment.Inset };
                using var font = new Font(Font.FontFamily, 11, FontStyle.Bold);
                g.FillRectangle(glow, cell);
                g.DrawRectangle(frame, cell.X, cell.Y, cell.Width, cell.Height);
                TextRenderer.DrawText(g, targetText, font, Rectangle.Round(cell), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            }
            else
            {
                using var frame = new Pen(dragging || spot == Selected ? ui.Accent : ui.Edge, spot == Selected && !dragging ? 4 : 2)
                {
                    DashStyle = dragging ? DashStyle.Dash : DashStyle.Solid, Alignment = PenAlignment.Inset,
                };
                if (editable || spot == Selected)
                {
                    g.DrawRectangle(frame, cell.X, cell.Y, cell.Width, cell.Height);
                }
            }
        }

        if (Focused)
        {
            var cell = Rectangle.Round(CellOf(NumberOf(Selected)));
            cell.Inflate(-7, -7);
            ControlPaint.DrawFocusRectangle(g, cell, Color.White, Color.Black);
        }
    }

    private void DrawLock(Graphics g, RectangleF cell)
    {
        var u = cell.Width / 100;
        using var pen = new Pen(ui.SoftText, 3 * u);
        using var brush = new SolidBrush(ui.SoftText);
        g.DrawArc(pen, cell.Right - 19 * u, cell.Y + 6 * u, 10 * u, 14 * u, 180, 180);
        g.FillRectangle(brush, cell.Right - 22 * u, cell.Y + 14 * u, 16 * u, 12 * u);
    }

    // ---- Mouse

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (SpotAt(e.Location) is { } spot)
        {
            Select(spot);
            pressedAt = editable && e.Button == MouseButtons.Left ? e.Location : null;
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Cursor = editable && SpotAt(e.Location) is not null ? Cursors.Hand : Cursors.Default;
        if (pressedAt is { } start
            && (Math.Abs(e.X - start.X) > SystemInformation.DragSize.Width || Math.Abs(e.Y - start.Y) > SystemInformation.DragSize.Height))
        {
            pressedAt = null;
            DragStarted?.Invoke(Selected);
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        pressedAt = null;
        base.OnMouseUp(e);
    }

    protected override void OnDragEnter(DragEventArgs e) => Hover(e);
    protected override void OnDragOver(DragEventArgs e) => Hover(e);

    protected override void OnDragLeave(EventArgs e) => EndHover();

    protected override void OnDragDrop(DragEventArgs e)
    {
        var spot = SpotAt(PointToClient(new Point(e.X, e.Y)));
        EndHover();
        if (spot is { } at && DescribeDrop?.Invoke(e, at) is not null)
        {
            Dropped?.Invoke(e, at);
        }
    }

    private void Hover(DragEventArgs e)
    {
        var spot = SpotAt(PointToClient(new Point(e.X, e.Y)));
        var text = spot is { } at ? DescribeDrop?.Invoke(e, at) : null;
        // Ask only for what the source offers, or Windows refuses the drop.
        e.Effect = text is null ? DragDropEffects.None
            : new[] { DragDropEffects.Move, DragDropEffects.Copy, DragDropEffects.Link }.FirstOrDefault(effect => e.AllowedEffect.HasFlag(effect));
        var newTarget = text is null ? null : spot;
        if (newTarget != target || !dragging || (text ?? "") != targetText)
        {
            (target, targetText, dragging) = (newTarget, text ?? "", true);
            Invalidate();
        }
    }

    private void EndHover()
    {
        (target, targetText, dragging) = (null, "", false);
        Invalidate();
    }

    // ---- Keyboard

    protected override bool IsInputKey(KeyCodes keyData) => (keyData & KeyCodes.KeyCode) is KeyCodes.Left or KeyCodes.Right or KeyCodes.Up or KeyCodes.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var (row, column) = Math.DivRem(Selected, SpotColumns);
        var to = e.KeyCode switch
        {
            KeyCodes.Left when column > 0 => Selected - 1,
            KeyCodes.Right when column < SpotColumns - 1 => Selected + 1,
            KeyCodes.Up when row > 0 => Selected - SpotColumns,
            KeyCodes.Down when row == 0 => Selected + SpotColumns,
            _ => Selected,
        };
        if (to != Selected)
        {
            if (e.Control)
            {
                MoveWanted?.Invoke(Selected, to);
            }
            else
            {
                Select(to);
            }
        }
        else if (e.KeyCode == KeyCodes.Delete)
        {
            RemoveWanted?.Invoke(Selected);
        }

        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var image in images)
            {
                image?.Dispose();
            }
        }

        base.Dispose(disposing);
    }
}
