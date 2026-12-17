using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunAirVertexTests(string temp)
    {
        Run("air vertices show select drag and delete route points without changing another route",() =>
        {
            foreach (string extension in new[] { ".sid",".str",".vrt",".isc" })
            {
                bool procedure = extension != ".vrt";
                string neighbour = procedure ? "TEST;01;NEIGHBOUR;55;37.03;0;;0;\n55;37.03;\n55.01;37.01;\n55.02;37.03;\n" : "NEIGHBOUR;55;37.03;\nNEIGHBOUR;55.01;37.01;\nNEIGHBOUR;55.02;37.03;\n";
                string edited = procedure ? "TEST;01;EDITED;55;37;0;;0;\n55;37;\n55.01;37.01;\n55.02;37;\n55.01;37.01;<br>;\n55.01;37.01;MID;\n" : "EDITED;55;37;\nEDITED;55.01;37.01;\nEDITED;55.02;37;\n";
                string source = (extension == ".isc" ? "[STAR]\n" : "") + neighbour + edited;
                string path = Path.Combine(temp,"air-vertices" + extension),settings = Path.Combine(temp,"air-vertices-" + extension[1..] + ".json");
                File.WriteAllText(path,source); new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
                if (extension == ".isc") { main.Current.SectorOverviewOnly = false; main.Current.Mode = "mixed"; main.Current.GeometryText = null; main.Map.RefreshScene(); }
                main.Map.EditMode = MapEditMode.Air; main.Map.SetTool(MapTool.Edit); main.Map.Fit();
                var middle = new GeoPoint(37.01,55.01); var screen = Point.Round(main.Map.Screen(middle));
                using (var bitmap = new Bitmap(main.Map.Width,main.Map.Height))
                {
                    main.Map.DrawToBitmap(bitmap,main.Map.ClientRectangle); bitmap.Save(Path.Combine(temp,"air-vertices-" + extension[1..] + ".png"));
                    Check(Enumerable.Range(-5,11).Any(x => Enumerable.Range(-5,11).Any(y => { var color = bitmap.GetPixel(screen.X + x,screen.Y + y); return x * x + y * y is >= 12 and <= 25 && Math.Min(color.R,Math.Min(color.G,color.B)) > 180; })),"editable handles are drawn even when ShowVertices is off: " + extension);
                }
                FigureClick(main.Map,screen); Check(main.Map.ContainsFocus && main.Editor.SelectionLength > 0,"route vertex selection keeps map focus and selects its source coordinates");
                var end = new Point(screen.X - 30,screen.Y + 25);
                FigureMouse(main.Map,"OnMouseDownMap",screen); FigureMouse(main.Map,"OnMouseMoveMap",end); FigureMouse(main.Map,"OnMouseUpMap",end);
                var shapes = main.Project.Shapes(main.Current); var track = shapes.First(shape => shape.Route?.Name == "EDITED"); var moved = track.Vertices[1].Point;
                Check(moved != middle && main.Current.Text.Contains(neighbour,StringComparison.Ordinal),"only the selected route moves at a shared coordinate: " + extension);
                if (procedure) Check(shapes.Where(shape => shape.Route?.Name == "EDITED").Skip(1).All(shape => shape.Vertices.All(vertex => vertex.Point == moved)),"isolated waypoint label follows its track point");
                main.Map.DeleteSelected(); shapes = main.Project.Shapes(main.Current);
                Check(shapes.First(shape => shape.Route?.Name == "EDITED").Vertices.Count == 2 && !shapes.Where(shape => shape.Route?.Name == "EDITED").SelectMany(shape => shape.Vertices).Any(vertex => vertex.Point == moved),"Delete removes the route point and its marker, not another branch");
                Check(main.Current.Text.Contains(neighbour,StringComparison.Ordinal),"delete keeps the neighbouring route unchanged");
                var undo = typeof(MainWindow).GetMethod("Undo",BindingFlags.NonPublic | BindingFlags.Instance)!;
                undo.Invoke(main,[false]); Check(main.Project.Shapes(main.Current).First(shape => shape.Route?.Name == "EDITED").Vertices[1].Point == moved,"one undo restores the deletion");
                undo.Invoke(main,[false]); Check(main.Current.Text == source,"one more undo restores the original drag exactly");
                main.Map.EditMode = MapEditMode.View; main.Map.DeleteSelected(); Check(main.Current.Text == source,"view mode remains read-only");
            }
        });
        Run("air vertices move closed figure corners within one object and retain editable recipes",() =>
        {
            foreach (bool tfl in new[] { false,true }) foreach (string mode in new[] { "auto","polygon","points" })
            {
                string extension = tfl ? ".tfl" : ".geo",path = Path.Combine(temp,"air-vertices-figure" + extension),settings = Path.Combine(temp,"air-vertices-figure-" + tfl + ".json");
                var recipe = new ObjectParameters { Kind = "Rectangle",Anchor = new(37.5,55.5),Width = 1000,Height = 1000,Tfl = tfl };
                string first = Geometry.WrapObject(recipe.Drawing()),source = first + Geometry.WrapObject(recipe.Drawing());
                File.WriteAllText(path,source); new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Current.Mode = mode; main.Current.GeometryText = null; main.Map.RefreshScene(); main.Map.EditMode = MapEditMode.Air; main.Map.SetTool(MapTool.Edit); main.Map.Fit();
                var point = main.Project.Shapes(main.Current)[0].Vertices[0].Point; var start = Point.Round(main.Map.Screen(point)); var end = new Point(start.X + 30,start.Y + 20);
                FigureMouse(main.Map,"OnMouseDownMap",start); FigureMouse(main.Map,"OnMouseMoveMap",end); FigureMouse(main.Map,"OnMouseUpMap",end);
                var objects = Geometry.Objects(main.Current.Text); Check(main.Current.Text.StartsWith(first,StringComparison.Ordinal),"coincident corner of another object stays unchanged");
                Check(main.Current.Text[objects[1].Start..objects[1].End] != first,"the chosen object corner moves");
                Check(ObjectParameters.Read(main.Current.Text[objects[1].Start..objects[1].End],extension,out _) != null,"manual geometry edits retain their recipe for parameter editing");
            }
        });
        Run("air vertices deletion retains exact native branch separators and surviving labels",() =>
        {
            foreach (string extension in new[] { ".sid",".str" })
            {
                const string source = "TEST;01;PATH;55;37;0;;0;\r\n55;37;\r\n55.01;37.01;\r\n56;38;<br>; // branch\r\n56.01;38.01;SURVIVOR;\r\n56.02;38.02;\r\n";
                var shapes = Geometry.Parse(source,"branch" + extension); string changed = VertexEditing.Delete(source,shapes,shapes[1].Vertices[0]);
                var result = Geometry.Parse(changed,"branch" + extension);
                Check(result.Count == 2 && result[0].Vertices.Count == 2 && result[1].Vertices[0].Point == new GeoPoint(38.01,56.01),"deleting a branch start cannot connect it to the previous track");
                Check(changed.Contains(";<br>; // branch\r\n") && result[1].WaypointLabels.Single().Text == "SURVIVOR","standalone break and surviving point label remain intact");
                const string closed = "TEST;01;HOLD;55;37;2;;0;\n55;37;\n55.01;37.01;\n55.02;37;\n55;37;\n";
                shapes = Geometry.Parse(closed,"closed" + extension); changed = VertexEditing.Delete(closed,shapes,shapes[0].Vertices[0]); result = Geometry.Parse(changed,"closed" + extension);
                Check(result[0].Vertices[0].Point == result[0].Vertices[^1].Point && result[0].Vertices.All(vertex => vertex.Point != new GeoPoint(37,55)),"deleting a holding closure removes both old copies and keeps it closed");
                string branchLoop = closed.Replace("55;37;\n55.01;37.01;","54;36;\n55;37;<br>;\n55.01;37.01;",StringComparison.Ordinal);
                shapes = Geometry.Parse(branchLoop,"closed-branch" + extension); changed = VertexEditing.Delete(branchLoop,shapes,shapes[1].Vertices[0]); result = Geometry.Parse(changed,"closed-branch" + extension);
                Check(result.Count == 2 && result[1].Vertices[0].Point == result[1].Vertices[^1].Point && result[1].Vertices.All(vertex => vertex.Point != new GeoPoint(37,55)),"a closed branch retains both its closure and its separator");
            }
        });
    }
}
