using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint = "SendMessageW")]
    static extern nint SendScrollTestMessage(nint window, int message, nint wParam, nint lParam);
    static void RunEditorPerformanceRegressionTests(string temp)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        void WaitForAnalysis(MainWindow main)
        {
            var timer = (System.Windows.Forms.Timer)typeof(MainWindow).GetField("refreshTimer",flags)!.GetValue(main)!;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                Application.DoEvents();
                if (!timer.Enabled && !(bool)typeof(MainWindow).GetField("analysisRunning",flags)!.GetValue(main)!) return;
                Thread.Sleep(5);
            } while (watch.ElapsedMilliseconds < 5000);
            Check(false,"background analysis completes after tab closure");
        }
        Run("streamed rows preserve CRLF offsets and trailing empty rows", () =>
        {
            var rows = Geometry.Rows("a\r\nб\n\n").ToArray();
            Check(rows.Length == 4 && rows[1] == ("б", 2, 3) && rows[3] == ("", 4, 6), "original source positions");
            string large = string.Concat(Enumerable.Repeat("line\n", 100000));
            long before = GC.GetAllocatedBytesForCurrentThread();
            Check(Geometry.Rows(large).First().Text == "line", "first row");
            Check(GC.GetAllocatedBytesForCurrentThread() - before < 10000, "reading one row does not split the whole file");
        });
        Run("symbol cache preserves geometry and invalidates actual dependencies", () =>
        {
            var project = new SectorProject();
            Document Add(string name, string text) { var d = new Document { Text = text }; d.Relocate(Path.Combine(temp, name)); project.Documents[d.Path!] = d; return d; }
            var fixes = Add("perf.fix", "REF;55;37;\n");
            var colors = Add("perf.def", "CUSTOM;#123456;\n");
            Add("perf-define.geo", "[DEFINE]\nIN_GEOMETRY;#112233;\n");
            var geo = Add("perf.geo", "REF;REF;56;38;CUSTOM;\n");
            project.RefreshSymbols(); var geometry = project.Shapes(geo);
            Check(project.Colors["IN_GEOMETRY"] == "#112233", "DEFINE remains supported in geometry files");
            project.RefreshSymbols(); Check(ReferenceEquals(geometry, project.Shapes(geo)), "unchanged refresh reuses geometry");
            colors.Text = "CUSTOM;#654321;\n"; project.RefreshSymbols();
            Check(project.Colors["CUSTOM"] == "#654321" && ReferenceEquals(geometry, project.Shapes(geo)), "color updates repaint without reparsing vertices");
            fixes.Text = "REF;54;36;\n"; project.RefreshSymbols();
            Check(!ReferenceEquals(geometry, project.Shapes(geo)) && project.Shapes(geo)[0].Vertices[0].Point == new GeoPoint(36,54), "reference changes update dependent geometry");
            project.Documents.Remove(colors.Path!); project.RefreshSymbols(); Check(!project.Colors.ContainsKey("CUSTOM"), "deleted symbols disappear");
        });
        Run("background snapshots reject stale edits and preserve layer visibility", () =>
        {
            var project = new SectorProject(); var doc = new Document { Text = "55;37;56;38;APRON;\n" };
            doc.Relocate(Path.Combine(temp, "snapshot.geo")); project.Documents[doc.Path!] = doc; project.RefreshSymbols();
            var stale = project.CreateSnapshot(); stale.Shapes(stale.Documents[doc.Path!]); doc.Text += "// edit\n";
            Check(!project.TryApplySnapshot(stale), "stale text rejected");
            var fresh = project.CreateSnapshot(); fresh.RefreshSymbols(); fresh.Shapes(fresh.Documents[doc.Path!]); doc.Visible = false;
            Check(project.TryApplySnapshot(fresh) && !doc.Visible && ReferenceEquals(doc.Geometry, fresh.Documents[doc.Path!].Geometry), "geometry adopted without restoring old visibility");
            var scheme = project.CreateSnapshot(); project.Scheme["APRON"] = "#123456";
            Check(!project.TryApplySnapshot(scheme), "changed color scheme rejected");
        });
        Run("native editor positions and pooled text match Unicode LF and CRLF", () =>
        {
            using var editor = new SectorTextBox(); editor.CreateControl();
            foreach (string text in new[] { "a\nb\n", "a\r\nб\r\n", "Текст 😀\t{}\\\n\nend", "" })
            {
                editor.Text = text; var standard = (RichTextBox)editor;
                Check(editor.GetDocumentText() == standard.Text.Replace("\r\n", "\n"), "text round trip");
                Check(editor.TextLength == standard.TextLength, "native UTF-16 length");
                for (int i = 0; i <= editor.TextLength; i++)
                {
                    editor.Select(i, Math.Min(2, editor.TextLength - i));
                    Check(editor.SelectionStart == standard.SelectionStart && editor.SelectionLength == standard.SelectionLength, "selection offsets");
                    Check(editor.GetLineFromCharIndex(i) == standard.GetLineFromCharIndex(i), "line from character");
                }
            }
        });
        Run("batched highlighting preserves exact text caret and undo redo", () =>
        {
            string path = Path.Combine(temp, "highlight-roundtrip.geo");
            string text = "// Кириллица 😀\t{RTF} \\ путь\n\n55.5;37.5;56;38;#000000;\n// конец";
            File.WriteAllText(path, text);
            string settings = Path.Combine(temp,"highlight-roundtrip-settings.json"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(path); Application.DoEvents();
            main.Editor.Select(4, 6);
            for (int i = 0; i < 3; i++) typeof(MainWindow).GetMethod("RefreshDocument", flags)!.Invoke(main, null);
            Check(main.Editor.Text == text && main.Current.Text == text && !main.Current.Dirty, "highlighting preserves Unicode, tabs, braces, blank lines and EOF");
            Check(main.Editor.SelectionStart == 4 && main.Editor.SelectionLength == 6, "selection preserved");
            main.Editor.Select(main.Editor.TextLength, 0); main.Editor.SelectedText = "!";
            typeof(MainWindow).GetMethod("HighlightVisible", flags)!.Invoke(main, null);
            Check(main.Editor.Text == text + "!" && main.Current.Text == text + "!", "edit still synchronized after formatting");
            typeof(MainWindow).GetMethod("Undo", flags)!.Invoke(main, [false]);
            Check(main.Current.Text == text && main.Editor.Text == text, "undo ignores formatting");
            typeof(MainWindow).GetMethod("Undo", flags)!.Invoke(main, [true]);
            Check(main.Current.Text == text + "!" && main.Editor.Text == text + "!", "redo ignores formatting");
        });
        Run("syntax colours update during continuous scrolling without changing edits or viewport", () =>
        {
            string path = Path.Combine(temp,"continuous-scroll.geo"), settings = Path.Combine(temp,"continuous-scroll-settings.json");
            const string row = "55.5;37.5;55.501;37.501;#12AB34;\n";
            string original = string.Concat(Enumerable.Repeat(row,12000)); File.WriteAllText(path,original);
            new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(path);
            main.Editor.AppendText("// unsaved\n"); main.Editor.Select(5,3); main.Editor.ScrollToCaret(); WaitForAnalysis(main);
            string edited = main.Current.Text;
            var field = typeof(MainWindow).GetField("highlighted",flags)!;
            (Document?,string?,List<Problem>?,int,int) HighlightRange() => ((Document?,string?,List<Problem>?,int,int))field.GetValue(main)!;
            int previous = HighlightRange().Item4, updates = 0, steps = 0; var durations = new List<double>();
            SendScrollTestMessage(main.Editor.Handle,0xB6 /* EM_LINESCROLL */,0,200);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 450)
            {
                var step = System.Diagnostics.Stopwatch.StartNew();
                SendScrollTestMessage(main.Editor.Handle,0x115 /* WM_VSCROLL */,3 /* SB_PAGEDOWN */,0);
                steps++;
                Application.DoEvents(); var range = HighlightRange();
                if (range.Item4 != previous) { previous = range.Item4; updates++; durations.Add(step.Elapsed.TotalMilliseconds); }
                Thread.Sleep(8);
            }
            int top = (int)SendScrollTestMessage(main.Editor.Handle,0xCE /* EM_GETFIRSTVISIBLELINE */,0,0);
            var pending = (System.Windows.Forms.Timer)typeof(MainWindow).GetField("viewportHighlightTimer",flags)!.GetValue(main)!;
            durations.Sort();
            Console.WriteLine($"Continuous scroll: {steps} page steps; {updates} highlight updates; maximum pump {durations.DefaultIfEmpty().Max():F1} ms");
            Check(updates >= 2,"new viewports are coloured repeatedly before scrolling stops");
            watch.Restart(); while (pending.Enabled && watch.ElapsedMilliseconds < 1000) { Application.DoEvents(); Thread.Sleep(5); }
            Check(top > 200 && (int)SendScrollTestMessage(main.Editor.Handle,0xCE,0,0) == top,"formatting preserves the native scroll position");
            Check(main.Editor.SelectionStart == 5 && main.Editor.SelectionLength == 3,"scroll highlighting preserves the caret and selection");
            int start = main.Editor.GetFirstCharIndexFromLine(top); main.Editor.Select(start,4);
            Check(main.Editor.SelectionColor.ToArgb() == Theme.Number.ToArgb(),"newly visible coordinates have syntax colours");
            main.Editor.Select(start + row.IndexOf('#'),7);
            Check(main.Editor.SelectionColor.ToArgb() == Color.FromArgb(18,171,52).ToArgb(),"HEX colour previews are also applied during scrolling");
            Check(ReferenceEquals(main.Current.Text,edited) && main.Editor.GetDocumentText() == edited && main.Current.Dirty,"formatting preserves unsaved document text");
            SendScrollTestMessage(main.Editor.Handle,0x115,3,0); watch.Restart();
            typeof(MainWindow).GetMethod("HighlightVisible",flags)!.Invoke(main,null);
            Console.WriteLine($"Uncached viewport highlight: {watch.Elapsed.TotalMilliseconds:F1} ms");
            SendScrollTestMessage(main.Editor.Handle,0xB6,0,-12); watch.Restart();
            typeof(MainWindow).GetMethod("HighlightVisible",flags)!.Invoke(main,null);
            Console.WriteLine($"Overlapping reverse scroll highlight: {watch.Elapsed.TotalMilliseconds:F1} ms");
            int reverseTop = (int)SendScrollTestMessage(main.Editor.Handle,0xCE,0,0);
            main.Editor.Select(main.Editor.GetFirstCharIndexFromLine(reverseTop) + row.IndexOf('#'),7);
            Check(main.Editor.SelectionColor.ToArgb() == Color.FromArgb(18,171,52).ToArgb(),"reverse scrolling retains correct colours across the reused range");
            typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[false]); Check(main.Current.Text == original,"scrolling adds no undo steps");
            typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[true]); Check(main.Current.Text == edited,"redo retains the original user edit");
        });
        Run("background analysis cancels obsolete text and publishes latest results", () =>
        {
            string path = Path.Combine(temp, "async-latest.geo"); File.WriteAllText(path, "55;37;56;38;APRON;\n");
            string settings = Path.Combine(temp,"async-latest-settings.json"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(path); Application.DoEvents();
            main.Editor.Text = string.Concat(Enumerable.Repeat("999;37;56;38;#INVALID;\n", 20000));
            var context = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);
                typeof(MainWindow).GetMethod("StartDocumentAnalysis", flags)!.Invoke(main, null);
            }
            finally { SynchronizationContext.SetSynchronizationContext(context); }
            main.Editor.Text = "54;36;55;37;#123456;\n";
            typeof(MainWindow).GetMethod("StartDocumentAnalysis", flags)!.Invoke(main, null);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var timer = (System.Windows.Forms.Timer)typeof(MainWindow).GetField("refreshTimer", flags)!.GetValue(main)!;
            while (watch.ElapsedMilliseconds < 5000)
            {
                Application.DoEvents();
                if (!(bool)typeof(MainWindow).GetField("analysisRunning", flags)!.GetValue(main)! && !timer.Enabled) break;
                Thread.Sleep(5);
            }
            Check(watch.ElapsedMilliseconds < 5000, "latest analysis completed");
            var issues = (Dictionary<string, List<Problem>>)typeof(MainWindow).GetField("problems", flags)!.GetValue(main)!;
            Check(issues[path].Count == 0 && main.Project.Shapes(main.Current)[0].Vertices[0].Point == new GeoPoint(36,54), "no obsolete errors or map geometry");
            Check(main.Editor.Text == main.Current.Text, "analysis does not replace newer editor text");
        });
        Run("closing clean tabs retains rendered map and layer selection without reanalysis", () =>
        {
            string folder = Path.Combine(temp,"close-cached"); Directory.CreateDirectory(folder);
            string first = Path.Combine(folder,"first.geo"), second = Path.Combine(folder,"second.geo");
            File.WriteAllText(first,"55;37;56;38;APRON;\n"); File.WriteAllText(second,"54;36;55;37;APRON;\n");
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(first); var neighbor = main.Current; main.Editor.Select(4,2); main.OpenFile(second); Application.DoEvents();
            var layers = (ListView)typeof(MainWindow).GetField("layers",flags)!.GetValue(main)!;
            var items = layers.Items.Cast<ListViewItem>().ToArray(); items[1].Selected = true;
            using var bitmap = new Bitmap(main.Map.Width,main.Map.Height); main.Map.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
            var background = typeof(MapCanvas).GetField("background",flags)!.GetValue(main.Map); Check(background != null,"map has a rendered scene");
            foreach (var doc in new[] { main.Current,neighbor })
            {
                typeof(MainWindow).GetMethod("CloseEditorTab",flags)!.Invoke(main,[doc]); Application.DoEvents();
                Check(ReferenceEquals(background,typeof(MapCanvas).GetField("background",flags)!.GetValue(main.Map)),"closing text does not rebuild the map bitmap");
                Check(items.SequenceEqual(layers.Items.Cast<ListViewItem>()) && items[1].Selected,"layer objects and selection stay intact");
                Check(!(bool)typeof(MainWindow).GetField("analysisRunning",flags)!.GetValue(main)!,"unchanged documents do not restart diagnostics");
                if (doc != neighbor) Check(main.Current == neighbor && main.Editor.SelectionStart == 4 && main.Editor.SelectionLength == 2,"neighbor restores its editor selection");
            }
            Check(main.Current.Path == null && main.Editor.TextLength == 0 && main.Editor.EmptyMessage.Length > 0,"last tab returns to empty editor");
        });
        Run("closing edited last tab completes pending map geometry and autosave", () =>
        {
            string path = Path.Combine(temp,"close-pending.geo"); File.WriteAllText(path,"55;37;56;38;APRON;\n");
            using var main = new MainWindow(Path.Combine(temp,"close-pending-settings.json")) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(path); var doc = main.Current;
            main.Editor.Text = "54;36;55;37;APRON;\n";
            typeof(MainWindow).GetMethod("CloseEditorTab",flags)!.Invoke(main,[doc]); WaitForAnalysis(main);
            Check(main.Current.Path == null && File.ReadAllText(path) == doc.Text && !doc.Dirty,"close keeps autosave and empty editor");
            Check(doc.Visible && doc.GeometryText == doc.Text && doc.Geometry![0].Vertices[0].Point == new GeoPoint(36,54),"pending map edit finishes after its text tab closes");
        });
        Run("closing with discarded edits restores rendered geometry without changing disk", () =>
        {
            string path = Path.Combine(temp,"close-discard.geo"), original = "55;37;56;38;APRON;\n"; File.WriteAllText(path,original);
            string settings = Path.Combine(temp,"close-discard-settings.json"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(path); var doc = main.Current; main.Editor.Text = "54;36;55;37;APRON;\n"; WaitForAnalysis(main);
            Check(doc.Geometry![0].Vertices[0].Point == new GeoPoint(36,54),"edited geometry reached map before closing");
            using var choose = new System.Windows.Forms.Timer { Interval = 30 };
            choose.Tick += (_,_) =>
            {
                var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault();
                var no = dialog?.Content.Controls.OfType<FlowLayoutPanel>().SelectMany(c => c.Controls.OfType<Button>()).FirstOrDefault(b => b.Tag as string == "No");
                if (no == null) return; choose.Stop(); no.PerformClick();
            };
            choose.Start(); typeof(MainWindow).GetMethod("CloseEditorTab",flags)!.Invoke(main,[doc]); WaitForAnalysis(main);
            Check(doc.Text == original && File.ReadAllText(path) == original && main.Current.Path == null,"discard restores original without saving edits");
            Check(doc.GeometryText == doc.Text && doc.Geometry![0].Vertices[0].Point == new GeoPoint(37,55),"discarded geometry is replaced on retained map layer");
        });
        Run("closing manually saved tab keeps map cache and writes confirmed edits", () =>
        {
            string path = Path.Combine(temp,"close-confirm-save.geo"); File.WriteAllText(path,"55;37;56;38;APRON;\n");
            string settings = Path.Combine(temp,"close-confirm-save-settings.json"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(path); var doc = main.Current; main.Editor.AppendText("// confirmed on close\n"); WaitForAnalysis(main);
            using var bitmap = new Bitmap(main.Map.Width,main.Map.Height); main.Map.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
            var background = typeof(MapCanvas).GetField("background",flags)!.GetValue(main.Map);
            using var choose = new System.Windows.Forms.Timer { Interval = 30 };
            choose.Tick += (_,_) =>
            {
                var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault();
                var yes = dialog?.Content.Controls.OfType<FlowLayoutPanel>().SelectMany(c => c.Controls.OfType<Button>()).FirstOrDefault(b => b.Tag as string == "Yes");
                if (yes == null) return; choose.Stop(); yes.PerformClick();
            };
            choose.Start(); typeof(MainWindow).GetMethod("CloseEditorTab",flags)!.Invoke(main,[doc]); Application.DoEvents();
            Check(main.Current.Path == null && !doc.Dirty && File.ReadAllText(path) == doc.Text,"confirmed save writes exact text before closing");
            Check(background != null && ReferenceEquals(background,typeof(MapCanvas).GetField("background",flags)!.GetValue(main.Map)),"save before tab change avoids rebuilding an unchanged map");
        });
        Run("closing symbol file rechecks cached neighbor when its references changed", () =>
        {
            string folder = Path.Combine(temp,"close-symbols"); Directory.CreateDirectory(folder);
            string fixes = Path.Combine(folder,"points.fix"), geo = Path.Combine(folder,"lines.geo");
            File.WriteAllText(fixes,"REF;55;37;\n"); File.WriteAllText(geo,"REF;REF;56;38;APRON;\n");
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(fixes); var symbols = main.Current; main.OpenFile(geo); var neighbor = main.Current;
            var issues = (Dictionary<string,List<Problem>>)typeof(MainWindow).GetField("problems",flags)!.GetValue(main)!;
            Check(issues[geo].Count == 0,"neighbor initially resolves its reference");
            typeof(MainWindow).GetMethod("SwitchDocument",flags)!.Invoke(main,[symbols]); main.Editor.Text = "OTHER;54;36;\n"; WaitForAnalysis(main);
            typeof(MainWindow).GetMethod("CloseEditorTab",flags)!.Invoke(main,[symbols]); WaitForAnalysis(main);
            Check(main.Current == neighbor && issues[geo].Any(p => p.Message == "Reference point not found: REF"),"cached diagnostics are refreshed for changed dependencies");
        });
    }
}
