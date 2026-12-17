using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunSmoothFlyOverTests(string temp)
    {
        Run("smooth procedure fly-over passes the fix and rejoins the outbound leg with two tangent spherical arcs",() =>
        {
            double Difference(double a,double b) => Math.Abs((a - b + 540) % 360 - 180);
            foreach (var fix in new[] { new GeoPoint(37.5,0),new GeoPoint(37.5,55.5),new GeoPoint(37.5,80),new GeoPoint(179.99,30) })
            foreach (double change in new[] { .01,10,45,90,150,174 }) foreach (int side in new[] { -1,1 })
            {
                var a = SmoothOffset(fix,180,12000); var c = SmoothOffset(fix,side * change,12000);
                var options = new SmoothProcedureOptions { RadiusFromSpeed = false,Radius = 500,FitRadius = false,Tolerance = .5,Waypoints = [new("A",a),new("B",fix,FlyOver:true),new("C",c)] };
                SmoothProcedureResult result;
                try { result = SmoothProcedure.Build(options); }
                catch (Exception ex) { throw new Exception($"{fix}, change {change}, side {side}: {ex.Message}",ex); }
                var turn = result.Turns.Single();
                Check(turn.FlyOver && !turn.Adjusted && turn.Entry == fix && turn.Setback == 0,"fly-over starts exactly at the fix without an early turn");
                int first = result.Track.IndexOf(fix),join = result.Track.IndexOf(turn.Join!.Value),last = result.Track.IndexOf(turn.Exit);
                Check(first > 0 && join > first && last > join && last < result.Track.Count - 1,"both arcs are connected inside one continuous track");
                foreach (var point in result.Track.Skip(first).Take(join - first + 1)) Near(Coordinates.BearingDistance(turn.Center,point).Distance,500,.01);
                foreach (var point in result.Track.Skip(join).Take(last - join + 1)) Near(Coordinates.BearingDistance(turn.RecoveryCenter!.Value,point).Distance,500,.01);
                Near(Coordinates.BearingDistance(turn.Center,turn.RecoveryCenter!.Value).Distance,1000,.01);
                Near(Difference(Coordinates.BearingDistance(fix,a).Bearing + 180,Coordinates.BearingDistance(fix,turn.Center).Bearing),90,.001);
                Near(Difference(Coordinates.BearingDistance(turn.Exit,c).Bearing,Coordinates.BearingDistance(turn.Exit,turn.RecoveryCenter.Value).Bearing),90,.001);
                var endDistance = Coordinates.BearingDistance(fix,turn.Exit).Distance;
                Near(endDistance + Coordinates.BearingDistance(turn.Exit,c).Distance,12000,.005);
                Check(endDistance > 0 && endDistance <= 5400.001 && result.Track[0] == a && result.Track[^1] == c,"rejoin is ahead of the fix on the actual outbound great circle");
                Near(Coordinates.BearingDistance(a,fix).Distance, result.Track.Take(first).Zip(result.Track.Skip(1).Take(first),(x,y) => Coordinates.BearingDistance(x,y).Distance).Sum(),.005);
                foreach (int j in new[] { first,join,last })
                {
                    double incoming = Coordinates.BearingDistance(result.Track[j],result.Track[j - 1]).Bearing + 180;
                    double outgoing = Coordinates.BearingDistance(result.Track[j],result.Track[j + 1]).Bearing;
                    Check(Difference(incoming,outgoing) < 6,"entry, counterturn and exit have no angular cusp");
                }
                Check(result.Track.Zip(result.Track.Skip(1),(x,y) => Coordinates.BearingDistance(x,y).Distance).All(distance => distance > .001 && distance < 2001),"no duplicate vertices or long jumps");
                var before = SmoothProcedure.Build(options with { FitRadius = true,Waypoints = [new("A",a),new("B",fix),new("C",c)] });
                Check(!before.Turns.Single().FlyOver && !before.Track.Contains(fix),"default fly-by remains distinct and bypasses the fix");
            }
        });
        Run("smooth procedure fly-over mixed adjacent turns fit short legs and strict mode rejects insufficient space",() =>
        {
            var a = new GeoPoint(37.5,55.5); var b = SmoothOffset(a,0,200); var c = SmoothOffset(b,90,200); var d = SmoothOffset(c,0,200); var e = SmoothOffset(d,90,200);
            foreach (var modes in new[] { new[] { true,true,true },new[] { true,false,true },new[] { false,true,false } })
            {
                var options = new SmoothProcedureOptions { RadiusFromSpeed = false,Radius = 2000,Waypoints = [new("A",a),new("B",b,FlyOver:modes[0]),new("C",c,FlyOver:modes[1]),new("D",d,FlyOver:modes[2]),new("E",e)] };
                var result = SmoothProcedure.Build(options);
                Check(result.Turns.Count == 3 && result.Turns.All(turn => turn.Adjusted),"all oversized turns expose fitted radii");
                for (int i = 0; i < 2; i++)
                {
                    var first = result.Turns[i]; var next = result.Turns[i + 1];
                    Check(Coordinates.BearingDistance(first.Exit,next.Entry).Distance >= 19.999 && result.Track.IndexOf(first.Exit) < result.Track.IndexOf(next.Entry),"mixed turns leave a positive straight section without reversing along the leg");
                }
                bool rejected = false; try { SmoothProcedure.Build(options with { FitRadius = false }); } catch (FormatException) { rejected = true; }
                Check(rejected,"strict mode never silently reduces a fly-over radius");
            }
        });
        Run("smooth procedure fly-over SID STAR metadata mixed modes labels and native paths round-trip",() =>
        {
            var b = new GeoPoint(37.5,55.5); var c = SmoothOffset(b,90,12000);
            foreach (string format in new[] { ".sid",".str" })
            {
                var p = new ObjectParameters { Kind = "SmoothProcedure",ProcedureFormat = format,ProcedureName = "MIXED1A",Airport = "TEST",Runways = "01",Anchor = b,SmoothRoute = new() { RadiusFromSpeed = false,Radius = 500,LabelLeg = 1,LabelPercent = 75.5,Waypoints = [new("A",SmoothOffset(b,180,12000)),new("B",b,true,true),new("C",c),new("D",SmoothOffset(c,0,12000))] } };
                var result = SmoothProcedure.Build(p.SmoothRoute!); string text = p.Drawing();
                File.WriteAllText(Path.Combine(temp,"mixed-fly-over" + format),text);
                var shapes = Geometry.Parse(text,"mixed" + format);
                Check(shapes.Count == 5 && shapes.Select(shape => shape.Route!.Key).Distinct().Count() == 1,"one continuous native track and four isolated markers share one route");
                Check(!Diagnostics.Check("mixed" + format,text).Any(problem => !problem.Warning),"native SID STAR grammar remains valid");
                var reopened = ObjectParameters.Read(text,format,out bool changed)!;
                Check(!changed && reopened.SmoothRoute!.Waypoints.Select(point => point.FlyOver).SequenceEqual(new[] { false,true,false,false }) && reopened.Drawing() == text,"per-point modes survive saving and reopening");
                var header = shapes[0].Route!;
                Near(Coordinates.BearingDistance(header.LabelPosition!.Value,SmoothProcedure.LabelPosition(p.SmoothRoute!,result)).Distance,0,.03);
                var legacy = p with { SmoothRoute = p.SmoothRoute! with { Waypoints = p.SmoothRoute.Waypoints.Select(point => point with { FlyOver = false }).ToList() } };
                string old = legacy.Drawing().Replace(",\"FlyOver\":false","",StringComparison.Ordinal);
                var loaded = ObjectParameters.Read(old,format,out changed);
                Check(loaded != null && loaded.SmoothRoute!.Waypoints.All(point => !point.FlyOver) && !changed,"older recipes without a turn type retain their fly-by geometry");
            }
        });
        Run("smooth procedure fly-over builder selects each point previews saves and reopens its type in both languages",() =>
        {
            foreach (string language in new[] { "en","ru" })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"fly-over-" + language + ".json")) { Language = language });
                var b = new GeoPoint(37.5,55.5); var c = SmoothOffset(b,90,12000);
                var initial = new ObjectParameters { Kind = "SmoothProcedure",ProcedureFormat = language == "en" ? ".sid" : ".str",ProcedureName = "MIXED1A",Airport = "TEST",Runways = "01",Anchor = b,SmoothRoute = new() { RadiusFromSpeed = false,Radius = 500,Waypoints = [new("A",SmoothOffset(b,180,12000)),new("B",b),new("C",c),new("D",SmoothOffset(c,0,12000))] } };
                using var host = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l) { EditMode = MapEditMode.Air }; host.Controls.Add(map); host.Show();
                ObjectParameters? edited = null;
                AirDialog(() => Dialogs.ObjectParametersEditor(host,l,map,initial,false,p => edited = p),dialog =>
                {
                    var point = AirInput<ComboBox>(dialog,"smooth-turn-point"); var mode = AirInput<ComboBox>(dialog,"smooth-turn-type");
                    Check(point.Items.Count == 2 && point.SelectedIndex == 0 && mode.SelectedIndex == 0 && mode.Items[1]!.ToString() == l.T("After the point (fly-over)"),"only intermediate points are selectable and choices are localized");
                    mode.SelectedIndex = 1; point.SelectedIndex = 1; Check(mode.SelectedIndex == 0,"choosing fly-over for B does not change C");
                    point.SelectedIndex = 0; Check(mode.SelectedIndex == 1,"point selection preserves its independent mode");
                    dialog.Content.Controls.OfType<Button>().Single(button => button.Text == l.T("Preview")).PerformClick();
                    var rows = AirInput<ListView>(dialog,"smooth-turns").Items;
                    Check(rows.Count == 2 && rows[0].SubItems[1].Text == "fly-over" && rows[1].SubItems[1].Text == "fly-by","preview table reports each actual turn type without clipped long captions");
                    var input = AirInput<RichTextBox>(dialog,"smooth-points"); string originalInput = input.Text;
                    input.Text = "Z;" + SmoothOffset(initial.SmoothRoute!.Waypoints[0].Point,180,12000).Pair + "\n" + originalInput;
                    dialog.Content.Controls.OfType<Button>().Single(button => button.Text == l.T("Preview")).PerformClick();
                    Check(point.Items.Count == 3 && point.SelectedIndex == 1 && mode.SelectedIndex == 1,"inserting a row preserves the selected point and its type without shifting modes");
                    input.Text = originalInput;
                    dialog.Content.Controls.OfType<Button>().Single(button => button.Text == l.T("Preview")).PerformClick();
                    input.Text = originalInput.Replace("B;" + b.Pair,SmoothOffset(b,0,20).Pair,StringComparison.Ordinal);
                    dialog.Content.Controls.OfType<Button>().Single(button => button.Text == l.T("Preview")).PerformClick();
                    Check(point.SelectedIndex == 0 && mode.SelectedIndex == 1,"editing an unnamed coordinate on the same row keeps its turn type");
                    input.Text = originalInput;
                    dialog.Content.Controls.OfType<Button>().Single(button => button.Text == l.T("Preview")).PerformClick();
                    AirCapture(dialog,Path.Combine(temp,"fly-over-builder-" + language + ".png"));
                    ((Button)dialog.AcceptButton!).PerformClick(); Check(edited != null,"mixed route applies successfully");
                });
                Check(edited!.SmoothRoute!.Waypoints[1].FlyOver && !edited.SmoothRoute.Waypoints[2].FlyOver,"saved recipe contains independent types");
                var reopened = ObjectParameters.Read(edited.Drawing(),edited.Extension,out bool changed)!; Check(!changed,"saved geometry matches its recipe"); edited = null;
                AirDialog(() => Dialogs.ObjectParametersEditor(host,l,map,reopened,false,p => edited = p),dialog =>
                {
                    Check(AirInput<ComboBox>(dialog,"smooth-turn-type").SelectedIndex == 1,"fly-over type reopens correctly");
                    AirInput<ComboBox>(dialog,"smooth-turn-type").SelectedIndex = 0; ((Button)dialog.AcceptButton!).PerformClick(); Check(edited != null,"mode can be switched back");
                });
                Check(edited!.SmoothRoute!.Waypoints.All(point => !point.FlyOver),"returning to fly-by updates the geometry recipe");
            }
        });
    }
}
