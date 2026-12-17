using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunSectionDuplicateTests(string temp)
    {
        Run("section duplicates parse valid headers and report precise errors ignoring comments and case",() =>
        {
            foreach (string newline in new[] { "\n","\r\n" })
            {
                string text = string.Join(newline,new[] { "\t[Info] // original","// [INFO]",";[INFO]","F;[INFO]","  [ info ] // duplicate","[AIRSPACE HIGH]","[airspace high]","[INFO","[INFO];" });
                var headers = IscSections.Headers(text);
                Check(headers.Select(header => header.Line).SequenceEqual(new[] { 1,5,6,7 }),"only complete standalone headers count as declarations");
                Check(headers[0].Name == "INFO" && headers[1].Name == "INFO" && headers[1].Column == 2 && text.Substring(headers[1].Offset,headers[1].Length) == "[ info ]","names are normalized and source spans exclude indentation and comments");
                var duplicates = Diagnostics.Check("x.isc",text).Where(problem => problem.Message.StartsWith("Duplicate section",StringComparison.Ordinal)).ToArray();
                Check(duplicates.Length == 2 && duplicates.All(problem => !problem.Warning),"repeated tags are errors, including case and surrounding whitespace variants");
                Check(duplicates[0] is { Line:5,Column:2,Length:8 } && duplicates[0].Message == "Duplicate section [INFO]; first declared on line 1","error highlights exactly the repeated header and identifies its first declaration");
                Check(duplicates[1].Line == 7 && duplicates[1].Message.EndsWith("line 6",StringComparison.Ordinal),"multiword section duplicates have the right source line");
                var fixedText = text.Replace("  [ info ] // duplicate","[DEFINE]",StringComparison.Ordinal).Replace("[airspace high]","[AIRSPACE LOW]",StringComparison.Ordinal);
                Check(!Diagnostics.Check("x.isc",fixedText).Any(problem => problem.Message.StartsWith("Duplicate section",StringComparison.Ordinal)),"replacing duplicate headers clears the error");
            }
            string large = "[INFO]\n" + string.Concat(Enumerable.Repeat("N055.30.00.000;E037.30.00.000;N055.31.00.000;E037.31.00.000;APRON;\n",50000)) + "[GEO]\n";
            long before = GC.GetAllocatedBytesForCurrentThread(); var indexed = IscSections.Headers(large); long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(indexed.Count == 2 && allocated < 65536,"completion scans large files without allocating a copy of every coordinate row");
        });
        Run("section duplicates unavailable suggestions are yellow labelled and blocked for Tab Enter and clicks",() =>
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            bool Key(MainWindow main,Keys key)
            {
                object[] args = [Message.Create(main.Editor.Handle,0x100,(nint)key,0),key];
                return (bool)typeof(MainWindow).GetMethod("ProcessCmdKey",flags)!.Invoke(main,args)!;
            }
            void Refresh(MainWindow main) => typeof(MainWindow).GetMethod("UpdateColorCompletion",flags)!.Invoke(main,null);
            foreach (string language in new[] { "en","ru" })
            {
                string path = Path.Combine(temp,"used-section-" + language + ".isc"),settings = Path.Combine(temp,"used-section-" + language + ".json");
                const string initial = "[INFO]\n55\n37\n60\n40\n0\n[GEO]\n"; File.WriteAllText(path,initial); new Preferences(settings) { Autosave = false,Language = language }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false,Size = new(1440,900) }; main.Show(); main.OpenFile(path,true);
                var popup = (ListBox)typeof(MainWindow).GetField("colorCompletion",flags)!.GetValue(main)!;
                main.Editor.Focus(); main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "["; Application.DoEvents();
                Check(popup.Visible && popup.SelectedItem as string == "[COLORSCHEME]","the first selectable suggestion skips existing INFO");
                string original = main.Current.Text;
                popup.SelectedItem = "[INFO]";
                Check(Key(main,Keys.Tab) && main.Current.Text == original && popup.Visible && main.Editor.Focused,"Tab cannot insert a used section");
                Check(Key(main,Keys.Enter) && main.Current.Text == original && popup.Visible,"Enter cannot insert it or create a newline");
                popup.TopIndex = 0; popup.SelectedItem = "[COLORSCHEME]";
                typeof(Control).GetMethod("OnMouseClick",flags)!.Invoke(popup,[new MouseEventArgs(MouseButtons.Left,1,8,popup.ItemHeight / 2,0)]);
                Check(main.Current.Text == original && popup.Visible && main.Editor.Focused,"clicking a disabled row cannot accept another currently selected suggestion");
                popup.SelectedItem = "[INFO]";
                typeof(MainWindow).GetMethod("SectionCompletionHint",flags)!.Invoke(main,[popup,new MouseEventArgs(MouseButtons.None,0,8,popup.ItemHeight / 2,0)]);
                var tips = (ToolTip)typeof(MainWindow).GetField("tooltips",flags)!.GetValue(main)!;
                Check(tips.GetToolTip(popup)?.Contains(string.Format(main.L.T("Already installed on line {0}."),1),StringComparison.Ordinal) == true,"occupied status is localized and identifies the original line");
                using (var bitmap = new Bitmap(popup.Width,popup.Height))
                {
                    popup.DrawToBitmap(bitmap,popup.ClientRectangle); bitmap.Save(Path.Combine(temp,"used-section-" + language + ".png"));
                    Check(Enumerable.Range(0,popup.Width).Any(x => Enumerable.Range(0,popup.ItemHeight).Any(y => bitmap.GetPixel(x,y).ToArgb() == Color.Gold.ToArgb())),"used headers are visibly yellow");
                }
                Check(Key(main,Keys.Down) && popup.SelectedItem as string == "[COLORSCHEME]","arrow navigation skips unavailable entries");
                Check(Key(main,Keys.Up) && popup.SelectedItem as string == "[COLORSCHEME]","navigation cannot select the unavailable first row");
                main.ApplyText(main.Current,initial + "[inf"); main.Editor.Select(main.Editor.TextLength,0); Refresh(main);
                Check(popup.Items.Count == 1 && popup.SelectedIndex == -1 && Key(main,Keys.Tab) && main.Current.Text == initial + "[inf","a prefix containing only a used section has no selectable item");
                main.ApplyText(main.Current,initial); main.Editor.Select(2,0); Refresh(main);
                Check(popup.Visible && popup.SelectedItem as string == "[INFO]" && Key(main,Keys.Tab) && main.Current.Text == initial,"editing the only INFO header does not block itself");
                string other = Path.Combine(temp,"other-used-" + language + ".isc"); File.WriteAllText(other,"[INFO]\n"); main.Project.Open(other);
                main.ApplyText(main.Current,"[GEO]\n["); main.Editor.Select(main.Editor.TextLength,0); Refresh(main);
                Check(popup.SelectedItem as string == "[INFO]" && Key(main,Keys.Enter) && main.Current.Text == "[GEO]\n[INFO]","removing the declaration unlocks it and other ISC documents do not block it");
                Check(File.ReadAllText(path) == initial,"all completion checks leave disk contents unchanged");
            }
        });
        Run("section duplicates manual typing appears in live error count and clears after undo",() =>
        {
            string path = Path.Combine(temp,"duplicate-error.isc"),settings = Path.Combine(temp,"duplicate-error.json");
            const string initial = "[INFO]\n55\n37\n60\n40\n0\n"; File.WriteAllText(path,initial); new Preferences(settings) { Autosave = false,Language = "ru" }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path,true);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            List<Problem>? Problems() => (List<Problem>?)typeof(MainWindow).GetMethod("CurrentProblems",flags)!.Invoke(main,null);
            main.Editor.Focus(); main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "  [info] // manually typed";
            MapPumpUntil(() => Problems()?.Any(problem => problem.Message.StartsWith("Duplicate section",StringComparison.Ordinal)) == true,"manually typed duplicates are reported by background analysis");
            var duplicate = Problems()!.Single(problem => problem.Message.StartsWith("Duplicate section",StringComparison.Ordinal));
            Check(!duplicate.Warning && duplicate.Column == 2 && duplicate.Length == 6 && main.L.T(duplicate.Message) == "Повторная секция [INFO]; впервые объявлена в строке 1","live error is localized and covers only the duplicate header");
            var counter = (Button)typeof(MainWindow).GetField("fileProblemCounter",flags)!.GetValue(main)!;
            Check(counter.Text == "⚠ 1","the editor error counter includes the duplicate");
            main.Editor.Select(initial.Length + 3,1);
            Check(main.Editor.SelectionColor.ToArgb() == Color.Salmon.ToArgb(),"the repeated header is visibly highlighted as an error");
            typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[false]);
            MapPumpUntil(() => Problems() is {} issues && !issues.Any(problem => problem.Message.StartsWith("Duplicate section",StringComparison.Ordinal)),"undo clears the duplicate diagnostic");
            Check(main.Current.Text == initial && counter.Text == "✓ 0","text and error count return to their original state");
        });
    }
}
