using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static int StrokeComponents(string text,string extension)
    {
        var adjacency = new Dictionary<GeoPoint,HashSet<GeoPoint>>();
        foreach (var shape in Geometry.Parse(text,"figure" + extension))
            for (int i = 1; i < shape.Vertices.Count; i++)
            {
                var a = shape.Vertices[i - 1].Point; var b = shape.Vertices[i].Point;
                if (!adjacency.ContainsKey(a)) adjacency[a] = []; if (!adjacency.ContainsKey(b)) adjacency[b] = [];
                adjacency[a].Add(b); adjacency[b].Add(a);
            }
        var seen = new HashSet<GeoPoint>(); int count = 0;
        foreach (var point in adjacency.Keys)
        {
            if (seen.Contains(point)) continue; count++; var pending = new Stack<GeoPoint>(); pending.Push(point);
            while (pending.TryPop(out var current)) if (seen.Add(current)) foreach (var next in adjacency[current]) pending.Push(next);
        }
        return count;
    }
    static void RunDashedFigureTests(string temp)
    {
        Run("dashed figures count exact uniform strokes and retain physical gaps in GEO and TFL", () =>
        {
            foreach (bool rectangle in new[] { false,true }) foreach (int count in new[] { 1,3,12,37,1000 })
            {
                var outline = rectangle ? Figures.Rectangle(new(37.5,55.5),20000,12000,27) : Figures.Circle(new(37.5,55.5),10000);
                var strokes = Figures.CountedDashes(outline,count); Check(strokes.Count == count,"exact dash count");
                var lengths = strokes.Select(stroke => stroke.Zip(stroke.Skip(1)).Sum(pair => Coordinates.BearingDistance(pair.First,pair.Second).Distance)).ToArray();
                foreach (double length in lengths) Near(length,lengths.Average(),.01);
                for (int i = 0; i < strokes.Count; i++) Check(Coordinates.BearingDistance(strokes[i][^1],strokes[(i + 1) % strokes.Count][0]).Distance > .01,"visible gap between strokes");
                foreach (bool tfl in new[] { false,true })
                {
                    string extension = tfl ? ".tfl" : ".geo", text = Figures.DashedOutline(outline,count,tfl,"APRON");
                    Check(StrokeComponents(text,extension) == count,"export retains requested connected stroke count");
                    Check(!Diagnostics.Check("figure" + extension,text).Any(),"valid native export");
                    if (tfl) Check(Geometry.Parse(text,"figure.tfl").All(shape => shape.Vertices.Count == 2),"TFL does not fill corner triangles or gaps");
                }
            }
            foreach (int count in new[] { 0,1001 })
            { bool rejected = false; try { Figures.CountedDashes(Figures.Circle(new(0,0),100),count); } catch (FormatException) { rejected = true; } Check(rejected,"invalid count rejected"); }
            bool tinyRejected = false; try { Figures.DashedOutline(Figures.Circle(new(0,0),.1),1000,false,"APRON"); } catch (FormatException) { tinyRejected = true; }
            Check(tinyRejected,"coordinate precision cannot silently collapse the chosen dash count");
        });
        Run("dashed figures recognize legacy circle and rectangle centres without annotations", () =>
        {
            var anchor = new GeoPoint(37.5,55.5);
            foreach (bool rectangle in new[] { false,true }) foreach (bool tfl in new[] { false,true })
            {
                var outline = rectangle ? Figures.Rectangle(anchor,200,100,37) : Figures.Circle(anchor,150);
                string extension = tfl ? ".tfl" : ".geo", text = Geometry.Serialize(outline,tfl,"APRON",true);
                var centers = FigureCenters.Find(text,Geometry.Parse(text,"legacy" + extension));
                var expected = rectangle ? new GeoPoint(outline.Average(point => point.Lon),outline.Average(point => point.Lat)) : anchor;
                Check(centers.Count == 1,"one legacy centre"); Near(Coordinates.BearingDistance(expected,centers[0]).Distance,0,.15);
            }
            Check(FigureCenters.Recognize([new(0,0),new(1,0),new(1.3,1),new(0,1)]) == null,"arbitrary quadrilateral is not a rectangle");
        });
        Run("dashed figures persist exact centres through move rotation scale and reload", () =>
        {
            var anchor = new GeoPoint(37.5,55.5);
            foreach (bool rectangle in new[] { false,true }) foreach (bool tfl in new[] { false,true }) foreach (int count in new[] { 1,7,24 })
            {
                var outline = rectangle ? Figures.Rectangle(anchor,200,100,23) : Figures.Circle(anchor,150);
                var center = rectangle ? new GeoPoint(outline.Average(point => point.Lon),outline.Average(point => point.Lat)) : anchor;
                string extension = tfl ? ".tfl" : ".geo", kind = rectangle ? "rectangle" : "circle";
                string text = Geometry.WrapObject(FigureCenters.Annotate(Figures.DashedOutline(outline,count,tfl,"APRON"),extension,kind,center));
                var shapes = Geometry.Parse(text,"figure" + extension); var centers = FigureCenters.Find(text,shapes);
                Check(centers.Count == 1,"one centre for dashed object"); Near(Coordinates.BearingDistance(center,centers[0]).Distance,0,.001);
                GeoPoint Transform(GeoPoint point) { var rotated = Coordinates.Rotate(point,anchor,63,1.7); return new(rotated.Lon + .01,rotated.Lat + .02); }
                text = Geometry.ReplaceVertices(text,shapes.SelectMany(shape => shape.Vertices).Select(vertex => (vertex,Transform(vertex.Point))));
                string path = Path.Combine(temp,"center-transform" + extension); File.WriteAllText(path,text); text = Document.Read(path).Text;
                centers = FigureCenters.Find(text,Geometry.Parse(text,path)); Check(centers.Count == 1,"one reloaded transformed centre");
                Near(Coordinates.BearingDistance(Transform(center),centers[0]).Distance,0,.2);
            }
        });
        Run("dashed figures centre snapping follows visibility colour filtering and edited geometry", () =>
        {
            var center = new GeoPoint(37.5,55.5); string path = Path.Combine(temp,"center-snap.tfl");
            string text = FigureCenters.Annotate(Geometry.Serialize(Figures.Circle(center,100),true,"APRON"),".tfl","circle",center); File.WriteAllText(path,text);
            var project = new SectorProject(); var document = project.Open(path); var l = new Localization(new Preferences(Path.Combine(temp,"center-snap.json")));
            using var host = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(800,600) }; using var map = new MapCanvas(project,l) { Editing = true };
            host.Controls.Add(map); host.Show(); map.FocusPoint(center); map.SetTool(MapTool.Line);
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            bool IsCentre() => (bool)typeof(MapCanvas).GetField("snappedToCenter",flags)!.GetValue(map)!;
            var screen = map.Screen(center); var snapped = map.Snap(new(screen.X + 3,screen.Y + 3));
            Check(IsCentre(),"centre has a distinct snap target"); Near(Coordinates.BearingDistance(snapped,center).Distance,0,.001);
            int revision = (int)typeof(MapCanvas).GetField("centersRevision",flags)!.GetValue(map)!;
            for (int i = 0; i < 100; i++) map.Snap(screen);
            Check((int)typeof(MapCanvas).GetField("centersRevision",flags)!.GetValue(map)! == revision,"unchanged scene reuses centre cache");
            map.HiddenPolygonColors.Add("<APRON>"); map.Snap(screen); Check(!IsCentre(),"filtered polygon has no snap centre"); map.HiddenPolygonColors.Clear();
            document.Visible = false; map.Snap(screen); Check(!IsCentre(),"hidden document has no snap centre"); document.Visible = true;
            var shapes = project.Shapes(document); document.Text = Geometry.ReplaceVertices(document.Text,shapes.SelectMany(shape => shape.Vertices).Select(vertex => (vertex,new GeoPoint(vertex.Point.Lon + .01,vertex.Point.Lat)))); document.GeometryText = null;
            map.Snap(screen); Check(!IsCentre(),"old centre removed after geometry changes");
            var moved = new GeoPoint(center.Lon + .01,center.Lat); snapped = map.Snap(map.Screen(moved)); Check(IsCentre(),"new centre is available"); Near(Coordinates.BearingDistance(snapped,moved).Distance,0,.1);
            document.Text = Geometry.Serialize(Figures.Circle(center,100),true,"APRON");
            foreach (string mode in new[] { "auto","lines","polygon","points" })
            {
                document.Mode = mode; document.GeometryText = null; snapped = map.Snap(screen);
                Check(IsCentre(),"legacy centre available in " + mode); Near(Coordinates.BearingDistance(snapped,center).Distance,0,.15);
            }
        });
        Run("dashed figures count dialog synchronizes slider numeric input Enter and Cancel", () =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"dash-count-dialog.json")) { Language = "ru" });
            using var host = new Form { Opacity = 0, ShowInTaskbar = false }; host.Show();
            foreach (bool cancel in new[] { false,true })
            {
                Exception? error = null; int preview = 0;
                using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                timer.Tick += (_,_) =>
                {
                    var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; timer.Stop();
                    try
                    {
                        var number = window.Content.Controls.OfType<NumericUpDown>().Single(); var slider = window.Content.Controls.OfType<TrackBar>().Single();
                        slider.Value = 15; Check(number.Value == 15 && preview == 15,"slider updates numeric input and preview");
                        number.Value = 37; Check(slider.Value == 37 && preview == 37,"numeric input updates slider and preview");
                        using var bitmap = new Bitmap(window.Width,window.Height); window.DrawToBitmap(bitmap,window.ClientRectangle); bitmap.Save(Path.Combine(temp,cancel ? "dash-rectangle-dialog.png" : "dash-circle-dialog.png"));
                        if (cancel) ((Button)window.CancelButton!).PerformClick();
                        else { number.Text = "19"; Check(DialogEnter(number.Controls.OfType<TextBox>().Single()),"Enter submits count input"); }
                    }
                    catch (Exception ex) { error = ex; window.Close(); }
                };
                timer.Start(); int? chosen = Dialogs.DashCount(host,l,24,count => preview = count,cancel);
                if (error != null) throw error; Check(cancel ? chosen == null : chosen == 19,"typed count accepted or cancellation preserved");
            }
        });
        Run("dashed figures manual tools ask count after sizing and Cancel writes nothing", () =>
        {
            foreach (bool rectangle in new[] { false,true }) foreach (bool tfl in new[] { false,true })
            {
                var preferences = new Preferences(Path.Combine(temp,"manual-dash-" + rectangle + tfl + ".json")) { ManualFigures = true, ManualFigureTfl = !tfl };
                var l = new Localization(preferences); using var host = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(800,600) }; using var map = new MapCanvas(new SectorProject(),l) { Editing = true };
                FigureDocument(map,tfl ? ".tfl" : ".geo");
                host.Controls.Add(map); host.Show(); map.SetTool(rectangle ? MapTool.DashedRectangle : MapTool.DashedCircle);
                var output = new List<(string Text,string Extension)>(); map.Drawn += (text,extension) => output.Add((text,extension));
                foreach (bool cancel in new[] { false,true })
                {
                    int before = output.Count; Exception? error = null; bool opened = false;
                    using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                    timer.Tick += (_,_) =>
                    {
                        var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; timer.Stop();
                        try
                        {
                            opened = true; Check(output.Count == before,"size selection does not write before count confirmation");
                            window.Content.Controls.OfType<TrackBar>().Single().Value = 17;
                            if (cancel) ((Button)window.CancelButton!).PerformClick(); else ((Button)window.AcceptButton!).PerformClick();
                        }
                        catch (Exception ex) { error = ex; window.Close(); }
                    };
                    FigureMouse(map,"OnMouseDownMap",new(200,180)); FigureMouse(map,"OnMouseMoveMap",new(400,350)); timer.Start(); FigureMouse(map,"OnMouseUpMap",new(400,350));
                    if (error != null) throw error; Check(opened,"count window follows manual gesture");
                    Check(output.Count == before + (cancel ? 0 : 1),"one confirmed object or no cancelled geometry");
                    if (!cancel)
                    {
                        var value = output[^1]; Check(StrokeComponents(value.Text,value.Extension) == 17,"manual output uses chosen dash count");
                        Check(FigureCenters.Find(value.Text,Geometry.Parse(value.Text,"manual" + value.Extension)).Count == 1,"manual dashed centre persisted");
                        Check(new Preferences(preferences.Path).FigureDashCount == 17,"chosen count remembered");
                    }
                }
            }
        });
        Run("dashed figures parameter mode keeps dimensions and chooses dash count before export", () =>
        {
            foreach (bool rectangle in new[] { false,true }) foreach (bool tfl in new[] { false,true })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"param-dash.json"))); using var host = new Form { Opacity = 0, ShowInTaskbar = false }; host.Show();
                string? output = null, extension = null; Exception? error = null; int stage = 0;
                using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                timer.Tick += (_,_) =>
                {
                    var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return;
                    try
                    {
                        if (stage == 0)
                        {
                            stage = 1; window.Content.Controls.OfType<ComboBox>().First().SelectedIndex = tfl ? 0 : 1;
                            Check(window.Content.Controls.OfType<TextBox>().Any(box => box.Text == "100"),"original size fields retained"); ((Button)window.AcceptButton!).PerformClick();
                        }
                        else if (window.Content.Controls.OfType<NumericUpDown>().FirstOrDefault() is {} number)
                        { timer.Stop(); stage = 2; number.Value = 13; ((Button)window.AcceptButton!).PerformClick(); }
                    }
                    catch (Exception ex) { error = ex; timer.Stop(); foreach (var dialog in Application.OpenForms.OfType<DialogWindow>().ToArray()) dialog.Close(); }
                };
                timer.Start(); Dialogs.Figure(host,l,new(37.5,55.5),rectangle,(text,suffix) => { output = text; extension = suffix; },"APRON",true);
                if (error != null) throw error; Check(stage == 2 && output != null && extension == (tfl ? ".tfl" : ".geo"),"parameter dialog exports selected format");
                Check(StrokeComponents(output!,extension!) == 13,"parameter output has chosen dash count");
            }
        });
        Run("dashed figures toolbar creates one undoable object and distinct dashed icons", () =>
        {
            string settings = Path.Combine(temp,"dash-toolbar.json"), path = Path.Combine(temp,"dash-toolbar.geo"); File.WriteAllText(path,"");
            new Preferences(settings) { ManualFigures = true, ManualFigureTfl = false, Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0, ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.Editing = true;
            var flags = BindingFlags.NonPublic | BindingFlags.Instance; var tools = (FlowLayoutPanel)typeof(MainWindow).GetField("mapTools",flags)!.GetValue(main)!; tools.Visible = true;
            var buttons = (Dictionary<MapTool,IconButton>)typeof(MainWindow).GetField("toolButtons",flags)!.GetValue(main)!;
            Check(buttons[MapTool.DashedCircle].Kind == "circle-dashed" && buttons[MapTool.DashedRectangle].Kind == "rectangle-dashed","distinct dashed tools and icons"); buttons[MapTool.DashedCircle].PerformClick();
            using var timer = new System.Windows.Forms.Timer { Interval = 30 }; timer.Tick += (_,_) => { var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; timer.Stop(); window.Content.Controls.OfType<NumericUpDown>().Single().Value = 12; ((Button)window.AcceptButton!).PerformClick(); };
            FigureMouse(main.Map,"OnMouseDownMap",new(120,180)); FigureMouse(main.Map,"OnMouseMoveMap",new(220,280)); timer.Start(); FigureMouse(main.Map,"OnMouseUpMap",new(220,280));
            Check(Geometry.Objects(main.Current.Text).Count == 1 && StrokeComponents(main.Current.Text,".geo") == 12,"all dashes form one editable object");
            typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[false]); Check(main.Current.Text.Length == 0,"one Undo removes complete dashed object");
        });
    }
}
