namespace StreamyDeckyDuck.Plugins;

/// <summary>Drawing helpers. Every key is drawn on a 72x72 grid.</summary>
public static class DeckGraphics
{
    /// <summary>An icon above a label. A long label gets two lines and a smaller icon.</summary>
    public static void DrawIconAndLabel(this Graphics g, string label, Color colour, Action<RectangleF> drawIcon)
    {
        using var font = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
        if (g.MeasureString(label, font, int.MaxValue, StringFormat.GenericTypographic).Width <= 70 || !label.Contains(' '))
        {
            drawIcon(new RectangleF(14, 4, 44, 44));
            DrawText(g, label, new RectangleF(1, 50, 70, 20), 13, FontStyle.Regular, colour, wrap: false);
        }
        else
        {
            drawIcon(new RectangleF(18, 1, 36, 36));
            DrawText(g, label, new RectangleF(1, 38, 70, 33), 13, FontStyle.Regular, colour, wrap: true);
        }
    }

    /// <summary>Draws centred text at the largest size that fits, up to maxFontSize.</summary>
    public static void DrawText(this Graphics g, string text, RectangleF area, float maxFontSize, FontStyle style, Color colour, bool wrap)
    {
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };
        if (wrap)
        {
            format.FormatFlags &= ~StringFormatFlags.NoWrap;
        }
        else
        {
            format.FormatFlags |= StringFormatFlags.NoWrap;
        }

        using var brush = new SolidBrush(colour);
        const float minFontSize = 9;
        for (var fontSize = maxFontSize; ; fontSize--)
        {
            using var font = new Font("Segoe UI", fontSize, style, GraphicsUnit.Pixel);
            var needed = g.MeasureString(text, font, wrap ? (int)area.Width : int.MaxValue, format);
            if (fontSize <= minFontSize || (needed.Width <= area.Width && needed.Height <= area.Height))
            {
                g.DrawString(text, font, brush, area, format);
                return;
            }
        }
    }
}
