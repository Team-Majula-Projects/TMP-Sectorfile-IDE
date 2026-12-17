namespace TmpSectorEditor;

// Reuse GDI resources within one map paint, including dense point layers.
internal sealed class MapLabelPainter : IDisposable
{
    readonly Dictionary<float,Font> fonts = [];
    readonly Dictionary<Color,SolidBrush> brushes = [];
    public SolidBrush Brush(Color color)
    { if (!brushes.TryGetValue(color,out var brush)) brushes[color] = brush = new SolidBrush(color); return brush; }
    public void Draw(Graphics graphics,string text,PointF position,Color color,float size = 10)
    {
        if (!fonts.TryGetValue(size,out var font)) fonts[size] = font = new Font("Segoe UI",size);
        var halo = Brush(Color.FromArgb(210,20,21,24));
        graphics.DrawString(text,font,halo,position.X - 1,position.Y - 1);
        graphics.DrawString(text,font,halo,position.X + 1,position.Y + 1);
        graphics.DrawString(text,font,Brush(color),position.X,position.Y);
    }
    public void Dispose() { foreach (var font in fonts.Values) font.Dispose(); foreach (var brush in brushes.Values) brush.Dispose(); }
}
