using System.Reflection;
using System.Runtime.InteropServices;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    [DllImport("user32.dll",EntryPoint="GetKeyboardState")] static extern bool ReadCursorKeys(byte[] state);
    [DllImport("user32.dll",EntryPoint="SetKeyboardState")] static extern bool WriteCursorKeys(byte[] state);
    static void CursorClick(MapCanvas map,Point point,bool control = false)
    {
        var saved = new byte[256]; Check(ReadCursorKeys(saved),"read UI thread modifier state"); var keys = (byte[])saved.Clone();
        keys[(int)Keys.ControlKey] = control ? (byte)128 : (byte)0; keys[(int)Keys.LControlKey] = keys[(int)Keys.RControlKey] = keys[(int)Keys.ControlKey];
        try { Check(WriteCursorKeys(keys),"set UI thread modifiers"); FigureClick(map,point); }
        finally { WriteCursorKeys(saved); }
    }
    static void RunCursorSelectionTests(string temp)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Run("cursor selection picks vertices and opens their source document in ground and air modes",() =>
        {
            foreach (var mode in new[] { MapEditMode.Ground,MapEditMode.Air }) foreach (string extension in new[] { ".geo",".tfl",".str",".vfi" })
            {
                string source = "// Кириллица 😀\n" + (extension switch
                {
                    ".geo" => "55.5;37.5;55.5;37.51;APRON;\n",
                    ".tfl" => "STATIC;APRON;1;APRON;\n55.5;37.5;\n55.5;37.51;\n55.51;37.51;\n",
                    ".str" => "TEST;01;ROUTE;55.5;37.5;0;;0;\n55.5;37.5;\n55.5;37.51;\n",
                    _ => "POINT;;55.5;37.5;\n"
                });
                string stem = "cursor-" + mode + extension[1..],path = Path.Combine(temp,stem + extension),otherPath = Path.Combine(temp,stem + "-other.geo"),settings = Path.Combine(temp,stem + ".json");
                File.WriteAllText(path,source); File.WriteAllText(otherPath,"55.52;37.52;55.53;37.53;APRON;\n"); new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); var document = main.Current; main.OpenFile(otherPath);
                main.Map.EditMode = mode; main.Map.ShowVertices = true; main.Map.SetTool(MapTool.Select); main.Map.Fit();
                var vertex = main.Project.Shapes(document).SelectMany(shape => shape.Vertices).First(); CursorClick(main.Map,Point.Round(main.Map.Screen(vertex.Point)));
                Check(main.Current == document && main.Editor.SelectionStart == vertex.Offset && main.Editor.SelectedText == vertex.Literal,"click opens and selects exactly the native coordinate pair: " + stem);
                Check(main.Map.ContainsFocus && !main.Map.HasSelectedObject,"cursor point selection keeps map focus without selecting a whole object");
                using var bitmap = new Bitmap(main.Map.Width,main.Map.Height); main.Map.DrawToBitmap(bitmap,main.Map.ClientRectangle); var selected = Point.Round(main.Map.Screen(vertex.Point));
                Check(bitmap.GetPixel(selected.X,selected.Y).ToArgb() == Theme.Brand.ToArgb(),"selected point is highlighted on the map");
                Check(document.Text == source && !document.Dirty,"navigation never edits source data");
            }
        });
        Run("cursor selection Ctrl highlights exactly the chain between comment lines in map and editor",() =>
        {
            foreach (var mode in new[] { MapEditMode.Ground,MapEditMode.Air }) foreach (string newline in new[] { "\n","\r\n" })
            {
                string source = "// Заголовок 😀\n// Первая цепочка\n55.5;37.5;55.5;37.51;APRON; // inline comment\n\n55.5;37.51;55.51;37.51;APRON;\n// Следующая цепочка\n55.52;37.5;55.52;37.51;APRON;\n// конец\n";
                string path = Path.Combine(temp,"cursor-chain-" + mode + newline.Length + ".geo"),settings = Path.Combine(temp,"cursor-chain-" + mode + newline.Length + ".json");
                File.WriteAllText(path,source.Replace("\n",newline)); new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); source = main.Current.Text;
                main.Map.EditMode = mode; main.Map.ShowVertices = true; main.Map.SetTool(MapTool.Select); main.Map.Fit();
                CursorClick(main.Map,Point.Round(main.Map.Screen(new(37.5,55.5))),true);
                int begin = source.IndexOf("55.5;",StringComparison.Ordinal),end = source.IndexOf("// Следующая",StringComparison.Ordinal);
                Check(main.Editor.SelectionStart == begin && main.Editor.SelectionLength == end - begin && main.Editor.SelectedText.Replace("\r\n","\n") == source[begin..end],"Ctrl selects all data and blank lines between comments, without either comment boundary");
                using (var bitmap = new Bitmap(main.Map.Width,main.Map.Height))
                {
                    main.Map.DrawToBitmap(bitmap,main.Map.ClientRectangle); bitmap.Save(Path.Combine(temp,"cursor-chain-" + mode + newline.Length + ".png"));
                    var middle = Point.Round(main.Map.Screen(new(37.505,55.5)));
                    Check(Enumerable.Range(-2,5).Any(x => Enumerable.Range(-2,5).Any(y => bitmap.GetPixel(middle.X + x,middle.Y + y).ToArgb() == Theme.Brand.ToArgb())),"the selected chain is visibly highlighted between vertices");
                }
                main.Map.DeleteSelected(); Check(main.Current.Text == source.Remove(begin,end - begin),"Delete affects just the selected chain and keeps comment lines and the neighbouring chain");
                typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[false]); Check(main.Current.Text == source,"one undo restores the entire chain");
                CursorClick(main.Map,Point.Round(main.Map.Screen(new(37.5,55.5))),true); main.Map.ShowVertices = false; main.Map.DeleteSelected();
                Check(main.Current.Text == source,"turning off vertex display clears point/chain selection");
            }
        });
        Run("cursor selection respects ISC sections file edges and source changes",() =>
        {
            foreach (bool isc in new[] { false,true })
            {
                string source = (isc ? "[GEO]\n" : "") + "55.5;37.5;55.5;37.51;APRON;\n55.5;37.51;55.51;37.51;APRON;" + (isc ? "\n[ARTCC]\nT;TEST;55.52;37.5;\nT;TEST;55.52;37.51;" : "");
                string path = Path.Combine(temp,"cursor-boundary" + (isc ? ".isc" : ".geo")),settings = Path.Combine(temp,"cursor-boundary-" + isc + ".json");
                File.WriteAllText(path,source); new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
                if (isc) { main.Current.SectorOverviewOnly = false; main.Current.Mode = "mixed"; main.Current.GeometryText = null; main.Map.RefreshScene(); }
                main.Map.EditMode = MapEditMode.Air; main.Map.ShowVertices = true; main.Map.SetTool(MapTool.Select); main.Map.Fit();
                CursorClick(main.Map,Point.Round(main.Map.Screen(new(37.5,55.5))),true);
                int begin = isc ? source.IndexOf('\n') + 1 : 0,end = isc ? source.IndexOf("[ARTCC]",StringComparison.Ordinal) : source.Length;
                Check(main.Editor.SelectionStart == begin && main.Editor.SelectionLength == end - begin,"selection stops at the next section or EOF, including a final row without a newline");
                main.Editor.Select(0,0); main.Editor.SelectedText = "// new source text\n"; string changed = main.Current.Text; main.Map.DeleteSelected();
                Check(main.Current.Text == changed,"a stale chain cannot remove newer editor text");
            }
        });
        Run("cursor selection preserves object selection and never drags selected point coordinates",() =>
        {
            string path = Path.Combine(temp,"cursor-wrapped.geo"),settings = Path.Combine(temp,"cursor-wrapped.json");
            string source = Geometry.WrapObject(new ObjectParameters { Kind = "Rectangle",Anchor = new(37.5,55.5),Width = 1000,Height = 1000 }.Drawing());
            File.WriteAllText(path,source); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.EditMode = MapEditMode.Ground; main.Map.SetTool(MapTool.Select); main.Map.Fit();
            var point = main.Project.Shapes(main.Current)[0].Vertices[0].Point; CursorClick(main.Map,Point.Round(main.Map.Screen(point)));
            Check(main.Map.HasSelectedObject,"cursor retains legacy object selection when vertices are hidden");
            main.Map.ShowVertices = true; var start = Point.Round(main.Map.Screen(point)); var end = new Point(start.X + 30,start.Y + 20);
            FigureMouse(main.Map,"OnMouseDownMap",start); FigureMouse(main.Map,"OnMouseMoveMap",end); FigureMouse(main.Map,"OnMouseUpMap",end);
            Check(!main.Map.HasSelectedObject && main.Current.Text == source && !main.Current.Dirty,"dragging a cursor-selected point performs navigation without modifying the figure");
            typeof(MapCanvas).GetMethod("OnKeyMap",flags)!.Invoke(main.Map,[null,new KeyEventArgs(Keys.Escape)]); main.Map.DeleteSelected(); Check(main.Current.Text == source,"Escape clears cursor selection");
        });
    }
}
