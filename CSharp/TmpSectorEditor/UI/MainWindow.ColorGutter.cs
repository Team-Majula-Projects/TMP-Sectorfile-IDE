using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    const int ColorSwatchSlots = 2;
    int ColorSwatchSize => Math.Max(10, (int)Math.Round(12 * DeviceDpi / 96f));
    int ColorSwatchGap => Math.Max(3, (int)Math.Round(4 * DeviceDpi / 96f));
    int ColorSwatchPadding => Math.Max(4, DeviceDpi / 16);
    int ColorGutterWidth => ColorSwatchPadding + ColorSwatchSlots * (ColorSwatchSize + ColorSwatchGap);
    string gutterColorTip = "";
    int[]? editorCustomColors;

    IReadOnlyList<ColorLiteral> RowColorLiterals(int start)
    {
        string text = Current.Text;
        if (start < 0 || start >= text.Length) return Array.Empty<ColorLiteral>();
        int end = text.IndexOf('\n', start); if (end < 0) end = text.Length;
        return ColorLiterals.InRow(text.AsSpan(start, end - start), start, Current.Path);
    }
    Rectangle ColorSwatchBounds(int slot, int rowY, int rowHeight) => new(
        ColorSwatchPadding + slot * (ColorSwatchSize + ColorSwatchGap), rowY + (rowHeight - ColorSwatchSize) / 2, ColorSwatchSize, ColorSwatchSize);

    void DrawColorSwatches(Graphics graphics, int start, int rowY, int rowHeight)
    {
        var colors = RowColorLiterals(start);
        for (int i = 0; i < Math.Min(ColorSwatchSlots, colors.Count); i++)
        {
            var bounds = ColorSwatchBounds(i, rowY, rowHeight);
            // Checkerboard keeps transparent and very dark colours distinguishable.
            using var light = new SolidBrush(Color.FromArgb(190, 190, 190));
            using var dark = new SolidBrush(Color.FromArgb(105, 105, 105));
            graphics.FillRectangle(light, bounds);
            int half = (bounds.Width + 1) / 2;
            graphics.FillRectangle(dark, bounds.X, bounds.Y, half, half);
            graphics.FillRectangle(dark, bounds.X + half, bounds.Y + half, bounds.Width - half, bounds.Height - half);
            using var fill = new SolidBrush(colors[i].Color); graphics.FillRectangle(fill, bounds);
            using var border = new Pen(Theme.Muted); graphics.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            if (i == ColorSwatchSlots - 1 && colors.Count > ColorSwatchSlots)
            {
                int x = bounds.Right - 4, y = bounds.Bottom - 4;
                graphics.FillRectangle(Brushes.Black, x - 2, y - 2, 5, 5);
                graphics.DrawLine(Pens.White, x - 1, y, x + 1, y); graphics.DrawLine(Pens.White, x, y - 1, x, y + 1);
            }
        }
    }
    IReadOnlyList<ColorLiteral> GutterColorsAt(Point point)
    {
        if (!HasEditorDocument || !Editor.IsHandleCreated || point.X >= ColorGutterWidth) return Array.Empty<ColorLiteral>();
        int line = Editor.GetLineFromCharIndex(Editor.GetCharIndexFromPosition(new Point(0, point.Y)));
        int start = Editor.GetFirstCharIndexFromLine(line);
        if (start < 0) return Array.Empty<ColorLiteral>();
        var colors = RowColorLiterals(start); int y = Editor.GetPositionFromCharIndex(start).Y;
        int height = TextRenderer.MeasureText("0", Editor.Font).Height;
        for (int slot = 0; slot < Math.Min(ColorSwatchSlots, colors.Count); slot++)
        {
            if (!ColorSwatchBounds(slot, y, height).Contains(point)) continue;
            if (slot == ColorSwatchSlots - 1 && colors.Count > ColorSwatchSlots) return colors.Skip(slot).ToArray();
            return new[] { colors[slot] };
        }
        return Array.Empty<ColorLiteral>();
    }
    void GutterMouseMove(object? sender, MouseEventArgs e)
    {
        var colors = GutterColorsAt(e.Location);
        gutter.Cursor = colors.Count > 0 ? Cursors.Hand : Cursors.Default;
        string tip = colors.Count == 0 ? "" : colors.Count > 1 ? L.T("More colours…") : L.T("Change colour") + ": " + colors[0].Text;
        if (tip == gutterColorTip) return;
        gutterColorTip = tip; tooltips.SetToolTip(gutter, tip);
    }
    void GutterMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var colors = GutterColorsAt(e.Location); if (colors.Count == 0) return;
        if (colors.Count == 1) { PickEditorColor(colors[0]); return; }
        var doc = Current; string text = doc.Text;
        var menu = Theme.Menu();
        foreach (var literal in colors)
        {
            var item = new ToolStripMenuItem(literal.Text) { ToolTipText = literal.Text };
            item.Click += (_, _) => { if (Current == doc && ReferenceEquals(doc.Text, text)) PickEditorColor(literal); }; menu.Items.Add(item);
        }
        Theme.ShowMenu(menu, gutter, e.Location);
    }
    bool IsCurrentColorLiteral(ColorLiteral literal) => literal.Offset >= 0 && literal.Offset <= Current.Text.Length - literal.Length &&
        Current.Text.AsSpan(literal.Offset, literal.Length).SequenceEqual(literal.Text);

    void PickEditorColor(ColorLiteral literal)
    {
        if (!IsCurrentColorLiteral(literal)) return;
        var doc = Current; string text = doc.Text;
        ClearEditorHint(); colorCompletion.Hide();
        using var dialog = new ColorDialog { Color = Color.FromArgb(literal.Color.R, literal.Color.G, literal.Color.B), FullOpen = true, AnyColor = true };
        if (editorCustomColors != null) dialog.CustomColors = editorCustomColors;
        var result = NativeDialogs.Show(dialog,this); editorCustomColors = dialog.CustomColors;
        if (result == DialogResult.OK && Current == doc && ReferenceEquals(doc.Text, text)) ReplaceEditorColor(literal, dialog.Color);
        Editor.Focus();
    }
    bool ReplaceEditorColor(ColorLiteral literal, Color chosen)
    {
        if (!IsCurrentColorLiteral(literal)) return false;
        string replacement = literal.WithColor(chosen);
        if (replacement == literal.Text) return true;
        int start = Editor.SelectionStart, end = start + Editor.SelectionLength;
        var scroll = Point.Empty; SendMessage(Editor.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref scroll);
        int MapOffset(int position) => position <= literal.Offset ? position : position >= literal.Offset + literal.Length ? position + replacement.Length - literal.Length : literal.Offset + Math.Min(position - literal.Offset, replacement.Length);
        int selection = MapOffset(start), selectionEnd = MapOffset(end);
        string text = Current.Text;
        ApplyText(Current, string.Concat(text.AsSpan(0, literal.Offset), replacement.AsSpan(), text.AsSpan(literal.Offset + literal.Length)));
        Editor.Select(selection, selectionEnd - selection); SendMessage(Editor.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref scroll);
        HighlightVisible(); gutter.Invalidate();
        return true;
    }
}
