using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunObjectParameterTests(string temp)
    {
        var anchor = new GeoPoint(37.5,55.5);
        Run("object parameters named points create select edit and reopen in FIX gates and taxi labels",() =>
        {
            foreach (string ext in new[] { ".fix",".gts",".txi" })
            {
                string path = Path.Combine(temp,"parameters-points" + ext),settings = Path.Combine(temp,"parameters-points-" + ext[1..] + ".json"); File.WriteAllText(path,""); new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.Editing = true; main.Map.SetTool(MapTool.Point);
                int stage = 0; using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                timer.Tick += (_,_) => { var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (dialog == null) return; var input = dialog.Content.Controls.OfType<TextBox>().Single(); input.Text = stage++ == 0 ? "PT1" : "UWKB"; ((Button)dialog.AcceptButton!).PerformClick(); };
                timer.Start(); typeof(MainWindow).GetMethod("AddNamedPoint",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main,[anchor]); timer.Stop();
                Check(main.Map.Tool == MapTool.Point,"creation keeps the point tool active for repeated clicks");
                main.Map.SetTool(MapTool.Select); main.Map.Fit(); FigureClick(main.Map,Point.Round(main.Map.Screen(anchor)));
                var p = main.Map.SelectedParameters(out bool changed); Check(p?.Kind == "Point" && p.Extension == ext && p.Text == "PT1" && !changed,"new point is selected with persisted parameters");
                Check(main.Map.ApplySelectedParameters(p! with { Text = "PT2",Anchor = new(37.501,55.501) }),"point parameters applied");
                Check(!Diagnostics.Check(path,main.Current.Text).Any(),"native point format preserved");
                var loaded = ObjectParameters.Read(main.Current.Text,ext,out changed); Check(loaded?.Text == "PT2" && !changed && loaded.Airport == (ext == ".fix" ? "" : "UWKB"),"point data survives reopen");
                string original = main.Current.Text; var vertices = Geometry.Parse(original,path).SelectMany(shape => shape.Vertices).ToArray();
                string moved = Geometry.ReplaceVertices(original,vertices.Select(vertex => (vertex,new GeoPoint(vertex.Point.Lon + .001,vertex.Point.Lat)))); loaded = ObjectParameters.Read(moved,ext,out changed);
                Check(loaded != null && !changed,"single point movement retains editable data"); Near(loaded!.Anchor.Lon,37.502,.000001);
            }
            foreach (string ext in new[] { ".plf",".fcl" })
            {
                string value = Geometry.Serialize(Figures.Circle(anchor,100),true,"APRON",true); var p = ObjectParameters.Read(value,ext,out _); Check(p?.Tfl == true,"legacy polygon container cannot be rewritten as GEO");
            }
        });
        ObjectParameters[] Samples(bool tfl) => [
            new() { Kind = "Circle",Anchor = anchor,Radius = 170,Rotation = 31,Tfl = tfl },
            new() { Kind = "Circle",Anchor = anchor,Radius = 250,Start = 40,End = 215,Dashed = true,Count = 17,Tfl = tfl },
            new() { Kind = "Rectangle",Anchor = anchor,Width = 230,Height = 90,Rotation = 27,Dashed = true,Count = 13,Tfl = tfl },
            new() { Kind = "DashedLine",Anchor = anchor,Points = [anchor,new(37.502,55.501),new(37.504,55.5)],Dash = 18,Gap = 7,Tfl = tfl },
            new() { Kind = "Holding",Anchor = anchor,Rotation = 95,Variation = 14,Leg = 600,Radius = 120,RightTurns = false,Arrow = false,Dashed = true,Dash = 25,Gap = 12,Tfl = tfl },
            new() { Kind = "Marking",Anchor = anchor,Rotation = 193,Marking = RunwayMarkingOptions.Defaults(RunwayMarkingKind.Numbers) with { Number = "18R" },Tfl = tfl },
            new() { Kind = "Text",Anchor = anchor,Text = "Б4\nB4",Height = 7,Rotation = 14,Tfl = tfl }
        ];
        Run("object parameters persist every generator and survive file reopen in GEO and TFL",() =>
        {
            foreach (bool tfl in new[] { false,true }) foreach (var p in Samples(tfl))
            {
                string value = p.Drawing(); Check(value.Split("// @parameters-v1 ").Length == 2,"exactly one recipe for the whole object");
                string path = Path.Combine(temp,"parameter-roundtrip" + p.Extension); File.WriteAllText(path,Geometry.WrapObject(value));
                var loaded = ObjectParameters.Read(File.ReadAllText(path),p.Extension,out bool changed);
                Check(loaded != null && !changed && loaded.Kind == p.Kind && loaded.Color == p.Color,"recipe recovered without geometry changes: " + p.Kind);
                Check(loaded!.Drawing() == value,"all dimensions flags text vertices and markings survive roundtrip: " + p.Kind);
                Check(!Diagnostics.Check(path,value).Any(),"comment metadata is valid native sector syntax: " + p.Kind);
            }
            var pair = Figures.LaunchPoint(anchor,"Б4",15,"DEFA",14);
            var circle = ObjectParameters.Read(pair.CircleTfl,".tfl",out _); var label = ObjectParameters.Read(pair.TextGeo,".geo",out bool changedLabel);
            Check(circle?.Kind == "Circle" && label?.Kind == "LaunchLabel" && !changedLabel && label.Text == "Б4","both launch components retain their editable parameters");
            Check(label!.Drawing().Contains("Launch point label"),"launch label regenerates correctly");
        });
        Run("object parameters follow move rotation and scale and detect arbitrary vertex changes",() =>
        {
            foreach (var p in Samples(false))
            {
                string body = p.Drawing(); var vertices = Geometry.Parse(body,"figure.geo").SelectMany(shape => shape.Vertices).DistinctBy(vertex => vertex.Offset).ToArray();
                GeoPoint Move(GeoPoint point) { var result = Coordinates.Rotate(point,anchor,33,1.4); return new(result.Lon + .003,result.Lat - .002); }
                string moved = Geometry.ReplaceVertices(body,vertices.Select(vertex => (vertex,Move(vertex.Point))));
                var current = ObjectParameters.Read(moved,".geo",out bool changed);
                Check(current != null && !changed,"affine map edits retain the recipe: " + p.Kind);
                Near(Coordinates.BearingDistance(current!.Anchor,Move(p.Anchor)).Distance,0,.2);
                Near(current.Rotation,p.Rotation + 33,.12); Near(current.Radius,p.Radius * 1.4,.2);
                Check(current.Drawing().Length > 0,"transformed parameters can regenerate: " + p.Kind);
                string altered = Geometry.ReplaceVertices(body,[(vertices[vertices.Length / 2],new GeoPoint(vertices[vertices.Length / 2].Point.Lon + .0004,vertices[vertices.Length / 2].Point.Lat))]);
                ObjectParameters.Read(altered,".geo",out changed); Check(changed,"non-affine vertex edit is not silently mistaken for a parametric object: " + p.Kind);
            }
        });
        Run("object parameters infer old circles rectangles dashed circles dashed rectangles and straight dashed lines",() =>
        {
            foreach (bool tfl in new[] { false,true }) foreach (bool rectangle in new[] { false,true }) foreach (bool dashed in new[] { false,true })
            {
                var outline = rectangle ? Figures.Rectangle(anchor,200,100,37) : Figures.Circle(anchor,150);
                string ext = tfl ? ".tfl" : ".geo";
                string value = dashed ? Figures.DashedOutline(outline,19,tfl,"APRON") : Geometry.Serialize(outline,tfl,"APRON",true);
                value = FigureCenters.Annotate(value,ext,rectangle ? "rectangle" : "circle",rectangle ? new(outline.Average(point => point.Lon),outline.Average(point => point.Lat)) : anchor);
                var p = ObjectParameters.Read(value,ext,out _);
                Check(p != null && p.Kind == (rectangle ? "Rectangle" : "Circle") && p.Dashed == dashed,"legacy figure recognized");
                if (dashed) Check(p!.Count == 19,"legacy dash count retained");
                Check(!Diagnostics.Check("legacy" + ext,p!.Drawing()).Any(),"legacy figure can be upgraded");
            }
            string line = Figures.DashedLine([anchor,new(37.51,55.51)],20,10,false,"APRON"); line = string.Join('\n',line.Split('\n').Where(row => !row.StartsWith("// @parameters-v1 ")));
            Check(ObjectParameters.Read(line,".geo",out _)?.Kind == "DashedLine","old straight dashed line recognized");
            Check(ObjectParameters.Read("// @parameters-v1 {broken}\n", ".geo",out _) == null,"bad recipe cannot crash the editor");
        });
        Run("object parameters manual drawing and parameter entry use the same editable model",() =>
        {
            foreach (MapTool tool in new[] { MapTool.Circle,MapTool.Rectangle })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"parameters-manual.json")) { ManualFigures = true,ManualFigureTfl = false });
                using var host = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l) { Editing = true,Size = new(700,500) }; host.Controls.Add(map); host.Show(); map.SetTool(tool);
                FigureDocument(map,".geo");
                string? output = null; map.Drawn += (value,_) => output = value;
                FigureMouse(map,"OnMouseDownMap",new(450,340)); FigureMouse(map,"OnMouseMoveMap",new(300,220)); FigureMouse(map,"OnMouseUpMap",new(300,220));
                Check(output != null,"manual geometry committed"); var p = ObjectParameters.Read(output!,".geo",out bool changed);
                Check(p != null && !changed && p.Kind == (tool == MapTool.Circle ? "Circle" : "Rectangle"),"manual object has the common recipe");
                Check(p!.Drawing() == output,"manual geometry is exactly reproducible through parameters");
            }
        });
        Run("object parameters selected edit affects one object keeps identity and is one undo redo",() =>
        {
            string path = Path.Combine(temp,"parameters-history.tfl"),settings = Path.Combine(temp,"parameters-history.json");
            var p = Samples(true)[0]; string first = Geometry.WrapObject(p.Drawing()),second = Geometry.WrapObject(Samples(true)[2].Drawing());
            string original = "// unrelated prefix\n" + first + second + "// unrelated suffix\n"; File.WriteAllText(path,original); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.Editing = true; main.Map.SetTool(MapTool.Select);
            var id = Geometry.Objects(original)[0].Id; Check(main.Map.SelectObject(main.Current,original.IndexOf(first) + 1),"first object selected");
            main.Map.RecolorSelected("#123ABC"); var current = main.Map.SelectedParameters(out _); Check(current?.Color == "#123ABC","toolbar colour overrides the old recipe colour");
            string before = main.Current.Text; Check(main.Map.ApplySelectedParameters(current! with { Radius = 340 }),"parameters committed"); string after = main.Current.Text;
            Check(Geometry.Objects(after).Count == 2 && Geometry.Objects(after)[0].Id == id && after.EndsWith(second + "// unrelated suffix\n"),"same identity and untouched neighbour");
            Check(main.Map.HasSelectedObject && main.Map.SelectedParameters(out _)?.Radius == 340,"selection remains on updated object");
            var undo = typeof(MainWindow).GetMethod("Undo",BindingFlags.NonPublic | BindingFlags.Instance)!; undo.Invoke(main,[false]); Check(main.Current.Text == before,"single undo restores the whole previous object"); undo.Invoke(main,[true]); Check(main.Current.Text == after,"single redo restores all parameters");
            main.Map.Editing = false; Check(!main.Map.ApplySelectedParameters(p) && main.Current.Text == after,"editing lock is respected");
        });
        Run("object parameters dialog cancel validation Enter preview and localized interface",() =>
        {
            foreach (bool russian in new[] { false,true })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"parameters-dialog.json")) { Language = russian ? "ru" : "en" });
                using var host = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l); host.Controls.Add(map); host.Show();
                IEnumerable<Control> Children(Control control) => control.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));
                ObjectParameters? applied = null; Exception? failure = null; int stage = 0;
                using var timer = new System.Windows.Forms.Timer { Interval = 60 };
                timer.Tick += (_,_) =>
                {
                    var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (dialog == null) return;
                    try
                    {
                        var radius = Children(dialog).OfType<TextBox>().Single(box => box.Name == "parameter-Radius");
                        if (stage++ == 0)
                        {
                            Check(dialog.Text == (russian ? "Редактировать параметры…" : "Edit parameters…"),"dialog title localized"); radius.Text = "-1"; ((Button)dialog.AcceptButton!).PerformClick();
                            Check(applied == null && dialog.Visible && Children(dialog).OfType<Label>().Single(label => label.Name == "parameter-Error").Text.Length > 0,"invalid dimensions keep the dialog open without committing"); return;
                        }
                        timer.Stop(); radius.Text = "225"; radius.Focus();
                        using var bitmap = new Bitmap(dialog.Width,dialog.Height); dialog.DrawToBitmap(bitmap,dialog.ClientRectangle); bitmap.Save(Path.Combine(temp,"object-parameters-" + (russian ? "ru" : "en") + ".png"));
                        string previousFeedback = Children(dialog).OfType<Label>().Single(label => label.Name == "parameter-Error").Text;
                        Check(DialogEnter(radius),"Enter handled by the primary action");
                        Check(applied?.Radius == 225,"Enter applies current fields: " + (applied?.Radius.ToString() ?? "not applied") + "; previous feedback=" + previousFeedback);
                        Check(dialog.IsDisposed,"accepted modeless dialog releases its controls");
                    }
                    catch (Exception error) { failure = error; timer.Stop(); dialog.Close(); }
                };
                timer.Start(); Dialogs.ObjectParametersEditor(host,l,map,Samples(true)[0],false,p => applied = p); if (failure != null) throw failure;
                Check(applied != null,"accepted once"); applied = null;
                using var cancel = new System.Windows.Forms.Timer { Interval = 40 }; cancel.Tick += (_,_) => { var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (dialog != null) { cancel.Stop(); ((Button)dialog.CancelButton!).PerformClick(); } };
                cancel.Start(); Dialogs.ObjectParametersEditor(host,l,map,Samples(true)[0],false,p => applied = p); Check(applied == null,"Cancel never invokes commit");
            }
        });
        Run("object parameters specialized dialogs preserve every tool setting and accept colour edits",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"parameters-all-tools.json")));
            using var host = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l); host.Controls.Add(map); host.Show();
            IEnumerable<Control> Children(Control control) => control.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));
            foreach (var initial in Samples(false).Append(new ObjectParameters { Kind = "Point",Anchor = anchor,Text = "PT1",PointFormat = ".gts",Airport = "UWKB" }))
            {
                ObjectParameters? applied = null; Exception? failure = null;
                using var timer = new System.Windows.Forms.Timer { Interval = 35 };
                timer.Tick += (_,_) =>
                {
                    var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (dialog == null) return; timer.Stop();
                    try
                    {
                        var inputs = Children(dialog).ToArray(); inputs.OfType<ComboBox>().Single(box => box.Name == "parameter-Color").Text = "#123ABC";
                        var units = inputs.OfType<ComboBox>().Single(box => box.Name == "parameter-Units"); units.SelectedItem = "ft"; units.SelectedItem = "NM"; units.SelectedItem = "m";
                        ((Button)dialog.AcceptButton!).PerformClick(); Check(applied != null,"specialized form applies: " + initial.Kind);
                    }
                    catch (Exception error) { failure = error; dialog.Close(); }
                };
                timer.Start(); Dialogs.ObjectParametersEditor(host,l,map,initial,false,value => applied = value); if (failure != null) throw failure;
                Check(applied!.Kind == initial.Kind && applied.Color == "#123ABC" && applied.Dashed == initial.Dashed && applied.Count == initial.Count,"specialized common flags preserved");
                Near(applied.Radius,initial.Radius,.000001); Near(applied.Width,initial.Width,.000001); Near(applied.Height,initial.Height,.000001); Near(applied.Dash,initial.Dash,.000001); Near(applied.Gap,initial.Gap,.000001);
                Check(applied.RightTurns == initial.RightTurns && applied.Arrow == initial.Arrow && applied.Marking == initial.Marking,"holding and marking options preserved");
                Check(applied.Text.Replace("\r\n","\n") == initial.Text && applied.Points.SequenceEqual(initial.Points),"text and editable path vertices preserved");
            }
        });
        Run("object parameters right click opens the editor while right drag keeps panning",() =>
        {
            string path = Path.Combine(temp,"parameters-context.geo"),settings = Path.Combine(temp,"parameters-context.json"),original = Geometry.WrapObject(Samples(false)[3].Drawing());
            File.WriteAllText(path,original); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.Editing = true; main.Map.SetTool(MapTool.Select); main.Map.SelectObject(main.Current,1);
            ContextMenuStrip? FindMenu()
            {
                ContextMenuStrip? result = null;
                EnumThreadWindows(GetCurrentThreadId(),(handle,_) => { if (Control.FromHandle(handle) is ContextMenuStrip { Visible: true } menu) result = menu; return true; },0);
                return result;
            }
            var point = new Point(50,50); FigureMouse(main.Map,"OnMouseDownMap",point,MouseButtons.Right); FigureMouse(main.Map,"OnMouseUpMap",point,MouseButtons.Right);
            var menu = FindMenu(); Check(menu != null,"stationary right click opens the object menu");
            var command = menu!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Edit parameters…"); menu.Close(ToolStripDropDownCloseReason.ItemClicked);
            bool opened = false; using var timer = new System.Windows.Forms.Timer { Interval = 35 };
            timer.Tick += (_,_) => { var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (dialog == null) return; timer.Stop(); opened = dialog.Text == "Edit parameters…"; ((Button)dialog.CancelButton!).PerformClick(); };
            timer.Start(); command.PerformClick(); Application.DoEvents(); Check(opened && main.Current.Text == original && main.Map.HasSelectedObject,"actual menu command opens editable properties and Cancel keeps selection");
            FigureMouse(main.Map,"OnMouseDownMap",point,MouseButtons.Right); FigureMouse(main.Map,"OnMouseMoveMap",new(100,100),MouseButtons.Right); FigureMouse(main.Map,"OnMouseUpMap",new(100,100),MouseButtons.Right);
            Check(FindMenu() == null && main.Current.Text == original,"right drag does not open a menu or edit geometry");
        });
    }
}
