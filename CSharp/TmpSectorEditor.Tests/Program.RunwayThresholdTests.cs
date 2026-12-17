using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    const string ThresholdFixture = "TEST;9;27;100;101;090;270;55.5;37.5;55.5;37.55;\nOTHR;18;36;0;0;180;360;55.8;37.8;56;38;\n";
    static void RunRunwayThresholdTests(string temp)
    {
        Run("runway threshold catalogue reads both ends inline and linked without opening tabs or layers",() =>
        {
            string folder = Path.Combine(temp,"threshold-sector"); Directory.CreateDirectory(folder);
            string root = Path.Combine(folder,"sector.isc"),rw = Path.Combine(folder,"runways.rwy");
            File.WriteAllText(rw,ThresholdFixture + "TEST;09;27;100;101;090;270;55.5;37.5;55.5;37.55;\nBAD1;37;00;0;0;0;0;55;37;56;38;\nBAD2;01;19;0;0;0;0;E037.00.00.000;N055.00.00.000;invalid;invalid;\n");
            File.WriteAllText(root,"[RUNWAY]\nF;runways.rwy\nTEST;14l;32r;0;0;140;320;55.6;37.6;55.7;37.7;\n[FIXES]\nFAKE;01;19;0;0;0;0;55;37;56;38;\n");
            var project = new SectorProject(); project.OpenSector(root); var entries = RunwayThresholds.Read(project);
            Check(entries.Count == 6 && entries.Where(end => end.Airport == "TEST").Select(end => end.Runway).SequenceEqual(new[] { "09","14L","27","32R" }),"ends normalize leading zero/suffixes, deduplicate identical records, and ignore other sections and malformed entries");
            Check(entries.Single(end => end.Airport == "TEST" && end.Runway == "27").Point == new GeoPoint(37.55,55.5),"opposite threshold uses fields 9/10, not headings or elevations");
            Check(project.Documents.Values.All(document => !document.Visible && !document.InLayerList),"catalogue lookup never connects hidden sector files to the map");
            project.Documents[rw].Text = project.Documents[rw].Text.Replace("55.5;37.55","55.51;37.56",StringComparison.Ordinal);
            Check(RunwayThresholds.Read(project).Single(end => end.Airport == "TEST" && end.Runway == "27").Point == new GeoPoint(37.56,55.51),"unsaved runway edits are immediately available");
        });
        Run("runway data in RWY uses RW coordinates diagnostics and hints alongside legacy outlines",() =>
        {
            const string runway = "TEST;09;27;100;101;090;270;55.5;37.5;55.5;37.55;";
            const string outline = "55.5;37.5;55.6;37.6;RUNWAY;";
            var rw = Geometry.Parse(runway,"airport.rw").Single();
            var mixed = Geometry.Parse(runway+"\n"+outline,"airport.rwy");
            Check(mixed.Count==2 && mixed[0].Role==".rw" && mixed[0].Vertices.Select(v=>v.Point).SequenceEqual(rw.Vertices.Select(v=>v.Point)),"the native runway uses the same endpoints for both extensions");
            Check(mixed[1].Role==".rwy" && mixed[1].Outline=="RUNWAY" && mixed[1].Vertices[^1].Point==new GeoPoint(37.6,55.6),"the old outline still uses its GEO fields");
            Check(Diagnostics.Check("airport.rwy",runway+"\n"+outline).Count==0,"both row types validate");
            string invalid=runway.Replace("37.55","137.55",StringComparison.Ordinal).Replace("55.5;137.55","95;137.55",StringComparison.Ordinal);
            Check(Diagnostics.Check("airport.rwy",invalid).Single().Column==invalid.IndexOf("95",StringComparison.Ordinal),"invalid runway coordinates are highlighted in the right field");
            int offset=runway.IndexOf("55.5",StringComparison.Ordinal);
            Check(FormatHelp.Get("airport.rwy",runway,1,offset)?.Format==FormatHelp.Get("airport.rw",runway,1,offset)?.Format,"hover describes the RW format on a runway record");
            var references=new Dictionary<string,GeoPoint> { ["ALPHA"]=new(37.5,55.5) };
            string reference=runway.Replace("55.5;37.5","ALPHA;ALPHA",StringComparison.Ordinal);
            Check(EditorCompletion.Context("airport.rwy",reference,offset+2,references)?.Kind==CompletionKind.Point,"the RWY runway coordinate field offers known points");
        });
        Run("runway threshold insertion keeps row boundaries terminators selection and header metadata",() =>
        {
            var point = new GeoPoint(37.55,55.5);
            string Apply(string text,int start,int length) { var edit = RunwayThresholds.Insert(text,start,length,point); return text.Remove(edit.Start,edit.Length).Insert(edit.Start,edit.Value); }
            foreach (string newline in new[] { "\n","\r\n" })
            {
                string text = "FIRST;FIRST;" + newline + "SECOND;SECOND;";
                Check(Apply(text,2,0) == "FIRST;FIRST;" + newline + point.Pair + ";" + newline + "SECOND;SECOND;","new points never split a nonempty existing row");
                Check(Apply("",0,0) == point.Pair + ";","empty input gets a terminated coordinate row");
                string source = "TEST;09;PROC;55;37;0;;0;" + newline + "55.5;37.5;INFO;" + newline;
                int start = source.IndexOf("55.5;37.5",StringComparison.Ordinal);
                Check(Apply(source,start,"55.5;37.5".Length) == source[..start] + point.Pair + ";INFO;" + newline,"selected coordinates retain waypoint information and do not duplicate the semicolon");
                Check(Apply(source,start,source.Length - start) == source[..start] + point.Pair + ";" + newline,"whole-line replacement preserves its final line break");
            }
            const string procedures = "TEST;01;FIRST;55;37;0;;0;\n55;37;\nOTHR;19;SECOND;56;38;0;;0;\n56;38;\n";
            Check(RunwayThresholds.PreferredAirport(procedures,procedures.Length) == "OTHR" && RunwayThresholds.PreferredAirport(procedures,0) == "TEST","airport defaults to the current procedure, including the first header at the top");
        });
        Run("runway threshold editor button inserts live sector data in SID STAR with a single undo",() =>
        {
            foreach (string extension in new[] { ".sid",".str" })
            {
                string path = Path.Combine(temp,"threshold-editor" + extension),rw = Path.Combine(temp,"threshold-editor-runways.rw"),settings = Path.Combine(temp,"threshold-editor-" + extension[1..] + ".json");
                const string source = "TEST;09;PROC;55;37;0;;0;\n55.5;37.5;INFO;\n"; File.WriteAllText(path,source); File.WriteAllText(rw,ThresholdFixture); new Preferences(settings) { Autosave = false,Language = extension == ".str" ? "ru" : "en" }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); var runways = main.Project.Open(rw); runways.Visible = runways.InLayerList = false;
                main.Editor.Select(source.IndexOf("55.5;37.5",StringComparison.Ordinal),"55.5;37.5".Length);
                var button = AirInput<Button>(main,"insert-runway-threshold"); Check(button.Visible,"SID/STAR exposes a visible runway-end button");
                AirDialog(button.PerformClick,dialog =>
                {
                    Check(!dialog.Modal && AirInput<ComboBox>(dialog,"threshold-airport").Text == "TEST","chooser is modeless and defaults to the current procedure airport");
                    Check(dialog.Text == main.L.T("Insert runway threshold") && button.Text == main.L.T("Runway end"),"button and chooser use the active interface language");
                    AirInput<ComboBox>(dialog,"threshold-runway").SelectedIndex = 1;
                    AirCapture(dialog,Path.Combine(temp,"threshold-chooser-" + extension[1..] + ".png"));
                    runways.Text = runways.Text.Replace("55.5;37.55","55.51;37.56",StringComparison.Ordinal);
                    ((Button)dialog.AcceptButton!).PerformClick();
                });
                var position = new GeoPoint(37.56,55.51); Check(main.Current.Text == source.Replace("55.5;37.5",position.Pair,StringComparison.Ordinal),"insertion uses current runway data and preserves the procedure header and INFO");
                typeof(MainWindow).GetMethod("Undo",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main,[false]); Check(main.Current.Text == source,"one undo restores the entire coordinate replacement");
                Check(!runways.Visible && !runways.InLayerList,"insertion does not change runway layer visibility");
            }
        });
        Run("runway threshold chooser can refresh missing data and never inserts into another tab",() =>
        {
            string path = Path.Combine(temp,"threshold-target.sid"),other = Path.Combine(temp,"threshold-other.str"),rw = Path.Combine(temp,"threshold-later.rw"),settings = Path.Combine(temp,"threshold-target.json");
            const string source = "TEST;09;PROC;55;37;0;;0;\n55;37;\n"; File.WriteAllText(path,source); File.WriteAllText(other,source); File.WriteAllText(rw,ThresholdFixture); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); var original = main.Current;
            AirDialog(AirInput<Button>(main,"insert-runway-threshold").PerformClick,dialog =>
            {
                Check(!((Control)dialog.AcceptButton!).Enabled && AirInput<Label>(dialog,"threshold-feedback").Text.Length > 0,"missing runway data has an inline explanation and cannot insert an invented coordinate");
                main.Project.Open(rw); AirInput<Button>(dialog,"threshold-refresh").PerformClick(); Check(((Control)dialog.AcceptButton!).Enabled,"newly loaded runway files become available via refresh");
                main.OpenFile(other); ((Button)dialog.AcceptButton!).PerformClick();
                Check(original.Text == source && main.Current.Text == source && !dialog.IsDisposed && AirInput<Label>(dialog,"threshold-feedback").Text.Length > 0,"tab switching cannot redirect insertion to a different procedure file");
                ((Button)dialog.CancelButton!).PerformClick();
            });
            main.OpenFile(rw); Check(!AirInput<Button>(main,"insert-runway-threshold").Visible,"non-procedure files hide the insertion button");
        });
        Run("runway threshold builder button adds a valid path point in both SID and STAR",() =>
        {
            foreach (string extension in new[] { ".sid",".str" })
            {
                string path = Path.Combine(temp,"threshold-builder" + extension),rw = Path.Combine(temp,"threshold-builder-runways.rw"),settings = Path.Combine(temp,"threshold-builder-" + extension[1..] + ".json");
                File.WriteAllText(path,"TEST;09;OLD;55;37;0;;0;\n55;37;\n"); File.WriteAllText(rw,ThresholdFixture); new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Project.Open(rw); main.Map.EditMode = MapEditMode.Air;
                AirDialog(() => typeof(MainWindow).GetMethod("ActivateMapTool",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main,[MapTool.SmoothProcedure]),dialog =>
                {
                    var input = AirInput<RichTextBox>(dialog,"smooth-points"); input.Text = "55.4;37.5\n55.5;37.5"; input.Select(input.TextLength,0);
                    AirDialog(AirInput<Button>(dialog,"smooth-runway-threshold").PerformClick,chooser => { AirInput<ComboBox>(chooser,"threshold-runway").SelectedIndex = 1; ((Button)chooser.AcceptButton!).PerformClick(); });
                    Check(input.Text.EndsWith("\n" + new GeoPoint(37.55,55.5).Pair + ";",StringComparison.Ordinal),"builder inserts the chosen end on its own row");
                    ((Button)dialog.AcceptButton!).PerformClick();
                });
                var parameters = main.Map.SelectedParameters(out bool changed)!;
                Check(!changed && parameters.SmoothRoute!.Waypoints.Count == 3 && parameters.SmoothRoute.Waypoints[^1].Point.Pair == new GeoPoint(37.55,55.5).Pair,"threshold participates in the generated and editable procedure");
            }
        });
    }
}
