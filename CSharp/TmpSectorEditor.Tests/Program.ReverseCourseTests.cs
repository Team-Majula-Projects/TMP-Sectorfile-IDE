using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunReverseCourseTests(string temp)
    {
        Run("reverse course handles wrapping decimals and invalid input without submitting the dialog",() =>
        {
            foreach (string language in new[] { "en","ru" })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"reverse-course-" + language + ".json")) { Language = language });
                using var window = new DialogWindow(l,"Draw holding pattern",600,500) { Opacity = 0,ShowInTaskbar = false };
                var field = window.Field("Outbound magnetic track (°)","124"); var variation = window.Field("Magnetic variation (° east positive)","10"); var bank = window.Field("Bank angle (°)","25"); var delta = window.Field("Clockwise rotation to apply (°):","10");
                int submitted = 0; window.Buttons(() => submitted++); window.Show();
                var button = window.ReverseCourseButton(field)!; Check(button.Visible && button.Text == l.T("Reverse course"),"course button is visible and localized");
                Check(window.ReverseCourseButton(variation) == null && window.ReverseCourseButton(bank) == null && window.ReverseCourseButton(delta) == null,"non-course angles do not receive reciprocal-course controls");
                foreach (var sample in new[] { ("124",304d),("304",124d),("350",170d),("359.75",179.75),("360",180d),("-10",170d),("-180",0d),("720.5",180.5),("12,5",192.5) })
                { field.Text = sample.Item1; button.PerformClick(); Near(Coordinates.Numeric(field.Text),sample.Item2); Check(submitted == 0 && !window.IsDisposed,"reversing a course only edits its field"); }
                foreach (string invalid in new[] { "","wrong","NaN","Infinity","1e999" })
                { field.Text = invalid; button.PerformClick(); Check(field.Text == invalid && submitted == 0 && !Application.OpenForms.OfType<DialogWindow>().Any(form => form != window),"invalid input remains unchanged without a modal error"); }
                field.Text = "124.5"; button.PerformClick(); button.PerformClick(); Near(Coordinates.Numeric(field.Text),124.5);
                field.ReadOnly = true; Check(!button.Enabled,"readonly course cannot be reversed"); field.ReadOnly = false; field.Enabled = false; Check(!button.Enabled,"disabled course cannot be reversed"); field.Enabled = true;
                field.Visible = false; Check(!button.Visible,"button follows hidden course fields"); field.Visible = true; Check(button.Visible && button.Enabled,"button state returns with the course field");
                Check(variation.Text == "10" && bank.Text == "25" && delta.Text == "10","other angles stay untouched");
            }
        });
        Run("reverse course covers object orientations and hides bearing buttons with inactive arc fields",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"reverse-orientations.json")));
            using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l) { Editing = true }; owner.Controls.Add(map); owner.Show();
            foreach (string kind in new[] { "Circle","Rectangle","Holding","Marking","Text","LaunchLabel" })
            {
                var initial = new ObjectParameters { Kind = kind,Anchor = new(37.5,55.5),Text = "A",Radius = 100,Leg = 700,Start = 30,End = 120,Marking = RunwayMarkingOptions.Defaults(RunwayMarkingKind.Threshold) };
                AirDialog(() => Dialogs.ObjectParametersEditor(owner,l,map,initial,false,_ => { }),dialog =>
                {
                    var course = AirInput<TextBox>(dialog,"parameter-Rotation"); var reverse = dialog.ReverseCourseButton(course); Check(reverse is { Visible: true },"orientation has a reciprocal button: " + kind);
                    course.Text = "124"; reverse!.PerformClick(); Check(course.Text == "304","button targets the correct field: " + kind);
                    if (kind == "Circle")
                    {
                        var start = AirInput<TextBox>(dialog,"parameter-Start"); var end = AirInput<TextBox>(dialog,"parameter-End");
                        var a = dialog.ReverseCourseButton(start)!; var b = dialog.ReverseCourseButton(end)!; Check(a.Visible && b.Visible,"arc bearings have independent controls");
                        a.PerformClick(); b.PerformClick(); Check(start.Text == "210" && end.Text == "300","each bearing is reversed independently");
                        var arc = dialog.Content.Controls.OfType<ComboBox>().Single(box => box.Items.Contains(l.T("Arc by bearings"))); arc.SelectedIndex = 0;
                        Check(!a.Visible && !b.Visible && reverse.Visible,"full circle hides only its unused bearing controls"); arc.SelectedIndex = 1; Check(a.Visible && b.Visible,"bearing mode restores both controls");
                    }
                });
            }
        });
        Run("reverse course works in paired legacy holding marking and figure dialogs",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"reverse-legacy.json")));
            using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; using var map = new MapCanvas(new SectorProject(),l); owner.Controls.Add(map); owner.Show();
            var anchor = new GeoPoint(37.5,55.5);
            foreach (string kind in new[] { "Holding","Marking","Figure" })
            {
                string? value = null,extension = null;
                void Create(string text,string ext) { value = text; extension = ext; }
                AirDialog(() =>
                {
                    if (kind == "Holding") Dialogs.Holding(owner,l,map,anchor,Create);
                    else if (kind == "Marking") Dialogs.RunwayMarking(owner,l,map,anchor,Create);
                    else Dialogs.Figure(owner,l,anchor,true,Create,"APRON");
                },dialog =>
                {
                    var field = AirInputs(dialog).OfType<TextBox>().Single(box => dialog.ReverseCourseButton(box) != null); var button = dialog.ReverseCourseButton(field)!;
                    Check(field.Parent == button.Parent,"paired field retains its reverse button in the same column"); field.Text = "124"; button.PerformClick(); Check(field.Text == "304","legacy field reverses its direction");
                    ((Button)dialog.AcceptButton!).PerformClick(); Check(value != null,"legacy dialog still applies its geometry");
                });
                var recipe = ObjectParameters.Read(value!,extension!,out bool changed); Check(recipe?.Rotation == 304 && !changed,"reversed direction is saved in legacy geometry");
            }
        });
        Run("reverse course updates the current SID STAR holding with one undo",() =>
        {
            var p = new ObjectParameters { Kind = "Holding",Anchor = new(37.5,55.5),Radius = 1852,Leg = 7408,Rotation = 124,Variation = 7,ProcedureFormat = ".str",ProcedureName = "HOLD",Airport = "TEST",Runways = "01",ReferencePoint = "ANCHOR" };
            string path = Path.Combine(temp,"reverse-native.str"),points = Path.Combine(temp,"reverse-native.fix"),settings = Path.Combine(temp,"reverse-native.json");
            string original = Geometry.WrapObject(p.Drawing()); File.WriteAllText(path,original); File.WriteAllText(points,"ANCHOR;55.5;37.5;0;0;\n"); new Preferences(settings) { Language = "ru",Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Project.Open(points); main.Map.EditMode = MapEditMode.Air; main.Map.SetTool(MapTool.Select); main.Map.SelectObject(main.Current,1);
            AirDialog(main.Map.EditSelectedParameters,dialog =>
            {
                var field = AirInput<TextBox>(dialog,"parameter-Rotation"); var button = dialog.ReverseCourseButton(field)!; button.PerformClick();
                Check(field.Text == "304" && main.Current.Text == original,"button previews without committing the document");
                dialog.Content.Controls.OfType<Button>().Single(control => control.Text == main.L.T("Preview")).PerformClick();
                dialog.Content.ScrollControlIntoView(button); AirCapture(dialog,Path.Combine(temp,"reverse-course-holding-ru.png"));
                ((Button)dialog.AcceptButton!).PerformClick();
            });
            var updated = main.Map.SelectedParameters(out bool changed)!; Check(updated.Rotation == 304 && updated.Variation == 7 && updated.Leg == p.Leg && updated.Radius == p.Radius && !changed,"only the desired course changed");
            typeof(MainWindow).GetMethod("Undo",BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main,[false]); Check(main.Current.Text == original,"one undo restores the entire prior holding");
        });
    }
}
