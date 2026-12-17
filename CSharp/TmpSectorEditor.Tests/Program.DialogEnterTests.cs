using System.Reflection;
using System.Runtime.InteropServices;
using TmpSectorEditor;

internal static partial class Program
{
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern nint SendDialogCharacter(nint window, int message, nint key, nint parameter);
    static bool DialogEnter(Control control)
    {
        control.Focus(); var message = Message.Create(control.Handle,0x100,(nint)Keys.Enter,0);
        return control.PreProcessMessage(ref message);
    }
    static void RunDialogEnterTests(string temp)
    {
        Run("dialog Enter accepts named point text in both interface languages", () =>
        {
            foreach (string language in new[] { "en","ru" })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"enter-" + language + ".json")) { Language = language });
                using var host = new Form { Opacity = 0, ShowInTaskbar = false }; host.Show();
                Exception? error = null;
                using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                timer.Tick += (_, _) =>
                {
                    var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return;
                    timer.Stop();
                    try { var input = window.Content.Controls.OfType<TextBox>().Single(); input.Text = "uwkd"; Check(DialogEnter(input),"Enter is consumed by the dialog default action"); }
                    catch (Exception ex) { error = ex; window.Close(); }
                };
                timer.Start(); string? value = Dialogs.Input(host,l,"Add named point","ICAO:");
                if (error != null) throw error; Check(value == "uwkd","Enter returns the entered ICAO instead of cancelling");
            }
        });
        Run("dialog Enter preserves numeric validation and acknowledges its error", () =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"enter-number.json")));
            using var host = new Form { Opacity = 0, ShowInTaskbar = false }; host.Show();
            Exception? error = null; int stage = 0, ticks = 0;
            using var timer = new System.Windows.Forms.Timer { Interval = 30 };
            timer.Tick += (_, _) =>
            {
                var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return;
                try
                {
                    if (++ticks > 150) throw new Exception("numeric Enter workflow timed out");
                    if (stage == 0) { stage = 1; var input = window.Content.Controls.OfType<TextBox>().Single(); input.Text = "invalid"; DialogEnter(input); }
                    else if (stage == 1 && window.Text == l.T("Error")) { stage = 2; DialogEnter(window.Content.Controls.OfType<TextBox>().Single()); }
                    else if (stage == 2 && window.Text != l.T("Error")) { stage = 3; timer.Stop(); var input = window.Content.Controls.OfType<TextBox>().Single(); input.Text = "12,5"; DialogEnter(input); }
                }
                catch (Exception ex) { error = ex; timer.Stop(); foreach (var dialog in Application.OpenForms.OfType<DialogWindow>().ToArray()) dialog.Close(); }
            };
            timer.Start(); double? value = Dialogs.Number(host,l,"Width:","Width:",1);
            if (error != null) throw error; Check(stage == 3 && value == 12.5,"invalid Enter leaves the input open and valid Enter accepts it");
        });
        Run("dialog Enter submits custom primary actions and preserves multiline input", () =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"enter-multiline.json")));
            using var window = new DialogWindow(l,"Draw circle") { Opacity = 0, ShowInTaskbar = false };
            var field = window.Field("Radius:","100"); int submitted = 0; window.Buttons(() => submitted++,"Draw");
            var paths = new TextBox { Multiline = true, AcceptsReturn = true, Width = 200, Height = 60 };
            var text = new RichTextBox { Width = 200, Height = 60 }; window.Content.Controls.Add(paths); window.Content.Controls.Add(text); window.Show();
            Check(!DialogEnter(paths),"multiline TextBox keeps Enter as an input key"); SendDialogCharacter(paths.Handle,0x102,13,0);
            Check(paths.Text.Contains('\n') && submitted == 0,"multiline file lists insert a newline without applying the dialog");
            Check(!DialogEnter(text),"multiline RichTextBox keeps Enter as an input key"); SendDialogCharacter(text.Handle,0x100,(nint)Keys.Enter,0); SendDialogCharacter(text.Handle,0x102,13,0);
            Check(text.Text.Contains('\n') && submitted == 0,$"converter-style text input retains line breaks: {System.Text.Json.JsonSerializer.Serialize(text.Text)}, submissions {submitted}");
            ((Control)window.AcceptButton!).Enabled = false; DialogEnter(field); Check(submitted == 0,"disabled action cannot be submitted");
            ((Control)window.AcceptButton!).Enabled = true; Check(DialogEnter(field) && submitted == 1,"Enter invokes the same custom Draw action exactly once");
        });
        Run("dialog Enter finds next match without applying replace all", () =>
        {
            string path = Path.Combine(temp,"enter-find.geo"); const string source = "APRON;APRON;\n"; File.WriteAllText(path,source);
            using var main = new MainWindow(Path.Combine(temp,"enter-find.json")) { Opacity = 0, ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
            var flags = BindingFlags.NonPublic | BindingFlags.Instance; typeof(MainWindow).GetMethod("ShowFind",flags)!.Invoke(main,[true,false]);
            var window = (DialogWindow)typeof(MainWindow).GetField("findWindow",flags)!.GetValue(main)!;
            var inputs = window.Content.Controls.OfType<TextBox>().ToArray(); inputs[0].Text = "APRON"; inputs[1].Text = "CHANGED";
            DialogEnter(inputs[0]); Check(main.Editor.SelectionStart == 0 && main.Editor.SelectionLength == 5,"Enter selects the first match");
            DialogEnter(inputs[1]); Check(main.Editor.SelectionStart == 6 && main.Current.Text == source && !window.IsDisposed,"Enter in the replacement field searches instead of replacing the whole file");
        });
    }
}
