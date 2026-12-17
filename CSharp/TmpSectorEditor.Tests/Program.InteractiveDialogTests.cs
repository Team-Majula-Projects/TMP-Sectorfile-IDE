using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    [DllImport("user32.dll",EntryPoint="IsWindowEnabled")] static extern bool IsInteractiveWindowEnabled(nint window);
    static void RunInteractiveDialogTests(string temp)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Run("interactive dialogs allow editor input nested windows and preserve results",() =>
        {
            string path = Path.Combine(temp,"interactive-input.geo"),settings = Path.Combine(temp,"interactive-input.json");
            File.WriteAllText(path,"55;37;56;38;APRON;\n"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
            string? result = null;
            AirDialog(() => result = Dialogs.Input(main,main.L,"Add named point","ICAO:"),window =>
            {
                Check(!window.Modal && IsInteractiveWindowEnabled(main.Handle),"input window leaves its editor enabled");
                main.Editor.Focus(); main.Editor.Select(main.Editor.TextLength,0); SendDialogCharacter(main.Editor.Handle,0x102,'X',0);
                Check(main.Current.Text.EndsWith("X"),"native editor receives text while the dialog remains open");
                AirDialog(() => Dialogs.Number(main,main.L,"Radius…","Radius:",100),nested =>
                {
                    Check(IsInteractiveWindowEnabled(main.Handle) && IsInteractiveWindowEnabled(window.Handle),"nested utility windows keep editor and previous dialog enabled");
                    ((Button)nested.CancelButton!).PerformClick();
                });
                Check(window.Visible,"closing another window preserves pending input");
                window.Content.Controls.OfType<TextBox>().Single().Text = "TEST"; ((Button)window.AcceptButton!).PerformClick();
            });
            Check(result == "TEST","synchronous input result is preserved");
        });
        Run("interactive dialogs errors remain modal and restore the editor on close",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"interactive-error.json")));
            using var host = new Form { Opacity = 0,ShowInTaskbar = false }; host.Show();
            AirDialog(() => Dialogs.Error(host,l,"Enter finite numbers."),window =>
            {
                Check(window.Modal && !IsInteractiveWindowEnabled(host.Handle),"error blocks its owner"); ((Button)window.AcceptButton!).PerformClick();
            });
            Check(IsInteractiveWindowEnabled(host.Handle),"closing error restores the owner");
        });
        Run("interactive dialogs close with their owner and cancel pending input",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"interactive-owner.json")));
            using var host = new Form { Opacity = 0,ShowInTaskbar = false }; host.Show(); string? result = "unset";
            AirDialog(() => result = Dialogs.Input(host,l,"Add named point","ICAO:"),window => host.Close());
            Check(host.IsDisposed && result == null,"owner closure unwinds without accepting or leaking the dialog");
        });
        Run("interactive dialogs procedure creation stays in the original file after tab switching",() =>
        {
            string firstPath = Path.Combine(temp,"interactive-original.str"),secondPath = Path.Combine(temp,"interactive-other.str"),settings = Path.Combine(temp,"interactive-procedure.json");
            File.WriteAllText(firstPath,RouteFixture); File.WriteAllText(secondPath,RouteFixture); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(firstPath); var original = main.Current; main.Map.EditMode = MapEditMode.Air;
            Document? other = null; string editedOther = "";
            AirDialog(() => typeof(MainWindow).GetMethod("ActivateMapTool",flags)!.Invoke(main,[MapTool.SmoothProcedure]),window =>
            {
                Check(IsInteractiveWindowEnabled(main.Handle) && !window.Modal,"procedure builder leaves the editor enabled");
                Check(main.OpenFile(secondPath),"can switch tabs underneath the builder"); other = main.Current;
                main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "// edited under dialog\n"; editedOther = main.Current.Text;
                AirInput<TextBox>(window,"smooth-name").Text = "PINNED";
                AirInput<RichTextBox>(window,"smooth-points").Text = "55.5;37.5\n55.6;37.6"; ((Button)window.AcceptButton!).PerformClick();
            });
            Check(Geometry.Objects(original.Text).Count == 1 && Geometry.Parse(original.Text,firstPath).Any(shape => shape.Route?.Name == "PINNED"),"new route belongs to the file where its dialog was opened");
            Check(main.Current == other && other!.Text == editedOther && Geometry.Objects(other.Text).Count == 0,"other tab and its independent unsaved edits are preserved");
        });
        Run("interactive dialogs object parameter edits retain their original selection",() =>
        {
            string path = Path.Combine(temp,"interactive-objects.geo"),settings = Path.Combine(temp,"interactive-objects.json");
            var recipe = new ObjectParameters { Kind = "Circle",Anchor = new(37.5,55.5),Radius = 100 };
            string source = Geometry.WrapObject(recipe.Drawing()) + Geometry.WrapObject((recipe with { Anchor = new(37.51,55.5),Radius = 200 }).Drawing());
            File.WriteAllText(path,source); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.Editing = true; main.Map.SetTool(MapTool.Select);
            var ranges = Geometry.Objects(source); main.Map.SelectObject(main.Current,ranges[0].Start + 1);
            AirDialog(main.Map.EditSelectedParameters,window =>
            {
                main.Map.SelectObject(main.Current,ranges[1].Start + 1); AirInput<TextBox>(window,"parameter-Radius").Text = "150"; ((Button)window.AcceptButton!).PerformClick();
            });
            var updated = Geometry.Objects(main.Current.Text);
            Check(ObjectParameters.Read(main.Current.Text[updated[0].Start..updated[0].End],".geo",out _)!.Radius == 150,"original circle receives the entered radius");
            Check(main.Current.Text[updated[1].Start..updated[1].End] == source[ranges[1].Start..ranges[1].End],"later map selection is never overwritten");
            main.Map.SelectObject(main.Current,updated[0].Start + 1);
            AirDialog(main.Map.EditSelectedParameters,window =>
            {
                main.Editor.Select(0,0); main.Editor.SelectedText = "// independent edit\n";
                AirInput<TextBox>(window,"parameter-Radius").Text = "175"; ((Button)window.AcceptButton!).PerformClick();
            });
            var relocated = Geometry.Objects(main.Current.Text)[0];
            Check(main.Current.Text.StartsWith("// independent edit\n") && ObjectParameters.Read(main.Current.Text[relocated.Start..relocated.End],".geo",out _)!.Radius == 175,"unrelated editor changes survive parameter replacement even when source offsets move");
        });
        Run("interactive dialogs native file chooser keeps the editor enabled and cancels cleanly",() =>
        {
            string path = Path.Combine(temp,"interactive-picker.geo"),settings = Path.Combine(temp,"interactive-picker.json");
            const string source = "55;37;56;38;APRON;\n"; File.WriteAllText(path,source); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
            bool opened = false; Exception? error = null;
            using var timer = new System.Windows.Forms.Timer { Interval = 40 };
            timer.Tick += (_,_) => EnumPickerWindows((window,_) =>
            {
                if (!IsTestPicker(window)) return true;
                var name = new StringBuilder(64); GetClassName(window,name,name.Capacity); if (name.ToString() != "#32770") return true;
                try { Check(IsInteractiveWindowEnabled(main.Handle),"native file chooser does not disable editor"); main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "// picker edit\n"; opened = true; }
                catch (Exception exception) { error = exception; }
                timer.Stop(); PostMessage(window,0x10,0,0); return false;
            },0);
            timer.Start(); typeof(MainWindow).GetMethod("ChooseFile",flags)!.Invoke(main,[false]);
            if (error != null) throw error;
            Check(opened && main.Current.Path == path && main.Current.Text == source + "// picker edit\n","cancel preserves editing done beneath the picker");
        });
        Run("interactive dialogs native chooser closes when its editor closes",() =>
        {
            using var main = new MainWindow(Path.Combine(temp,"interactive-picker-close.json")) { Opacity = 0,ShowInTaskbar = false }; main.Show(); bool opened = false;
            using var timer = new System.Windows.Forms.Timer { Interval = 40 };
            timer.Tick += (_,_) => EnumPickerWindows((window,_) =>
            {
                if (!IsTestPicker(window)) return true;
                var name = new StringBuilder(64); GetClassName(window,name,name.Capacity); if (name.ToString() != "#32770") return true;
                timer.Stop(); opened = true; main.Close(); return false;
            },0);
            timer.Start(); typeof(MainWindow).GetMethod("ChooseFile",flags)!.Invoke(main,[false]);
            Check(opened && main.IsDisposed,"owner closure cancels native chooser without leaving its waiting call alive");
        });
        Run("interactive dialogs preserve newer edits during an outstanding discard confirmation",() =>
        {
            string path = Path.Combine(temp,"interactive-guard.geo"),settings = Path.Combine(temp,"interactive-guard.json");
            File.WriteAllText(path,"55;37;56;38;APRON;\n"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Editor.AppendText("// first edit\n");
            bool? guarded = null; string latest = "";
            AirDialog(() => guarded = (bool)typeof(MainWindow).GetMethod("Guard",flags)!.Invoke(main,[false])!,window =>
            {
                main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "// newer edit\n"; latest = main.Current.Text;
                Check(!(bool)typeof(MainWindow).GetMethod("Guard",flags)!.Invoke(main,[false])!,"another guarded action cannot recursively discard the same documents");
                window.Content.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().Single(button => button.Text == "No").PerformClick();
            });
            Check(guarded == false && main.Current.Text == latest && main.Editor.GetDocumentText() == latest,"discard confirmation cannot erase typing performed beneath it");
        });
    }
}
