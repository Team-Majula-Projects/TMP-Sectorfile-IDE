using System.Drawing.Drawing2D;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

internal enum FileIconKind { Folder, Sector, Definition, Polygon, Line, Points, Fix, Ndb, Vor, Other }

internal static class FileVisuals
{
    public static FileIconKind Kind(string? path)
    {
        string ext = Formats.Ext(path);
        return ext switch
        {
            ".isc" or ".sct" => FileIconKind.Sector,
            ".def" or ".clr" => FileIconKind.Definition,
            ".fix" => FileIconKind.Fix,
            ".ndb" => FileIconKind.Ndb,
            ".vor" => FileIconKind.Vor,
            _ when Formats.Polygon.Contains(ext) => FileIconKind.Polygon,
            _ when Formats.Modes.GetValueOrDefault(ext) == "lines" => FileIconKind.Line,
            _ when Formats.PointFields.ContainsKey(ext) => FileIconKind.Points,
            _ => FileIconKind.Other
        };
    }
    public static string Key(FileIconKind kind) => kind.ToString();
    public static Color ColorFor(FileIconKind kind) => kind switch
    {
        FileIconKind.Sector => Theme.Accent,
        FileIconKind.Definition => Color.FromArgb(217,180,119),
        FileIconKind.Polygon => Color.FromArgb(177,144,229),
        FileIconKind.Line => Color.FromArgb(137,167,246),
        FileIconKind.Points or FileIconKind.Fix or FileIconKind.Ndb or FileIconKind.Vor => Theme.String,
        _ => Theme.Muted
    };
    public static void DrawIcon(Graphics graphics, Rectangle bounds, FileIconKind kind)
    {
        Color color = ColorFor(kind);
        if (kind is FileIconKind.Folder or FileIconKind.Sector or FileIconKind.Definition or FileIconKind.Other)
        { IdeDrawing.FileIcon(graphics,bounds,color,kind == FileIconKind.Folder); return; }
        var state = graphics.Save();
        graphics.TranslateTransform(bounds.X,bounds.Y); graphics.ScaleTransform(bounds.Width / 16f,bounds.Height / 16f);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color,1.25f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var fill = new SolidBrush(color);
        switch (kind)
        {
            case FileIconKind.Polygon:
                PointF[] polygon = [new(2,5),new(10,2),new(14,9),new(8,14),new(2,11)];
                using (var tint = new SolidBrush(Color.FromArgb(35,color))) graphics.FillPolygon(tint,polygon);
                graphics.DrawPolygon(pen,polygon); break;
            case FileIconKind.Line:
                graphics.DrawLines(pen,[new(2,12),new(6,5),new(10,10),new(14,3)]);
                graphics.FillEllipse(fill,.6f,10.6f,2.8f,2.8f); graphics.FillEllipse(fill,12.6f,1.6f,2.8f,2.8f); break;
            case FileIconKind.Points:
                foreach (var p in new PointF[] { new(4,4),new(12,6),new(7,12) }) graphics.FillEllipse(fill,p.X - 1.8f,p.Y - 1.8f,3.6f,3.6f);
                break;
            case FileIconKind.Fix:
                graphics.DrawPolygon(pen,[new(8,2),new(14,13),new(2,13)]); break;
            case FileIconKind.Ndb:
                foreach (var (radius,count) in new[] { (6.1f,14),(3.7f,9) })
                    for (int i = 0; i < count; i++)
                    { double angle = i * Math.PI * 2 / count; graphics.FillEllipse(fill,8 + (float)Math.Cos(angle) * radius - .65f,8 + (float)Math.Sin(angle) * radius - .65f,1.3f,1.3f); }
                graphics.FillEllipse(fill,6.7f,6.7f,2.6f,2.6f); break;
            case FileIconKind.Vor:
                graphics.DrawPolygon(pen,new PointF[] { new(14,8),new(11,13.2f),new(5,13.2f),new(2,8),new(5,2.8f),new(11,2.8f) });
                graphics.FillEllipse(fill,6.7f,6.7f,2.6f,2.6f); break;
        }
        graphics.Restore(state);
    }
}
