using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunVertexEditingTests(string temp)
    {
        Run("vertex deletion preserves polygons inline ISC comments and closure", () =>
        {
            foreach (string extension in new[] { ".tfl",".isc" })
            {
                string source = (extension == ".isc" ? "[FILLCOLOR]\r\n" : "") + "STATIC;<APRON>;1;<APRON>;\r\n55;37; // first\r\n55;38;\r\n56;38; // selected\r\n56;37;\r\n55;37;\r\n";
                var shapes = Geometry.Parse(source,"test" + extension); var shape = shapes.Single(); var target = shape.Vertices[2];
                string result = VertexEditing.Delete(source,shapes,target);
                Check(result.Contains("// selected\r\n") && !result.Contains("56;38;"),"only selected coordinates removed and comment retained");
                Check(Geometry.Parse(result,"test" + extension).Single().Vertices.Count == 4,"other polygon vertices retained");
                result = VertexEditing.Delete(source,shapes,shape.Vertices[^1]);
                Check(!result.Contains("55;37;") && Geometry.Parse(result,"test" + extension).Single().Vertices.Count == 3,"duplicated closing vertex removed at both ends");
                Check(!Diagnostics.Check("test" + extension,result).Any(),"result remains valid native polygon");
            }
            const string minimal = "STATIC;<APRON>;1;<APRON>;\n55;37;\n56;38;\n";
            var minimumShapes = Geometry.Parse(minimal,"minimum.tfl"); bool rejected = false;
            try { VertexEditing.Delete(minimal,minimumShapes,minimumShapes[0].Vertices[0]); } catch (FormatException) { rejected = true; }
            Check(rejected,"native minimum vertex count is protected");
        });
        Run("vertex deletion reconnects GEO neighbours without touching other contours", () =>
        {
            const string source = "// contour\r\n55;37;55;38;APRON; // keep\r\n55;38;56;39;APRON; // selected\r\n56;39;57;40;APRON;\r\n// other contour\r\n55;38;54;36;APRON;\r\n";
            var shapes = Geometry.Parse(source,"contour.geo"); var vertex = shapes[1].Vertices[0];
            string result = VertexEditing.Delete(source,shapes,vertex);
            Check(result == "// contour\r\n55;37;56;39;APRON; // keep\r\n// selected\r\n56;39;57;40;APRON;\r\n// other contour\r\n55;38;54;36;APRON;\r\n","two incident edges become one, comments CRLF and unrelated point preserved");
            Check(!Diagnostics.Check("contour.geo",result).Any(),"joined contour passes diagnostics");
            const string endpoints = "55;37;55;38;APRON;\n55;38;56;39;APRON;\n";
            shapes = Geometry.Parse(endpoints,"endpoints.geo");
            result = VertexEditing.Delete(endpoints,shapes,shapes[1].Vertices[1]);
            Check(result == "55;37;55;38;APRON;\n","deleting an endpoint removes its terminal segment");
            const string boundary = "55;37;55;38;APRON;\n55;38;56;39;COAST;\n";
            shapes = Geometry.Parse(boundary,"boundary.geo"); result = VertexEditing.Delete(boundary,shapes,shapes[1].Vertices[0]);
            Check(result == "55;37;55;38;APRON;\n","different colour segments are not joined");
            const string closed = "55;37;55;38;APRON;\n55;38;56;39;APRON;\n56;39;56;37;APRON;\n56;37;55;37;APRON;\n";
            shapes = Geometry.Parse(closed,"closed.geo"); result = VertexEditing.Delete(closed,shapes,shapes[^1].Vertices[^1]);
            shapes = Geometry.Parse(result,"closed.geo");
            Check(shapes.Count == 3 && shapes.All(shape => shape.Vertices.All(vertex => vertex.Point != new GeoPoint(37,55))),"closing vertex removed from both incident edges");
            Check(shapes[^1].Vertices[^1].Point == shapes[0].Vertices[0].Point,"closed GEO contour stays closed");
        });
        Run("vertex deletion supports routes points and rejects stale source coordinates", () =>
        {
            foreach (string extension in new[] { ".vrt",".fix" })
            {
                const string source = "A;55;37;\r\nA;55;38; // selected\r\nA;56;39;\r\n";
                var shapes = Geometry.Parse(source,"test" + extension); var vertex = shapes.SelectMany(shape => shape.Vertices).Single(vertex => vertex.Line == 2);
                string result = VertexEditing.Delete(source,shapes,vertex);
                Check(result == "A;55;37;\r\n// selected\r\nA;56;39;\r\n","only selected data row removed");
                bool rejected = false; try { VertexEditing.Delete(source.Replace("55;38","54;38"),shapes,vertex); } catch (InvalidOperationException) { rejected = true; }
                Check(rejected,"stale selection cannot delete changed coordinates");
            }
        });
        Run("vertex deletion map selection keeps focus Delete toolbar and undo work", () =>
        {
            string settings = Path.Combine(temp,"vertex-delete-ui.json"), path = Path.Combine(temp,"vertex-delete-ui.tfl");
            string original = Geometry.WrapObject(Geometry.Serialize([new(37.49,55.49),new(37.51,55.49),new(37.51,55.51),new(37.49,55.51)],true,"APRON"));
            File.WriteAllText(path,original); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0, ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.Editing = true; main.Map.SetTool(MapTool.Edit); main.Map.Fit();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            bool Press(Keys key)
            { var message = Message.Create(main.Map.Handle,0x100,(nint)(key & Keys.KeyCode),0); return (bool)typeof(MainWindow).GetMethod("ProcessCmdKey",flags)!.Invoke(main,[message,key])!; }
            Point VertexScreen(int index) => Point.Round(main.Map.Screen(main.Project.Shapes(main.Current).Single().Vertices[index].Point));
            FigureClick(main.Map,VertexScreen(1));
            Check(main.Map.ContainsFocus && !main.Editor.ContainsFocus,"selecting a vertex keeps keyboard focus on the map");
            Check(main.Editor.SelectionLength > 0,"selected source coordinate still shown in editor");
            using (var bitmap = new Bitmap(main.Map.Width,main.Map.Height)) { main.Map.DrawToBitmap(bitmap,main.Map.ClientRectangle); bitmap.Save(Path.Combine(temp,"selected-vertex.png")); }
            Check(Press(Keys.Delete),"Delete routed from map");
            Check(main.Project.Shapes(main.Current).Single().Vertices.Count == 3 && main.Current.Dirty,"one vertex deleted without removing object");
            Check(Press(Keys.Control | Keys.Z) && main.Current.Text == original,"Ctrl+Z restores vertex and original text from map");
            Check(Press(Keys.Control | Keys.Y) && main.Project.Shapes(main.Current).Single().Vertices.Count == 3,"Ctrl+Y reapplies deletion from map");
            Press(Keys.Control | Keys.Z);
            var tools = (FlowLayoutPanel)typeof(MainWindow).GetField("mapTools",flags)!.GetValue(main)!; tools.Visible = true;
            FigureClick(main.Map,VertexScreen(2)); var deleteButton = tools.Controls.OfType<IconButton>().Single(button => button.Kind == "delete"); deleteButton.Focus(); deleteButton.PerformClick();
            Check(main.Project.Shapes(main.Current).Single().Vertices.Count == 3,"toolbar delete action removes selected vertex");
            Check(Press(Keys.Control | Keys.Z) && main.Current.Text == original,"Ctrl+Z also works while delete button retains focus"); FigureClick(main.Map,VertexScreen(1));
            typeof(MapCanvas).GetMethod("OnKeyMap",flags)!.Invoke(main.Map,[null,new KeyEventArgs(Keys.Escape)]); Press(Keys.Delete);
            Check(main.Current.Text == original,"Esc clears selection and Delete becomes harmless");
            FigureClick(main.Map,VertexScreen(1)); main.Map.Editing = false; main.Map.DeleteSelected(); Check(main.Current.Text == original,"view mode cannot delete geometry");
        });
        Run("vertex deletion after moving a selected vertex targets its updated position", () =>
        {
            string settings = Path.Combine(temp,"vertex-drag-delete.json"), path = Path.Combine(temp,"vertex-drag-delete.tfl");
            File.WriteAllText(path,Geometry.Serialize([new(37.49,55.49),new(37.51,55.49),new(37.51,55.51),new(37.49,55.51)],true,"APRON"));
            new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0, ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.Editing = true; main.Map.SetTool(MapTool.Edit); main.Map.Fit();
            var before = main.Project.Shapes(main.Current).Single().Vertices[1]; var first = Point.Round(main.Map.Screen(before.Point)); var end = new Point(first.X - 35,first.Y - 25);
            FigureMouse(main.Map,"OnMouseDownMap",first); FigureMouse(main.Map,"OnMouseMoveMap",end); FigureMouse(main.Map,"OnMouseUpMap",end);
            var moved = main.Project.Shapes(main.Current).Single().Vertices[1]; Check(moved.Point != before.Point,"vertex moved"); main.Map.DeleteSelected();
            Check(main.Project.Shapes(main.Current).Single().Vertices.Count == 3,"moved selection can immediately be deleted");
        });
        Run("vertex deletion uses native GEO coordinates in every layer display mode", () =>
        {
            foreach (string mode in new[] { "auto","lines","polygon","points" })
            {
                string path = Path.Combine(temp,"vertex-mode-" + mode + ".geo"), settings = Path.Combine(temp,"vertex-mode-" + mode + ".json");
                File.WriteAllText(path,Geometry.WrapObject(Geometry.Serialize([new(37.49,55.49),new(37.51,55.49),new(37.51,55.51),new(37.49,55.51)],false,"APRON",true)));
                new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0, ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
                main.Current.Mode = mode; main.Current.GeometryText = null; main.Map.Editing = true; main.Map.SetTool(MapTool.Edit); main.Map.Fit();
                var point = new GeoPoint(37.51,55.49); FigureClick(main.Map,Point.Round(main.Map.Screen(point))); main.Map.DeleteSelected();
                var shapes = Geometry.Parse(main.Current.Text,path);
                Check(shapes.Count == 3 && !shapes.SelectMany(shape => shape.Vertices).Any(vertex => vertex.Point == point),"selected corner deleted in " + mode);
                Check(!Diagnostics.Check(path,main.Current.Text).Any(),"native GEO remains valid in " + mode);
            }
        });
    }
}
