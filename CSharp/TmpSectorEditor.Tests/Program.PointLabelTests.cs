using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunPointLabelTests(string temp)
    {
        Run("point labels preserve identifiers for VFI FIX NDB VOR and other point files",() =>
        {
            var cases = new[] {
                (".vfi","SUROVKA;;N053.54.00.000;E048.07.12.000;\nT1;;N054.37.18.000;E056.06.30.000;\n",new[] { "SUROVKA","T1" }),
                (".fix","FIXA;55.5;37.5;\n",new[] { "FIXA" }),
                (".vor","VORA;113.00;55.5;37.5;\n",new[] { "VORA" }),
                (".ndb","NDBA;345;55.5;37.5;\n",new[] { "NDBA" }),
                (".gts","B4;TEST;55.5;37.5;\n",new[] { "B4" }),
                (".txi","A;TEST;55.5;37.5;\n",new[] { "A" }),
                (".apt","TEST;0;0;55.5;37.5;AIRPORT NAME;\n",new[] { "TEST" })
            };
            foreach (var (ext,text,names) in cases)
            {
                var shapes = Geometry.Parse(text,"points" + ext);
                Check(shapes.Select(shape => shape.PointName).SequenceEqual(names),"point identifiers are available for " + ext);
                Check(shapes.All(shape => shape.Vertices.Count == 1),"point names do not add geometry vertices");
                foreach (var vertex in shapes.SelectMany(shape => shape.Vertices)) Check(text.Substring(vertex.Offset,vertex.Length) == vertex.Literal,"editable coordinate span retained");
            }
            var airport = Geometry.Parse(cases[^1].Item2,"test.apt").Single(); Check(airport.Label == "TEST — AIRPORT NAME","existing descriptive airport caption retained");
            foreach (string mode in new[] { "lines","polygon" }) Check(Geometry.Parse(cases[0].Item2,"test.vfi",mode:mode).SelectMany(shape => shape.WaypointLabels).Select(label => label.Text).SequenceEqual(cases[0].Item3),"point names survive a change of display mode");
            var inline = Geometry.Parse("[VFRFIX]\nSUROVKA;;55.5;37.5;\n[FIXES]\nFIXA;55.6;37.6;\n","points.isc");
            Check(inline.Select(shape => shape.PointName).SequenceEqual(new[] { "SUROVKA","FIXA" }),"inline point sections also retain names");
        });
        Run("point labels attach procedure annotations and named references to their actual waypoints",() =>
        {
            var refs = new Dictionary<string,GeoPoint>(StringComparer.OrdinalIgnoreCase) { ["FIXA"] = new(37.5,55.5),["FIXB"] = new(37.6,55.6),["4C"] = new(37.7,55.7) };
            const string text = "TEST;01;PROC;55.51;37.51;\nFIXA;FIXA;min 9000ft:max 250Kt;\nFIXB;FIXB;FIXB (3000+);\n55.8;37.8;EXPLICIT;\n4C;4C;<br>;\n55.9;37.9;\n";
            foreach (string ext in new[] { ".sid",".str",".isc" }) foreach (string mode in new[] { "auto","mixed","points","lines","polygon" })
            {
                string value = ext == ".isc" ? "[SID]\n" + text : text;
                var shapes = Geometry.Parse(value,"test" + ext,refs,mode);
                var labels = shapes.SelectMany(shape => shape.WaypointLabels).ToArray();
                Check(labels.Select(label => label.Text).SequenceEqual(new[] { "FIXA\nmin 9000ft\nmax 250Kt","FIXB (3000+)","EXPLICIT","4C" }),"captions survive all route display modes");
                Check(labels.All(label => shapes.Any(shape => shape.Vertices.Any(vertex => vertex.Offset == label.Vertex.Offset)) && value.Substring(label.Vertex.Offset,label.Vertex.Length) == label.Vertex.Literal),"waypoint labels are attached to editable track positions");
                Check(shapes.SelectMany(shape => shape.Vertices).Count() == 5 && shapes.Select(shape => shape.Route!.Key).Distinct().Count() == 1,"labels do not connect headers or split a br branch into another route");
            }
            foreach (string textVfr in new[] { "Route1;FIXA;FIXA;\nRoute1;FIXB;FIXB;\n","[VFRRTEENR]\nNorth;1;FIXA;FIXA;\nNorth;1;FIXB;FIXB;\n" })
                Check(Geometry.Parse(textVfr,"vfr.vrt",refs).SelectMany(shape => shape.WaypointLabels).Select(label => label.Text).SequenceEqual(new[] { "FIXA","FIXB" }),"VFR references are named without treating the route id as a waypoint");
            var airway = Geometry.Parse("T;A33;FIXA;FIXA;\nT;A33;FIXB;FIXB;\n","test.awl",refs);
            Check(airway.Single().WaypointLabels.Count == 2,"named airway fixes are displayed too");
            refs["1234"] = new(37.8,55.8); refs["1E3"] = new(37.9,55.9); refs["55"] = new(37.1,56.1);
            var numericNames = Geometry.Parse("Route;1234;1234;\nRoute;1E3;1E3;\nRoute;55;37;\n","test.vrt",refs);
            Check(numericNames.SelectMany(shape => shape.WaypointLabels).Select(label => label.Text).SequenceEqual(new[] { "1234","1E3" }),"names follow reference resolution even for numeric-looking identifiers, while ordinary numeric coordinates remain unnamed");
        });
        Run("point labels render on the map and vanish with hidden point layers and routes",() =>
        {
            string path = Path.Combine(temp,"point-labels.vfi"); const string source = "SUROVKA;;55.5;37.5;\nT1;;55.503;37.503;\n"; File.WriteAllText(path,source);
            var project = new SectorProject(); var doc = project.Open(path);
            using var host = new Form { Opacity = 0,ShowInTaskbar = false,ClientSize = new(800,600) };
            using var map = new MapCanvas(project,new Localization(new Preferences(Path.Combine(temp,"point-labels.json")))); host.Controls.Add(map); host.Show(); map.Fit();
            bool Ink(Bitmap bitmap,PointF p,int below,Color? expected = null)
            {
                int left = Math.Clamp((int)p.X + 5,0,bitmap.Width),top = Math.Clamp((int)p.Y + below,0,bitmap.Height);
                return Enumerable.Range(left,Math.Min(130,bitmap.Width - left)).Any(x => Enumerable.Range(top,Math.Min(16,bitmap.Height - top)).Any(y => expected is {} color ? bitmap.GetPixel(x,y).ToArgb() == color.ToArgb() : bitmap.GetPixel(x,y).ToArgb() != Color.FromArgb(23,23,23).ToArgb()));
            }
            using (var bitmap = new Bitmap(map.Width,map.Height))
            {
                map.DrawToBitmap(bitmap,map.ClientRectangle); bitmap.Save(Path.Combine(temp,"point-labels-vfi.png"));
                foreach (var shape in project.Shapes(doc)) Check(Ink(bitmap,map.Screen(shape.Vertices[0].Point),-16),"point identifier is rendered next to its marker");
            }
            string routePath = Path.Combine(temp,"point-labels.sid"); File.WriteAllText(routePath,"TEST;01;PROC;55.502;37.501;\n55.5;37.5;ALPHA;\n55.503;37.503;BRAVO;\n");
            var routeDoc = project.Open(routePath); doc.Visible = false; map.Fit();
            var route = map.Routes(routeDoc).Single(); var routeColor = map.RouteColor(routeDoc,route.Key);
            using (var bitmap = new Bitmap(map.Width,map.Height))
            {
                map.DrawToBitmap(bitmap,map.ClientRectangle); bitmap.Save(Path.Combine(temp,"point-labels-route.png"));
                foreach (var label in project.Shapes(routeDoc).SelectMany(shape => shape.WaypointLabels)) Check(Ink(bitmap,map.Screen(label.Vertex.Point),4,routeColor),"route waypoint name has the route colour below its marker");
            }
            map.SetRouteVisibility(routeDoc,[route.Key],false); Check(!map.Scene().Any(),"route visibility hides its waypoint names as well");
            using (var bitmap = new Bitmap(map.Width,map.Height)) { map.DrawToBitmap(bitmap,map.ClientRectangle); Check(!Ink(bitmap,map.Screen(new(37.5,55.5)),4,routeColor),"hidden route leaves no waypoint text behind"); }
            Check(!doc.Dirty && !routeDoc.Dirty && File.ReadAllText(path) == source,"label rendering never edits original text");
        });
    }
}
