using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static IEnumerable<Control> AirInputs(Control control) => control.Controls.Cast<Control>().SelectMany(child => AirInputs(child).Prepend(child));
    static T AirInput<T>(Control parent,string name) where T : Control => AirInputs(parent).OfType<T>().Single(control => control.Name == name);
    static void AirCapture(Control control,string path)
    { using var image = new Bitmap(control.Width,control.Height); control.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size)); image.Save(path); }
    static void AirDialog(Action launch,Action<DialogWindow> interact)
    {
        bool opened = false; Exception? error = null;
        using var timer = new System.Windows.Forms.Timer { Interval = 35 };
        timer.Tick += (_,_) =>
        {
            var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (dialog == null) return;
            timer.Stop(); opened = true;
            try { interact(dialog); } catch (Exception ex) { error = ex; }
            finally { if (!dialog.IsDisposed) dialog.Close(); }
        };
        timer.Start(); launch(); if (error != null) throw error; Check(opened,"expected a native parameter dialog");
    }
    static void RunAirEditingTests(string temp)
    {
        Run("air editing modes switch toolsets cancel drafts and preserve source and ground preferences",() =>
        {
            string settings = Path.Combine(temp,"air-modes.json"),path = Path.Combine(temp,"air-modes.geo");
            new Preferences(settings) { Autosave = false,ManualFigures = true }.Save(); File.WriteAllText(path,"55;37;55.001;37.001;APRON;\n");
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
            var choice = AirInput<ComboBox>(main,"map-edit-mode"); var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var buttons = (Dictionary<MapTool,IconButton>)typeof(MainWindow).GetField("toolButtons",flags)!.GetValue(main)!;
            string original = main.Current.Text; Check(choice.Items.Count == 3 && !main.Map.Editing && choice.SelectedIndex == 0,"view is the initial mode");
            choice.SelectedIndex = 1; Check(main.Map.EditMode == MapEditMode.Ground && buttons[MapTool.RunwayMarking].Visible && !buttons[MapTool.AiracImport].Visible,"ground exposes ground tools");
            main.Map.SetTool(MapTool.Line); FigureClick(main.Map,new(80,80)); choice.SelectedIndex = 2;
            Check(main.Map.EditMode == MapEditMode.Air && main.Map.Tool == MapTool.Pan && !main.Map.Capture,"mode switch clears draft and capture");
            Check(buttons[MapTool.Holding].Visible && buttons[MapTool.AiracImport].Visible && buttons[MapTool.Edit].Visible && !buttons[MapTool.RunwayMarking].Visible && !buttons[MapTool.LaunchPoint].Visible,"air exposes AIRAC holding points and parametric figures");
            Check(main.Preferences.ManualFigures,"air does not overwrite ground manual mode");
            Check(main.Map.DrawingColor == "DEFA","air starts with a visible foreground colour instead of apron fill");
            AirCapture(main,Path.Combine(temp,"air-editing-mode.png"));
            main.Map.SetTool(MapTool.Circle); main.L.Switch("ru"); Check(choice.Text == "Редактирование воздуха" && main.Map.Tool == MapTool.Circle,"language switch preserves mode and selected tool");
            choice.SelectedIndex = 0; FigureClick(main.Map,new(90,90)); main.Map.FinishDrawing();
            Check(main.Current.Text == original && !main.Current.Dirty,"view and changing modes never write geometry");
            choice.SelectedIndex = 1; Check(main.Preferences.ManualFigures && buttons[MapTool.LaunchPoint].Visible && main.Map.DrawingColor == "APRON","returning to ground restores its toolset and drawing colour");
        });
        Run("air editing figures always open parameters and never collect manual vertices",() =>
        {
            string settings = Path.Combine(temp,"air-figures.json"),path = Path.Combine(temp,"air-figures.geo");
            new Preferences(settings) { Autosave = false,ManualFigures = true }.Save(); File.WriteAllText(path,"");
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.EditMode = MapEditMode.Air;
            var buttons = (Dictionary<MapTool,IconButton>)typeof(MainWindow).GetField("toolButtons",BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
            foreach (var tool in Enum.GetValues<MapTool>().Where(MapCanvas.ParameterFigureTool))
                AirDialog(() => buttons[tool].PerformClick(),dialog => Check(AirInput<ComboBox>(dialog,"parameter-Format").Items.Count == 2,"air creation explicitly offers GEO and TFL"));
            Check(main.Current.Text.Length == 0,"cancelling seven parameter tools does not write or save anything");
            main.Map.SetTool(MapTool.Circle);
            FigureMouse(main.Map,"OnMouseDownMap",new(70,70)); FigureMouse(main.Map,"OnMouseMoveMap",new(140,140)); FigureMouse(main.Map,"OnMouseUpMap",new(140,140)); main.Map.FinishDrawing();
            Check(main.Current.Text.Length == 0,"dragging in air cannot create manual geometry even with the ground preference enabled");
            AirDialog(() => FigureClick(main.Map,new(90,90)),dialog =>
            {
                AirInput<TextBox>(dialog,"parameter-Radius").Text = "2500"; ((Button)dialog.AcceptButton!).PerformClick();
                Check(Geometry.Objects(main.Current.Text).Count == 1,"accepting air parameters creates one object in active GEO file");
            });
            var recipe = ObjectParameters.Read(main.Current.Text,".geo",out _); Check(recipe?.Radius == 2500,"air parameter values round-trip");
            typeof(MainWindow).GetMethod("Undo",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main,[false]); Check(main.Current.Text == "","one undo removes the figure");
        });
        Run("air editing text places a parameterized label at the map click",() =>
        {
            string settings = Path.Combine(temp,"air-text.json");
            new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false };
            main.Show(); main.Map.EditMode = MapEditMode.Air;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var buttons = (Dictionary<MapTool,IconButton>)typeof(MainWindow).GetField("toolButtons",flags)!.GetValue(main)!;
            foreach (string format in new[] { "GEO","TFL" })
            {
                string extension = "." + format.ToLowerInvariant();
                string path = Path.Combine(temp,"air-text" + extension);
                File.WriteAllText(path,""); main.OpenFile(path);
                main.Map.FocusPoint(new(37.5,55.5));
                Check(buttons[MapTool.Text].Visible,"text is visible in air editing");
                buttons[MapTool.Text].PerformClick();
                Check(main.Map.Tool == MapTool.Text && !Application.OpenForms.OfType<DialogWindow>().Any(),"toolbar waits for a position");
                var location = new Point(90,90);
                AirDialog(() => FigureClick(main.Map,location),dialog => Check(dialog.Text == "Draw text","map click opens text parameters"));
                Check(main.Current.Text.Length == 0,"cancelling leaves the file empty");
                GeoPoint anchor = default;
                AirDialog(() =>
                {
                    Application.DoEvents();
                    anchor = main.Map.Snap(location);
                    FigureClick(main.Map,location);
                },dialog =>
                {
                    Check(AirInput<ComboBox>(dialog,"parameter-Format").Text == format,"format follows the active file");
                    AirInput<TextBox>(dialog,"parameter-Text").Text = "HOLD";
                    AirInput<TextBox>(dialog,"parameter-Height").Text = "75";
                    AirInput<TextBox>(dialog,"parameter-Rotation").Text = "10";
                    ((Button)dialog.AcceptButton!).PerformClick();
                });
                var text = ObjectParameters.Read(main.Current.Text,extension,out bool changed);
                Check(text is { Kind: "Text", Text: "HOLD", Height: 75, Rotation: 10 } && !changed,"text parameters survive serialization");
                Check(Coordinates.BearingDistance(anchor,text!.Anchor).Distance < .01,$"{format} stores the snapped map position {anchor.Pair} (got {text.Anchor.Pair})");
                Check(main.Map.HasSelectedObject && Geometry.Parse(main.Current.Text,path).Count > 0,"text is selectable map geometry");
                typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[false]);
                Check(main.Current.Text.Length == 0,"one undo removes the label");
            }
        });
        Run("air editing holding uses unopened sector references supports circles and reopens every parameter",() =>
        {
            string root = Path.Combine(temp,"air-holding"); Directory.CreateDirectory(root); Directory.CreateDirectory(Path.Combine(root,"points"));
            string sector = Path.Combine(root,"test.isc"); File.WriteAllText(sector,"[INFO]\npoints\n"); File.WriteAllText(Path.Combine(root,"points","unopened.fix"),"ANCHOR;55.5;37.5;0;0;\nSECOND;55.6;37.6;0;0;\n");
            var project = new SectorProject(); project.OpenSector(sector);
            var l = new Localization(new Preferences(Path.Combine(temp,"air-holding.json")));
            using var host = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(project,l) { EditMode = MapEditMode.Air }; host.Controls.Add(map); host.Show();
            string? drawn = null; AirDialog(() => Dialogs.AirHolding(host,l,map,new(37.5,55.5),(value,_) => drawn = value),dialog =>
            {
                var reference = AirInput<ComboBox>(dialog,"parameter-ReferencePoint"); Check(reference.Items.Contains("ANCHOR") && reference.Items.Contains("SECOND"),"point catalog includes files never opened in tabs or map");
                Check(AirInput<ComboBox>(dialog,"parameter-Format").Items.Cast<string>().SequenceEqual(new[] { "SID","STAR" }),"holding exports use native procedure formats");
                AirInput<TextBox>(dialog,"parameter-ProcedureAirport").Text = "TEST"; AirInput<TextBox>(dialog,"parameter-Runways").Text = "01:19";
                Check(AirInput<TextBox>(dialog,"parameter-Anchor").ReadOnly,"air holding anchor is resolved from the sector point");
                AirInput<TextBox>(dialog,"parameter-Leg").Text = "0"; AirInput<TextBox>(dialog,"parameter-Radius").Text = "0.05";
                reference.Text = "UNKNOWN"; ((Button)dialog.AcceptButton!).PerformClick();
                Check(drawn == null && AirInput<Label>(dialog,"parameter-Error").Text.Contains("Reference point not found"),"unknown reference is rejected without exporting geometry");
                reference.Text = "SECOND"; dialog.Content.Controls.OfType<Button>().Single(button => button.Text == "Preview").PerformClick();
                AirCapture(dialog,Path.Combine(temp,"air-holding-parameters.png"));
                ((Button)dialog.AcceptButton!).PerformClick(); Check(drawn != null,"zero straight leg accepts a circular holding");
            });
            var p = ObjectParameters.Read(drawn!,".str",out _)!; Near(p.Radius,92.6,.00001); Check(p.Leg == 0 && p.ReferencePoint == "SECOND" && p.Anchor == new GeoPoint(37.6,55.6) && p.Extension == ".str","reference name and exact parameters are saved with the procedure");
            Check(!Diagnostics.Check("hold.str",drawn!).Any(problem => !problem.Warning),"circle holding is valid native procedure geometry");
            ObjectParameters? edited = null; AirDialog(() => Dialogs.ObjectParametersEditor(host,l,map,p,false,value => edited = value),dialog =>
            {
                Check(AirInput<ComboBox>(dialog,"parameter-ReferencePoint").Text == "SECOND","existing holding reopens its anchor name");
                AirInput<TextBox>(dialog,"parameter-Leg").Text = "2"; AirInput<TextBox>(dialog,"parameter-Radius").Text = "1";
                AirInput<ComboBox>(dialog,"parameter-ReferencePoint").Text = "ANCHOR"; ((Button)dialog.AcceptButton!).PerformClick(); Check(edited != null,"holding can be changed back to a racetrack");
            });
            Check(edited!.Anchor == new GeoPoint(37.5,55.5) && edited.ReferencePoint == "ANCHOR" && edited.Leg == 3704 && edited.Radius == 1852,"edited anchor and NM dimensions resolve correctly");
        });
        Run("air editing holding geometry permits zero leg tiny and large radii and keeps turn direction",() =>
        {
            var fix = new GeoPoint(37.5,55.5);
            foreach (double radius in new[] { .1,100d,1852d,40000d }) foreach (bool right in new[] { false,true }) foreach (bool tfl in new[] { false,true })
            {
                var path = Figures.HoldingPattern(fix,40,5,0,radius,right); Check(path[0] == fix && path[^1] == fix && path.All(point => point.IsValid),"circular holding is closed at the fix at every scale");
                Near(Coordinates.BearingDistance(fix,path[36]).Distance,2 * radius,1e-5);
                string text = Figures.HoldingDrawing(fix,40,5,0,radius,right,true,false,1,1,tfl,"#FFFFFF");
                Check(!Diagnostics.Check(tfl ? "hold.tfl" : "hold.geo",text).Any(problem => !problem.Warning),"circular holding and its arrow have valid serialization");
                var p = ObjectParameters.Read(text,tfl ? ".tfl" : ".geo",out bool changed); Check(p?.Leg == 0 && p.Radius == radius && p.RightTurns == right && !changed,"circular recipe round-trips");
            }
            foreach (double invalid in new[] { -1d,double.NaN,double.PositiveInfinity })
            { bool rejected = false; try { Figures.HoldingPattern(fix,0,0,invalid,100,true); } catch (FormatException) { rejected = true; } Check(rejected,"invalid straight leg stays rejected"); }
        });
        Run("air editing native point records retain optional fields whitespace comments and reference coordinates",() =>
        {
            foreach (var sample in new[] { (".fix","  NAME ;55.5;37.5;2;1;HOLD; // note"),(".vfi","NAME;2500-4000;55.5;37.5;1; // note"),(".vor","NAME;113.8;55.5;37.5;0;2;42X;HOLD; // note"),(".ndb","NAME;351;55.5;37.5;0; // note") })
            {
                var point = NativePoint.Read(sample.Item1,sample.Item2)!;
                Check(point.Update(point.Name,point.Position,new Dictionary<int,string>()) == sample.Item2,"no-op retains native fields and spelling exactly");
                string changed = point.Update("NEW",new(37.6,55.6),new Dictionary<int,string>());
                Check(changed.Contains("// note") && NativePoint.Read(sample.Item1,changed)!.Name == "NEW","name and coordinates change without losing inline comment");
                Check(point.Fields.Where((_,i) => i != 0 && i != point.CoordinateField && i != point.CoordinateField + 1).SequenceEqual(NativePoint.Read(sample.Item1,changed)!.Fields.Where((_,i) => i != 0 && i != point.CoordinateField && i != point.CoordinateField + 1)),"all optional fields survive");
            }
            var refs = new Dictionary<string,GeoPoint> { ["BASE"] = new(37.5,55.5) };
            var referenced = NativePoint.Read(".fix","NAME;BASE;BASE;0;0;",refs)!;
            Check(referenced.Update("NEXT",referenced.Position,new Dictionary<int,string>()).Contains(";BASE;BASE;"),"unchanged coordinates keep original references");
            Check(Dialogs.ParseFigurePath("BASE;BASE\n55.6;37.6",refs).SequenceEqual(new[] { new GeoPoint(37.5,55.5),new GeoPoint(37.6,55.6) }),"parameter paths accept native reference point pairs");
        });
        Run("air editing points edit unwrapped VFR and inline ISC records on the map with one undo",() =>
        {
            string settings = Path.Combine(temp,"air-point-edit.json"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.Map.EditMode = MapEditMode.Air;
            string wrapped = Geometry.WrapObject(new ObjectParameters { Kind = "Point",PointFormat = ".gts",Text = "POINT",Airport = "TEST",Anchor = new(37.5,55.5) }.Drawing());
            foreach (var sample in new[] { (".vfi","POINT;2500-4000;55.5;37.5;1; // keep\n"),(".isc","[VFRFIX]\nPOINT;2500-4000;55.5;37.5;1; // keep\n"),(".gts",wrapped) })
            {
                string path = Path.Combine(temp,"air-point-edit" + sample.Item1); File.WriteAllText(path,sample.Item2); main.OpenFile(path);
                if (sample.Item1 == ".isc") { main.Current.SectorOverviewOnly = false; main.Current.Mode = "mixed"; main.Map.RefreshScene(); }
                main.Map.FocusPoint(new(37.5,55.5)); main.Map.SetTool(MapTool.Edit); FigureClick(main.Map,Point.Round(main.Map.Screen(new(37.5,55.5))));
                AirDialog(main.Map.EditSelectedPoint,dialog =>
                {
                    if (sample.Item1 != ".gts") Check(AirInput<TextBox>(dialog,"point-Field-1").Text == "2500-4000" && AirInput<TextBox>(dialog,"point-Field-4").Text == "1","VFR metadata is editable in the point form");
                    AirInput<TextBox>(dialog,"point-Name").Text = "RENAMED"; AirInput<TextBox>(dialog,"point-Position").Text = "55.6;37.6";
                    ((Button)dialog.AcceptButton!).PerformClick();
                    if (sample.Item1 == ".gts")
                    {
                        var recipe = ObjectParameters.Read(main.Current.Text,".gts",out bool changed); Check(recipe?.Text == "RENAMED" && recipe.Anchor == new GeoPoint(37.6,55.6) && !changed,"native edits keep old editor point recipes synchronized");
                    }
                    else Check(main.Current.Text.Contains("RENAMED;2500-4000;N055.36.00.000;E037.36.00.000;1; // keep"),"map point form applies exactly the current row");
                });
                typeof(MainWindow).GetMethod("Undo",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main,[false]); Check(main.Current.Text == sample.Item2,"point edits have one undo including inline ISC");
            }
        });
        Run("air editing point creation validates frequency and exposes native fields for each chosen format",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"air-new-points.json")));
            using var host = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l) { EditMode = MapEditMode.Air }; host.Controls.Add(map); host.Show();
            foreach (string format in new[] { "FIX","VFI","VOR","NDB","GTS","TXI","APT","AP","ELEV" })
            {
                string? value = null,extension = null;
                AirDialog(() => Dialogs.PointEditor(host,l,map,new(37.5,55.5),null,(row,ext) => { value = row; extension = ext; }),dialog =>
                {
                    AirInput<ComboBox>(dialog,"point-Format").SelectedItem = format;
                    AirInput<TextBox>(dialog,"point-Name").Text = format is "APT" or "AP" ? "TEST" : "NEWPOINT";
                    if (format is "VOR" or "NDB")
                    {
                        ((Button)dialog.AcceptButton!).PerformClick(); Check(value == null && AirInput<Label>(dialog,"point-Error").Text.Length > 0,"missing frequency is not silently assigned an example value");
                        AirInput<TextBox>(dialog,"point-Field-1").Text = format == "VOR" ? "113.8" : "351";
                    }
                    if (format == "VFI") AirInput<TextBox>(dialog,"point-Field-1").Text = "2500-4000";
                    if (format is "GTS" or "TXI") AirInput<TextBox>(dialog,"point-Field-1").Text = "TEST";
                    if (format is "APT" or "AP") AirInput<TextBox>(dialog,"point-Field-5").Text = "Test airport";
                    if (format == "ELEV") AirInput<TextBox>(dialog,"point-Field-4").Text = "0ft";
                    ((Button)dialog.AcceptButton!).PerformClick(); Check(value != null,"point creation accepts valid native fields: " + format);
                });
                Check(extension == "." + format.ToLowerInvariant() && NativePoint.Read(extension,value!)!.Name == (format is "APT" or "AP" ? "TEST" : "NEWPOINT"),"the chosen point type is exported");
                Check(Geometry.Rows(value!).Count(row => row.Text.Length > 0) == 1,"creation emits one point without copying format examples");
                Check(!Diagnostics.Check("new" + extension,value!).Any(problem => !problem.Warning),"new point passes native validation");
            }
        });
    }
}
