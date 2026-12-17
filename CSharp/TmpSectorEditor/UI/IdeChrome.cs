using System.Drawing.Drawing2D;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

internal static class IdeDrawing
{
    public static bool PaintToolbarBackground(Control control, Graphics graphics)
    {
        var offset = Point.Empty;
        for (Control? ancestor = control; ancestor != null; ancestor = ancestor.Parent)
        {
            if (ancestor is IdeToolbar toolbar)
            { toolbar.PaintBackground(graphics,control.ClientRectangle,offset); return true; }
            offset.Offset(ancestor.Location);
        }
        return false;
    }
    public static void FillRoundedRectangle(this Graphics graphics, Brush brush, RectangleF rectangle, float radius)
    {
        using var path = new GraphicsPath(); float diameter = radius * 2;
        path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure(); graphics.FillPath(brush, path);
    }
    public static void FileIcon(Graphics g, Rectangle bounds, Color color, bool folder = false)
    {
        var state = g.Save(); g.TranslateTransform(bounds.X, bounds.Y); g.ScaleTransform(bounds.Width / 16f, bounds.Height / 16f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.1f) { LineJoin = LineJoin.Round };
        if (folder) g.DrawLines(pen, [new(1, 5), new(1, 13), new(15, 13), new(15, 4), new(8, 4), new(6, 2), new(1, 2), new(1, 5)]);
        else
        {
            g.DrawLines(pen, [new(3, 1), new(9, 1), new(13, 5), new(13, 15), new(3, 15), new(3, 1)]);
            g.DrawLines(pen, [new(9, 1), new(9, 5), new(13, 5)]);
            g.DrawLine(pen, 5, 8, 10, 8); g.DrawLine(pen, 5, 11, 10, 11);
        }
        g.Restore(state);
    }
}

internal sealed class IdeToolbar : Panel
{
    public IdeToolbar() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw,true); }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        // Every child uses this toolbar's gradient coordinates. Repaint all of
        // them when its width changes, including maximise/restore and DPI moves.
        Invalidate(true);
    }
    public void PaintBackground(Graphics graphics, Rectangle bounds, Point offset)
    {
        if (Width < 1 || Height < 1) return;
        using var gradient = new LinearGradientBrush(new Rectangle(-offset.X,-offset.Y,Width,Height), Theme.ToolbarTint, Theme.Panel, LinearGradientMode.Horizontal);
        gradient.Blend = new Blend { Positions = [0, .4f, 1], Factors = [0, 1, 1] };
        graphics.FillRectangle(gradient,bounds);
        using var line = new Pen(Theme.Divider); graphics.DrawLine(line,-offset.X,Height - 1 - offset.Y,Width - offset.X,Height - 1 - offset.Y);
    }
    protected override void OnPaintBackground(PaintEventArgs e) => PaintBackground(e.Graphics,ClientRectangle,Point.Empty);
}

internal sealed class IdeToolbarGroup : FlowLayoutPanel
{
    public IdeToolbarGroup() { BackColor = Color.Transparent; DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw,true); }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (!IdeDrawing.PaintToolbarBackground(this,e.Graphics)) base.OnPaintBackground(e);
    }
}

internal sealed class ChromeButton : Button
{
    bool hovered, pressed;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool WindowStateIcon { get; set; }
    public ChromeButton()
    {
        FlatStyle = FlatStyle.Flat;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
    }
    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (!IdeDrawing.PaintToolbarBackground(this,e.Graphics))
            e.Graphics.Clear(Parent?.BackColor is {} parent && parent != Color.Transparent ? parent : Theme.Panel);
        var bounds = new RectangleF(.5f, .5f, Width - 1, Height - 1);
        Color hover = FlatAppearance.MouseOverBackColor.IsEmpty ? Theme.Hover : FlatAppearance.MouseOverBackColor;
        if (hovered || pressed || BackColor != Color.Transparent)
        { using var fill = new SolidBrush(pressed ? Theme.Selected : hovered ? hover : BackColor); e.Graphics.FillRoundedRectangle(fill, bounds, 4); }
        if (FlatAppearance.BorderSize > 0) { using var border = new Pen(FlatAppearance.BorderColor.IsEmpty ? Theme.Border : FlatAppearance.BorderColor); e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1); }
        var alignment = TextAlign is ContentAlignment.MiddleLeft or ContentAlignment.TopLeft or ContentAlignment.BottomLeft ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter;
        if (WindowStateIcon) DrawWindowStateIcon(e.Graphics);
        else TextRenderer.DrawText(e.Graphics, Text, Font, Rectangle.Inflate(ClientRectangle, -7, 0), Enabled ? ForeColor : Theme.Muted, alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4), Theme.Text, Theme.Surface);
    }
    void DrawWindowStateIcon(Graphics graphics)
    {
        var smoothing = graphics.SmoothingMode; graphics.SmoothingMode = SmoothingMode.None;
        float scale = DeviceDpi / 96f;
        int size = Math.Max(10,(int)Math.Round(10 * scale)), shift = Math.Max(3,(int)Math.Round(3 * scale));
        int x = (Width - size) / 2, y = (Height - size) / 2;
        using var pen = new Pen(Enabled ? ForeColor : Theme.Muted,Math.Max(1,(int)Math.Round(scale)));
        if (FindForm()?.WindowState == FormWindowState.Maximized)
        {
            int front = size - shift;
            graphics.DrawLines(pen,[new(x + shift,y + shift),new(x + shift,y),new(x + size,y),new(x + size,y + front),new(x + front,y + front)]);
            graphics.DrawRectangle(pen,x,y + shift,front,front);
        }
        else graphics.DrawRectangle(pen,x,y,size,size);
        graphics.SmoothingMode = smoothing;
    }
}

