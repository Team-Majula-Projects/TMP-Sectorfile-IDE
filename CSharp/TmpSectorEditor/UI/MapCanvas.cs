using System.ComponentModel;
using System.Drawing.Drawing2D;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public enum MapTool { Pan, Select, Edit, Line, DashedLine, LaunchPoint, Polygon, Circle, Rectangle, Text, Point, Insert, FreehandPolygon, Holding, RunwayMarking, AiracImport, ZonesImport, DashedCircle, DashedRectangle, SmoothProcedure }
public sealed partial class MapCanvas : Control
{
    public SectorProject Project { get; }
    public Localization L { get; }
    public TileLayer Tiles { get; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Editing { get => EditMode != MapEditMode.View; set => EditMode = value ? Editing ? EditMode : MapEditMode.Ground : MapEditMode.View; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowVertices
    {
        get => showVertices;
        set
        {
            if (showVertices == value) return; showVertices = value;
            if (!value && Tool == MapTool.Select) { selectedVertex = null; selectedChain = null; preview.Clear(); }
            if (value && Tool == MapTool.Select) Status?.Invoke(L.T(VertexSelectionHint));
            RefreshScene();
        }
    }
    bool showVertices;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Satellite { get => Tiles.Enabled; set { Tiles.Enabled = value; RefreshScene(); } }
    public bool UseSatellite => Satellite;
    public int Zoom { get; private set; } = 15;
    public GeoPoint Center { get; private set; } = new(37.5, 55.5);
    public MapTool Tool { get; private set; } = MapTool.Pan;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string DrawingColor { get; set; } = "APRON";
    public double DashLength = 10, DashGap = 5, LaunchRadius = 10;
    public bool DashedTfl;
    public string LaunchName = "1";
    public string LaunchTextColor = "DEFA";
    public string? LaunchTflPath, LaunchGeoPath;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Document? Current { get; set; }
    public HashSet<string> HiddenPolygonColors { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<BeaconPreviewPoint> BeaconPreview { get; } = [];
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ComparisonLabels {get;set;}
    public static Color BeaconPreviewColor(BeaconPreviewState state) => state switch
    { BeaconPreviewState.Previous=>Color.FromArgb(255,124,105),BeaconPreviewState.Added=>Color.FromArgb(77,173,255),_=>Color.FromArgb(96,220,148) };
    string beaconHint="";
    public event Action<Document, string>? Edited;
    public event Action<Document, Vertex>? SourceSelected;
    public event Action<Document,int,int>? SourceRangeSelected;
    public event Action<string>? Status;
    public event Action<MapTool>? ToolChanged;
    public event Action<GeoPoint>? NamedPointRequested;
    public event Action<GeoPoint>? HoldingRequested;
    public event Action<GeoPoint>? RunwayMarkingRequested;
    public event Action<string, string>? Drawn;
    public event Action<string, string>? LaunchDrawn;
    Bitmap? background;
    readonly List<GeoPoint> draft = [];
    Point mouseDown, mouseLast;
    GeoPoint? snapPosition;
    GeoPoint startCenter;
    bool down, moved, panDrag;
    (Document Doc, Vertex Vertex)? selectedVertex;
    (Document Doc, int Start, int End,string Text)? selectedChain;
    (Document Doc, ObjectRange Range, List<Vertex> Vertices)? selectedObject;
    Dictionary<int, GeoPoint> preview = [];
    string transformMode = "move";
    GeoPoint transformAnchor, startLocation;
    float pendingAngle;
    Panel? textFrame;
    RichTextBox? textInput;
    ComboBox? textFormat;
    GeoPoint textAnchor;
    readonly ToolTip hints = new() { AutoPopDelay = 10000 };
    readonly System.Windows.Forms.Timer tileRefreshTimer = new() { Interval = 50 };
    readonly List<(Document Doc, List<Shape> Shapes, int Count)> sceneSources = [];
    readonly List<(Document Doc, Shape Shape)> scene = [];
    int sceneRevision;
    readonly HashSet<string> sceneHiddenColors = new(StringComparer.OrdinalIgnoreCase);
    public MapCanvas(SectorProject project, Localization l,HttpClient? tileHttp = null)
    {
        Project = project; L = l; DoubleBuffered = true; ResizeRedraw = true; TabStop = true; BackColor = Theme.Background; Dock = DockStyle.Fill;
        tileRefreshTimer.Tick += (_, _) => { tileRefreshTimer.Stop(); RefreshScene(); };
        Tiles = new(this,tileHttp); Tiles.Updated += () => { if (!tileRefreshTimer.Enabled) tileRefreshTimer.Start(); };
        MouseDown += OnMouseDownMap; MouseMove += OnMouseMoveMap; MouseUp += OnMouseUpMap; MouseWheel += OnWheelMap; KeyDown += OnKeyMap;
        MouseDoubleClick += (_,e) => { if (Editing && Tool == MapTool.Edit && e.Button == MouseButtons.Left && SelectedNativePoint() != null) { down = false; Capture = false; EditSelectedPoint(); } };
        MouseLeave += (_, _) => { hints.Hide(this); beaconHint=""; if (!down) { snapPosition = null; Invalidate(); } };
    }
    protected override void Dispose(bool disposing) { if (disposing) { tileRefreshTimer.Dispose(); Tiles.Dispose(); background?.Dispose(); hints.Dispose(); } base.Dispose(disposing); }
    public IEnumerable<(Document Doc, Shape Shape)> Scene()
    {
        int index = 0; bool changed = !sceneHiddenColors.SetEquals(HiddenPolygonColors);
        foreach (var doc in Project.Documents.Values)
        {
            if (!doc.Visible) continue;
            var shapes = Project.Shapes(doc);
            if (sceneRouteVersions.GetValueOrDefault(doc,-1) != doc.RouteVisibilityVersion) changed = true;
            if (index >= sceneSources.Count || sceneSources[index].Doc != doc || !ReferenceEquals(sceneSources[index].Shapes, shapes) || sceneSources[index].Count != shapes.Count) changed = true;
            index++;
        }
        if (!changed && index == sceneSources.Count) return scene;
        sceneRevision++; sceneSources.Clear(); scene.Clear(); sceneHiddenColors.Clear(); sceneHiddenColors.UnionWith(HiddenPolygonColors); sceneRouteVersions.Clear();
        var activeDocuments = Project.Documents.Values.ToHashSet();
        foreach (var key in routeColors.Keys.Where(key => !activeDocuments.Contains(key.Document)).ToArray()) routeColors.Remove(key);
        foreach (var doc in routeCatalogs.Keys.Where(doc => !activeDocuments.Contains(doc)).ToArray()) routeCatalogs.Remove(doc);
        foreach (var doc in Project.Documents.Values) if (doc.Visible)
        {
            var shapes = Project.Shapes(doc); sceneSources.Add((doc, shapes, shapes.Count)); sceneRouteVersions[doc] = doc.RouteVisibilityVersion;
            foreach (var shape in shapes) if (shape.Route is {} route) RouteColor(doc,route.Key);
        }
        // Preserve source order within the polygon and line passes.
        foreach (bool polygons in new[] { true, false })
            foreach (var source in sceneSources) foreach (var shape in source.Shapes)
                if (shape.Polygon == polygons && (!polygons || !HiddenPolygonColors.Contains(shape.Fill)) && (shape.Route == null || source.Doc.IsRouteVisible(shape.Route.Key))) scene.Add((source.Doc, shape));
        return scene;
    }
    public PointF Screen(GeoPoint point)
    {
        bool elliptical = Tiles.Provider == "Yandex" && UseSatellite; var p = Coordinates.World(point, Zoom, elliptical); var c = Coordinates.World(Center, Zoom, elliptical);
        return new((float)(p.X - c.X + ClientSize.Width / 2d), (float)(p.Y - c.Y + ClientSize.Height / 2d));
    }
    public GeoPoint ToGeo(PointF screen)
    {
        bool elliptical = Tiles.Provider == "Yandex" && UseSatellite; var c = Coordinates.World(Center, Zoom, elliptical); return Coordinates.Geographic(screen.X + c.X - ClientSize.Width / 2d, screen.Y + c.Y - ClientSize.Height / 2d, Zoom, elliptical);
    }
    public void SetTool(MapTool tool)
    {
        // Standalone canvases may prepare a tool before enabling editing.
        if (EditMode == MapEditMode.Air && !ToolAvailable(EditMode,tool)) tool = MapTool.Pan;
        Cancel(); Tool = tool; Cursor = tool == MapTool.Pan ? Cursors.Hand : Cursors.Cross; ToolChanged?.Invoke(tool);
        Status?.Invoke(L.T(ManualFigureTool ? CircleFigureTool ? "Choose the centre, then the radius. Drag or click twice. Esc cancels." : "Choose two opposite corners. Drag or click twice. Esc cancels." : tool == MapTool.RunwayMarking ? "Click the map to place a runway marking." : tool == MapTool.Holding ? "Click the map to place the holding fix." : tool == MapTool.FreehandPolygon ? "Hold the left mouse button to draw a polygon; release to finish. Esc cancels." : tool == MapTool.Text ? "Click the map to place text." : tool == MapTool.Insert ? "Click an edge or inside a polygon to insert a vertex." : ""));
        if (EditMode == MapEditMode.Air && tool == MapTool.Edit) Status?.Invoke(L.T("Drag a vertex to change the route. Double-click or right-click a named point to edit its parameters."));
        if (EditMode == MapEditMode.Air && ParameterFigureTool(tool)) Status?.Invoke(L.T("Figures use parameters. Click the map to choose an origin."));
        if (tool == MapTool.Select && ShowVertices) Status?.Invoke(L.T(VertexSelectionHint));
    }
    public void Fit()
    {
        var routeLabels = Scene().Select(entry => entry.Shape.Route?.LabelPosition).OfType<GeoPoint>().Distinct();
        var points = Scene().SelectMany(p => p.Shape.Vertices).Select(v=>v.Point).Concat(routeLabels).Concat(BeaconPreview.SelectMany(b=>b.Beacon.Geometry??[b.Beacon.Point])).Select(p => Coordinates.World(p, 0, Tiles.Provider == "Yandex" && UseSatellite)).ToArray();
        if (points.Length == 0) { RefreshScene(); return; }
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X), minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        Center = Coordinates.Geographic((minX + maxX) / 2, (minY + maxY) / 2, 0, Tiles.Provider == "Yandex" && UseSatellite);
        Zoom = Math.Clamp((int)Math.Floor(Math.Log2(Math.Min(Math.Max(100, Width - 80) / Math.Max(.00001, maxX - minX), Math.Max(100, Height - 80) / Math.Max(.00001, maxY - minY)))), 2, 20); RefreshScene();
    }
    public void FocusPoint(GeoPoint point) { Center = point; Zoom = 17; RefreshScene(); }
    public void ChangeProvider(string provider) { Tiles.Provider = provider; RefreshScene(); }
    public void RefreshScene() { background?.Dispose(); background = null; Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); RefreshScene(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); if (Width < 1 || Height < 1) return;
        if (background == null || background.Size != ClientSize)
        {
            background?.Dispose(); background = new Bitmap(Width, Height);
            using var g = Graphics.FromImage(background); g.Clear(Formats.ResolveColor("RADARBACK", Project.Colors, "#171717"));
            if (UseSatellite) Tiles.Draw(g, ClientSize, Center, Zoom);
            DrawScene(g, skipSelected: down && preview.Count > 0);
        }
        e.Graphics.DrawImageUnscaled(background, 0, 0);
        DrawBeaconPreview(e.Graphics);
        if (down && preview.Count > 0) DrawScene(e.Graphics, selectedOnly: true);
        DrawSelection(e.Graphics); DrawDraft(e.Graphics); DrawManualFigure(e.Graphics);
        if (snapPosition is { } snapped)
        {
            var p = Screen(snapped); float radius = 8 * DeviceDpi / 96f;
            using var pen = new Pen(Color.FromArgb(101, 214, 160), Math.Max(2, DeviceDpi / 48f));
            e.Graphics.DrawEllipse(pen, p.X - radius, p.Y - radius, radius * 2, radius * 2);
            if (snappedToCenter) { e.Graphics.DrawLine(pen,p.X - radius / 2,p.Y,p.X + radius / 2,p.Y); e.Graphics.DrawLine(pen,p.X,p.Y - radius / 2,p.X,p.Y + radius / 2); }
        }
    }
    void DrawBeaconPreview(Graphics graphics)
    {
        graphics.SmoothingMode=SmoothingMode.AntiAlias; float scale=DeviceDpi/96f;
        var routeLabels=new HashSet<string>();
        foreach(var item in BeaconPreview.OrderBy(b=>b.State==BeaconPreviewState.Previous?0:1))
        {
            var p=Screen(item.Beacon.Point);
            if(item.Beacon.Geometry is {} geometry)
            {
                var xy=geometry.Select(Screen).ToArray();
                if(xy.All(v=>v.X< -15)||xy.All(v=>v.X>Width+15)||xy.All(v=>v.Y< -15)||xy.All(v=>v.Y>Height+15)) continue;
                using var stroke=new Pen(BeaconPreviewColor(item.State),(item.State==BeaconPreviewState.Previous?6:3)*scale);
                graphics.DrawLines(stroke,xy);
                if(ComparisonLabels&&item.Beacon.Kind=="airways"&&item.Beacon.Ident.Length>0&&routeLabels.Add(item.State+"|"+item.Beacon.Ident))
                {
                    using var text=new SolidBrush(BeaconPreviewColor(item.State));
                    var centre=new PointF((xy[0].X+xy[^1].X)/2,(xy[0].Y+xy[^1].Y)/2);
                    graphics.DrawString(item.Beacon.Ident,Font,text,centre.X+5,centre.Y+(item.State==BeaconPreviewState.Previous?5:-20));
                }
            }
            if(p.X< -15||p.X>Width+15||p.Y< -15||p.Y>Height+15) continue;
            using var brush=new SolidBrush(BeaconPreviewColor(item.State)); using var pen=new Pen(BeaconPreviewColor(item.State),2*scale);
            float r=(item.State==BeaconPreviewState.Previous?7:4)*scale;
            if(item.State==BeaconPreviewState.Previous) graphics.DrawRectangle(pen,p.X-r,p.Y-r,r*2,r*2);
            else if(item.State==BeaconPreviewState.Added) {graphics.FillEllipse(brush,p.X-r,p.Y-r,r*2,r*2);graphics.DrawEllipse(Pens.White,p.X-r,p.Y-r,r*2,r*2);}
            else graphics.FillPolygon(brush,new PointF[]{new(p.X,p.Y-r-1),new(p.X+r+1,p.Y),new(p.X,p.Y+r+1),new(p.X-r-1,p.Y)});
        }
    }
    void DrawScene(Graphics g, bool skipSelected = false, bool selectedOnly = false)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var labels = new MapLabelPainter();
        var colors = new Dictionary<(string Token, string Fallback), Color>();
        Color Resolve(string token, string fallback)
        {
            var key = (token, fallback);
            if (!colors.TryGetValue(key, out var color)) colors[key] = color = Formats.ResolveColor(token, Project.Colors, fallback);
            return color;
        }
        using var lines = new GraphicsPath();
        var segments = new HashSet<(PointF A, PointF B)>();
        Color lineColor = Color.Empty; float lineWidth = 0;
        void FlushLines()
        {
            if (lines.PointCount == 0) return;
            using var stroke = new Pen(lineColor, lineWidth); g.DrawPath(stroke, lines);
            lines.Reset(); segments.Clear();
        }
        bool elliptical = Tiles.Provider == "Yandex" && UseSatellite;
        var center = Coordinates.World(Center, Zoom, elliptical);
        PointF ProjectPoint(GeoPoint point)
        { var p = Coordinates.World(point, Zoom, elliptical); return new((float)(p.X - center.X + Width / 2d), (float)(p.Y - center.Y + Height / 2d)); }
        foreach (var (doc, shape) in Scene())
        {
            bool selected = ShapeSelected(doc,shape);
            if (skipSelected && selected || selectedOnly && !selected) continue;
            var xy = shape.Vertices.Select(v => ProjectPoint(preview.GetValueOrDefault(v.Offset, v.Point) is { } p && (selectedObject?.Doc == doc || selectedVertex?.Doc == doc) ? p : v.Point)).ToArray();
            if (xy.Length == 0 || xy.All(p => p.X < -20) || xy.All(p => p.X > Width + 20) || xy.All(p => p.Y < -20) || xy.All(p => p.Y > Height + 20)) continue;
            string fallback = Project.Colors.GetValueOrDefault(Formats.SchemeRoles.GetValueOrDefault(shape.Role, ""), "#65d6c2"); Color color = shape.Route is {} route ? RouteColor(doc,route.Key) : Resolve(shape.Outline, fallback);
            float width = Math.Max(shape.Width, 1);
            if (shape.Polygon && xy.Length >= 3)
            {
                FlushLines();
                using var fill = new SolidBrush(Color.FromArgb(UseSatellite || shape.TranslucentFill ? 80 : 210, shape.Route != null ? color : Resolve(shape.Fill, fallback)));
                using var path = new GraphicsPath(FillMode.Alternate);
                path.AddPolygon(xy); g.FillPath(fill, path);
                if (shape.Role != ".fcl" || shape.Width > 0) { using var pen = new Pen(color, shape.Role == ".fcl" ? shape.Width : width); g.DrawPath(pen, path); }
            }
            else if (xy.Length > 1)
            {
                if (color != lineColor || width != lineWidth || lines.PointCount >= 8192) FlushLines();
                lineColor = color; lineWidth = width;
                // Coincident opaque segments have one visible stroke, while every
                // source object remains in Scene for selection and editing.
                var a = xy[0]; var b = xy[^1];
                if (a.X > b.X || a.X == b.X && a.Y > b.Y) (a, b) = (b, a);
                if (xy.Length != 2 || segments.Add((a, b))) { lines.StartFigure(); lines.AddLines(xy); }
            }
            if (ShowVertices || Editing && Tool == MapTool.Edit || xy.Length == 1)
            {
                FlushLines();
                using var brush = new SolidBrush(color); float r = Editing && Tool == MapTool.Edit ? 4 : 2;
                foreach (var p in xy) { if (p.X < -r || p.Y < -r || p.X > Width + r || p.Y > Height + r) continue; g.FillEllipse(brush, p.X - r, p.Y - r, r * 2, r * 2); g.DrawEllipse(Pens.Gainsboro, p.X - r, p.Y - r, r * 2, r * 2); }
            }
            string caption = shape.Label.Length > 0 ? shape.Label : shape.PointName;
            if (caption.Length > 0 && shape.Route == null) { FlushLines(); labels.Draw(g,caption,new(xy[0].X + 5,xy[0].Y - 16),color,shape.FontSize); }
        }
        FlushLines();
        DrawRouteLabels(g,labels,skipSelected,selectedOnly);
    }
    RectangleF? SelectedBounds()
    {
        if (selectedObject is not { } obj) return null; var points = obj.Vertices.Select(v => Screen(preview.GetValueOrDefault(v.Offset, v.Point))).ToArray(); if (points.Length == 0) return null;
        return RectangleF.FromLTRB(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
    }
    void DrawSelection(Graphics g)
    {
        if (Editing && (Tool == MapTool.Edit || Tool == MapTool.Select && ShowVertices) && selectedChain is {} chain && chain.Doc.Text == chain.Text)
        {
            using var stroke = new Pen(Theme.Brand,3 * DeviceDpi / 96f); using var brush = new SolidBrush(Theme.Brand);
            bool Inside(Vertex vertex) => vertex.Offset >= chain.Start && vertex.Offset < chain.End;
            foreach (var (doc,shape) in Scene().Where(entry => entry.Doc == chain.Doc))
            {
                for (int i = 1; i < shape.Vertices.Count; i++)
                    if (Inside(shape.Vertices[i - 1]) && Inside(shape.Vertices[i])) g.DrawLine(stroke,Screen(shape.Vertices[i - 1].Point),Screen(shape.Vertices[i].Point));
                if (shape.Polygon && shape.Vertices.Count > 2 && Inside(shape.Vertices[0]) && Inside(shape.Vertices[^1])) g.DrawLine(stroke,Screen(shape.Vertices[^1].Point),Screen(shape.Vertices[0].Point));
                foreach (var item in shape.Vertices.Where(Inside)) { var point = Screen(item.Point); g.FillEllipse(brush,point.X - 4,point.Y - 4,8,8); }
            }
        }
        if (Editing && (Tool == MapTool.Edit || Tool == MapTool.Select && ShowVertices) && selectedVertex is {} vertex)
        {
            var p = Screen(preview.GetValueOrDefault(vertex.Vertex.Offset,vertex.Vertex.Point)); float scale = DeviceDpi / 96f;
            using var halo = new Pen(Theme.Background,4 * scale); using var ring = new Pen(Theme.Brand,2 * scale); using var fill = new SolidBrush(Theme.Brand);
            g.DrawEllipse(halo,p.X - 8 * scale,p.Y - 8 * scale,16 * scale,16 * scale);
            g.DrawEllipse(ring,p.X - 8 * scale,p.Y - 8 * scale,16 * scale,16 * scale);
            g.FillEllipse(fill,p.X - 4 * scale,p.Y - 4 * scale,8 * scale,8 * scale);
            return;
        }
        if (Tool != MapTool.Select || SelectedBounds() is not { } b) return;
        using var pen = new Pen(Color.Orange, 1) { DashStyle = DashStyle.Dash }; g.DrawRectangle(pen, b.X, b.Y, b.Width, b.Height);
        if (EditMode == MapEditMode.Air) return;
        var rotate = new PointF(b.Left + b.Width / 2, b.Top - 26); g.DrawLine(Pens.Orange, b.Left + b.Width / 2, b.Top, rotate.X, rotate.Y);
        foreach (var p in new[] { new PointF(b.Right, b.Bottom), rotate }) { g.FillEllipse(Brushes.Orange, p.X - 5, p.Y - 5, 10, 10); g.DrawEllipse(Pens.White, p.X - 5, p.Y - 5, 10, 10); }
    }
    void DrawDraft(Graphics g)
    {
        if (draft.Count == 0) return; var points = draft.Select(Screen).Append((PointF)mouseLast).ToArray(); using var pen = new Pen(Formats.ResolveColor(DrawingColor, Project.Colors), 2);
        if (Tool == MapTool.DashedLine)
        {
            double metersPerPixel = Math.Max(.001, Coordinates.BearingDistance(ToGeo(Point.Empty), ToGeo(new PointF(1, 0))).Distance);
            pen.DashPattern = [(float)Math.Clamp(DashLength / metersPerPixel / 2, .1, 10000), (float)Math.Clamp(DashGap / metersPerPixel / 2, .1, 10000)];
        }
        if (Tool == MapTool.FreehandPolygon && points.Length >= 3)
        {
            using var fill = new SolidBrush(Color.FromArgb(65, pen.Color));
            g.FillPolygon(fill, points); g.DrawPolygon(pen, points); return;
        }
        if (points.Length > 1) g.DrawLines(pen, points); foreach (var p in points.Take(draft.Count)) g.FillEllipse(Brushes.White, p.X - 3, p.Y - 3, 6, 6);
    }
    static double Distance(PointF a, PointF b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
    static (PointF Point, double T, double Distance) ProjectSegment(PointF p, PointF a, PointF b)
    { double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy, t = length > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1) : 0; var q = new PointF(a.X + (float)(t * dx), a.Y + (float)(t * dy)); return (q, t, Distance(p, q)); }
    static bool Inside(PointF p, PointF[] xy)
    { bool inside = false; for (int i = 0, j = xy.Length - 1; i < xy.Length; j = i++) { var a = xy[i]; var b = xy[j]; if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside; } return inside; }
    public GeoPoint Snap(PointF point, Vertex? exclude = null, Document? excludeDoc = null)
    {
        snapPosition = null; snappedToCenter = false;
        Vertex? best = null; double distance = 10 * DeviceDpi / 96d;
        var scene = Scene().ToArray();
        bool Moving(Document doc, Vertex vertex) => vertex.Point == exclude?.Point && (excludeDoc == null || doc == excludeDoc);
        foreach (var (doc, shape) in scene) foreach (var vertex in shape.Vertices)
        { if (Moving(doc, vertex)) continue; double d = Distance(point, Screen(vertex.Point)); if (d <= distance) { distance = d; best = vertex; } }
        if (best != null) { snapPosition = best.Point; return best.Point; }
        foreach (var vertex in draft)
        { double d = Distance(point, Screen(vertex)); if (d <= distance) { distance = d; snapPosition = vertex; } }
        if (snapPosition.HasValue) return snapPosition.Value;
        foreach (var center in SnapCenters())
        { double d = Distance(point,Screen(center)); if (d <= distance) { distance = d; snapPosition = center; snappedToCenter = true; } }
        if (snapPosition.HasValue) return snapPosition.Value;
        GeoPoint? snapped = null;
        foreach (var (doc, shape) in scene) foreach (var (a, b) in Segments(shape))
        { if (Moving(doc, a) || Moving(doc, b)) continue; var q = ProjectSegment(point, Screen(a.Point), Screen(b.Point)); if (q.Distance <= distance) { distance = q.Distance; snapped = ToGeo(q.Point); } }
        snapPosition = snapped;
        return snapped ?? ToGeo(point);
    }
    static IEnumerable<(Vertex A, Vertex B)> Segments(Shape shape)
    { for (int i = 1; i < shape.Vertices.Count; i++) yield return (shape.Vertices[i - 1], shape.Vertices[i]); if (shape.Polygon && shape.Vertices.Count > 2) yield return (shape.Vertices[^1], shape.Vertices[0]); }
    (Document Doc, Vertex Vertex)? HitVertex(PointF point)
    {
        (Document, Vertex)? best = null; double distance = 10 * DeviceDpi / 96d; int priority = -1;
        foreach (var (doc, shape) in Scene())
        {
            int rank = shape.Route != null && shape.Vertices.All(vertex => vertex.Point == shape.Vertices[0].Point) ? 0 : 1;
            foreach (var v in shape.Vertices) { double d = Distance(point, Screen(v.Point)); if (d < distance - .0001 || d <= distance && rank >= priority) { distance = d; priority = rank; best = (doc, v); } }
        }
        return best;
    }
    public event Action<Document,string,string>? DrawnToDocument;
    Action<string,string> CaptureDrawnTarget()
    {
        var document = Current;
        return (value,extension) => { if (document != null && DrawnToDocument != null) DrawnToDocument(document,value,extension); else Drawn?.Invoke(value,extension); };
    }
    public bool SelectObject(Document doc, int offset)
    {
        var range = Geometry.Objects(doc.Text).FirstOrDefault(o => offset >= o.Start && offset < o.End); if (range == null) return false;
        var vertices = Project.Shapes(doc).SelectMany(s => s.Vertices).Where(v => v.Offset >= range.Start && v.Offset < range.End).DistinctBy(v => v.Offset).ToList(); if (vertices.Count == 0) return false;
        selectedObject = (doc, range, vertices); selectedVertex = null; preview.Clear(); ObjectSelectionChanged?.Invoke(); Invalidate(); return true;
    }
    bool HitObject(PointF point)
    {
        (Document Doc, int Offset)? best = null; double distance = 14;
        var objects = Project.Documents.Values.Where(d => d.Visible).ToDictionary(d => d, d => Geometry.Objects(d.Text));
        foreach (var (doc, shape) in Scene())
        {
            if (!objects[doc].Any(o => shape.Vertices[0].Offset >= o.Start && shape.Vertices[0].Offset < o.End)) continue;
            if (shape.Vertices.Count == 1) { double d = Distance(point,Screen(shape.Vertices[0].Point)); if (d < distance) { distance = d; best = (doc,shape.Vertices[0].Offset); } }
            foreach (var (a, b) in Segments(shape)) { double d = ProjectSegment(point, Screen(a.Point), Screen(b.Point)).Distance; if (d < distance) { distance = d; best = (doc, a.Offset); } }
            if (best == null && shape.Polygon && Inside(point, shape.Vertices.Select(ScreenVertex).ToArray())) best = (doc, shape.Vertices[0].Offset);
        }
        return best is { } b2 && SelectObject(b2.Doc, b2.Offset);
    }
    PointF ScreenVertex(Vertex v) => Screen(v.Point);
    void OnMouseDownMap(object? sender, MouseEventArgs e)
    {
        Focus(); mouseDown = mouseLast = e.Location; startCenter = Center; startLocation = ToGeo(e.Location); moved = false;
        panDrag = e.Button is MouseButtons.Right or MouseButtons.Middle;
        down = true; Capture = true;
        if (panDrag) { snapPosition = null; return; }
        if (!Editing) return;
        if (ManualFigureTool && e.Button == MouseButtons.Left) { StartManualFigure(e.Location); return; }
        if (Tool == MapTool.FreehandPolygon && e.Button == MouseButtons.Left)
        {
            draft.Clear(); snapPosition = null; draft.Add(ToGeo(e.Location)); Invalidate(); return;
        }
        if (Tool == MapTool.Select)
        {
            if (ShowVertices && e.Button == MouseButtons.Left && TrySelectVertex(e.Location,(ModifierKeys & Keys.Control) != 0)) return;
            selectedVertex = null; selectedChain = null;
            transformMode = "move";
            if (SelectedBounds() is { } b)
            {
                if (Distance(e.Location, new PointF(b.Right, b.Bottom)) < 12) transformMode = "scale";
                else if (Distance(e.Location, new PointF(b.Left + b.Width / 2, b.Top - 26)) < 12) transformMode = "rotate";
                else if (!b.Contains(e.Location) && !HitObject(e.Location)) selectedObject = null;
            }
            else if (!HitObject(e.Location)) selectedObject = null;
            if (selectedObject is { } obj) transformAnchor = new((obj.Vertices.Min(v => v.Point.Lon) + obj.Vertices.Max(v => v.Point.Lon)) / 2, (obj.Vertices.Min(v => v.Point.Lat) + obj.Vertices.Max(v => v.Point.Lat)) / 2);
            ObjectSelectionChanged?.Invoke();
            Invalidate();
        }
        else if (Tool == MapTool.Edit)
        {
            selectedObject = null; TrySelectVertex(e.Location,EditMode != MapEditMode.Air && (ModifierKeys & Keys.Control) != 0);
            Invalidate();
        }
    }
    void OnMouseMoveMap(object? sender, MouseEventArgs e)
    {
        if(!down && BeaconPreview.Count>0)
        {
            double Hit(BeaconPreviewPoint b)=>b.Beacon.Geometry is {} g?g.Zip(g.Skip(1),(a,c)=>ProjectSegment(e.Location,Screen(a),Screen(c)).Distance).DefaultIfEmpty(double.MaxValue).Min():Distance(Screen(b.Beacon.Point),e.Location);
            string text=string.Join("\n",BeaconPreview.Where(b=>Hit(b)<10*DeviceDpi/96f).Take(20).Select(b=>$"{b.Beacon.Kind.ToUpperInvariant()} {b.Beacon.Ident} · {b.Beacon.FrequencyText} · {L.T(b.State switch {BeaconPreviewState.Previous=>"Previous element",BeaconPreviewState.Added=>"New element",_=>"Unchanged element"})}"));
            if(text!=beaconHint) {hints.Hide(this);beaconHint=text;if(text.Length>0) hints.Show(text,this,e.X+14,e.Y+14,10000);}
        }
        bool hadPreview = preview.Count > 0;
        mouseLast = e.Location;
        if (Editing && ManualFigureTool && figureAnchor != null && !panDrag) { UpdateManualFigure(e.Location); return; }
        if (!down)
        {
            var previous = snapPosition;
            if (Editing && (ManualFigureTool || Tool is MapTool.Line or MapTool.DashedLine or MapTool.Polygon or MapTool.Point or MapTool.LaunchPoint or MapTool.Text))
            { var target = Snap(e.Location); mouseLast = Point.Round(Screen(target)); }
            else snapPosition = null;
            if (draft.Count > 0 || previous != snapPosition) Invalidate();
            return;
        }
        if (Distance(e.Location, mouseDown) > 3) moved = true; if (!moved) return;
        if (panDrag || !Editing || Tool == MapTool.Pan)
        {
            var c = Coordinates.World(startCenter, Zoom, Tiles.Provider == "Yandex" && UseSatellite); Center = Coordinates.Geographic(c.X + mouseDown.X - e.X, c.Y + mouseDown.Y - e.Y, Zoom, Tiles.Provider == "Yandex" && UseSatellite); RefreshScene(); return;
        }
        if (Tool == MapTool.FreehandPolygon && draft.Count > 0)
        {
            if (Distance(Screen(draft[^1]), e.Location) >= 4 * DeviceDpi / 96d) draft.Add(ToGeo(e.Location));
            Invalidate(); return;
        }
        if (Tool == MapTool.Edit && selectedVertex is { } v)
        {
            if (selectedChain != null) return;
            var target = Snap(e.Location, v.Vertex, v.Doc); preview = EditableVertexPeers(v.Doc,v.Vertex).ToDictionary(p => p.Offset, _ => target);
        }
        else if (EditMode != MapEditMode.Air && Tool == MapTool.Select && selectedObject is { } obj)
        {
            var end = ToGeo(e.Location); double f = Coordinates.Factor(transformAnchor.Lat), sx = (startLocation.Lon - transformAnchor.Lon) * f, sy = startLocation.Lat - transformAnchor.Lat, ex = (end.Lon - transformAnchor.Lon) * f, ey = end.Lat - transformAnchor.Lat;
            double angle = transformMode == "rotate" ? -(Math.Atan2(ey, ex) - Math.Atan2(sy, sx)) * 180 / Math.PI : 0;
            double scale = transformMode == "scale" ? Math.Clamp(Math.Sqrt(ex * ex + ey * ey) / Math.Max(1e-12, Math.Sqrt(sx * sx + sy * sy)), .01, 100) : 1;
            pendingAngle = (float)angle; preview.Clear();
            foreach (var vertex in obj.Vertices)
            { var p = Coordinates.Rotate(vertex.Point, transformAnchor, angle, scale); if (transformMode == "move") p = new(p.Lon + end.Lon - startLocation.Lon, p.Lat + end.Lat - startLocation.Lat); preview[vertex.Offset] = p; }
        }
        if (preview.Count > 0) { if (!hadPreview) { background?.Dispose(); background = null; } Invalidate(); }
    }
    void OnMouseUpMap(object? sender, MouseEventArgs e)
    {
        bool wasDown = down;
        down = false; Capture = false;
        if (panDrag)
        {
            panDrag = false; RefreshScene();
            if (e.Button == MouseButtons.Right && !moved && Editing && (Tool == MapTool.Select && selectedObject != null || Tool == MapTool.Edit && SelectedNativePoint() != null)) ShowContext(e.Location);
            return;
        }
        if (!Editing) { if (!moved && HitVertex(e.Location) is { } v) SourceSelected?.Invoke(v.Doc, v.Vertex); return; }
        if (EditMode == MapEditMode.Air && ParameterFigureTool(Tool))
        {
            if (!moved && e.Button == MouseButtons.Left) ParameterFigureRequested?.Invoke(Tool,ToGeo(e.Location));
            return;
        }
        if (ManualFigureTool)
        {
            if (wasDown && e.Button == MouseButtons.Left && figureAnchor != null)
            {
                UpdateManualFigure(e.Location);
                if (!firstFigurePress || Distance(mouseDown,e.Location) > 3 * DeviceDpi / 96d) FinishManualFigure();
            }
            return;
        }
        if (Tool == MapTool.FreehandPolygon)
        {
            if (!wasDown || draft.Count == 0) return;
            if (Distance(Screen(draft[^1]), e.Location) >= 1) draft.Add(ToGeo(e.Location));
            if (draft.Count > 1 && Distance(Screen(draft[0]), Screen(draft[^1])) < 4 * DeviceDpi / 96d) draft.RemoveAt(draft.Count - 1);
            if (draft.Distinct().Count() >= 3) FinishDrawing();
            else { draft.Clear(); Invalidate(); }
            return;
        }
        if (preview.Count > 0)
        {
            Document? doc = selectedObject?.Doc ?? selectedVertex?.Doc;
            if (doc != null)
            {
                var vertices = Project.Shapes(doc).SelectMany(s => s.Vertices).DistinctBy(v => v.Offset).Where(v => preview.ContainsKey(v.Offset)).ToList(); int objectStart = selectedObject?.Range.Start ?? -1;
                try
                {
                    var movingVertex = selectedVertex; string? movedLiteral = movingVertex is {} selected ? preview.GetValueOrDefault(selected.Vertex.Offset,selected.Vertex.Point).Pair : null;
                    Edited?.Invoke(doc, Geometry.ReplaceVertices(doc.Text, vertices.Select(v => (v, preview[v.Offset])))); preview.Clear();
                    if (objectStart >= 0) SelectObject(doc, objectStart + 1);
                    else if (movingVertex is {} movedVertex)
                    {
                        var updated = Project.Shapes(doc).SelectMany(shape => shape.Vertices).FirstOrDefault(vertex => vertex.Line == movedVertex.Vertex.Line && vertex.Literal == movedLiteral);
                        selectedVertex = updated == null ? null : (doc,updated);
                    }
                }
                catch (Exception ex) { Status?.Invoke(ex.Message); preview.Clear(); }
            }
            RefreshScene(); return;
        }
        if (Tool == MapTool.Select && ShowVertices && selectedVertex != null) { PublishVertexSelection(); return; }
        if (moved) return;
        switch (Tool)
        {
            case MapTool.RunwayMarking: RunwayMarkingRequested?.Invoke(Snap(e.Location)); break;
            case MapTool.Holding: HoldingRequested?.Invoke(Snap(e.Location)); break;
            case MapTool.Insert: InsertVertex(e.Location); break;
            case MapTool.Text:
                if (EditMode == MapEditMode.Air) ParameterFigureRequested?.Invoke(Tool,Snap(e.Location));
                else ShowTextInput(e.Location);
                break;
            case MapTool.Point: NamedPointRequested?.Invoke(Snap(e.Location)); break;
            case MapTool.Line: case MapTool.DashedLine: case MapTool.Polygon: draft.Add(Snap(e.Location)); Invalidate(); break;
            case MapTool.LaunchPoint:
                try { var point = Figures.LaunchPoint(Snap(e.Location), LaunchName, LaunchRadius, LaunchTextColor, Project.MagneticVariation); LaunchDrawn?.Invoke(point.CircleTfl, point.TextGeo); }
                catch (FormatException ex) { Dialogs.Error(FindForm(), L, ex.Message); }
                break;
            case MapTool.Edit: PublishVertexSelection(); break;
        }
    }
    void OnWheelMap(object? sender, MouseEventArgs e)
    {
        var under = ToGeo(e.Location); int zoom = Math.Clamp(Zoom + (e.Delta > 0 ? 1 : -1), 2, 20); if (zoom == Zoom) return; Zoom = zoom;
        var p = Coordinates.World(under, Zoom, Tiles.Provider == "Yandex" && UseSatellite); Center = Coordinates.Geographic(p.X - e.X + Width / 2d, p.Y - e.Y + Height / 2d, Zoom, Tiles.Provider == "Yandex" && UseSatellite); RefreshScene();
    }
    void OnKeyMap(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { Cancel(); e.Handled = true; } else if (e.KeyCode == Keys.Enter) { FinishDrawing(); e.Handled = true; } else if (e.KeyCode == Keys.Back) { if (draft.Count > 0) draft.RemoveAt(draft.Count - 1); Invalidate(); e.Handled = true; } else if (e.KeyCode == Keys.Delete) { DeleteSelected(); e.Handled = true; }
    }
    public void Cancel() { down = false; Capture = false; ClearManualFigure(); snapPosition = null; draft.Clear(); preview.Clear(); selectedObject = null; selectedVertex = null; selectedChain = null; textFrame?.Dispose(); textFrame = null; ObjectSelectionChanged?.Invoke(); RefreshScene(); }
    public void FinishDrawing()
    {
        if (!Editing || EditMode == MapEditMode.Air) return;
        if (ManualFigureTool) { FinishManualFigure(); return; }
        if (Tool == MapTool.Text) { CommitText(); return; }
        bool polygon = Tool is MapTool.Polygon or MapTool.FreehandPolygon; if (draft.Count < (Tool == MapTool.FreehandPolygon ? 3 : 2)) { Status?.Invoke(L.T("Add at least two vertices.")); return; }
        try
        {
            string value = Tool == MapTool.DashedLine ? Figures.DashedLine(draft, DashLength, DashGap, DashedTfl, DrawingColor) : Geometry.Serialize(draft, polygon, DrawingColor);
            Drawn?.Invoke(value, polygon || Tool == MapTool.DashedLine && DashedTfl ? ".tfl" : ".geo"); draft.Clear(); RefreshScene();
        }
        catch (FormatException ex) { Dialogs.Error(FindForm(), L, ex.Message); }
    }
    public void UndoDraft() { if (draft.Count > 0) draft.RemoveAt(draft.Count - 1); Invalidate(); }
    public void SelectLastObject(Document doc)
    { SetTool(MapTool.Select); var obj = Geometry.Objects(doc.Text).LastOrDefault(); if (obj != null) SelectObject(doc, obj.Start + 1); }
    void ShowTextInput(Point point)
    {
        textFrame?.Dispose(); textAnchor = Snap(point);
        textFrame = new Panel { Location = new(Math.Clamp(point.X, 0, Math.Max(0, Width - 310)), Math.Clamp(point.Y, 0, Math.Max(0, Height - 145))), Size = new(310, 145), BackColor = Theme.Border, Padding = new Padding(1) };
        textInput = new RichTextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Background, ForeColor = Theme.Text, Font = new Font("Arial", 14), AcceptsTab = false, WordWrap = false };
        var controls = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 36, BackColor = Theme.Panel }; textFormat = Theme.Combo(["TFL", "GEO"], 64); textFormat.SelectedItem = Current != null && Formats.Ext(Current.Path) == ".geo" ? "GEO" : "TFL";
        controls.Controls.Add(textFormat); controls.Controls.Add(Theme.Button(L, "Add text", CommitText, 100)); controls.Controls.Add(Theme.Button(L, "Cancel", Cancel, 100));
        textFrame.Controls.Add(textInput); textFrame.Controls.Add(controls);
        float dpiScale = DeviceDpi / 96f; if (Math.Abs(dpiScale - 1) > .01f) textFrame.Scale(new SizeF(dpiScale, dpiScale));
        textFrame.Location = new Point(Math.Clamp(point.X, 0, Math.Max(0, Width - textFrame.Width)), Math.Clamp(point.Y, 0, Math.Max(0, Height - textFrame.Height)));
        Controls.Add(textFrame); textFrame.BringToFront(); textInput.Focus();
        textInput.KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitText(); } else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Cancel(); } };
    }
    void CommitText()
    {
        if (textInput == null || textInput.IsDisposed || string.IsNullOrWhiteSpace(textInput.Text)) return;
        double pixelHeight = Math.Abs(ToGeo(new PointF(0, textInput.Font.SizeInPoints * DeviceDpi / 72)).Lat - ToGeo(PointF.Empty).Lat) * Coordinates.Unit;
        string suffix = textFormat?.SelectedItem?.ToString() == "GEO" ? ".geo" : ".tfl";
        try { string value = Figures.Text(textInput.Text, textAnchor, Math.Max(.01, pixelHeight), suffix == ".tfl", DrawingColor, Project.MagneticVariation); Drawn?.Invoke(value, suffix); }
        catch (Exception e) when (e is FormatException or ArgumentException) { Status?.Invoke(L.T(e.Message)); }
    }
    public void InsertVertex(PointF point)
    {
        (Document Doc, Shape Shape, Vertex A, Vertex B, GeoPoint Point)? best = null; double nearest = double.MaxValue;
        foreach (var (doc, shape) in Scene())
        {
            if (!shape.Polygon && !Formats.Lines.Contains(Formats.Ext(doc.Path))) continue;
            bool inside = shape.Polygon && Inside(point, shape.Vertices.Select(ScreenVertex).ToArray());
            foreach (var (a, b) in Segments(shape))
            { var q = ProjectSegment(point, Screen(a.Point), Screen(b.Point)); if (q.T <= 0 || q.T >= 1 || !inside && q.Distance > 18) continue; if (q.Distance < nearest) { nearest = q.Distance; best = (doc, shape, a, b, ToGeo(q.Point)); } }
        }
        if (best is not { } hit) { Status?.Invoke(L.T("Click an edge or inside a polygon to insert a vertex.")); return; }
        string text = hit.Doc.Text; var a1 = hit.A; var b1 = hit.B; string pair = hit.Point.Pair;
        if (hit.Shape.Polygon)
        {
            if (a1.Line == b1.Line)
            {
                var row = Geometry.Rows(text).First(r => r.Number == a1.Line); var literals = new List<string>();
                foreach (var v in Coordinates.Pairs(row.Text)) { literals.Add(v.Literal); if (v.Column == a1.Column) literals.Add(pair); }
                string replacement = string.Join(";\n", literals) + ";"; int comment = row.Text.IndexOf("//", StringComparison.Ordinal); if (comment >= 0) replacement += " " + row.Text[comment..];
                text = text.Remove(row.Offset, row.Text.Length).Insert(row.Offset, replacement);
            }
            else if (b1.Line > a1.Line) text = text.Insert(b1.Offset - b1.Column, pair + ";\n");
            else { int end = text.IndexOf('\n', a1.Offset); if (end < 0) end = text.Length; text = text.Insert(end, "\n" + pair + ";"); }
        }
        else if (a1.Line == b1.Line)
        {
            var row = Geometry.Rows(text).First(r => r.Number == a1.Line); string suffix = row.Text[(b1.Column + b1.Length)..]; string value = row.Text[..(a1.Column + a1.Length)] + ";" + pair + suffix + "\n" + pair + ";" + b1.Literal + suffix;
            text = text.Remove(row.Offset, row.Text.Length).Insert(row.Offset, value);
        }
        else return;
        Edited?.Invoke(hit.Doc, text); RefreshScene(); Status?.Invoke(L.T("Vertex inserted."));
    }
    public void DeleteSelected()
    {
        if (!Editing) return;
        if (selectedChain is { } chain)
        {
            if (chain.Doc.Text != chain.Text) { Cancel(); Status?.Invoke(L.T("Source text changed. Select the chain again.")); return; }
            Edited?.Invoke(chain.Doc, chain.Doc.Text.Remove(chain.Start, chain.End - chain.Start)); selectedChain = null; selectedVertex = null; RefreshScene(); return;
        }
        if (selectedObject is { } obj) { Edited?.Invoke(obj.Doc, obj.Doc.Text.Remove(obj.Range.Start, obj.Range.End - obj.Range.Start)); selectedObject = null; ObjectSelectionChanged?.Invoke(); RefreshScene(); return; }
        if (selectedVertex is not { } v) return;
        try
        {
            var shapes = v.Doc.Mode == "auto" ? Project.Shapes(v.Doc) : Geometry.Parse(v.Doc.Text,v.Doc.Path ?? "",Project.References);
            string text = VertexEditing.Delete(v.Doc.Text,shapes,v.Vertex);
            selectedVertex = null; snapPosition = null; preview.Clear(); down = false; Capture = false;
            Edited?.Invoke(v.Doc,text); RefreshScene(); Status?.Invoke(L.T("Vertex deleted."));
        }
        catch (Exception error) when (error is FormatException or InvalidOperationException)
        { if (error is InvalidOperationException) selectedVertex = null; Status?.Invoke(L.T(error.Message)); RefreshScene(); }
    }
    void ShowContext(Point point)
    {
        var menu = Theme.Menu();
        void Item(string text, Action action) { var item = new ToolStripMenuItem(L.T(text)); item.Click += (_, _) => action(); menu.Items.Add(item); }
        if (Tool == MapTool.Edit && SelectedNativePoint() != null) Item("Edit point…",EditSelectedPoint);
        else if (Tool == MapTool.Select && selectedObject != null)
        {
            Item("Edit parameters…", EditSelectedParameters);
            if (SelectedParameters(out _) is { Kind: "Holding",IsProcedureHolding: false }) Item("Export holding as SID/STAR…",ExportSelectedHoldingProcedure);
            if (EditMode != MapEditMode.Air)
            {
            Item("Rotate object…", () => { var restore = CaptureDialogSelection(); double? value = Dialogs.Number(FindForm(), L, "Rotate object…", "Clockwise rotation to apply (°):", 0); if (value.HasValue && restore()) RotateSelected(value.Value); });
            Item("Scale object…", () => { var restore = CaptureDialogSelection(); double? value = Dialogs.Number(FindForm(), L, "Scale object…", "Scale (%):", 100); if (value is > 0 && restore()) ScaleSelected(value.Value / 100); });
            Item("Radius…", () => ChangeCircleRadius());
            Item("Optimize selected text",OptimizeSelectedText);
            }
            Item("Delete file…", () => { var restore = CaptureDialogSelection(); if (Dialogs.Confirm(FindForm(), L, "Delete vertex or selected chain", false) == DialogResult.Yes && restore()) DeleteSelected(); });
        }
        else Item("Fit map", Fit);
        Theme.ShowMenu(menu, this, point);
    }
    public void RotateSelected(double degrees)
    {
        if (selectedObject is not { } obj || !double.IsFinite(degrees)) return;
        var center = new GeoPoint((obj.Vertices.Min(v => v.Point.Lon) + obj.Vertices.Max(v => v.Point.Lon)) / 2, (obj.Vertices.Min(v => v.Point.Lat) + obj.Vertices.Max(v => v.Point.Lat)) / 2); int offset = obj.Range.Start;
        Edited?.Invoke(obj.Doc, Geometry.ReplaceVertices(obj.Doc.Text, obj.Vertices.Select(v => (v, Coordinates.Rotate(v.Point, center, degrees))))); SelectObject(obj.Doc, offset + 1); RefreshScene();
    }
    public void ScaleSelected(double scale)
    {
        if (selectedObject is not { } obj || !double.IsFinite(scale) || scale <= 0) return;
        var center = new GeoPoint((obj.Vertices.Min(v => v.Point.Lon) + obj.Vertices.Max(v => v.Point.Lon)) / 2, (obj.Vertices.Min(v => v.Point.Lat) + obj.Vertices.Max(v => v.Point.Lat)) / 2); int offset = obj.Range.Start;
        Edited?.Invoke(obj.Doc, Geometry.ReplaceVertices(obj.Doc.Text, obj.Vertices.Select(v => (v, Coordinates.Rotate(v.Point, center, 0, scale))))); SelectObject(obj.Doc, offset + 1); RefreshScene();
    }
    public void OptimizeSelectedText()
    {
        if(selectedObject is not{}obj||!obj.Doc.Text.Substring(obj.Range.Start,obj.Range.End-obj.Range.Start).Contains("// Text geometry")){Status?.Invoke(L.T("Select a text object first."));return;}
        if(Formats.Ext(obj.Doc.Path)!=".tfl")return;
        try
        {
            var shapes=Project.Shapes(obj.Doc).Where(s=>s.Vertices.All(v=>v.Offset>=obj.Range.Start&&v.Offset<obj.Range.End));
            var parameters=SelectedParameters(out _);string body=Figures.CompactText(shapes);
            string value=Geometry.WrapObject(parameters==null?body:ObjectParameters.Attach(body,parameters));
            Edited?.Invoke(obj.Doc,obj.Doc.Text.Remove(obj.Range.Start,obj.Range.End-obj.Range.Start).Insert(obj.Range.Start,value));SelectObject(obj.Doc,obj.Range.Start+1);RefreshScene();
        }catch(FormatException e){Status?.Invoke(L.T(e.Message));}
    }
    void ChangeCircleRadius()
    {
        if (selectedObject is not { } obj) return; var points = obj.Vertices.Select(v => v.Point).Distinct().ToArray();
        if (points.Length != 72) { Status?.Invoke(L.T("Select a circle created with the circle tool.")); return; }
        var center = new GeoPoint(points.Average(p => p.Lon), points.Average(p => p.Lat)); double old = points.Average(p => Coordinates.BearingDistance(center, p).Distance);
        var restore = CaptureDialogSelection(); double? radius = Dialogs.Number(FindForm(), L, "Radius…", "Radius (m):", old); if (radius is > 0 && restore()) ScaleSelected(radius.Value / old);
    }
}
