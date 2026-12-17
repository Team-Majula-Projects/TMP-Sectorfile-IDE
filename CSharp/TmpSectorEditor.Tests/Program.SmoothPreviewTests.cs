using System.Runtime.InteropServices;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    [DllImport("user32.dll",EntryPoint = "SendMessageW",CharSet = CharSet.Unicode)] static extern nint SmoothComboMessage(nint window,uint message,nint wParam,nint lParam);
    [DllImport("user32.dll")] static extern int GetDlgCtrlID(nint window);
    static void NativeSmoothChoice(ComboBox combo,int index)
    {
        // A native dropdown selection notifies CBN_SELCHANGE, independently
        // of the editable text notification. No global keyboard input is used.
        SmoothComboMessage(combo.Handle,0x14E,index,0); // CB_SETCURSEL
        SmoothComboMessage(combo.Parent!.Handle,0x111,(1 << 16) | (GetDlgCtrlID(combo.Handle) & 0xFFFF),combo.Handle);
        Check(combo.SelectedIndex == index,"native dropdown selected the requested item");
    }
    static void RunSmoothPreviewTests(string temp)
    {
        Run("smooth procedure preview automatically follows native fly-over selection and rejoin without pressing Preview",() =>
        {
            foreach (string language in new[] { "en","ru" })
            {
                string pointsFile = Path.Combine(temp,"live-turn-" + language + ".fix"); File.WriteAllText(pointsFile,"DEMAK;N054.41.36.000;E055.49.06.000;0;0;\n");
                var project = new SectorProject(); project.Open(pointsFile); project.RefreshSymbols();
                var l = new Localization(new Preferences(Path.Combine(temp,"live-turn-" + language + ".json")) { Language = language });
                string input = "N054.32.37.433;E055.52.39.610;\nN054.34.23.316;E055.50.57.692;\nDEMAK";
                var options = new SmoothProcedureOptions { Input = input,Waypoints = SmoothProcedure.Parse(input,project.References) };
                var initial = new ObjectParameters { Kind = "SmoothProcedure",ProcedureFormat = ".str",ProcedureName = "LIVE1A",Airport = "UWUU",Runways = "32L",Anchor = options.Waypoints[0].Point,SmoothRoute = options };
                using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(project,l); owner.Controls.Add(map); owner.Show();
                ObjectParameters? saved = null;
                AirDialog(() => Dialogs.ObjectParametersEditor(owner,l,map,initial,false,p => saved = p),dialog =>
                {
                    var type = AirInput<ComboBox>(dialog,"smooth-turn-type"); var rows = AirInput<ListView>(dialog,"smooth-turns");
                    var preview = AirInputs(dialog).OfType<MapCanvas>().Single();
                    string DisplayedType() => rows.Items.Count == 1 ? rows.Items[0].SubItems[1].Text : "";
                    string PreviewText() => preview.Project.Documents.Values.Single().Text;
                    Check(DisplayedType() == "fly-by","initial preview has the original turn type"); string original = PreviewText();
                    NativeSmoothChoice(type,1);
                    MapPumpUntil(() => DisplayedType() == "fly-over","native fly-over selection automatically recalculates the preview");
                    var p = ObjectParameters.Read(PreviewText(),".str",out bool changed)!;
                    Check(PreviewText() != original && !changed && p.SmoothRoute!.Waypoints[1].FlyOver,"the displayed geometry and recipe update together");
                    Check(SmoothProcedure.Build(p.SmoothRoute!).Track.Contains(options.Waypoints[1].Point),"new preview passes through the real intermediate point");
                    AirInput<CheckBox>(dialog,"smooth-rejoin-track").Checked = false;
                    MapPumpUntil(() => DisplayedType() == l.T("fly-over (direct)"),"unchecking rejoin automatically updates the curve and table");
                    NativeSmoothChoice(type,0);
                    MapPumpUntil(() => DisplayedType() == "fly-by","switching back restores the fly-by preview automatically");
                    NativeSmoothChoice(type,1);
                    MapPumpUntil(() => DisplayedType() == l.T("fly-over (direct)"),"direct preference survives switching turn type");
                    AirCapture(dialog,Path.Combine(temp,"live-fly-over-" + language + ".png"));
                    ((Button)dialog.AcceptButton!).PerformClick();
                });
                Check(saved?.SmoothRoute?.Waypoints[1] is { FlyOver:true,RejoinTrack:false },"applying uses exactly the settings last previewed");
            }
        });
        Run("smooth procedure preview native radius format and label choices recalculate without a refresh loop",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"live-choices.json")) { Language = "en" });
            var b = new GeoPoint(37.5,55.5);
            var options = new SmoothProcedureOptions { Radius = 3704,Waypoints = [new("A",SmoothOffset(b,180,12000)),new("B",b),new("C",SmoothOffset(b,90,12000))] };
            var initial = new ObjectParameters { Kind = "SmoothProcedure",ProcedureFormat = ".str",ProcedureName = "LIVE1A",Airport = "TEST",Runways = "01",Anchor = options.Waypoints[0].Point,SmoothRoute = options };
            using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l); owner.Controls.Add(map); owner.Show();
            AirDialog(() => Dialogs.SmoothProcedureEditor(owner,l,map,initial,false,_ => { },chooseFormat:true),dialog =>
            {
                var preview = AirInputs(dialog).OfType<MapCanvas>().Single();
                ObjectParameters Displayed() => ObjectParameters.Read(preview.Project.Documents.Values.Single().Text,preview.Project.Documents.Keys.Single()["preview".Length..],out _)!;
                NativeSmoothChoice(AirInput<ComboBox>(dialog,"smooth-radius-mode"),1);
                MapPumpUntil(() => !Displayed().SmoothRoute!.RadiusFromSpeed,"native radius mode updates automatically");
                Near(SmoothProcedure.Build(Displayed().SmoothRoute!).RequestedRadius,3704,.00001);
                NativeSmoothChoice(AirInput<ComboBox>(dialog,"smooth-format"),0);
                MapPumpUntil(() => preview.Project.Documents.Keys.Single() == "preview.sid","native format selection refreshes the preview document");
                NativeSmoothChoice(AirInput<ComboBox>(dialog,"smooth-label-leg"),2);
                MapPumpUntil(() => Displayed().SmoothRoute!.LabelLeg == 1,"native label section selection moves the procedure name automatically");
                var geometry = preview.Project.Documents.Values.Single().Geometry;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds < 750) { Application.DoEvents(); Thread.Sleep(5); }
                Check(ReferenceEquals(geometry,preview.Project.Documents.Values.Single().Geometry),"synchronizing dropdowns does not trigger a repeating preview refresh");
                ((Button)dialog.CancelButton!).PerformClick();
            });
        });
    }
}