internal sealed class EditorTabStrip : Panel
{
    int offset;
    bool arranging;
    public EditorTabStrip() { DoubleBuffered = true; }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e); ArrangeTabs();
    }
    void ArrangeTabs()
    {
        if (arranging) return; arranging = true;
        try
        {
            int total = Controls.Cast<Control>().Sum(c => c.Width);
            offset = Math.Clamp(offset, 0, Math.Max(0, total - ClientSize.Width));
            int x = -offset;
            foreach (Control tab in Controls) { tab.SetBounds(x, 0, tab.Width, ClientSize.Height); x += tab.Width; }
        }
        finally { arranging = false; }
    }
    public new void ScrollControlIntoView(Control tab)
    {
        int start = 0;
        foreach (Control item in Controls) { if (item == tab) break; start += item.Width; }
        if (start < offset) offset = start;
        else if (start + tab.Width > offset + ClientSize.Width) offset = start + tab.Width - ClientSize.Width;
        ArrangeTabs();
    }
    public void ScrollBy(int delta) { offset += delta; ArrangeTabs(); }
    protected override void OnMouseWheel(MouseEventArgs e) { ScrollBy(-e.Delta); base.OnMouseWheel(e); }
}

internal sealed class EditorTab : Control
{
    public readonly Document Document;
    public bool Active;
    public string Label = "";
    bool hovered, closeHovered;
    readonly Action select, close;
    public EditorTab(Document document, Action select, Action close)
    {
        Document = document; this.select = select; this.close = close;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Height = 36; Margin = Padding.Empty; Padding = Padding.Empty; Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PageTab;
    }
    protected override void OnMouseMove(MouseEventArgs e) { hovered = true; closeHovered = e.X >= Width - 28; Invalidate(); base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = closeHovered = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseWheel(MouseEventArgs e) { if (Parent is EditorTabStrip strip) strip.ScrollBy(-e.Delta); base.OnMouseWheel(e); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Left && e.X >= Width - 28) close();
        else if (e.Button == MouseButtons.Left) select();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Active ? Theme.Background : hovered ? Theme.Surface : Theme.Panel);
        float scale = DeviceDpi / 96f;
        var kind = FileVisuals.Kind(Document.Path); var color = FileVisuals.ColorFor(kind);
        FileVisuals.DrawIcon(e.Graphics, new Rectangle((int)(12 * scale), (Height - (int)(16 * scale)) / 2, (int)(16 * scale), (int)(16 * scale)), kind);
        TextRenderer.DrawText(e.Graphics, Label, Font, new Rectangle((int)(35 * scale), 0, Width - (int)(64 * scale), Height - 2), Active ? color : Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        int x = Width - (int)(18 * scale), y = Height / 2;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (Document.Dirty && !closeHovered) { using var dot = new SolidBrush(Theme.Muted); e.Graphics.FillEllipse(dot, x - 3, y - 3, 6, 6); }
        else if (Active || hovered) { using var pen = new Pen(closeHovered ? Theme.Text : Theme.Muted, 1.1f); e.Graphics.DrawLine(pen, x - 3, y - 3, x + 3, y + 3); e.Graphics.DrawLine(pen, x + 3, y - 3, x - 3, y + 3); }
        if (Active) { using var accent = new SolidBrush(Theme.Accent); e.Graphics.FillRectangle(accent, 0, Height - Math.Max(2, (int)(3 * scale)), Width, Math.Max(2, (int)(3 * scale))); }
    }
}
