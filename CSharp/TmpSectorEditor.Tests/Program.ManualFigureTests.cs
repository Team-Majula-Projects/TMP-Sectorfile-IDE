using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void FigureMouse(MapCanvas map, string method, Point point, MouseButtons button = MouseButtons.Left) =>
        typeof(MapCanvas).GetMethod(method,BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(map,[null,new MouseEventArgs(button,1,point.X,point.Y,0)]);
    static void FigureClick(MapCanvas map, Point point)
    { FigureMouse(map,"OnMouseDownMap",point); FigureMouse(map,"OnMouseUpMap",point); }
    static void FigureDocument(MapCanvas map,string extension)
    { var doc = new Document(); doc.Relocate(Path.Combine(Path.GetTempPath(),"manual-preview" + extension)); map.Current = doc; }
    static void RunManualFigureTests(string temp)
    {
        Run("manual figures circle drag and rectangle clicks produce valid geometry in both formats", () =>
        {
            foreach (bool tfl in new[] { true,false }) foreach (MapTool tool in new[] { MapTool.Circle,MapTool.Rectangle })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"manual-gestures.json")) { ManualFigures = true, ManualFigureTfl = !tfl });
                using var host = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(800,600) };
                using var map = new MapCanvas(new SectorProject(),l) { Editing = true }; host.Controls.Add(map); host.Show(); Application.DoEvents(); map.SetTool(tool);
                FigureDocument(map,tfl ? ".tfl" : ".geo");
                var output = new List<(string Text,string Suffix)>(); map.Drawn += (text,suffix) => output.Add((text,suffix));
                Point first = new(430,320), last = new(280,180); var anchor = map.ToGeo(first); var end = map.ToGeo(last);
                FigureMouse(map,"OnMouseDownMap",first);
                if (tool == MapTool.Rectangle) FigureMouse(map,"OnMouseUpMap",first);
                FigureMouse(map,"OnMouseMoveMap",last,tool == MapTool.Circle ? MouseButtons.Left : MouseButtons.None);
                Check(output.Count == 0,"preview does not commit data");
                using (var bitmap = new Bitmap(map.Width,map.Height))
                { map.DrawToBitmap(bitmap,map.ClientRectangle); bitmap.Save(Path.Combine(temp,$"manual-{tool}-{tfl}.png")); }
                if (tool == MapTool.Circle) FigureMouse(map,"OnMouseUpMap",last); else FigureClick(map,last);
                Check(output.Count == 1 && output[0].Suffix == (tfl ? ".tfl" : ".geo"),"gesture commits once in selected format");
                var shapes = Geometry.Parse(output[0].Text,"figure" + output[0].Suffix);
                var vertices = shapes.SelectMany(shape => shape.Vertices).Select(vertex => vertex.Point).Distinct().ToArray();
                Check(!Diagnostics.Check("figure" + output[0].Suffix,output[0].Text).Any(),"native drawing passes diagnostics");
                Check(shapes.All(shape => shape.Polygon == tfl) && vertices.Length == (tool == MapTool.Circle ? 72 : 4),"correct contour type and vertices");
                if (tool == MapTool.Circle)
                {
                    double radius = Coordinates.BearingDistance(anchor,end).Distance;
                    foreach (var vertex in vertices) Near(Coordinates.BearingDistance(anchor,vertex).Distance,radius,.2);
                }
                else
                {
                    Check(vertices.Any(vertex => Coordinates.BearingDistance(vertex,anchor).Distance < .2),"first click is a corner");
                    Check(vertices.Any(vertex => Coordinates.BearingDistance(vertex,end).Distance < .2),"second click is opposite corner");
                }
                FigureMouse(map,"OnMouseUpMap",last); Check(output.Count == 1 && !map.Capture,"duplicate release cannot repeat a drawing");
            }
        });
        Run("manual figures circle clicks rectangle drag cancellation and capture loss", () =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"manual-cancel.json")) { ManualFigures = true });
            using var host = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(800,600) };
            using var map = new MapCanvas(new SectorProject(),l) { Editing = true }; host.Controls.Add(map); host.Show(); Application.DoEvents();
            FigureDocument(map,".tfl");
            int writes = 0; map.Drawn += (_,_) => writes++; Point first = new(220,170), last = new(400,320);
            map.SetTool(MapTool.Circle); FigureClick(map,first); FigureMouse(map,"OnMouseMoveMap",last,MouseButtons.None); FigureClick(map,last);
            Check(writes == 1,"two clicks complete circle");
            map.SetTool(MapTool.Rectangle); FigureMouse(map,"OnMouseDownMap",first); FigureMouse(map,"OnMouseMoveMap",last); FigureMouse(map,"OnMouseUpMap",last);
            Check(writes == 2,"drag completes rectangle");
            FigureClick(map,first); FigureClick(map,first); Check(writes == 2,"zero sized figure does not commit"); map.Cancel();
            foreach (string cancel in new[] { "escape","tool","editing","capture" })
            {
                map.Editing = true; map.SetTool(MapTool.Circle); FigureMouse(map,"OnMouseDownMap",first); FigureMouse(map,"OnMouseMoveMap",last);
                switch (cancel)
                {
                    case "escape": typeof(MapCanvas).GetMethod("OnKeyMap",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(map,[null,new KeyEventArgs(Keys.Escape)]); break;
                    case "tool": map.SetTool(MapTool.Rectangle); break;
                    case "editing": map.Editing = false; break;
                    default: map.Capture = false; break;
                }
                FigureMouse(map,"OnMouseUpMap",last); map.FinishDrawing(); Check(writes == 2,"no commit after " + cancel);
            }
            map.Editing = true; map.SetTool(MapTool.Rectangle); FigureClick(map,first);
            var center = map.Center; FigureMouse(map,"OnMouseDownMap",first,MouseButtons.Right); FigureMouse(map,"OnMouseMoveMap",last,MouseButtons.Right); FigureMouse(map,"OnMouseUpMap",last,MouseButtons.Right);
            Check(map.Center != center && writes == 2,"right drag pans without drawing");
            FigureMouse(map,"OnMouseMoveMap",new(500,380),MouseButtons.None); map.FinishDrawing(); Check(writes == 3,"pending corner survives panning and Enter finishes it");
            map.FinishDrawing(); Check(writes == 3,"Enter does not duplicate finished figure");
        });
        Run("manual figures settings persist mode format and preserve existing preferences", () =>
        {
            string settings = Path.Combine(temp,"manual-settings.json"); File.WriteAllText(settings,"{\"language\":\"ru\",\"custom\":42}");
            var preferences = new Preferences(settings); Check(!preferences.ManualFigures && preferences.ManualFigureTfl,"old settings keep parameter workflow");
            var l = new Localization(preferences);
            using var host = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(800,600) };
            using var map = new MapCanvas(new SectorProject(),l) { Editing = true }; host.Controls.Add(map); host.Show();
            FigureDocument(map,".geo");
            Exception? error = null;
            using var timer = new System.Windows.Forms.Timer { Interval = 30 };
            timer.Tick += (_,_) =>
            {
                var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; timer.Stop();
                try
                {
                    var combos = window.Content.Controls.OfType<ComboBox>().ToArray();
                    var drawingMode = combos.Single(box => box.Items.Contains(l.T("Draw on map")));
                    Check(combos.All(box => ReferenceEquals(box,drawingMode) || box.Name == "map-satellite-provider") &&
                        window.Content.Controls.OfType<Label>().Any(label => label.Text == l.T("Manual figure format follows the current file. If it cannot be determined, the figure dialog opens.")),
                        "format selector is replaced by automatic format information");
                    drawingMode.SelectedIndex = 1;
                    Check(preferences.ManualFigures && map.AutomaticFigureFormat == ".geo","settings enable map gestures with the current file format");
                    map.SetTool(MapTool.Circle); FigureClick(map,new(100,100)); FigureMouse(map,"OnMouseMoveMap",new(200,200),MouseButtons.None);
                    drawingMode.SelectedIndex = 0; drawingMode.SelectedIndex = 1; int writes = 0; map.Drawn += (_,_) => writes++; map.FinishDrawing(); Check(writes == 0,"switching mode cancels unfinished figure");
                    window.PerformLayout(); var close = (Control)window.AcceptButton!;
                    Check(window.Content.ClientRectangle.Contains(close.Bounds),"settings close action fits without scrolling");
                    using var bitmap = new Bitmap(window.Width,window.Height); window.DrawToBitmap(bitmap,window.ClientRectangle); bitmap.Save(Path.Combine(temp,"manual-settings-ru.png"));
                    ((Button)window.AcceptButton!).PerformClick();
                }
                catch (Exception ex) { error = ex; window.Close(); }
            };
            timer.Start(); using var settingsWindow = Dialogs.MapSettings(host,l,map,() => {},() => {});
            var wait = System.Diagnostics.Stopwatch.StartNew(); while (!settingsWindow.IsDisposed && wait.ElapsedMilliseconds < 5000) { Application.DoEvents(); Thread.Sleep(5); }
            Check(settingsWindow.IsDisposed,"modeless settings close normally"); if (error != null) throw error;
            var loaded = new Preferences(settings); Check(loaded.ManualFigures && loaded.Language == "ru","mode and language survive reload");
            using var data = System.Text.Json.JsonDocument.Parse(File.ReadAllText(settings)); Check(data.RootElement.GetProperty("custom").GetInt32() == 42,"unknown preferences preserved");
        });
        Run("manual figures toolbar parameter dialogs remain and drawing is one undo", () =>
        {
            using var main = new MainWindow(Path.Combine(temp,"manual-toolbar.json")) { Opacity = 0, ShowInTaskbar = false }; main.Show();
            main.Preferences.Autosave = false; main.Preferences.ManualFigures = true;
            string path = Path.Combine(temp,"manual-toolbar.tfl"); File.WriteAllText(path,""); main.OpenFile(path);
            IEnumerable<Control> Children(Control control) => control.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));
            Children(main).OfType<ComboBox>().Single(control => control.Name == "map-edit-mode").SelectedIndex = 1;
            var buttons = (Dictionary<MapTool,IconButton>)typeof(MainWindow).GetField("toolButtons",BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!;
            buttons[MapTool.Circle].PerformClick(); Check(!Application.OpenForms.OfType<DialogWindow>().Any(),"manual circle button opens no parameter dialog");
            FigureMouse(main.Map,"OnMouseDownMap",new(120,120)); FigureMouse(main.Map,"OnMouseMoveMap",new(220,210)); FigureMouse(main.Map,"OnMouseUpMap",new(220,210));
            Check(main.Current.Dirty && Geometry.Objects(main.Current.Text).Count == 1,"manual shape appended as one object");
            typeof(MainWindow).GetMethod("Undo",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main,[false]); Check(main.Current.Text.Length == 0,"one Undo removes entire manual shape");
            main.Preferences.ManualFigures = false;
            foreach (MapTool tool in new[] { MapTool.Circle,MapTool.Rectangle })
            {
                Exception? error = null; bool opened = false;
                using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                timer.Tick += (_,_) =>
                {
                    var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; timer.Stop();
                    try { Check(window.Text == (tool == MapTool.Circle ? "Draw circle" : "Draw rectangle"),"original parameter dialog title"); Check(window.Content.Controls.OfType<TextBox>().Any(box => box.Text == "100"),"original dimensions retained"); opened = true; }
                    catch (Exception ex) { error = ex; }
                    window.Close();
                };
                timer.Start(); buttons[tool].PerformClick(); if (error != null) throw error; Check(opened,"parameter mode still opens dialog");
            }
        });
    }
}
