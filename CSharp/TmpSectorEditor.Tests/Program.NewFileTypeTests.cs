using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunNewFileTypeTests(string temp)
    {
        Run("new file types exclude legacy creation and validate filename extension and folder boundaries",() =>
        {
            var expected = Formats.Extensions.Where(ext => !Formats.Discouraged("file" + ext)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Check(SectorFileDialogs.Extensions.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(expected) && !SectorFileDialogs.Extensions.Contains(".txt") && !SectorFileDialogs.Extensions.Contains(".plf"),"creation excludes obsolete files while retaining other registered formats");
            Check(Formats.Extensions.Contains(".txt") && Formats.Extensions.Contains(".plf"),"legacy files can still be opened");
            string root = Path.Combine(temp,"new-paths"),sub = Path.Combine(root,"Include","UWWW"); Directory.CreateDirectory(sub);
            Check(SectorFileDialogs.TargetPath(root,"Include/UWWW","UWWW",".fir") == Path.Combine(sub,"UWWW.fir"),"selected type supplies the extension in a relative sector folder");
            Check(SectorFileDialogs.TargetPath(root,sub,"UWWW.FIR",".fir") == Path.Combine(sub,"UWWW.FIR"),"an explicit matching extension is kept without duplication");
            Check(SectorFileDialogs.TargetPath(root,sub,"UWWW.fir",".tfl") == Path.Combine(sub,"UWWW.tfl"),"changing the type replaces a current extension");
            foreach (var (folder,name,ext) in new[] { (".","old.txt",".geo"),(".","old.plf",".geo"),(".","wrong.exe",".geo"),(".","x",".txt"),(".","CON",".geo"),(".","../escape",".geo"),(".","bad.",".geo"),(".","",".geo"),("missing","x",".geo"),(root + "-other","x",".geo"),("..","x",".geo") })
            {
                bool rejected = false; try { SectorFileDialogs.TargetPath(root,folder,name,ext); } catch (FormatException) { rejected = true; }
                Check(rejected,"invalid creation request is rejected: " + folder + " / " + name + " / " + ext);
            }
            foreach (string language in new[] { "en","ru" })
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"new-labels-" + language + ".json")) { Language = language });
                Check(SectorFileDialogs.Caption(l,".fir") == (language == "ru" ? "Границы FIR (*.fir)" : "FIR boundaries (*.fir)"),"current types retain localized descriptions");
            }
        });
        Run("new file types built-in dialog creates FIR SID and TFL in the selected folder and supports Enter",() =>
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            foreach (var (language,extension) in new[] { ("en",".fir"),("ru",".sid"),("ru",".tfl") })
            {
                string root = Path.Combine(temp,"built-in-create-" + extension[1..]),sub = Path.Combine(root,"Include","UWWW"); Directory.CreateDirectory(sub);
                string sector = Path.Combine(root,"UWWW.isc"),settings = Path.Combine(temp,"built-in-create-" + extension[1..] + ".json");
                File.WriteAllText(sector,"[INFO]\n55\n37\n60\n40\n0\nUWWW;\n"); new Preferences(settings) { Autosave = false,Language = language }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(sector,true);
                AirDialog(() => typeof(MainWindow).GetMethod("CreateFileIn",flags)!.Invoke(main,[sub]),dialog =>
                {
                    var name = AirInput<TextBox>(dialog,"new-file-name"); var type = AirInput<ComboBox>(dialog,"new-file-type");
                    Check(dialog.Text == main.L.T("Create file") && AirInput<TextBox>(dialog,"new-file-root").ReadOnly,"creation uses the application's localized dialog");
                    Check(AirInput<TreeView>(dialog,"new-file-folders").SelectedNode?.Tag as string == sub && AirInput<TextBox>(dialog,"new-file-folder").Text == Path.GetRelativePath(root,sub),"the selected project folder is already selected in the embedded tree");
                    Check(type.Items.Count == SectorFileDialogs.Extensions.Count && !type.Items.Cast<string>().Any(item => item.Contains("*.txt") || item.Contains("*.plf")),"no legacy formats are offered");
                    Check(IsInteractiveWindowEnabled(main.Handle),"editor stays enabled underneath the creation dialog");
                    name.Text = "UWWW.fir"; Check(type.SelectedIndex == SectorFileDialogs.Extensions.ToList().IndexOf(".fir"),"typing a current extension selects its type");
                    type.SelectedIndex = SectorFileDialogs.Extensions.ToList().IndexOf(extension);
                    Check(name.Text == "UWWW" + extension && AirInput<Label>(dialog,"new-file-preview").Text == Path.Combine(sub,"UWWW" + extension),"changing the type updates the suffix and full path without duplication");
                    Check(AirInput<Label>(dialog,"new-file-error").Text.Length == 0 && ((Control)dialog.AcceptButton!).Enabled,"valid requests can be created");
                    AirCapture(dialog,Path.Combine(temp,"built-in-create-" + language + extension + ".png"));
                    if (extension == ".fir") Check((bool)typeof(DialogWindow).GetMethod("ProcessDialogKey",flags)!.Invoke(dialog,[Keys.Enter])!,"Enter activates Create from a single-line input");
                    else ((Button)dialog.AcceptButton!).PerformClick();
                });
                string target = Path.Combine(sub,"UWWW" + extension);
                Check(File.Exists(target) && new FileInfo(target).Length == 0 && main.Current.Path == target,"the created file opens directly in the editor");
                var nodes = (Dictionary<string,TreeNode>)typeof(MainWindow).GetField("treeNodesByPath",flags)!.GetValue(main)!;
                Check(nodes.ContainsKey(target),"new file appears in the project tree");
            }
        });
        Run("new file types built-in validation blocks legacy names collisions and invalid folders while Cancel preserves edits",() =>
        {
            string root = Path.Combine(temp,"built-in-validation"); Directory.CreateDirectory(root);
            string original = Path.Combine(root,"original.geo"),existing = Path.Combine(root,"exists.geo"),settings = Path.Combine(temp,"built-in-validation.json");
            const string text = "55;37;56;38;APRON;\n"; File.WriteAllText(original,text); File.WriteAllText(existing,"keep me"); new Preferences(settings) { Autosave = false,Language = "ru" }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(original);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            AirDialog(() => typeof(MainWindow).GetMethod("CreateFile",flags)!.Invoke(main,null),dialog =>
            {
                var name = AirInput<TextBox>(dialog,"new-file-name"); var folder = AirInput<TextBox>(dialog,"new-file-folder"); var error = AirInput<Label>(dialog,"new-file-error");
                foreach (string invalid in new[] { "old.txt","old.plf","bad.exe","CON","../escape","exists.geo" })
                { name.Text = invalid; Check(!((Control)dialog.AcceptButton!).Enabled && error.Text.Length > 0,"invalid name or existing file cannot be created: " + invalid); }
                name.Text = "fresh"; folder.Text = "missing"; Check(!((Control)dialog.AcceptButton!).Enabled,"missing folders are not silently created");
                folder.Text = ".."; Check(!((Control)dialog.AcceptButton!).Enabled,"creation stays inside the selected sector");
                folder.Text = "."; Check(((Control)dialog.AcceptButton!).Enabled,"returning to a valid folder restores creation");
                File.WriteAllText(Path.Combine(root,"fresh.geo"),"race content"); ((Button)dialog.AcceptButton!).PerformClick();
                Check(!dialog.IsDisposed && error.Text == main.L.T("A file or folder with this name already exists.") && File.ReadAllText(Path.Combine(root,"fresh.geo")) == "race content","a file created after preview is never overwritten");
                main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "// editing beneath dialog\n";
                Check(IsInteractiveWindowEnabled(main.Handle),"editor input remains possible"); ((Button)dialog.CancelButton!).PerformClick();
            });
            Check(main.Current.Path == original && main.Current.Text == text + "// editing beneath dialog\n" && File.ReadAllText(original) == text && File.ReadAllText(existing) == "keep me","Cancel preserves the original file and edits made beneath the dialog");
        });
        Run("new file types built-in creation remains pinned to its sector when another sector opens",() =>
        {
            string first = Path.Combine(temp,"new-sector-one"),second = Path.Combine(temp,"new-sector-two"); Directory.CreateDirectory(first); Directory.CreateDirectory(second);
            string one = Path.Combine(first,"one.isc"),two = Path.Combine(second,"two.isc"),settings = Path.Combine(temp,"new-sector-change.json"); File.WriteAllText(one,"[INFO]\n"); File.WriteAllText(two,"[INFO]\n"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(one,true);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            AirDialog(() => typeof(MainWindow).GetMethod("CreateFile",flags)!.Invoke(main,null),dialog =>
            {
                AirInput<TextBox>(dialog,"new-file-name").Text = "pinned"; main.OpenFile(two,true); ((Button)dialog.AcceptButton!).PerformClick();
                Check(!dialog.IsDisposed && AirInput<Label>(dialog,"new-file-error").Text == main.L.T("The active sector changed. Reopen Create file."),"switching sectors cannot redirect pending file creation");
                ((Button)dialog.CancelButton!).PerformClick();
            });
            Check(main.Current.Path == two && !File.Exists(Path.Combine(first,"pinned.geo")) && !File.Exists(Path.Combine(second,"pinned.geo")),"neither sector receives a stale creation request");
        });
        Run("new file types closing creation during an outstanding save prompt cancels the pending file",() =>
        {
            string root = Path.Combine(temp,"new-file-cancel-guard"); Directory.CreateDirectory(root);
            string source = Path.Combine(root,"source.geo"),target = Path.Combine(root,"cancelled.geo"),settings = Path.Combine(temp,"new-file-cancel-guard.json");
            File.WriteAllText(source,"55;37;56;38;APRON;\n"); new Preferences(settings) { Autosave = false,Language = "en" }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(source); main.Editor.AppendText("// dirty\n");
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            AirDialog(() => typeof(MainWindow).GetMethod("CreateFile",flags)!.Invoke(main,null),creator =>
            {
                AirInput<TextBox>(creator,"new-file-name").Text = "cancelled";
                AirDialog(() => ((Button)creator.AcceptButton!).PerformClick(),prompt =>
                {
                    creator.Close(); AirInputs(prompt).OfType<Button>().Single(button => button.Text == "No").PerformClick();
                });
            });
            Check(!File.Exists(target) && main.Current.Path == source,"closing creation cannot create a file after a delayed confirmation returns");
        });
    }
}
