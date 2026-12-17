using System.Diagnostics;
using System.Reflection;
using System.Text;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static RecoveryDocumentSnapshot RecoveryPart(Document document, string id, bool tab = true, int start = 0, int length = 0)
    {
        var info = new RecoveryFileInfo(id,document.Path,document.Encoding.CodePage,document.Encoding.GetPreamble().Length > 0,document.Newline,document.DiskHash,
            document.Mode,document.Visible,document.InLayerList,document.SectorOverviewOnly,tab,start,length,0,0);
        return new(info,document.Dirty || document.Path == null ? document.Text : null,document.Dirty || document.Path == null ? document.Original : null);
    }
    static int RunRecoveryCrashChild(string[] args)
    {
        var session = RecoverySession.Begin(args[1]); var document = Document.Read(args[2]); document.Text += "// аварийные правки 😀\n";
        session.Request(new(null,"document",[RecoveryPart(document,"document")])); session.Flush();
        File.WriteAllText(args[3],"ready"); Thread.Sleep(Timeout.Infinite); return 0;
    }
    static void RunRecoveryTests(string temp)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        object? Call(MainWindow main, string method, params object[] args) => typeof(MainWindow).GetMethod(method,flags)!.Invoke(main,args);
        void InRoot(string name, Action<string> action)
        {
            string folder = Path.Combine(temp,name); Directory.CreateDirectory(folder);
            string previous = BackupStore.Root; BackupStore.Root = Path.Combine(folder,"program","Backups");
            try { action(folder); } finally { BackupStore.Root = previous; }
        }
        void Choose(MainWindow main, string tag, Action action, bool recovery = false)
        {
            Exception? error = null; bool clicked = false; int ticks = 0;
            using var timer = new System.Windows.Forms.Timer { Interval = 20 };
            timer.Tick += (_, _) =>
            {
                var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return;
                try
                {
                    if (++ticks > 250) throw new Exception("dialog timed out: " + window.Text);
                    if (window.Text == main.L.T("Error")) throw new Exception(string.Join(" ",window.Content.Controls.OfType<TextBox>().Select(text => text.Text)));
                    if (clicked) return;
                    var button = window.Content.Controls.OfType<FlowLayoutPanel>().SelectMany(panel => panel.Controls.OfType<Button>()).FirstOrDefault(button => button.Tag as string == tag);
                    if (button == null) return;
                    if (recovery)
                    {
                        Check(window.ClientRectangle.Contains(window.PointToClient(button.PointToScreen(new Point(5,5)))),"recovery action is visible without scrolling");
                        using var screenshot = new Bitmap(window.Width,window.Height); window.DrawToBitmap(screenshot,new Rectangle(Point.Empty,screenshot.Size)); screenshot.Save(Path.Combine(temp,"recovery-dialog.png"));
                    }
                    clicked = true; button.PerformClick();
                }
                catch (Exception ex) { error = ex; timer.Stop(); window.Close(); }
            };
            timer.Start(); action(); timer.Stop(); if (error != null) throw error; Check(clicked,"dialog action was selected: " + tag);
        }
        Run("recovery backups preserve originals centrally without altering legacy sector backups", () => InRoot("central-backups",folder =>
        {
            string a = Path.Combine(folder,"sector-a"), b = Path.Combine(folder,"sector-b"); Directory.CreateDirectory(a); Directory.CreateDirectory(b);
            string first = Path.Combine(a,"same.geo"), second = Path.Combine(b,"same.geo"); File.WriteAllText(first,"55;37;56;38;APRON;\n"); File.WriteAllText(second,"56;38;57;39;APRON;\n");
            File.WriteAllText(first + ".bak","legacy backup"); var one = Document.Read(first); var two = Document.Read(second);
            one.Text += "// one\n"; two.Text += "// two\n"; one.Save(); two.Save();
            Check(one.LastBackupPath != two.LastBackupPath && one.LastBackupPath!.StartsWith(BackupStore.Root,StringComparison.OrdinalIgnoreCase),"same filenames in different sectors have separate program backups");
            Check(File.ReadAllText(one.LastBackupPath!) == "55;37;56;38;APRON;\n" && File.ReadAllText(two.LastBackupPath!) == "56;38;57;39;APRON;\n","backups keep original bytes");
            Check(File.ReadAllText(first + ".bak") == "legacy backup" && !File.Exists(second + ".bak"),"pre-existing user backups are retained and no new sidecar is created");
            string initial = one.LastBackupPath!; one.Text += "// next\n"; one.Save(); Check(one.LastBackupPath == initial,"autosave does not rewrite the original backup");
            string archive = Path.Combine(BackupStore.Root,"AIRAC"); Directory.CreateDirectory(archive); File.WriteAllText(Path.Combine(archive,"old.fix"),"STALE;56;38;\n");
            string sector = Path.Combine(folder,"main.isc"); File.WriteAllText(sector,"[INFO]\n.;\n[FIXES]\nREAL;55;37;\n");
            var project = new SectorProject(); project.OpenSector(sector);
            Check(!project.References.ContainsKey("STALE"),"backup point files are not indexed as sector definitions even if the program is inside the sector tree");
            var index = EditorCompletion.IndexFiles([folder],[],default); Check(!EditorCompletion.FileValues(index,"old").Any(),"backup files are excluded from F completion");
        }));
        Run("recovery detects a killed child but never treats a live editor as crashed", () => InRoot("crash-process",folder =>
        {
            string path = Path.Combine(folder,"source.geo"), ready = Path.Combine(folder,"ready");
            var cp = Encoding.GetEncoding(1251); byte[] original = cp.GetBytes("55;37;56;38;APRON;\r\n// исходный\r\n"); File.WriteAllBytes(path,original);
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            foreach (string argument in new[] { "--recovery-crash-child",BackupStore.Root,path,ready }) start.ArgumentList.Add(argument);
            using var child = Process.Start(start)!;
            try
            {
                var watch = Stopwatch.StartNew(); while (!File.Exists(ready) && !child.HasExited && watch.ElapsedMilliseconds < 10000) Thread.Sleep(10);
                Check(File.Exists(ready),"child completed its recovery checkpoint");
                var live = RecoverySession.FindPending(); Check(live.Count == 0,"live process lease prevents false crash prompts");
                child.Kill(true); Check(child.WaitForExit(5000),"test child terminated");
                var pending = RecoverySession.FindPending(); Check(pending.Count == 1,"abrupt process exit exposes one recoverable session");
                using var candidate = pending.Single(); var recovered = candidate.LoadDocuments().Single().Document;
                Check(recovered.Text.EndsWith("// аварийные правки 😀\n") && recovered.Dirty && recovered.Encoding.CodePage == 1251 && recovered.Newline == "\r\n","unsaved Unicode text and original format survive process termination");
                Check(File.ReadAllBytes(path).SequenceEqual(original),"crash checkpoint never saves into the sector");
                Check(RecoverySession.FindPending().Count == 0,"a chosen recovery session is reserved against simultaneous recovery");
                File.WriteAllText(path,"external edit"); bool blocked = false; try { recovered.Save(); } catch (IOException) { blocked = true; }
                Check(blocked && File.ReadAllText(path) == "external edit","restored disk hash protects later changes by another application");
            }
            finally { if (!child.HasExited) { child.Kill(true); child.WaitForExit(); } }
        }));
        Run("recovery keeps the last complete checkpoint when a later write fails", () => InRoot("checkpoint-atomic",folder =>
        {
            var doc = new Document { Text = "// first\n" }; using var session = RecoverySession.Begin();
            session.Request(new(null,"document",[RecoveryPart(doc,"document")])); session.Flush();
            string manifest = Path.Combine(session.Directory,"session.json"); byte[] saved = File.ReadAllBytes(manifest);
            using (var locked = new FileStream(manifest,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                doc.Text = "// second\n"; session.Request(new(null,"document",[RecoveryPart(doc,"document")]));
                bool failed = false; try { session.Flush(); } catch (IOException) { failed = true; }
                Check(failed && File.ReadAllBytes(manifest).SequenceEqual(saved),"failed atomic replacement leaves the previous checkpoint intact");
            }
            for (int i = 0; i < 25; i++) { doc.Text = "// latest " + i; session.Request(new(null,"document",[RecoveryPart(doc,"document")])); }
            session.Flush(); Check(Directory.GetFiles(session.Directory,"*.txt").Length == 2,"obsolete content generations are removed after publication");
            session.Complete(); Check(RecoverySession.FindPending().Count == 0,"clean completion is not offered as a crash");
        }));
        Run("recovery UI restores tabs linked edits encoding and unsaved files without saving them", () => InRoot("recovery-ui",folder =>
        {
            string sector = Path.Combine(folder,"main.isc"), path = Path.Combine(folder,"drawing.geo"), settings = Path.Combine(folder,"settings.json");
            const string rootOriginal = "[FIXES]\nA;55;37;\n", geometry = "55;37;56;38;APRON;\n// исходный\n";
            File.WriteAllText(sector,rootOriginal); var cp = Encoding.GetEncoding(1251); File.WriteAllBytes(path,cp.GetBytes(geometry.Replace("\n","\r\n")));
            var root = Document.Read(sector); root.Text += "[GEO]\nA;A;56;38;APRON;\n"; root.Mode = "mixed"; root.SectorOverviewOnly = true;
            var drawing = Document.Read(path); drawing.Text += "// восстановленный\n"; var untitled = new Document { Text = "// unsaved new file 😀\n" };
            string editedRoot = root.Text, editedDrawing = drawing.Text;
            using (var crashed = RecoverySession.Begin())
            {
                crashed.Request(new(sector,"drawing",[RecoveryPart(root,"root"),RecoveryPart(drawing,"drawing",start:4,length:3),RecoveryPart(untitled,"new")]) { LinkedGroups = [["root","drawing"]] }); crashed.Flush();
            }
            new Preferences(settings) { Autosave = false, Language = "ru" }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.InitializeRecovery(false);
            Choose(main,"Not now",() => Check(!main.OfferRecovery(),"postponing restoration leaves the editor unchanged"),true);
            var stillPending = RecoverySession.FindPending(); Check(stillPending.Count == 1,"Not now keeps the checkpoint for a later attempt"); foreach (var candidate in stillPending) candidate.Dispose();
            Choose(main,"Restore",() => Check(main.OfferRecovery(),"restore action succeeds"),true);
            Check(main.Current.Path == path && main.Editor.GetDocumentText() == editedDrawing && main.Current.Dirty && main.Current.Encoding.CodePage == 1251,"active document text and encoding restored");
            Check(main.Editor.SelectionStart == 4 && main.Editor.SelectionLength == 3,"caret and selection restored");
            var tabs = (Panel)typeof(MainWindow).GetField("editorTabs",flags)!.GetValue(main)!;
            Check(tabs.Controls.Count == 3 && main.Project.Documents[sector].Text == editedRoot && main.Project.References.ContainsKey("A"),"tabs and the unsaved sector definition restored");
            Check(File.ReadAllText(sector) == rootOriginal && File.ReadAllBytes(path).SequenceEqual(cp.GetBytes(geometry.Replace("\n","\r\n"))),"restoration itself never overwrites sector files");
            Check(RecoverySession.FindPending().Count == 0,"old checkpoint is consumed only after a new checkpoint is durable");
            Check(main.Save() && File.ReadAllText(sector) == editedRoot && File.ReadAllBytes(path).SequenceEqual(cp.GetBytes(editedDrawing.Replace("\n","\r\n"))),"linked documents save together with their original encoding and line endings");
        }));
        Run("recovery clean exit guards all modified tabs and cancelled exit keeps protection active", () => InRoot("recovery-close",folder =>
        {
            foreach (string answer in new[] { "No","Yes" })
            {
                string first = Path.Combine(folder,answer + "-one.geo"), second = Path.Combine(folder,answer + "-two.geo"), settings = Path.Combine(folder,answer + ".json");
                const string text = "55;37;56;38;APRON;\n"; File.WriteAllText(first,text); File.WriteAllText(second,text); new Preferences(settings) { Autosave = false }.Save();
                using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(first); var one = main.Current; main.OpenFile(second); var two = main.Current;
                main.ApplyText(one,text + "// one\n"); main.ApplyText(two,text + "// two\n"); main.InitializeRecovery(false);
                Choose(main,"Cancel",main.Close); Check(!main.IsDisposed && one.Dirty && two.Dirty,"Cancel keeps every changed document");
                Check(RecoverySession.FindPending().Count == 0,"cancelled exit keeps its live-session lease");
                Choose(main,answer,main.Close); Check(main.IsDisposed,"confirmed exit closes normally");
                Check(File.ReadAllText(first) == (answer == "Yes" ? text + "// one\n" : text) && File.ReadAllText(second) == (answer == "Yes" ? text + "// two\n" : text),"Save and Discard apply to every modified tab");
                Check(RecoverySession.FindPending().Count == 0,"normal exit leaves no crash prompt");
            }
        }));
        Run("recovery checkpoint capture keeps large text by reference on the UI thread", () => InRoot("recovery-capture",folder =>
        {
            string path = Path.Combine(folder,"large.geo"); File.WriteAllText(path,"55;37;56;38;APRON;\n");
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(path);
            string large = new('x',8_000_000); main.Current.Text = large;
            long allocated = GC.GetAllocatedBytesForCurrentThread(); var watch = Stopwatch.StartNew();
            for (int i = 0; i < 20; i++)
            { var snapshot = (RecoverySnapshot)Call(main,"CaptureRecovery")!; Check(ReferenceEquals(snapshot.Documents.Single().Text,large),"checkpoint does not clone document text"); }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Console.WriteLine($"Recovery capture 20 x 8 MB: {watch.Elapsed.TotalMilliseconds:F1} ms; {bytes / 1024d:F0} KiB on UI thread");
            Check(bytes < 2_000_000,"checkpoint capture allocation is bounded by document count, not file size");
        }));
    }
}
