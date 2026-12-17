using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed class ErrorScrollMarkers : Control
{
    int lineCount = 1;
    int[] lines = [];
    public event Action<int>? LineSelected;
    public ErrorScrollMarkers()
    {
        DoubleBuffered = true; BackColor = Theme.Background; Cursor = Cursors.Hand;
        SetStyle(ControlStyles.Selectable, false); TabStop = false;
    }
    public void UpdateErrors(IEnumerable<Problem> issues, int totalLines)
    {
        lineCount = Math.Max(1, totalLines);
        lines = issues.Where(p => !p.Warning).Select(p => p.Line).Distinct().Order().ToArray();
        Invalidate();
    }
    public int PositionForLine(int line) => (int)Math.Round(Math.Clamp(line - 1d, 0, lineCount - 1) / Math.Max(1, lineCount - 1) * Math.Max(0, Height - MarkerHeight));
    int MarkerHeight => Math.Max(3, DeviceDpi / 32);
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var brush = new SolidBrush(Color.Salmon);
        foreach (int line in lines) e.Graphics.FillRectangle(brush, 0, PositionForLine(line), Width, MarkerHeight);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && lines.Length > 0)
            LineSelected?.Invoke(lines.MinBy(line => Math.Abs(PositionForLine(line) + MarkerHeight / 2 - e.Y)));
    }
}
