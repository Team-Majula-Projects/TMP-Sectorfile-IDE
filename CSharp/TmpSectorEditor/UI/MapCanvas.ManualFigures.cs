using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MapCanvas
{
    GeoPoint? figureAnchor;
    GeoPoint figureEnd;
    bool firstFigurePress;
    List<GeoPoint> figureOutline = [];
    int? previewDashCount;
    bool CircleFigureTool => Tool is MapTool.Circle or MapTool.DashedCircle;
    bool DashedFigureTool => Tool is MapTool.DashedCircle or MapTool.DashedRectangle;
    bool ManualFigureTool => EditMode != MapEditMode.Air && L.Preferences.ManualFigures && Tool is MapTool.Circle or MapTool.Rectangle or MapTool.DashedCircle or MapTool.DashedRectangle;
    public string? AutomaticFigureFormat => Formats.FigureFormat(Current?.Path);
    void ShowManualFigureDialog(GeoPoint origin)
    {
        bool rectangle = Tool is MapTool.Rectangle or MapTool.DashedRectangle, dashed = DashedFigureTool;
        down = false; Capture = false; ClearManualFigure(); snapPosition = null;
        Dialogs.Figure(FindForm()!,L,origin,rectangle,CaptureDrawnTarget(),DrawingColor,dashed);
        RefreshScene();
    }
    void StartManualFigure(Point position)
    {
        if (AutomaticFigureFormat == null) { ShowManualFigureDialog(Snap(position)); return; }
        firstFigurePress = figureAnchor == null;
        if (firstFigurePress) figureAnchor = Snap(position);
        UpdateManualFigure(position);
    }
    void UpdateManualFigure(Point position)
    {
        if (figureAnchor is not {} anchor) return;
        figureEnd = Snap(position); mouseLast = Point.Round(Screen(figureEnd)); figureOutline.Clear();
        if (CircleFigureTool)
        {
            double radius = Coordinates.BearingDistance(anchor,figureEnd).Distance;
            if (radius > .001) figureOutline = Figures.Circle(anchor,radius);
        }
        else if (Math.Abs(anchor.Lon - figureEnd.Lon) > 1e-10 && Math.Abs(anchor.Lat - figureEnd.Lat) > 1e-10)
            figureOutline = [anchor,new(figureEnd.Lon,anchor.Lat),figureEnd,new(anchor.Lon,figureEnd.Lat)];
        Invalidate();
    }
    void ClearManualFigure() { figureAnchor = null; figureOutline.Clear(); previewDashCount = null; }
    void FinishManualFigure()
    {
        if (AutomaticFigureFormat == null) { ShowManualFigureDialog(figureAnchor ?? ToGeo(new PointF(Width / 2f,Height / 2f))); return; }
        if (figureAnchor == null || figureOutline.Count < 3) { Status?.Invoke(L.T("Choose a different point to set the figure size.")); return; }
        if (figureOutline.Any(point => !point.IsValid || Math.Abs(point.Lat) > 85)) { Status?.Invoke(L.T("Figure is outside map bounds.")); return; }
        bool tfl = AutomaticFigureFormat == ".tfl";
        var sourceAnchor = figureAnchor.Value; var sourceEnd = figureEnd; var outline = figureOutline.ToList();
        bool circle = CircleFigureTool,dashed = DashedFigureTool; string color = DrawingColor; var append = CaptureDrawnTarget();
        int count = L.Preferences.FigureDashCount;
        if (dashed)
        {
            down = false; Capture = false;
            int? chosen = Dialogs.DashCount(FindForm(),L,count,chosenCount => { if (figureAnchor == sourceAnchor && figureEnd == sourceEnd) { previewDashCount = chosenCount; Invalidate(); } },!circle,chosenCount => Figures.DashedOutline(outline,chosenCount,tfl,color));
            if (chosen == null) { if (figureAnchor == sourceAnchor && figureEnd == sourceEnd) Cancel(); return; }
            count = chosen.Value; L.Preferences.FigureDashCount = count; L.Preferences.Save();
        }
        string suffix = tfl ? ".tfl" : ".geo";
        var anchor = circle ? sourceAnchor : new GeoPoint(outline.Min(point => point.Lon),outline.Min(point => point.Lat));
        var parameters = new ObjectParameters { Kind = circle ? "Circle" : "Rectangle", Anchor = anchor, Tfl = tfl, Color = color, Dashed = dashed, Count = count,
            Radius = Coordinates.BearingDistance(sourceAnchor,sourceEnd).Distance,
            Width = Math.Abs(sourceEnd.Lon - sourceAnchor.Lon) * Coordinates.Unit * Coordinates.Factor(anchor.Lat), Height = Math.Abs(sourceEnd.Lat - sourceAnchor.Lat) * Coordinates.Unit };
        string value = parameters.Drawing();
        if (figureAnchor == sourceAnchor && figureEnd == sourceEnd) { ClearManualFigure(); down = false; Capture = false; snapPosition = null; }
        append(value,suffix); RefreshScene();
    }
    void DrawManualFigure(Graphics graphics)
    {
        if (figureAnchor is not {} anchor) return;
        Color color = Formats.ResolveColor(DrawingColor,Project.Colors);
        using var pen = new Pen(color,2); using var fill = new SolidBrush(Color.FromArgb(45,color));
        if (figureOutline.Count >= 3)
        {
            var points = figureOutline.Select(Screen).ToArray();
            if (DashedFigureTool)
            {
                if (figureOutline.All(point => point.IsValid && Math.Abs(point.Lat) <= 85))
                    foreach (var dash in Figures.CountedDashes(figureOutline,previewDashCount ?? L.Preferences.FigureDashCount)) graphics.DrawLines(pen,dash.Select(Screen).ToArray());
            }
            else { if (AutomaticFigureFormat == ".tfl") graphics.FillPolygon(fill,points); graphics.DrawPolygon(pen,points); }
        }
        var start = Screen(anchor); var end = Screen(figureEnd);
        graphics.FillEllipse(Brushes.White,start.X - 3,start.Y - 3,6,6);
        string size;
        if (CircleFigureTool)
        {
            graphics.DrawLine(pen,start,end);
            size = $"R {Coordinates.BearingDistance(anchor,figureEnd).Distance:F1} m";
        }
        else size = $"{Coordinates.BearingDistance(anchor,new(figureEnd.Lon,anchor.Lat)).Distance:F1} × {Coordinates.BearingDistance(anchor,new(anchor.Lon,figureEnd.Lat)).Distance:F1} m";
        TextRenderer.DrawText(graphics,size,Font,new Point((int)end.X + 12,(int)end.Y + 12),Theme.Text,Theme.Panel);
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && down && figureAnchor != null) { down = false; ClearManualFigure(); Invalidate(); }
    }
}
