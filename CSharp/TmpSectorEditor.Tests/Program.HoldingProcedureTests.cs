using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunHoldingProcedureTests(string temp)
    {
        Run("holding procedure labels use the geometric centre without moving the holding fix or track",() =>
        {
            foreach (string format in new[] { ".sid",".str" }) foreach (double leg in new[] { 0d,7408d }) foreach (bool right in new[] { false,true }) foreach (double track in new[] { 0d,94,230 }) foreach (var fix in new[] { new GeoPoint(37.5,55.5),new GeoPoint(179.99,60),new GeoPoint(-70,-40) })
            {
                var p = new ObjectParameters { Kind = "Holding",ProcedureFormat = format,ProcedureName = "CENTRE HOLD",Airport = "TEST",Runways = "01",Anchor = fix,Radius = 1852,Leg = leg,Rotation = track,Variation = 12,RightTurns = right,ArrowCount = 2 };
                double bearing = (track + p.Variation + Math.Atan2(right ? -p.Radius : p.Radius,leg / 2) * 180 / Math.PI + 360) % 360;
                var expected = SmoothOffset(fix,bearing,Math.Sqrt(p.Radius * p.Radius + leg * leg / 4));
                string text = p.Drawing(); var shapes = Geometry.Parse(text,"holding" + format); var label = shapes[0].Route!.LabelPosition!.Value;
                Near(Coordinates.BearingDistance(expected,label).Distance,0,.05);
                Check(label != fix && shapes[0].Vertices[0].Point.Pair == fix.Pair,"title is inside the shape while its first fix stays on the contour");
                var geometry = shapes.SelectMany(shape => shape.Vertices).Select(vertex => vertex.Point).ToArray();
                var header = Geometry.Rows(text).Single(row => row.Text.StartsWith("TEST;"));
                string old = text.Remove(header.Offset,header.Text.Length).Insert(header.Offset,HoldingProcedure.Header(p,format == ".str" ? 2 : 0).TrimEnd('\n'));
                var loaded = ObjectParameters.Read(old,format,out bool changed); Check(loaded != null && !changed && loaded.Anchor == fix,"older fix-positioned titles reopen without changing the saved anchor or falsely flagging geometry edits");
                Check(Geometry.Parse(loaded!.Drawing(),"holding" + format).SelectMany(shape => shape.Vertices).Select(vertex => vertex.Point).SequenceEqual(geometry),"resaving an older holding moves only its title");
                string renamed = old.Replace("TEST;01;CENTRE HOLD;","TEST;14R:32L;NR 1;",StringComparison.Ordinal);
                var edited = ObjectParameters.Read(renamed,format,out changed);
                Check(!changed && edited is { ProcedureName: "NR 1",Runways: "14R:32L" } && edited.Drawing().Contains("TEST;14R:32L;NR 1;"),"manual native header names and runways survive parameter editing and title relocation");
                foreach (bool dashed in new[] { false,true })
                {
                    var variant = p with { Dashed = dashed,ArrowCount = 0 }; var route = Geometry.Parse(variant.Drawing(),"holding" + format)[0].Route!;
                    Check(route.LabelPosition == label,"dash spacing and direction arrows never displace the name");
                }
            }
            foreach (bool second in new[] { false,true })
            {
                var p = new ObjectParameters { Kind = "Holding",ProcedureFormat = ".str",ProcedureName = second ? "T3" : "T2",ReferencePoint = second ? "T3" : "T2",Airport = "UWUU",Runways = "14R",Anchor = second ? new(56.04,54.55) : new(55.96666666666667,54.6),Rotation = second ? 94 : 88,Variation = 12,Leg = 0,Radius = 1852,RightTurns = true };
                File.WriteAllText(Path.Combine(temp,"holding-centred-" + p.ProcedureName + ".str"),p.Drawing());
            }
        });
        var anchor = new GeoPoint(37.5,55.5);
        ObjectParameters Sample(string format) => new() { Kind = "Holding",Anchor = anchor,ReferencePoint = "ANCHOR",ProcedureFormat = format,ProcedureName = "ANCHOR HOLD",Airport = "TEST",Runways = "01:19R",Radius = 100,Leg = 700,Dash = 25,Gap = 12 };
        Run("holding presets switch orbit and area dimensions respect units and retain custom edits",() =>
        {
            foreach (string language in new[] { "en","ru" }) foreach (string format in new[] { ".sid",".str" })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"holding-presets-" + language + format + ".json")) { Language = language });
                var project = new SectorProject(); string path = Path.Combine(temp,"holding-presets.fix"); File.WriteAllText(path,"ANCHOR;55.5;37.5;0;0;\n"); project.Open(path);
                using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(project,l) { EditMode = MapEditMode.Air }; owner.Controls.Add(map); owner.Show();
                var initial = Sample(format) with { Radius = 3704,Leg = 5556 }; ObjectParameters? edited = null;
                AirDialog(() => Dialogs.ObjectParametersEditor(owner,l,map,initial,false,p => edited = p),dialog =>
                {
                    var shape = AirInput<ComboBox>(dialog,"parameter-HoldingShape"); var units = AirInput<ComboBox>(dialog,"parameter-Units"); var radius = AirInput<TextBox>(dialog,"parameter-Radius"); var leg = AirInput<TextBox>(dialog,"parameter-Leg");
                    Check(shape.Items.Count == 2 && shape.Text == l.T("Holding area (racetrack)") && units.Text == "NM","both localized shapes are available");
                    Near(Coordinates.Numeric(radius.Text),2); Near(Coordinates.Numeric(leg.Text),3);
                    units.SelectedItem = "ft"; shape.SelectedIndex = 0;
                    Near(Coordinates.Numeric(radius.Text) * .3048,1852,.000001); Check(leg.Text == "0" && !leg.Enabled,"orbit preset converts its radius to the active units and removes the straight leg");
                    units.SelectedItem = "m"; radius.Text = "2100";
                    Check(shape.SelectedIndex == 0 && radius.Text == "2100","a custom orbit radius does not reset itself");
                    AirInput<Button>(dialog,"parameter-HoldingDefaults").PerformClick(); Near(Coordinates.Numeric(radius.Text),1852); Check(leg.Text == "0","reset restores the selected orbit preset");
                    shape.SelectedIndex = 1; Near(Coordinates.Numeric(radius.Text),1852); Near(Coordinates.Numeric(leg.Text),7408); Check(leg.Enabled,"area preset restores the standard straight leg");
                    radius.Text = "1234"; leg.Text = "0"; Check(shape.SelectedIndex == 0 && radius.Text == "1234","manual zero-leg input infers orbit without overwriting radius");
                    leg.Text = "2500"; Check(shape.SelectedIndex == 1 && leg.Enabled && radius.Text == "1234","manual positive leg input infers area without applying defaults");
                    shape.SelectedIndex = 0; radius.Text = "2100";
                    if (language == "ru" && format == ".str")
                    {
                        dialog.Content.Controls.OfType<Button>().Single(button => button.Text == l.T("Preview")).PerformClick();
                        AirCapture(dialog,Path.Combine(temp,"holding-presets-ru.png"));
                    }
                    ((Button)dialog.AcceptButton!).PerformClick(); Check(edited != null,"preset-based holding applies");
                });
                Check(edited!.Leg == 0 && edited.Radius == 2100 && edited.Extension == format && edited.ReferencePoint == "ANCHOR","custom orbit dimensions persist in the selected native format");
                var loaded = ObjectParameters.Read(edited.Drawing(),format,out bool changed); Check(loaded?.Leg == 0 && loaded.Radius == 2100 && !changed,"saved orbit retains its editable dimensions");
            }
        });
        Run("holding presets reopen custom legacy and native dimensions without resetting them",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"holding-custom-presets.json")));
            using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l) { Editing = true }; owner.Controls.Add(map); owner.Show();
            foreach (bool orbit in new[] { false,true }) foreach (string format in new[] { ".geo",".tfl",".sid",".str" })
            {
                var initial = Sample(format) with { ReferencePoint = "",ProcedureFormat = format is ".sid" or ".str" ? format : "",Tfl = format == ".tfl",Radius = 2345,Leg = orbit ? 0 : 6543 };
                ObjectParameters? applied = null;
                AirDialog(() => Dialogs.ObjectParametersEditor(owner,l,map,initial,false,p => applied = p),dialog =>
                {
                    Check(AirInput<ComboBox>(dialog,"parameter-HoldingShape").SelectedIndex == (orbit ? 0 : 1),"existing geometry determines the type");
                    ((Button)dialog.AcceptButton!).PerformClick(); Check(applied != null,"existing holding can be accepted without selecting a preset");
                });
                Near(applied!.Radius,initial.Radius,.000001); Near(applied.Leg,initial.Leg,.000001); Check(applied.Extension == initial.Extension,"opening presets preserves the native file format");
            }
        });
        Run("holding presets are available in the legacy drawing dialog and export an orbit",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"holding-legacy-presets.json")));
            using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l); owner.Controls.Add(map); owner.Show();
            string? value = null;
            AirDialog(() => Dialogs.Holding(owner,l,map,anchor,(text,_) => value = text),dialog =>
            {
                AirInput<ComboBox>(dialog,"parameter-HoldingShape").SelectedIndex = 0;
                AirInput<TextBox>(dialog,"parameter-Radius").Text = "0.25";
                AirInput<Button>(dialog,"parameter-HoldingDefaults").PerformClick();
                Check(AirInput<TextBox>(dialog,"parameter-Radius").Text == "1" && AirInput<TextBox>(dialog,"parameter-Leg").Text == "0","legacy dialog shares the same presets in NM");
                ((Button)dialog.AcceptButton!).PerformClick(); Check(value != null,"orbit is drawn after choosing the preset");
            });
            var loaded = ObjectParameters.Read(value!,".geo",out bool changed); Check(loaded?.Leg == 0 && loaded.Radius == 1852 && !changed,"legacy orbit has the same saved dimensions");
        });
        Run("holding procedure exports SID and STAR tracks preserving contour dashes arrows and parameters",() =>
        {
            foreach (string format in new[] { ".sid",".str" }) foreach (double leg in new[] { 0d,700d }) foreach (bool right in new[] { false,true }) foreach (bool arrow in new[] { false,true }) foreach (bool dashed in new[] { false,true })
            {
                var p = Sample(format) with { Leg = leg,RightTurns = right,Arrow = arrow,Dashed = dashed };
                string text = p.Drawing(); var shapes = Geometry.Parse(text,"holding" + format);
                var route = shapes.Select(shape => shape.Route!).DistinctBy(route => route.Key).Single();
                Check(route.Airport == "TEST" && route.Runways == "01:19R" && route.Name == "ANCHOR HOLD" && route.Category == (format == ".sid" ? "SID" : "STAR") && route.Type == (format == ".str" ? 2 : 0),"native header declares the correct procedure and STAR holding type");
                Check(shapes.All(shape => !shape.Polygon) && (dashed ? shapes.Count > 1 : shapes.Count == (arrow ? 3 : 1)),"solid contour dashes and arrow wings have separate paths");
                var legacy = Geometry.Parse(Figures.HoldingDrawing(anchor,p.Rotation,p.Variation,p.Leg,p.Radius,p.RightTurns,p.Arrow,p.Dashed,p.Dash,p.Gap,false,p.Color),"legacy.geo");
                IEnumerable<(GeoPoint,GeoPoint)> Segments(IEnumerable<Shape> source) => source.SelectMany(shape => shape.Vertices.Zip(shape.Vertices.Skip(1),(a,b) => (a.Point,b.Point)));
                Check(Segments(shapes).SequenceEqual(Segments(legacy)),"native track segments match the drawing exactly without connectors across gaps or arrow wings");
                Check(!Diagnostics.Check("holding" + format,text).Any(problem => !problem.Warning),"export passes native procedure validation");
                var loaded = ObjectParameters.Read(text,format,out bool changed); Check(loaded != null && loaded.IsProcedureHolding && !changed && loaded.Drawing() == text,"native holding parameters survive reopening without source references");
                Check(shapes.SelectMany(shape => shape.Vertices).All(vertex => text.Substring(vertex.Offset,vertex.Length) == vertex.Literal),"procedure editing retains exact source spans");
            }
            foreach (var invalid in new[] { Sample(".str") with { Airport = "BAD" },Sample(".str") with { Runways = "" },Sample(".str") with { Runways = "99" },Sample(".str") with { ProcedureName = "bad;name" } })
            { bool rejected = false; try { invalid.Drawing(); } catch (FormatException) { rejected = true; } Check(rejected,"invalid required header fields cannot export malformed data"); }
        });
        Run("holding procedure creator appends to current SID STAR edits one object and supports route toggles",() =>
        {
            foreach (string format in new[] { ".sid",".str" })
            {
                string folder = Path.Combine(temp,"holding-procedure-" + format[1..]); Directory.CreateDirectory(folder);
                string path = Path.Combine(folder,"TEST" + format),settings = Path.Combine(folder,"settings.json"),points = Path.Combine(folder,"points.fix");
                File.WriteAllText(path,RouteFixture); File.WriteAllText(points,"ANCHOR;55.5;37.5;0;0;\n"); new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Project.Open(points); main.Map.EditMode = MapEditMode.Air;
                AirDialog(() => typeof(MainWindow).GetMethod("ActivateMapTool",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main,[MapTool.Holding]),dialog =>
                {
                    Check(AirInput<ComboBox>(dialog,"parameter-Format").Text == (format == ".sid" ? "SID" : "STAR"),"current native file selects its own format");
                    Check(AirInput<TextBox>(dialog,"parameter-ProcedureAirport").Text == "TEST" && AirInput<TextBox>(dialog,"parameter-Runways").Text == "01","current procedure supplies editable ICAO and runways");
                    AirInput<TextBox>(dialog,"parameter-ProcedureName").Text = "NEW HOLD"; ((Button)dialog.AcceptButton!).PerformClick();
                    Check(main.Current.Text.StartsWith(RouteFixture,StringComparison.Ordinal) && main.Current.Path == path && Geometry.Objects(main.Current.Text).Count == 1,"creation appends one object to the existing procedure file without Save As");
                });
                string before = main.Current.Text; var id = Geometry.Objects(before).Single().Id;
                var p = main.Map.SelectedParameters(out bool changed)!; Check(p.IsProcedureHolding && p.Extension == format && !changed,"new procedure is selected with editable parameters");
                Check(main.Map.ApplySelectedParameters(p with { Leg = 0,Radius = 3704 }),"native holding parameters can be replaced in place");
                Check(main.Current.Text.StartsWith(RouteFixture,StringComparison.Ordinal) && Geometry.Objects(main.Current.Text).Single().Id == id,"editing preserves neighbouring procedures and object identity");
                Check(main.Map.SelectedParameters(out _) is { Leg: 0,Radius: 3704 },"circle remains editable after applying");
                typeof(MainWindow).GetMethod("Undo",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main,[false]); Check(main.Current.Text == before,"one undo restores the entire prior holding");
                var routes = main.Map.Routes(main.Current); var holding = routes.Single(route => route.Name == "NEW HOLD");
                main.Map.SetRouteVisibility(main.Current,[holding.Key],false); Check(!main.Map.Scene().Any(entry => entry.Shape.Route?.Key == holding.Key) && main.Map.Scene().Any(entry => entry.Shape.Route?.Name == "ALPHA1A"),"one checkbox can hide the contour and both arrow wings without affecting neighbours");
                main.Map.SetRouteVisibility(main.Current,[holding.Key],true); Check(main.Map.Scene().Count(entry => entry.Shape.Route?.Key == holding.Key) == 3,"showing the holding restores every path");
                main.Current.Save(); string saved = Document.Read(path).Text; var range = Geometry.Objects(saved).Single(); var reopened = ObjectParameters.Read(saved[range.Start..range.End],format,out changed); Check(reopened?.ProcedureName == "NEW HOLD" && !changed,"saved native procedure retains its parameters");
            }
        });
        Run("holding procedure exports existing GEO holdings without changing the source object",() =>
        {
            var original = Sample(".str") with { ProcedureFormat = "",ProcedureName = "",Runways = "" };
            string path = Path.Combine(temp,"holding-old.geo"),points = Path.Combine(temp,"holding-old.fix");
            string text = Geometry.WrapObject(original.Drawing()); File.WriteAllText(path,text); File.WriteAllText(points,"ANCHOR;55.5;37.5;0;0;\n");
            var project = new SectorProject(); var doc = project.Open(path); project.Open(points);
            using var host = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(project,new Localization(new Preferences(Path.Combine(temp,"holding-export.json")))) { EditMode = MapEditMode.Air,Current = doc }; host.Controls.Add(map); host.Show(); map.SetTool(MapTool.Select); map.SelectObject(doc,1);
            string? drawn = null,extension = null; map.Drawn += (value,ext) => { drawn = value; extension = ext; };
            AirDialog(map.ExportSelectedHoldingProcedure,dialog =>
            {
                AirInput<ComboBox>(dialog,"parameter-Format").SelectedItem = "SID"; AirInput<TextBox>(dialog,"parameter-ProcedureAirport").Text = "TEST"; AirInput<TextBox>(dialog,"parameter-Runways").Text = "19";
                ((Button)dialog.AcceptButton!).PerformClick(); Check(drawn != null,"conversion emits a native procedure");
            });
            Check(extension == ".sid" && Geometry.Parse(drawn!,"holding.sid").All(shape => shape.Route?.Category == "SID"),"conversion uses the selected procedure format");
            Check(doc.Text == text && File.ReadAllText(path) == text && !doc.Dirty,"export never rewrites the original GEO file or object");
        });
    }
}
