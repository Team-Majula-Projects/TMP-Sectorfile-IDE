using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static double DirectCourseDifference(double a,double b) => Math.Abs((a - b + 540) % 360 - 180);
    static void CheckDirectJoins(SmoothProcedureResult result)
    {
        foreach (var turn in result.Turns)
        foreach (var point in new[] { turn.Entry,turn.Exit })
        {
            int j = result.Track.IndexOf(point);
            Check(j > 0 && j < result.Track.Count - 1,"turn entry and exit are part of the continuous track");
            double incoming = Coordinates.BearingDistance(point,result.Track[j - 1]).Bearing + 180;
            double outgoing = Coordinates.BearingDistance(point,result.Track[j + 1]).Bearing;
            Check(DirectCourseDifference(incoming,outgoing) < 6,"the actual arriving and departing tracks join without a cusp");
        }
    }
    static void RunSmoothDirectTests(string temp)
    {
        Run("smooth procedure direct fly-over uses one tangent arc to the next fix without a recovery turn",() =>
        {
            foreach (var fix in new[] { new GeoPoint(37.5,0),new GeoPoint(37.5,55.5),new GeoPoint(37.5,80),new GeoPoint(179.99,30) })
            foreach (double change in new[] { .01,10,45,90,116.6,150,174 }) foreach (int side in new[] { -1,1 })
            {
                var a = SmoothOffset(fix,180,12000); var c = SmoothOffset(fix,side * change,12000);
                var options = new SmoothProcedureOptions { RadiusFromSpeed = false,Radius = 500,FitRadius = false,Tolerance = .5,Waypoints = [new("A",a),new("B",fix,FlyOver:true,RejoinTrack:false),new("C",c)] };
                var result = SmoothProcedure.Build(options); var turn = result.Turns.Single();
                Check(turn.FlyOver && !turn.RejoinTrack && !turn.Adjusted && turn.Entry == fix && turn.Setback == 0,"direct turn starts at the real fix and retains the requested radius");
                Check(turn.RecoveryCenter == null && turn.Join == null,"there is no reverse recovery arc");
                int first = result.Track.IndexOf(fix),last = result.Track.IndexOf(turn.Exit);
                foreach (var point in result.Track.Skip(first).Take(last - first + 1)) Near(Coordinates.BearingDistance(turn.Center,point).Distance,500,.01);
                Near(DirectCourseDifference(Coordinates.BearingDistance(fix,a).Bearing + 180,Coordinates.BearingDistance(fix,turn.Center).Bearing),90,.001);
                Near(DirectCourseDifference(Coordinates.BearingDistance(turn.Exit,c).Bearing,Coordinates.BearingDistance(turn.Exit,turn.Center).Bearing),90,.001);
                CheckDirectJoins(result);
                Near(Coordinates.BearingDistance(turn.Exit,c).Distance,result.Track.Skip(last).Zip(result.Track.Skip(last + 1),(x,y) => Coordinates.BearingDistance(x,y).Distance).Sum(),.005);
                Check(result.Track[0] == a && result.Track[^1] == c && Coordinates.BearingDistance(fix,turn.Exit).Distance <= 5400.001,"endpoints are preserved and the next leg retains space for another turn");
                Check(result.Track.Zip(result.Track.Skip(1),(x,y) => Coordinates.BearingDistance(x,y).Distance).All(distance => distance > .001 && distance < 2001),"track has no duplicate vertices or long jumps");
                if (change >= 10)
                {
                    var rejoin = SmoothProcedure.Build(options with { Waypoints = [new("A",a),new("B",fix,FlyOver:true),new("C",c)] });
                    double Length(SmoothProcedureResult r) => r.Track.Zip(r.Track.Skip(1),(x,y) => Coordinates.BearingDistance(x,y).Distance).Sum();
                    Check(Length(result) < Length(rejoin),"direct routing removes the extra distance of the counterturn");
                }
            }
        });
        Run("smooth procedure direct fly-over updates subsequent fly-by fly-over and direct turns and fits short legs",() =>
        {
            foreach (var origin in new[] { new GeoPoint(37.5,55.5),new GeoPoint(179.999,75) })
            foreach (double length in new[] { 200d,12000d }) foreach (int following in new[] { 0,1,2 })
            {
                var b = SmoothOffset(origin,0,length); var c = SmoothOffset(b,90,length); var d = SmoothOffset(c,0,length); var e = SmoothOffset(d,90,length);
                var options = new SmoothProcedureOptions { RadiusFromSpeed = false,Radius = length == 200 ? 2000 : 500,Tolerance = .5,Waypoints = [new("A",origin),new("B",b,FlyOver:true,RejoinTrack:false),new("C",c,FlyOver:following > 0,RejoinTrack:following != 2),new("D",d,FlyOver:true,RejoinTrack:false),new("E",e)] };
                var result = SmoothProcedure.Build(options);
                Check(result.Turns.Count == 3 && result.Turns[0].RejoinTrack == false,"a mixed multi-turn procedure is built");
                CheckDirectJoins(result);
                for (int i = 0; i < result.Turns.Count - 1; i++)
                {
                    var first = result.Turns[i]; var next = result.Turns[i + 1];
                    Check(result.Track.IndexOf(first.Exit) < result.Track.IndexOf(next.Entry),"adjacent turns do not overlap or reverse along the leg");
                    Near(Coordinates.BearingDistance(first.Exit,next.Entry).Distance + Coordinates.BearingDistance(next.Entry,options.Waypoints[i + 2].Point).Distance,Coordinates.BearingDistance(first.Exit,options.Waypoints[i + 2].Point).Distance,.005);
                }
                Check(Math.Abs(Math.Abs(result.Turns[1].Angle) - 90) > .01,"the next turn uses the new arrival course instead of the original waypoint-to-waypoint heading");
                if (length == 200)
                {
                    Check(result.Turns.All(turn => turn.Adjusted),"oversized direct and neighbouring turns expose reduced radii");
                    bool rejected = false; try { SmoothProcedure.Build(options with { FitRadius = false }); } catch (FormatException) { rejected = true; }
                    Check(rejected,"strict mode rejects an oversized direct turn");
                }
            }
        });
        Run("smooth procedure direct fly-over native SID STAR retains modes labels and compatibility with earlier recipes",() =>
        {
            var b = new GeoPoint(37.5,55.5); var c = SmoothOffset(b,90,12000);
            foreach (string format in new[] { ".sid",".str" })
            {
                var options = new SmoothProcedureOptions { RadiusFromSpeed = false,Radius = 500,LabelLeg = 1,LabelPercent = 65.5,Waypoints = [new("A",SmoothOffset(b,180,12000)),new("B",b,FlyOver:true,RejoinTrack:false),new("C",c),new("D",SmoothOffset(c,0,12000))] };
                var p = new ObjectParameters { Kind = "SmoothProcedure",ProcedureFormat = format,ProcedureName = "DIRECT1A",Airport = "TEST",Runways = "01",Anchor = options.Waypoints[0].Point,SmoothRoute = options };
                string text = p.Drawing(); File.WriteAllText(Path.Combine(temp,"direct-fly-over" + format),text);
                var reopened = ObjectParameters.Read(text,format,out bool changed)!;
                Check(!changed && !reopened.SmoothRoute!.Waypoints[1].RejoinTrack && reopened.Drawing() == text,"direct mode survives saving and regenerates identical native geometry");
                var shapes = Geometry.Parse(text,"route" + format);
                Check(shapes.Count == 5 && shapes.Select(shape => shape.Route!.Key).Distinct().Count() == 1,"there are no extra connections from original waypoint labels");
                Check(!Diagnostics.Check("route" + format,text).Any(problem => !problem.Warning),"native grammar is valid");
                Near(Coordinates.BearingDistance(shapes[0].Route!.LabelPosition!.Value,SmoothProcedure.LabelPosition(options,SmoothProcedure.Build(options))).Distance,0,.03);
                var old = p with { SmoothRoute = options with { Waypoints = options.Waypoints.Select(point => point with { RejoinTrack = true }).ToList() } };
                string legacy = old.Drawing().Replace(",\"RejoinTrack\":true","",StringComparison.Ordinal);
                Check(!legacy.Contains("RejoinTrack",StringComparison.Ordinal),"fixture represents the preceding version of the recipe");
                var loaded = ObjectParameters.Read(legacy,format,out changed)!;
                Check(!changed && loaded.SmoothRoute!.Waypoints.All(point => point.RejoinTrack) && loaded.Drawing() == old.Drawing(),"missing fields preserve the previous two-arc behaviour and geometry");
            }
        });
        Run("smooth procedure direct fly-over checkbox is per-point localized previews and preserves edits and undo",() =>
        {
            foreach (string language in new[] { "en","ru" })
            {
                var b = new GeoPoint(37.5,55.5); var c = SmoothOffset(b,90,12000);
                var initial = new ObjectParameters { Kind = "SmoothProcedure",ProcedureFormat = language == "en" ? ".sid" : ".str",ProcedureName = "DIRECT1A",Airport = "TEST",Runways = "01",Anchor = b,SmoothRoute = new() { RadiusFromSpeed = false,Radius = 500,Waypoints = [new("A",SmoothOffset(b,180,12000)),new("B",b,FlyOver:true),new("C",c,FlyOver:true),new("D",SmoothOffset(c,0,12000))] } };
                string settings = Path.Combine(temp,"direct-ui-" + language + ".json"),path = Path.Combine(temp,"direct-ui" + initial.Extension);
                new Preferences(settings) { Language = language,Autosave = false }.Save(); File.WriteAllText(path,RouteFixture);
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.EditMode = MapEditMode.Air;
                ObjectParameters? edited = null;
                AirDialog(() => Dialogs.ObjectParametersEditor(main,main.L,main.Map,initial,false,p => edited = p),dialog =>
                {
                    var point = AirInput<ComboBox>(dialog,"smooth-turn-point"); var mode = AirInput<ComboBox>(dialog,"smooth-turn-type"); var rejoin = AirInput<CheckBox>(dialog,"smooth-rejoin-track");
                    Check(rejoin.Enabled && rejoin.Checked && rejoin.Text == main.L.T("Rejoin the outbound track"),"existing fly-over defaults to the localized rejoin option");
                    rejoin.Checked = false; point.SelectedIndex = 1; Check(rejoin.Checked,"other fixes keep their own choice");
                    point.SelectedIndex = 0; Check(!rejoin.Checked,"direct mode stays attached to its point");
                    mode.SelectedIndex = 0; Check(!rejoin.Enabled,"fly-by does not offer a recovery arc"); mode.SelectedIndex = 1; Check(rejoin.Enabled && !rejoin.Checked,"returning to fly-over restores its preference");
                    dialog.Content.Controls.OfType<Button>().Single(button => button.Text == main.L.T("Preview")).PerformClick();
                    Check(AirInput<ListView>(dialog,"smooth-turns").Items[0].SubItems[1].Text == main.L.T("fly-over (direct)"),"preview identifies the direct turn");
                    var input = AirInput<RichTextBox>(dialog,"smooth-points"); string original = input.Text;
                    input.Text = "Z;" + SmoothOffset(initial.SmoothRoute!.Waypoints[0].Point,180,12000).Pair + "\n" + original;
                    dialog.Content.Controls.OfType<Button>().Single(button => button.Text == main.L.T("Preview")).PerformClick();
                    Check(point.SelectedIndex == 1 && !rejoin.Checked,"inserting a point does not shift the direct setting");
                    input.Text = original; dialog.Content.Controls.OfType<Button>().Single(button => button.Text == main.L.T("Preview")).PerformClick();
                    AirCapture(dialog,Path.Combine(temp,"direct-fly-over-" + language + ".png"));
                    ((Button)dialog.AcceptButton!).PerformClick(); Check(edited != null,"direct procedure can be applied");
                });
                Check(!edited!.SmoothRoute!.Waypoints[1].RejoinTrack && edited.SmoothRoute.Waypoints[2].RejoinTrack,"only the selected point loses its recovery arc");
                // Use the ordinary document edit path so that parameter changes
                // and undo are tested against the actual map/editor wiring.
                main.AppendGeometry(edited.Drawing(),edited.Extension);
                main.Map.SelectLastObject(main.Current); string before = main.Current.Text;
                AirDialog(main.Map.EditSelectedParameters,dialog =>
                {
                    Check(!AirInput<CheckBox>(dialog,"smooth-rejoin-track").Checked,"saved direct mode reopens for parameter editing");
                    AirInput<CheckBox>(dialog,"smooth-rejoin-track").Checked = true; ((Button)dialog.AcceptButton!).PerformClick();
                });
                Check(main.Current.Text != before && main.Current.Text.StartsWith(RouteFixture,StringComparison.Ordinal),"toggling rejoin regenerates only the selected object");
                typeof(MainWindow).GetMethod("Undo",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main,[false]);
                Check(main.Current.Text == before,"one undo restores the entire direct-mode object");
            }
        });
    }
}
