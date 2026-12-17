using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunHoldingArrowTests(string temp)
    {
        var anchor = new GeoPoint(37.5,55.5);
        ObjectParameters Sample(string format,double leg,int count) => new() { Kind = "Holding",Anchor = anchor,Radius = 1852,Leg = leg,Rotation = 45,Variation = 7,RightTurns = true,Arrow = count > 0,ArrowCount = count,Dash = 370.4,Gap = 185.2,Tfl = format == ".tfl",ProcedureFormat = format is ".sid" or ".str" ? format : "",ProcedureName = "ARROWS",Airport = "TEST",Runways = "01",ReferencePoint = "ANCHOR" };
        Run("holding arrow counts zero one two survive all formats circle directions and dashed exports",() =>
        {
            foreach (string format in new[] { ".geo",".tfl",".sid",".str" }) foreach (double leg in new[] { 0d,7408d }) foreach (bool right in new[] { false,true }) foreach (bool dashed in new[] { false,true }) foreach (int count in new[] { 0,1,2 })
            {
                var p = Sample(format,leg,count) with { RightTurns = right,Dashed = dashed };
                var strokes = Figures.HoldingStrokes(anchor,p.Rotation,p.Variation,p.Leg,p.Radius,right,count,dashed,p.Dash,p.Gap);
                var plain = Figures.HoldingStrokes(anchor,p.Rotation,p.Variation,p.Leg,p.Radius,right,0,dashed,p.Dash,p.Gap);
                Check(strokes.Count == plain.Count + count * 2 && strokes.Take(plain.Count).SelectMany(s => s).SequenceEqual(plain.SelectMany(s => s)),"arrow count adds exactly two wings per head without altering the contour");
                string text = p.Drawing(); Check(!Diagnostics.Check("holding" + format,text).Any(problem => !problem.Warning),"native grammar stays valid");
                var loaded = ObjectParameters.Read(text,format,out bool changed); Check(loaded?.EffectiveArrowCount == count && loaded.ArrowCount == count && !changed && loaded.Drawing() == text,"count and geometry round-trip exactly");
                if (!dashed && p.IsProcedureHolding) Check(Geometry.Parse(text,"holding" + format).Count == 1 + count * 2,"arrow wings remain disconnected paths in the same procedure");
            }
            foreach (int invalid in new[] { -1,3 })
            { bool rejected = false; try { Sample(".str",7408,invalid).Drawing(); } catch (FormatException) { rejected = true; } Check(rejected,"counts outside the supported range are rejected"); }
        });
        Run("holding two arrows occupy opposite parts and follow clockwise or counterclockwise motion",() =>
        {
            foreach (double leg in new[] { 0d,7408d }) foreach (bool right in new[] { false,true })
            {
                var p = Sample(".str",leg,2) with { RightTurns = right };
                var path = Figures.HoldingPattern(anchor,p.Rotation,p.Variation,p.Leg,p.Radius,right);
                var wings = Figures.HoldingStrokes(anchor,p.Rotation,p.Variation,p.Leg,p.Radius,right,2,false,p.Dash,p.Gap).TakeLast(4).ToArray();
                var first = wings[0][0]; var second = wings[2][0]; Check(first == wings[1][0] && second == wings[3][0],"each head has two wings with one common tip");
                Near(Coordinates.BearingDistance(first,second).Distance,3704,2);
                double Bearing(int index)
                { var a = wings[index][1]; var b = wings[index + 1][1]; return Coordinates.BearingDistance(new((a.Lon + b.Lon) / 2,(a.Lat + b.Lat) / 2),wings[index][0]).Bearing; }
                double Difference(double a,double b) => Math.Abs(((a - b + 540) % 360) - 180);
                double expectedFirst = leg == 0 ? Coordinates.BearingDistance(path[53],path[54]).Bearing : 232;
                double expectedSecond = leg == 0 ? Coordinates.BearingDistance(path[16],path[17]).Bearing : 52;
                Check(Difference(Bearing(0),expectedFirst) < .1 && Difference(Bearing(2),expectedSecond) < .1,"both arrows follow the selected movement direction");
            }
        });
        Run("holding arrow boolean recipes remain compatible and default to their original zero or one count",() =>
        {
            foreach (bool arrow in new[] { false,true }) foreach (string format in new[] { ".geo",".str" })
            {
                var p = Sample(format,7408,1) with { Arrow = arrow,ArrowCount = null };
                string old = p.Drawing().Replace("\"ArrowCount\":null,","",StringComparison.Ordinal); Check(!old.Contains("ArrowCount",StringComparison.Ordinal),"fixture represents the previous boolean-only recipe");
                var loaded = ObjectParameters.Read(old,format,out bool changed); Check(loaded != null && loaded.ArrowCount == null && loaded.EffectiveArrowCount == (arrow ? 1 : 0) && loaded.Arrow == arrow && !changed,"old flag maps to its prior appearance");
                var before = Geometry.Parse(old,"old" + format).SelectMany(shape => shape.Vertices).Select(vertex => vertex.Point);
                var after = Geometry.Parse(loaded!.Drawing(),"new" + format).SelectMany(shape => shape.Vertices).Select(vertex => vertex.Point);
                Check(before.SequenceEqual(after),"migration does not move an existing arrow");
            }
        });
        Run("holding arrow spinner previews persists reopens and undoes counts in SID STAR orbit and area",() =>
        {
            foreach (string format in new[] { ".sid",".str" }) foreach (double leg in new[] { 0d,7408d })
            {
                string folder = Path.Combine(temp,"holding-count-" + format[1..] + "-" + (leg == 0 ? "orbit" : "area")); Directory.CreateDirectory(folder);
                string path = Path.Combine(folder,"TEST" + format),points = Path.Combine(folder,"points.fix"),settings = Path.Combine(folder,"settings.json");
                var p = Sample(format,leg,0) with { ArrowCount = null }; string original = Geometry.WrapObject(p.Drawing().Replace("\"ArrowCount\":null,","",StringComparison.Ordinal));
                File.WriteAllText(path,original); File.WriteAllText(points,"ANCHOR;55.5;37.5;0;0;\n"); new Preferences(settings) { Language = "ru",Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Project.Open(points); main.Map.EditMode = MapEditMode.Air; main.Map.SetTool(MapTool.Select); main.Map.SelectObject(main.Current,1);
                AirDialog(main.Map.EditSelectedParameters,dialog =>
                {
                    var count = AirInput<NumericUpDown>(dialog,"parameter-ArrowCount"); Check(count.Minimum == 0 && count.Maximum == 2 && count.Value == 0,"old disabled arrow becomes zero in a bounded integer control");
                    var preview = AirInputs(dialog).OfType<MapCanvas>().Single();
                    foreach (int number in new[] { 0,1,2 })
                    {
                        count.Value = number; dialog.Content.Controls.OfType<Button>().Single(button => button.Text == main.L.T("Preview")).PerformClick();
                        Check(preview.Scene().Count(entry => entry.Shape.Route != null) == 1 + number * 2,"preview renders the requested count and keeps wings disconnected");
                        Check(main.Current.Text == original,"changing a count does not commit before Apply");
                    }
                    dialog.Content.ScrollControlIntoView(count); if (format == ".str") AirCapture(dialog,Path.Combine(temp,leg == 0 ? "holding-two-arrows-orbit.png" : "holding-two-arrows-area.png"));
                    ((Button)dialog.AcceptButton!).PerformClick();
                });
                string changed = main.Current.Text; Check(main.Map.SelectedParameters(out _) is { ArrowCount: 2,EffectiveArrowCount: 2,Arrow: true },"two arrows persist after Apply");
                var undo = typeof(MainWindow).GetMethod("Undo",BindingFlags.Instance | BindingFlags.NonPublic)!; undo.Invoke(main,[false]); Check(main.Current.Text == original,"one undo restores the old boolean-only object"); undo.Invoke(main,[true]); Check(main.Current.Text == changed,"one redo restores both arrows");
                main.Current.Save(); var reopened = ObjectParameters.Read(Document.Read(path).Text,format,out bool altered); Check(reopened?.EffectiveArrowCount == 2 && !altered,"count survives saving and reopening");
            }
        });
        Run("holding arrow count is editable in the legacy drawing dialog",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"holding-arrow-legacy.json")));
            using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l); owner.Controls.Add(map); owner.Show(); string? value = null;
            AirDialog(() => Dialogs.Holding(owner,l,map,anchor,(text,_) => value = text),dialog =>
            {
                var count = AirInput<NumericUpDown>(dialog,"parameter-ArrowCount"); Check(count.Value == 1,"legacy creator keeps one arrow by default"); count.Value = 2;
                ((Button)dialog.AcceptButton!).PerformClick(); Check(value != null,"legacy dialog exports the new count");
            });
            var loaded = ObjectParameters.Read(value!,".geo",out bool changed); Check(loaded?.ArrowCount == 2 && !changed,"legacy geometry retains both arrows");
        });
    }
}
