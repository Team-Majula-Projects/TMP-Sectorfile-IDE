using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MapCanvas
{
    readonly Dictionary<Document,int> sceneRouteVersions = [];
    readonly Dictionary<(Document Document,string Key),Color> routeColors = [];
    readonly Dictionary<Document,(string Text,List<Shape> Source,string Mode,IReadOnlyList<MapRoute> Routes)> routeCatalogs = [];
    int nextRouteColor;
    public Color RouteColor(Document document,string key)
    {
        var id = (document,key);
        if (routeColors.TryGetValue(id,out var color)) return color;
        double hue = (205 + nextRouteColor++ * 137.50776405) % 360, h = hue / 60;
        double x = 1 - Math.Abs(h % 2 - 1);
        var (r,g,b) = (int)h switch { 0 => (1d,x,0d),1 => (x,1d,0d),2 => (0d,1d,x),3 => (0d,x,1d),4 => (x,0d,1d),_ => (1d,0d,x) };
        color = Color.FromArgb((int)(85 + r * 155),(int)(85 + g * 155),(int)(85 + b * 155));
        routeColors[id] = color; return color;
    }
    public IReadOnlyList<MapRoute> Routes(Document document)
    {
        var source = Project.Shapes(document);
        if (routeCatalogs.TryGetValue(document,out var cached) && ReferenceEquals(cached.Text,document.Text) && ReferenceEquals(cached.Source,source) && cached.Mode == document.Mode) return cached.Routes;
        var shapes = document.Mode == "none" || document.SectorOverviewOnly && document.Mode != "mixed"
            ? Geometry.Parse(document.Text,document.Path ?? "new.isc",Project.References,Formats.Ext(document.Path) == ".isc" ? "mixed" : "auto") : source;
        var routes = shapes.Where(shape => shape.Route != null).Select(shape => shape.Route!).DistinctBy(route => route.Key).ToArray();
        routeCatalogs[document] = (document.Text,source,document.Mode,routes); return routes;
    }
    public bool SetRouteVisibility(Document document,IEnumerable<string> keys,bool visible)
    {
        bool changed = document.SetRoutesVisible(keys,visible);
        if (changed)
        {
            if (selectedVertex is {} vertex && vertex.Doc == document && !Scene().Any(entry => entry.Doc == document && entry.Shape.Vertices.Any(point => point.Offset == vertex.Vertex.Offset)))
            { selectedVertex = null; selectedChain = null; preview.Clear(); }
            if (selectedObject is {} obj && obj.Doc == document)
            {
                var offsets = Scene().Where(entry => entry.Doc == document).SelectMany(entry => entry.Shape.Vertices).Select(vertex => vertex.Offset).ToHashSet();
                if (obj.Vertices.Any(vertex => !offsets.Contains(vertex.Offset))) { selectedObject = null; preview.Clear(); ObjectSelectionChanged?.Invoke(); }
            }
            RefreshScene();
        }
        return changed;
    }
    bool ShapeSelected(Document doc,Shape shape) => selectedObject is {} obj && obj.Doc == doc && shape.Vertices.All(vertex => vertex.Offset >= obj.Range.Start && vertex.Offset < obj.Range.End) || selectedVertex is {} selected && selected.Doc == doc && shape.Vertices.Any(vertex => vertex.Offset == selected.Vertex.Offset || preview.ContainsKey(vertex.Offset));
    void DrawRouteLabels(Graphics graphics,MapLabelPainter painter,bool skipSelected,bool selectedOnly)
    {
        var source = Scene().Where(entry => entry.Shape.Route != null || entry.Shape.WaypointLabels.Count > 0).Where(entry => { bool selected = ShapeSelected(entry.Doc,entry.Shape); return !(skipSelected && selected || selectedOnly && !selected); }).ToArray();
        var routes = new Dictionary<(Document,string),(MapRoute Route,GeoPoint Point,float Size)>();
        var explicitLabels = new List<(Document Doc,MapRoute Route,GeoPoint Point,float Size)>();
        foreach (var (doc,shape) in source)
            if (shape.Route is {} route && shape.Vertices.Count > 0)
            {
                routes.TryAdd((doc,route.Key),(route,route.LabelPosition ?? shape.Vertices[0].Point,10));
                if (MapRoute.IsAirway(shape.Role) && shape.Label.Length > 0) explicitLabels.Add((doc,route,shape.Vertices[0].Point,shape.FontSize));
            }
        var explicitKeys = explicitLabels.Select(label => (label.Doc,label.Route.Key)).ToHashSet();
        var labels = routes.Where(pair => !explicitKeys.Contains(pair.Key)).Select(pair => (Doc:pair.Key.Item1,Route:pair.Value.Route,Point:pair.Value.Point,Size:pair.Value.Size)).Concat(explicitLabels);
        foreach (var label in labels)
        {
            var point = Screen(label.Point); if (point.X < -150 || point.X > Width || point.Y < 0 || point.Y > Height + 25) continue;
            string name = label.Route.Name;
            if (name.Length == 0) continue;
            painter.Draw(graphics,name,new(point.X + 5,point.Y - 16),RouteColor(label.Doc,label.Route.Key),label.Size);
        }
        var drawn = new HashSet<(GeoPoint Point,string Text)>();
        foreach (var (doc,shape) in source) foreach (var label in shape.WaypointLabels)
        {
            var location = selectedObject?.Doc == doc || selectedVertex?.Doc == doc ? preview.GetValueOrDefault(label.Vertex.Offset,label.Vertex.Point) : label.Vertex.Point;
            var point = Screen(location);
            if (point.X < -150 || point.X > Width || point.Y < -50 || point.Y > Height || !drawn.Add((location,label.Text))) continue;
            var color = shape.Route is {} route ? RouteColor(doc,route.Key) : Formats.ResolveColor(shape.Outline,Project.Colors,Project.Colors.GetValueOrDefault(Formats.SchemeRoles.GetValueOrDefault(shape.Role,""),"#65d6c2"));
            graphics.FillEllipse(painter.Brush(color),point.X - 2,point.Y - 2,4,4); graphics.DrawEllipse(Pens.Gainsboro,point.X - 2,point.Y - 2,4,4);
            // Route titles are above their anchors; waypoint names sit below.
            painter.Draw(graphics,label.Text,new(point.X + 5,point.Y + 4),color);
        }
    }
}
