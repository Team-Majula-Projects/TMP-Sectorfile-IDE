using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static GeoPoint SmoothOffset(GeoPoint start,double bearing,double distance)
    {
        double lat = start.Lat * Math.PI / 180,lon = start.Lon * Math.PI / 180,a = bearing * Math.PI / 180,d = distance / Coordinates.EarthRadius;
        double y = Math.Asin(Math.Sin(lat) * Math.Cos(d) + Math.Cos(lat) * Math.Sin(d) * Math.Cos(a));
        double x = lon + Math.Atan2(Math.Sin(a) * Math.Sin(d) * Math.Cos(lat),Math.Cos(d) - Math.Sin(lat) * Math.Sin(y));
        return new(((x * 180 / Math.PI + 540) % 360) - 180,y * 180 / Math.PI);
    }
    static void RunSmoothProcedureTests(string temp)
    {
        Run("smooth procedure Aurora exact break compatibility prevents the IPROK ASPUM UU407 triangle",() =>
        {
            // Independent export reader: Aurora's information token must equal
            // <br>. Do not reuse the editor's path-break parser in this check.
            (List<List<GeoPoint>> Paths,List<string> Labels) AuroraPaths(string text)
            {
                var paths = new List<List<GeoPoint>>(); var labels = new List<string>(); List<GeoPoint>? current = null;
                foreach (string row in text.Split('\n'))
                {
                    var fields = row.Trim().Split(';');
                    if (fields.Length < 3 || !System.Text.RegularExpressions.Regex.IsMatch(fields[0],@"^[NS]\d{3}\.")) continue;
                    var point = new GeoPoint(Coordinates.Parse(fields[1]).Value,Coordinates.Parse(fields[0]).Value);
                    if (current == null || fields[2].Equals("<br>",StringComparison.OrdinalIgnoreCase)) { current = []; paths.Add(current); }
                    current.Add(point);
                    if (fields[2].Length > 0 && !fields[2].Equals("<br>",StringComparison.OrdinalIgnoreCase)) labels.Add(fields[2]);
                }
                return (paths,labels);
            }
            foreach (string format in new[] { ".sid",".str" })
            {
                var options = new SmoothProcedureOptions { Input = "IPROK\nASPUM\nUU407",SpeedKnots = 280,BankDegrees = 45,Waypoints = [new("IPROK",new(56.50278,55.09111),true),new("ASPUM",new(57.11889,54.77417),true),new("UU407",new(55.93833,54.93522),true)] };
                var p = new ObjectParameters { Kind = "SmoothProcedure",Anchor = options.Waypoints[0].Point,ProcedureFormat = format,Airport = "UWUU",Runways = "14R",ProcedureName = "NEW_ROUTE",SmoothRoute = options };
                var track = SmoothProcedure.Build(options).Track;
                string legacy = ObjectParameters.Attach("// Smooth procedure (fly-by)\n" + HoldingProcedure.Header(p with { Anchor = SmoothProcedure.LabelPosition(options,SmoothProcedure.Build(options)) },0) + string.Concat(track.Select(point => point.Pair + ";;\n")) + string.Concat(options.Waypoints.Select(point => point.Point.Pair + ";" + point.Name + "<br>;\n")),p);
                var broken = AuroraPaths(legacy); Check(broken.Paths.Count == 1 && broken.Labels.All(label => label.EndsWith("<br>",StringComparison.Ordinal)),"old export reproduces the connected triangle and literal markup");
                string fixedText = p.Drawing(); var actual = AuroraPaths(fixedText);
                File.WriteAllText(Path.Combine(temp,"smooth-aurora-native-fixed" + format),fixedText);
                Check(actual.Paths.Count == 4 && actual.Paths[0].Select(point => point.Pair).SequenceEqual(track.Select(point => point.Pair)),"native reader sees the original curve and three isolated label paths");
                Check(actual.Paths.Skip(1).All(path => path.Count == 2 && path[0] == path[1]),"labels add only zero-length segments without closing a triangle");
                Check(actual.Labels.SequenceEqual(new[] { "IPROK","ASPUM","UU407" }),"Aurora receives clean labels without literal br text");
                Check(!Diagnostics.Check("route" + format,fixedText).Any(problem => !problem.Warning) && Diagnostics.Check("route" + format,legacy).Any(problem => problem.Message.Contains("Path break")),"diagnostics flag the unsupported combined token");
                var mirrored = Geometry.Parse(legacy,"route" + format); Check(mirrored.Count == 1 && mirrored[0].WaypointLabels.Any(label => label.Text == "ASPUM<br>"),"editor mirrors native interpretation instead of masking malformed export");
                var loaded = ObjectParameters.Read(legacy,format,out bool changed); Check(loaded != null && !changed && loaded.Drawing() == fixedText,"old generated recipe reexports correctly without a false edited-vertices warning");
                var vertex = mirrored[0].Vertices[mirrored[0].Vertices.Count / 2]; string altered = Geometry.ReplaceVertices(legacy,[(vertex,new GeoPoint(vertex.Point.Lon + .0001,vertex.Point.Lat))]);
                ObjectParameters.Read(altered,format,out changed); Check(changed,"actual manual vertex changes are still detected");
                foreach (string newline in new[] { "\n","\r\n" })
                {
                    string original = legacy.Replace("\n",newline),repaired = ProcedureTrack.RepairLegacyLabels(original,out int repairs);
                    Check(repairs == 3 && repaired == fixedText.Replace("\n",newline),"repair changes only the three exported label records and preserves newline style");
                }
            }
        });
        Run("smooth procedure title defaults to longest trimmed leg and exports independently of geometry",() =>
        {
            foreach (string format in new[] { ".sid",".str" }) foreach (var corner in new[] { new GeoPoint(37.5,55.5),new GeoPoint(179.99,75) })
            {
                var options = new SmoothProcedureOptions { RadiusFromSpeed = false,Radius = 500,Waypoints = [new("A",SmoothOffset(corner,180,12000)),new("B",corner),new("C",SmoothOffset(corner,90,6000))] };
                var result = SmoothProcedure.Build(options); Check(SmoothProcedure.LongestLabelLeg(options,result) == 0,"automatic name uses the longest remaining straight rather than a fly-by corner");
                var initial = new ObjectParameters { Kind = "SmoothProcedure",ProcedureFormat = format,ProcedureName = "TITLE1A",Airport = "TEST",Runways = "01",Anchor = options.Waypoints[0].Point,SmoothRoute = options };
                var before = Geometry.Parse(initial.Drawing(),"title" + format);
                var middle = SmoothProcedure.LabelPosition(options,result); var leg = SmoothProcedure.LabelLeg(options,result,0);
                Near(Coordinates.BearingDistance(leg.Start,middle).Distance,Coordinates.BearingDistance(middle,leg.End).Distance,.001);
                Check(Coordinates.BearingDistance(middle,initial.Anchor).Distance > 1000,"new name no longer overlaps the first waypoint");
                foreach (int selected in new[] { 0,1 }) foreach (double percent in new[] { 0d,25.5,50,100 })
                {
                    var edited = initial with { SmoothRoute = options with { LabelLeg = selected,LabelPercent = percent } };
                    string text = edited.Drawing(); var shapes = Geometry.Parse(text,"title" + format); var route = shapes[0].Route!;
                    var chosen = SmoothProcedure.LabelLeg(options,result,selected); var position = route.LabelPosition!.Value;
                    double length = Coordinates.BearingDistance(chosen.Start,chosen.End).Distance;
                    Near(Coordinates.BearingDistance(chosen.Start,position).Distance,length * percent / 100,.05);
                    Near(Coordinates.BearingDistance(chosen.Start,position).Distance + Coordinates.BearingDistance(position,chosen.End).Distance,length,.05);
                    Check(shapes.SelectMany(shape => shape.Vertices).Select(v => v.Point).SequenceEqual(before.SelectMany(shape => shape.Vertices).Select(v => v.Point)),"moving the title preserves every curve and waypoint vertex");
                    Check(route.Name == "TITLE1A" && shapes.All(shape => shape.Route?.Key == route.Key),"native header keeps the route title and one visibility entry");
                    var reopened = ObjectParameters.Read(text,format,out bool changed); Check(!changed && reopened!.SmoothRoute!.LabelLeg == selected && reopened.SmoothRoute.LabelPercent == percent && reopened.Drawing() == text,"selected leg and fractional title position survive saving and reopening");
                }
                string oldBody = initial.Drawing(); var header = Geometry.Rows(oldBody).Single(row => row.Text.StartsWith("TEST;"));
                oldBody = oldBody.Remove(header.Offset,header.Text.Length).Insert(header.Offset,HoldingProcedure.Header(initial,0).TrimEnd('\n'));
                var old = ObjectParameters.Read(oldBody,format,out bool oldChanged); Check(old != null && !oldChanged,"older first-waypoint title coordinates do not falsely flag manual geometry edits");
            }
        });
        Run("smooth procedure title rejects invalid sections and positions",() =>
        {
            var options = new SmoothProcedureOptions { Waypoints = [new("A",new(37.5,55.5)),new("B",new(37.6,55.6))] }; var result = SmoothProcedure.Build(options);
            foreach (var invalid in new[] { options with { LabelLeg = -1 },options with { LabelLeg = 1 },options with { LabelPercent = -1 },options with { LabelPercent = 101 },options with { LabelPercent = double.NaN },options with { LabelPercent = double.PositiveInfinity } })
            { bool rejected = false; try { SmoothProcedure.LabelPosition(invalid,result); } catch (FormatException) { rejected = true; } Check(rejected,"invalid title placement cannot export a bad native header"); }
        });
        Run("smooth procedure turn radius follows TAS and bank and rejects invalid physical inputs",() =>
        {
            double radius = SmoothProcedure.TurnRadius(120,30); Near(radius,675,3);
            Near(SmoothProcedure.TurnRadius(240,30),radius * 4,.000001); Near(SmoothProcedure.SpeedForRadius(radius,30),120,.000001);
            Check(SmoothProcedure.TurnRadius(120,45) < radius,"larger bank produces a smaller radius");
            foreach (var invalid in new[] { (0d,25d),(120d,0d),(120d,90d),(double.NaN,25d),(120d,double.PositiveInfinity) })
            { bool rejected = false; try { SmoothProcedure.TurnRadius(invalid.Item1,invalid.Item2); } catch (FormatException) { rejected = true; } Check(rejected,"invalid speed or bank cannot produce a route"); }
        });
        Run("smooth procedure spherical arcs are tangent to both legs across latitudes and the date line",() =>
        {
            foreach (var corner in new[] { new GeoPoint(37.5,0),new GeoPoint(37.5,55.5),new GeoPoint(37.5,80),new GeoPoint(179.99,30) }) foreach (bool right in new[] { false,true })
            {
                var a = SmoothOffset(corner,180,12000); var c = SmoothOffset(corner,right ? 90 : 270,12000);
                var options = new SmoothProcedureOptions { RadiusFromSpeed = false,Radius = 1000,FitRadius = false,Tolerance = 1,Waypoints = [new("A",a),new("B",corner),new("C",c)] };
                var result = SmoothProcedure.Build(options); var turn = result.Turns.Single();
                Check(turn.Angle < 0 == right && !turn.Adjusted,"left and right turns retain the requested radius"); Near(Math.Abs(turn.Angle),90,.00001);
                int first = result.Track.IndexOf(turn.Entry),last = result.Track.IndexOf(turn.Exit); Check(first > 0 && last > first && last < result.Track.Count - 1,"arc joins two straight legs");
                foreach (var point in result.Track.Skip(first).Take(last - first + 1)) Near(Coordinates.BearingDistance(turn.Center,point).Distance,1000,.002);
                double Angle(double x,double y) => Math.Abs(((x - y + 540) % 360) - 180);
                double inbound = (Coordinates.BearingDistance(turn.Entry,a).Bearing + 180) % 360;
                double outbound = Coordinates.BearingDistance(turn.Exit,c).Bearing;
                Near(Angle(inbound,Coordinates.BearingDistance(turn.Entry,turn.Center).Bearing),90,.00001);
                Near(Angle(outbound,Coordinates.BearingDistance(turn.Exit,turn.Center).Bearing),90,.00001);
                Check(result.Track[0] == a && result.Track[^1] == c && result.Track.All(point => Coordinates.BearingDistance(point,corner).Distance > 100),"fly-by preserves endpoints and bypasses the original corner");
                Check(result.Track.Zip(result.Track.Skip(1),(x,y) => Coordinates.BearingDistance(x,y).Distance).All(distance => distance > .001 && distance < 2001),"track has no duplicate vertices or long jumps");
            }
            var b = new GeoPoint(37.5,55.5);
            var shallow = SmoothProcedure.Build(new() { RadiusFromSpeed = false,Radius = 1000,Waypoints = [new("A",SmoothOffset(b,180,12000)),new("B",b),new("C",SmoothOffset(b,.01,12000))] });
            Check(shallow.Turns.Count == 1,"small but nonzero course changes are rounded too");
        });
        Run("smooth procedure short legs fit adjacent turns without overlap and strict mode rejects them",() =>
        {
            var a = new GeoPoint(37.5,55.5); var b = SmoothOffset(a,0,200); var c = SmoothOffset(b,90,200); var d = SmoothOffset(c,0,200);
            var options = new SmoothProcedureOptions { Waypoints = [new("A",a),new("B",b),new("C",c),new("D",d)],RadiusFromSpeed = false,Radius = 2000,FitRadius = true };
            var result = SmoothProcedure.Build(options); Check(result.Turns.Count == 2 && result.Turns.All(turn => turn.Adjusted && turn.Radius < 91),"both turns expose their reduced radii");
            Check(result.Turns.Sum(turn => turn.Setback) < 181 && Coordinates.BearingDistance(result.Turns[0].Exit,result.Turns[1].Entry).Distance > 19,"neighbouring curves retain a positive straight segment");
            bool rejected = false; try { SmoothProcedure.Build(options with { FitRadius = false }); } catch (FormatException) { rejected = true; } Check(rejected,"strict mode never silently shrinks the radius");
            foreach (var path in new[] { new List<ProcedureWaypoint> { new("A",a),new("A",a),new("B",b) },new List<ProcedureWaypoint> { new("A",a),new("B",b),new("A",a) } })
            { rejected = false; try { SmoothProcedure.Build(options with { Waypoints = path }); } catch (FormatException) { rejected = true; } Check(rejected,"duplicates and near reversals are rejected"); }
            var straight = SmoothProcedure.Build(options with { Waypoints = [new("A",a),new("B",b),new("C",SmoothOffset(b,0,200))] }); Check(straight.Turns.Count == 0 && straight.Track.Contains(b),"collinear waypoints retain a straight track");
        });
        Run("smooth procedure input accepts mixed sector names native track rows and explicit named coordinates",() =>
        {
            var refs = new Dictionary<string,GeoPoint>(StringComparer.OrdinalIgnoreCase) { ["FIX ONE"] = new(37.5,55.5),["1234"] = new(37.6,55.6),["55"] = new(1,2) };
            var points = SmoothProcedure.Parse("// path\nFIX ONE\n1234;1234;\n55,7;37,7;\nLABEL;N055.48.00.000;E037.48.00.000;\n55.9;37.9;LAST;",refs);
            Check(points.Count == 5 && points[0].Reference && points[1].Reference && points[0].Point == refs["FIX ONE"] && points[1].Point == refs["1234"],"reference names use the sector coordinates");
            Check(points[3].Name == "LABEL" && points[4].Name == "LAST" && points[2].Point == new GeoPoint(37.7,55.7),"both labelled coordinate syntaxes and decimal commas work");
            Check(SmoothProcedure.Parse("55;55\n56;56",refs)[0] is { Name: "",Point: { Lat: 55,Lon: 55 } },"ordinary numeric coordinates do not become gate names");
            foreach (string invalid in new[] { "UNKNOWN\nFIX ONE","55;37;junk;extra\n56;38","55;37;<br>\n56;38",RouteFixture })
            { bool rejected = false; try { SmoothProcedure.Parse(invalid,refs); } catch (FormatException) { rejected = true; } Check(rejected,"invalid rows and multiple paths cannot be silently joined"); }
        });
        Run("smooth procedure SID STAR export retains true waypoint labels one route and editable source recipe",() =>
        {
            foreach (string format in new[] { ".sid",".str" })
            {
                var refs = new Dictionary<string,GeoPoint> { ["A"] = new(37.5,55.5),["B"] = new(37.5,55.6),["C"] = new(37.7,55.6) };
                var p = new ObjectParameters { Kind = "SmoothProcedure",ProcedureFormat = format,ProcedureName = "ROUND1A",Airport = "TEST",Runways = "01",Anchor = refs["A"],SmoothRoute = new() { Input = "A\nB\nC",Waypoints = SmoothProcedure.Parse("A\nB\nC",refs) } };
                string text = p.Drawing(); var shapes = Geometry.Parse(text,"route" + format);
                Check(shapes.Count == 4 && shapes[0].Vertices.Count > 10 && shapes.Skip(1).All(shape => shape.Vertices.Count == 2 && shape.Vertices[0].Point == shape.Vertices[1].Point),"isolated waypoint labels add no spokes to the rounded route");
                Check(shapes.Select(shape => shape.Route!.Key).Distinct().Count() == 1,"curve and markers share one selectable route");
                foreach (var waypoint in p.SmoothRoute.Waypoints) Check(shapes.Skip(1).Any(shape => shape.Vertices[0].Point == waypoint.Point && shape.WaypointLabels.Single().Text == waypoint.Name),"labels remain at the real fixes");
                Check(!Diagnostics.Check("route" + format,text).Any(problem => !problem.Warning),"native procedure grammar is valid");
                var loaded = ObjectParameters.Read(text,format,out bool changed); Check(loaded?.SmoothRoute?.Input == p.SmoothRoute.Input && !changed && loaded.Drawing() == text,"waypoint input and turn settings round-trip");
                var vertex = shapes[0].Vertices[shapes[0].Vertices.Count / 2]; string altered = Geometry.ReplaceVertices(text,[(vertex,new GeoPoint(vertex.Point.Lon + .0001,vertex.Point.Lat))]);
                ObjectParameters.Read(altered,format,out changed); Check(changed,"arbitrary vertex changes are identified before rebuilding");
            }
        });
        Run("smooth procedure native builder previews validates saves edits and undoes without changing neighbours",() =>
        {
            string path = Path.Combine(temp,"smooth-TEST.str"),pointsFile = Path.Combine(temp,"smooth-points.fix"),settings = Path.Combine(temp,"smooth-settings.json");
            File.WriteAllText(path,RouteFixture); File.WriteAllText(pointsFile,"A;55.5;37.5;0;0;\nB;55.6;37.5;0;0;\nC;55.6;37.7;0;0;\n"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Project.Open(pointsFile); main.Map.EditMode = MapEditMode.Air;
            AirDialog(() => typeof(MainWindow).GetMethod("ActivateMapTool",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main,[MapTool.SmoothProcedure]),dialog =>
            {
                AirInput<TextBox>(dialog,"smooth-name").Text = "SMOOTH1A"; AirInput<RichTextBox>(dialog,"smooth-points").Text = "A\nB\nC";
                Check(AirInput<RichTextBox>(dialog,"smooth-points").GetPositionFromCharIndex(2).Y > AirInput<RichTextBox>(dialog,"smooth-points").GetPositionFromCharIndex(0).Y,"LF input is rendered as separate visible lines");
                AirInput<ComboBox>(dialog,"smooth-radius-mode").SelectedIndex = 1; AirInput<TextBox>(dialog,"smooth-radius").Text = "100"; AirInput<CheckBox>(dialog,"smooth-fit").Checked = false;
                ((Button)dialog.AcceptButton!).PerformClick(); Check(main.Current.Text == RouteFixture && AirInput<Label>(dialog,"smooth-error").Text.Contains("does not fit") && AirInput<Label>(dialog,"smooth-error").Visible,"invalid geometry cannot commit and its error remains visible without scrolling");
                AirInput<CheckBox>(dialog,"smooth-fit").Checked = true;
                dialog.Content.Controls.OfType<Button>().Single(button => button.Text == "Preview").PerformClick();
                Check(AirInput<ListView>(dialog,"smooth-turns").Items.Count == 1 && AirInput<Label>(dialog,"smooth-summary").Text.Contains("Adjusted radii: 1"),"preview exposes automatically reduced radii");
                var preview = AirInputs(dialog).OfType<MapCanvas>().Single();
                Color PreviewColor() { var row = preview.Scene().First(entry => entry.Shape.Route != null); return preview.RouteColor(row.Doc,row.Shape.Route!.Key); }
                var color = PreviewColor();
                var labelLeg = AirInput<ComboBox>(dialog,"smooth-label-leg"); Check(labelLeg.Items.Count == 3 && labelLeg.SelectedIndex == 0,"all source legs are selectable and automatic title placement is the default");
                labelLeg.SelectedIndex = 2; AirInput<TrackBar>(dialog,"smooth-label-slider").Value = 75;
                var labelPercent = AirInput<NumericUpDown>(dialog,"smooth-label-percent"); Check(labelPercent.Value == 75,"slider updates title percentage");
                labelPercent.Value = 75.5m; Check(labelPercent.Value == 75.5m && AirInput<TrackBar>(dialog,"smooth-label-slider").Value == 75,"manual fractional position is preserved while slider follows");
                AirInput<ComboBox>(dialog,"smooth-radius-mode").SelectedIndex = 0; AirInput<TextBox>(dialog,"smooth-speed").Text = "180"; AirInput<TextBox>(dialog,"smooth-bank").Text = "25";
                dialog.Content.Controls.OfType<Button>().Single(button => button.Text == "Preview").PerformClick(); AirCapture(dialog,Path.Combine(temp,"smooth-procedure-dialog.png"));
                Check(PreviewColor() == color,"parameter preview keeps the route colour stable");
                var title = preview.Scene().First().Shape.Route!; var titlePoint = preview.Screen(title.LabelPosition!.Value);
                using (var bitmap = new Bitmap(preview.Width,preview.Height))
                {
                    preview.DrawToBitmap(bitmap,preview.ClientRectangle);
                    Check(Enumerable.Range(Math.Max(0,(int)titlePoint.X + 5),Math.Max(0,Math.Min(120,bitmap.Width - (int)titlePoint.X - 5))).Any(x => Enumerable.Range(Math.Max(0,(int)titlePoint.Y - 16),16).Where(y => y < bitmap.Height).Any(y => bitmap.GetPixel(x,y).ToArgb() == color.ToArgb())),"new procedure title is immediately drawn at its chosen native header position");
                }
                ((Button)dialog.AcceptButton!).PerformClick(); Check(Geometry.Objects(main.Current.Text).Count == 1,"builder appends one object to the active STAR file");
            });
            string original = main.Current.Text; Check(original.StartsWith(RouteFixture,StringComparison.Ordinal),"neighbouring procedures remain unchanged");
            var p = main.Map.SelectedParameters(out bool changed)!; Check(p.Kind == "SmoothProcedure" && !changed && p.SmoothRoute!.Waypoints.Count == 3,"new curve is selected with persisted input");
            AirDialog(main.Map.EditSelectedParameters,dialog =>
            {
                Check(AirInput<RichTextBox>(dialog,"smooth-points").Text.Replace("\r\n","\n") == "A\nB\nC" && !AirInput<ComboBox>(dialog,"smooth-format").Enabled,"existing route reopens its input and native format");
                Check(AirInput<ComboBox>(dialog,"smooth-label-leg").SelectedIndex == 2 && AirInput<NumericUpDown>(dialog,"smooth-label-percent").Value == 75.5m,"editing reopens the selected title section and exact position");
                AirInput<TextBox>(dialog,"smooth-speed").Text = "120"; ((Button)dialog.AcceptButton!).PerformClick(); Check(main.Current.Text != original,"parameter edit regenerates the selected route");
            });
            typeof(MainWindow).GetMethod("Undo",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main,[false]); Check(main.Current.Text == original,"one undo restores the entire prior curve");
            main.Map.SelectLastObject(main.Current); AirDialog(main.Map.EditSelectedParameters,dialog => ((Button)dialog.CancelButton!).PerformClick()); Check(main.Current.Text == original,"Cancel preserves the route");
            var route = main.Map.Routes(main.Current).Single(route => route.Name == "SMOOTH1A"); main.Map.SetRouteVisibility(main.Current,[route.Key],false); Check(!main.Map.Scene().Any(entry => entry.Shape.Route?.Key == route.Key),"one checkbox hides curve and original-point markers");
            main.Current.Save(); string saved = Document.Read(path).Text; var range = Geometry.Objects(saved).Single(); var reopened = ObjectParameters.Read(saved[range.Start..range.End],".str",out changed);
            Check(saved == original && reopened?.SmoothRoute?.Waypoints.Count == 3 && !changed,"saved native file retains both the generated route and its editable source");
        });
        Run("smooth procedure localized editor uses saved coordinates offline and refreshes known sector fixes",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"smooth-ru.json")) { Language = "ru" });
            var refs = new Dictionary<string,GeoPoint> { ["A"] = new(37.5,55.5),["B"] = new(37.5,55.6),["C"] = new(37.7,55.6) };
            var initial = new ObjectParameters { Kind = "SmoothProcedure",ProcedureFormat = ".str",ProcedureName = "ROUND1A",Airport = "TEST",Runways = "01",Anchor = refs["A"],SmoothRoute = new() { Input = "A\nB\nC",Waypoints = SmoothProcedure.Parse("A\nB\nC",refs) } };
            initial = initial with { SmoothRoute = initial.SmoothRoute! with { Waypoints = initial.SmoothRoute.Waypoints.Select((point,index) => point with { FlyOver = index == 1 }).ToList() } };
            var project = new SectorProject(); using var host = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(project,l) { EditMode = MapEditMode.Air }; host.Controls.Add(map); host.Show();
            ObjectParameters? edited = null;
            AirDialog(() => Dialogs.ObjectParametersEditor(host,l,map,initial,false,p => edited = p),dialog =>
            {
                Check(dialog.Text == "Схема с автоматическими поворотами","new tool title is localized");
                AirInput<TextBox>(dialog,"smooth-speed").Text = "0"; ((Button)dialog.AcceptButton!).PerformClick();
                Check(edited == null && AirInput<Label>(dialog,"smooth-error").Text == l.T("Enter a positive TAS and a bank angle from 1 to 60 degrees."),"invalid TAS has a fully localized visible error");
                AirInput<ComboBox>(dialog,"smooth-radius-mode").SelectedIndex = 1; AirInput<TextBox>(dialog,"smooth-speed").Text = ""; AirInput<TextBox>(dialog,"smooth-radius").Text = "0.5";
                ((Button)dialog.AcceptButton!).PerformClick(); Check(edited != null,"unused speed does not block manual radius mode and saved reference positions work offline");
            });
            Check(edited!.SmoothRoute!.Waypoints.Select(p => p.Point).SequenceEqual(initial.SmoothRoute.Waypoints.Select(p => p.Point)),"offline editing retains cached input coordinates");
            Check(edited.SmoothRoute.Waypoints[1].FlyOver,"saved fly-over setting survives offline reference resolution");
            string points = Path.Combine(temp,"smooth-new-reference.fix"); File.WriteAllText(points,"B;55.65;37.5;0;0;\n"); project.Open(points); edited = null;
            AirDialog(() => Dialogs.ObjectParametersEditor(host,l,map,initial,false,p => edited = p),dialog => { ((Button)dialog.AcceptButton!).PerformClick(); Check(edited != null,"known sector fix refreshes on edit"); });
            Check(edited!.SmoothRoute!.Waypoints[1].Point == new GeoPoint(37.5,55.65),"live sector data takes precedence over saved reference positions");
            Check(edited.SmoothRoute.Waypoints[1].FlyOver,"refreshing a named point's coordinates preserves its chosen turn type");
        });
    }
}
