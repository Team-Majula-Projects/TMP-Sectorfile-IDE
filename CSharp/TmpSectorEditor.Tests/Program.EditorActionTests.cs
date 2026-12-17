using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunEditorActionTests(string temp)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        void Invoke(MainWindow main, string method, params object[] args) => typeof(MainWindow).GetMethod(method,flags)!.Invoke(main,args);
        void Settle(MainWindow main)
        {
            var timer = (System.Windows.Forms.Timer)typeof(MainWindow).GetField("refreshTimer",flags)!.GetValue(main)!;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                Application.DoEvents();
                if (!timer.Enabled && !(bool)typeof(MainWindow).GetField("analysisRunning",flags)!.GetValue(main)!) return;
                Thread.Sleep(5);
            } while (watch.ElapsedMilliseconds < 5000);
            Check(false,"editor analysis completes");
        }
        Run("Ctrl slash comments current or selected lines and preserves undo", () =>
        {
            string folder = Path.Combine(temp,"comment-shortcut"); Directory.CreateDirectory(folder);
            string path = Path.Combine(folder,"lines.geo"), settings = Path.Combine(folder,"settings.json");
            const string first = "  55;37;56;38;APRON;\n", second = "\t56;38;57;39;APRON;\n", third = "57;39;58;40;APRON;\n";
            string original = first + second + third; File.WriteAllText(path,original); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(path); main.Editor.Focus();
            Check(main.Editor.ContainsFocus,"shortcut is routed from the text editor");
            void Press()
            {
                object[] args = [Message.Create(main.Editor.Handle,0x100,(nint)Keys.OemQuestion,0),Keys.Control | Keys.OemQuestion];
                Check((bool)typeof(MainWindow).GetMethod("ProcessCmdKey",flags)!.Invoke(main,args)!,"Ctrl+/ is consumed before native text input");
            }
            main.Editor.Select(3,0); Press();
            Check(main.Current.Text == "  //" + first[2..] + second + third,"caret comments only its line and retains indentation");
            Press(); Check(main.Current.Text == original,"same shortcut removes the line comment");
            main.Editor.Select(0,first.Length + second.Length); Press();
            string commented = "  //" + first[2..] + "\t//" + second[1..] + third;
            Check(main.Current.Text == commented,"selected lines are commented while the following boundary line is untouched");
            Press(); Check(main.Current.Text == original,"repeated shortcut uncomments the selected lines");
            Invoke(main,"Undo",false); Check(main.Current.Text == commented,"uncomment is one undo step");
            Invoke(main,"Undo",true); Check(main.Current.Text == original,"redo restores the original uncommented lines");
            foreach (string language in new[] { "en","ru" })
            {
                main.L.Switch(language);
                using var menu = (ContextMenuStrip)typeof(MainWindow).GetMethod("EditCommands",flags)!.Invoke(main,null)!;
                var item = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == main.L.T("Toggle line comments"));
                Check(item.ShortcutKeys == (Keys.Control | Keys.OemQuestion) && item.ShortcutKeyDisplayString == "Ctrl+/","menu advertises the English slash shortcut in " + language);
            }
            Check(File.ReadAllText(path) == original,"shortcut does not save manual edits without a save action");
        });
        Run("layer mode dropdown affects only its row and preserves other selected layers", () =>
        {
            string folder = Path.Combine(temp,"layer-mode-rows"); Directory.CreateDirectory(folder);
            string one = Path.Combine(folder,"one.geo"), two = Path.Combine(folder,"two.geo"), text = "55;37;56;38;APRON;\n56;38;57;39;APRON;\n";
            File.WriteAllText(one,text); File.WriteAllText(two,text);
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(one); var first = main.Current; main.OpenFile(two); var second = main.Current; Application.DoEvents();
            var layers = (ListView)typeof(MainWindow).GetField("layers",flags)!.GetValue(main)!;
            var items = layers.Items.Cast<ListViewItem>().ToArray(); foreach (var item in items) item.Selected = true;
            var cached = second.Geometry;
            void Choose(string code)
            {
                using var menu = (ContextMenuStrip)typeof(MainWindow).GetMethod("LayerModeMenu",flags)!.Invoke(main,[first])!;
                menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Tag as string == code).PerformClick();
            }
            Choose("points"); Settle(main);
            Check(first.Mode == "points" && first.Geometry!.Count == 4 && first.Geometry.All(s => s.Vertices.Count == 1),"selected row renders as points");
            Check(second.Mode == "lines" && ReferenceEquals(cached,second.Geometry),"other selected row keeps its mode and parsed geometry");
            Check(items.SequenceEqual(layers.Items.Cast<ListViewItem>()) && items.All(i => i.Selected && i.Checked),"row objects selection and visibility survive the change");
            Choose("polygon"); Settle(main);
            Check(first.Geometry!.Count == 1 && first.Geometry[0].Polygon && first.Geometry[0].Vertices.Count == 3,"polygon mode joins connected GEO edges into a filled contour");
            Choose("auto"); Settle(main);
            Check(first.Geometry!.Count == 2 && first.Geometry.All(s => !s.Polygon && s.Vertices.Count == 2),"auto restores the native format interpretation");
            const string polygonText = "STATIC;<APRON>;1;<APRON>;\n55;37;\n56;38;\n57;39;\n";
            Check(Geometry.Parse(polygonText,"shape.tfl",mode:"lines").All(s => !s.Polygon) && Geometry.Parse(polygonText,"shape.tfl").All(s => s.Polygon),"explicit lines mode opens TFL contours while auto retains polygons");
            Choose("none"); Choose("polygon"); Choose("points"); Settle(main);
            Check(first.Mode == "points" && first.Geometry!.All(s => s.Vertices.Count == 1),"obsolete background mode changes cannot replace the latest choice");
            Choose("none"); Settle(main);
            Check(!main.Map.Scene().Any(p => p.Doc == first) && main.Map.Scene().Any(p => p.Doc == second) && first.Visible,"none hides only this layer without changing its visibility checkbox");
            main.L.Switch("ru");
            using var russian = (ContextMenuStrip)typeof(MainWindow).GetMethod("LayerModeMenu",flags)!.Invoke(main,[first])!;
            Check(russian.Items.OfType<ToolStripMenuItem>().Single(i => i.Checked).Text == "Не показывать" && layers.Items.Cast<ListViewItem>().Single(i => i.Tag == first).SubItems[1].Text == "Не показывать","picker and row use the selected interface language");
            Check(File.ReadAllText(one) == text && File.ReadAllText(two) == text && !first.Dirty && !second.Dirty,"display mode changes do not edit source files");
        });
        Run("quick fix all semicolons scopes current file preserves comments selection and one undo", () =>
        {
            string folder = Path.Combine(temp,"quick-fix-current"); Directory.CreateDirectory(folder);
            string path = Path.Combine(folder,"current.geo"), otherPath = Path.Combine(folder,"other.geo"), settings = Path.Combine(folder,"settings.json");
            const string original = "// Шапка\n55;37;56;38;APRON   // комментарий\n\n; заметка\n55;37;56;38;APRON;\n95;37;56;38;APRON\n";
            const string expected = "// Шапка\n55;37;56;38;APRON;   // комментарий\n\n; заметка\n55;37;56;38;APRON;\n95;37;56;38;APRON;\n";
            const string otherText = "55;37;56;38;APRON\n56;38;57;39;APRON\n";
            File.WriteAllText(path,original.Replace("\n","\r\n")); File.WriteAllText(otherPath,otherText);
            new Preferences(settings) { Autosave = false, Language = "ru" }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show();
            var counter = (Button)typeof(MainWindow).GetField("fileProblemCounter",flags)!.GetValue(main)!;
            Check(!counter.Visible,"empty editor has no file error indicator");
            main.OpenFile(otherPath); var other = main.Current; main.OpenFile(path); var current = main.Current;
            Check(counter.Text == "⚠ 3","counter includes both missing semicolons and the separate range error");
            int caret = original.IndexOf("95;37",StringComparison.Ordinal); main.Editor.Select(caret,5);
            void OpenProblems(bool apply)
            {
                bool found = false, enabled = false, singleAction = false; int ticks = 0;
                IEnumerable<Control> Descendants(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));
                using var click = new System.Windows.Forms.Timer { Interval = 30 };
                click.Tick += (_, _) =>
                {
                    var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault();
                    if (++ticks > 100) { click.Stop(); dialog?.Close(); return; }
                    var button = dialog == null ? null : Descendants(dialog).OfType<Button>().FirstOrDefault(b => b.Tag as string == "Quick fix all semicolons");
                    if (button == null) return;
                    singleAction = Descendants(dialog!).OfType<Button>().Count(b => b.Tag as string is "Quick fix all semicolons" or "Fix automatically") == 1;
                    found = true; enabled = button.Enabled; click.Stop();
                    using var bitmap = new Bitmap(dialog!.Width,dialog.Height); dialog.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                    bitmap.Save(Path.Combine(temp,"file-problems-quick-fix.png"));
                    if (apply) button.PerformClick(); else dialog.Close();
                };
                click.Start(); counter.PerformClick();
                Check(found && enabled == apply && singleAction,"counter opens the error list with only one semicolon-fix action, enabled when relevant");
            }
            Check(!main.Editor.ContextMenuStrip!.Items.OfType<ToolStripMenuItem>().Any(i => i.Text == main.L.T("Quick fix all semicolons")),"quick fix is offered only in the error list");
            OpenProblems(true);
            Check(current.Text == expected && main.Editor.Text == expected,"all and only diagnosed missing semicolons are inserted before comments");
            Check(main.Editor.SelectionStart == caret + 1 && main.Editor.SelectedText == "95;37","selection follows insertions without changing selected source");
            Check(other.Text == otherText && File.ReadAllText(otherPath) == otherText && File.ReadAllText(path) == original.Replace("\n","\r\n"),"other files and manual-save disk contents stay untouched");
            Settle(main); Check(counter.Text == "⚠ 1","counter removes fixed errors and retains the unrelated coordinate error");
            OpenProblems(false);
            Invoke(main,"Undo",false); Check(current.Text == original,"one undo restores every inserted semicolon");
            Invoke(main,"Undo",true); Check(current.Text == expected,"one redo reapplies the whole fix");
            main.Save(); Check(File.ReadAllText(path) == expected.Replace("\n","\r\n") && File.ReadAllText(main.Current.LastBackupPath!) == original.Replace("\n","\r\n") && !File.Exists(path + ".bak"),"normal save keeps original CRLF and central backup");
            Invoke(main,"SwitchDocument",other); Check(counter.Text == "⚠ 2","counter follows the newly selected file");
        });
        Run("quick fix waits for current text analysis and cancels on document switch", () =>
        {
            string folder = Path.Combine(temp,"quick-fix-pending"); Directory.CreateDirectory(folder);
            string firstPath = Path.Combine(folder,"first.geo"), secondPath = Path.Combine(folder,"second.geo");
            File.WriteAllText(firstPath,"55;37;56;38;APRON;\n"); File.WriteAllText(secondPath,"54;36;55;37;APRON;\n");
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(firstPath); var first = main.Current; main.OpenFile(secondPath); var second = main.Current; Invoke(main,"SwitchDocument",first);
            main.Editor.AppendText("55;37;56;38;APRON\n"); Invoke(main,"QuickFixCurrentFile"); Settle(main);
            Check(first.Text.EndsWith("55;37;56;38;APRON;\n") && first.Text.AsSpan().Count(';') == 10,"pending quick fix uses fresh diagnostics after typing");
            main.Editor.AppendText("56;38;57;39;APRON\n"); string pending = first.Text;
            Invoke(main,"QuickFixCurrentFile"); Invoke(main,"SwitchDocument",second); Settle(main);
            Check(first.Text == pending && second.Text == "54;36;55;37;APRON;\n" && main.Current == second,"switching files cancels the pending fix without applying it elsewhere");
        });
    }
}
