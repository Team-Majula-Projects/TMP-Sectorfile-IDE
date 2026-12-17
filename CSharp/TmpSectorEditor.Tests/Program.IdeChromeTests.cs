using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunIdeChromeTests(string temp)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        DragEventArgs Drag(Control target, IDataObject data, string method, DragDropEffects allowed = DragDropEffects.Copy)
        {
            var args = new DragEventArgs(data,0,0,0,allowed,DragDropEffects.None);
            typeof(Control).GetMethod(method,flags)!.Invoke(target,[args]); return args;
        }
        DataObject Files(params string[] paths) => new(DataFormats.FileDrop,paths);
        Run("IDE file drop opens full sector from editor and accepts dynamic tabs", () =>
        {
            string folder = Path.Combine(temp,"file-drop-sector"); Directory.CreateDirectory(folder);
            string sector = Path.Combine(folder,"Dropped.ISC"), child = Path.Combine(folder,"child.geo");
            File.WriteAllText(child,"55;37;56;38;APRON;\n"); File.WriteAllText(sector,"[GEO]\nF;child.geo;\n");
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 };
            main.Show();
            Check(main.AllowDrop && main.Editor.AllowDrop && main.Map.AllowDrop,"window editor and map all accept file drops");
            var files = Files(sector);
            Check(Drag(main.Editor,files,"OnDragEnter").Effect == DragDropEffects.Copy && Drag(main.Editor,files,"OnDragOver").Effect == DragDropEffects.Copy,"supported file has copy cursor over editor");
            Check(Drag(main.Editor,files,"OnDragDrop").Effect == DragDropEffects.None,"RichEdit native object insertion is suppressed"); Application.DoEvents();
            Check(main.Project.SectorPath == sector && main.Current.Path == sector && main.Project.Documents.ContainsKey(child),"drop resolves the full sector and its included file");
            Check(main.Editor.Text == File.ReadAllText(sector) && !main.Current.Dirty && main.Preferences.RecentSectors[0] == sector,"drop opens source text without inserting a path and records recent sector");
            var tabs = (Panel)typeof(MainWindow).GetField("editorTabs",flags)!.GetValue(main)!;
            var tab = tabs.Controls[0]; Check(tab.AllowDrop,"newly created tab is a drop target");
            Drag(tab,Files(child),"OnDragDrop"); Application.DoEvents();
            Check(main.Current.Path == child && tabs.Controls.Count == 2 && File.Exists(sector),"drop onto tab opens another editor file and leaves source on disk");
        });
        Run("IDE file drop opens multiple supported files and rejects unrelated data", () =>
        {
            string folder = Path.Combine(temp,"file-drop-many"); Directory.CreateDirectory(folder);
            string first = Path.Combine(folder,"one.geo"), second = Path.Combine(folder,"two.fix"), unknown = Path.Combine(folder,"image.png");
            File.WriteAllText(first,"55;37;56;38;APRON;\n"); File.WriteAllText(second,"POINT;55;37;\n"); File.WriteAllText(unknown,"unrelated");
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 }; main.Show();
            Drag(main.Map,Files(first,unknown,second,first),"OnDragDrop"); Application.DoEvents();
            var tabs = (Panel)typeof(MainWindow).GetField("editorTabs",flags)!.GetValue(main)!;
            Check(tabs.Controls.Count == 2 && main.Current.Path == second && main.Project.Documents.Count == 2,"valid files each open a tab with duplicates and unsupported data skipped");
            var current = main.Current;
            Check(Drag(main,Files(first),"OnDragEnter",DragDropEffects.Move).Effect == DragDropEffects.None,"move-only source is rejected");
            foreach (var data in new[] { Files(unknown),new DataObject(DataFormats.UnicodeText,first),Files(folder) })
            {
                Check(Drag(main.Editor,data,"OnDragEnter").Effect == DragDropEffects.None,"unrelated data is not accepted");
                Drag(main.Editor,data,"OnDragDrop"); Application.DoEvents();
            }
            Check(main.Current == current && tabs.Controls.Count == 2 && !current.Dirty,"rejected drops do not alter the editor");
            Check(File.ReadAllText(first) == "55;37;56;38;APRON;\n" && File.Exists(second),"source files remain unchanged");
        });
        Run("IDE file drop cancel preserves unsaved edits and current project", () =>
        {
            string folder = Path.Combine(temp,"file-drop-cancel"); Directory.CreateDirectory(folder);
            string path = Path.Combine(folder,"edited.geo"), sector = Path.Combine(folder,"another.isc"), settings = Path.Combine(folder,"settings.json");
            File.WriteAllText(path,"55;37;56;38;APRON;\n"); File.WriteAllText(sector,"[GEO]\n"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(path); main.Editor.AppendText("// keep unsaved\n"); var current = main.Current;
            using var choose = new System.Windows.Forms.Timer { Interval = 30 };
            choose.Tick += (_,_) =>
            {
                var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault();
                var cancel = dialog?.Content.Controls.OfType<FlowLayoutPanel>().SelectMany(c => c.Controls.OfType<Button>()).FirstOrDefault(b => b.Tag as string == "Cancel");
                if (cancel == null) return; choose.Stop(); cancel.PerformClick();
            };
            choose.Start(); Drag(main.Editor,Files(sector),"OnDragDrop"); Application.DoEvents();
            Check(main.Current == current && current.Dirty && main.Editor.Text.Contains("keep unsaved"),"Cancel keeps the edited document intact");
            Check(main.Project.SectorPath == null && main.Preferences.RecentSectors.Count == 0 && !File.ReadAllText(path).Contains("keep unsaved"),"cancelled drop does not open a sector or save edits");
        });
        Run("recent sector preferences persist order deduplicate and bound history", () =>
        {
            string folder = Path.Combine(temp,"recent-sector-settings"); Directory.CreateDirectory(folder);
            string settings = Path.Combine(folder,"settings.json"), first = Path.Combine(folder,"first.isc"), second = Path.Combine(folder,"second.isc");
            File.WriteAllText(settings,System.Text.Json.JsonSerializer.Serialize(new { language = "ru", autosave = false, recentSectors = new object?[] { first, first.ToUpperInvariant(), "", null, 12, second }, futureSetting = "keep" }));
            var preferences = new Preferences(settings);
            Check(preferences.RecentSectors.SequenceEqual(new[] { first,second }),"malformed entries skipped and paths deduplicated without case sensitivity");
            preferences.RememberSector(second);
            Check(new Preferences(settings).RecentSectors.SequenceEqual(new[] { second,first }),"recent order persists across restarts");
            for (int i = 0; i < 15; i++) preferences.RememberSector(Path.Combine(folder,$"sector{i}.isc"));
            preferences.RememberSector(Path.Combine(folder,"sector8.isc").ToUpperInvariant());
            var restored = new Preferences(settings);
            Check(restored.RecentSectors.Count == 12 && restored.RecentSectors.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 12 && restored.RecentSectors[0].EndsWith("SECTOR8.ISC"),"bounded MRU history promotes existing entry");
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(settings));
            Check(json.RootElement.GetProperty("futureSetting").GetString() == "keep" && restored.Language == "ru" && !restored.Autosave,"saving recent sectors preserves other settings");
            File.WriteAllText(settings,"{\"recentSectors\":false}"); Check(new Preferences(settings).RecentSectors.Count == 0,"wrong recent-history type does not block startup");
        });
        Run("IDE sector selector names active sector and opens persisted recent sectors", () =>
        {
            string folder = Path.Combine(temp,"recent-sector-ui","SectorFiles"); Directory.CreateDirectory(folder);
            string first = Path.Combine(folder,"Alpha.isc"), second = Path.Combine(folder,"Beta.isc"), child = Path.Combine(folder,"child.geo"), settings = Path.Combine(folder,"settings.json");
            File.WriteAllText(child,"55;37;56;38;APRON;\n"); File.WriteAllText(first,"[GEO]\nF;child.geo;\n"); File.WriteAllText(second,"[GEO]\nF;child.geo;\n");
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show();
            var selector = (Button)typeof(MainWindow).GetField("projectSelector",flags)!.GetValue(main)!;
            Check(!selector.Parent!.Controls.OfType<IconButton>().Any(b => b.Kind == "menu") && !selector.Parent.Controls.OfType<Label>().Any(l => l.Text == "S"),"hamburger and letter badge removed");
            using (var empty = (ContextMenuStrip)typeof(MainWindow).GetMethod("SectorCommands",flags)!.Invoke(main,null)!)
                Check(empty.Items.OfType<ToolStripMenuItem>().Any(i => i.Text == main.L.T("No recent sectors") && !i.Enabled),"empty history has a clear placeholder");
            Check(main.OpenFile(first,true),"first sector opens"); Check(selector.Text.StartsWith("Alpha"),"sector filename replaces generic SectorFiles folder");
            main.OpenFile(child); Check(selector.Text.StartsWith("Alpha") && main.Preferences.RecentSectors.SequenceEqual(new[] { first }),"editing a child preserves sector name and does not add layers to history");
            Check(main.OpenFile(second,true),"second sector opens");
            using (var menu = (ContextMenuStrip)typeof(MainWindow).GetMethod("SectorCommands",flags)!.Invoke(main,null)!)
            {
                var entries = menu.Items.OfType<ToolStripMenuItem>().Where(i => i.Tag is string).ToArray();
                Check(entries.Select(i => (string)i.Tag!).SequenceEqual(new[] { second,first }) && entries[0].Checked && entries[1].ToolTipText == first,"most recent first with current-sector check and full-path tooltip");
                entries[1].PerformClick();
            }
            Check(main.Project.SectorPath == first && main.Project.Documents.ContainsKey(child) && selector.Text.StartsWith("Alpha"),"recent entry opens the full sector including references");
            Check(new Preferences(settings).RecentSectors.SequenceEqual(new[] { first,second }),"opening from dropdown promotes and persists entry");
        });
        Run("IDE recent sector switching preserves unsaved edits on cancel", () =>
        {
            string folder = Path.Combine(temp,"recent-sector-cancel"); Directory.CreateDirectory(folder);
            string first = Path.Combine(folder,"First.isc"), second = Path.Combine(folder,"Second.isc"), settings = Path.Combine(folder,"settings.json");
            File.WriteAllText(first,"[GEO]\n"); File.WriteAllText(second,"[GEO]\n");
            new Preferences(settings) { Autosave = false }.RememberSector(second);
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(first,true); main.Editor.AppendText("// unsaved\n");
            using var choose = new System.Windows.Forms.Timer { Interval = 30 };
            choose.Tick += (_,_) =>
            {
                var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (dialog == null) return;
                var cancel = dialog.Content.Controls.OfType<FlowLayoutPanel>().SelectMany(c => c.Controls.OfType<Button>()).FirstOrDefault(b => b.Tag as string == "Cancel");
                if (cancel == null) return; choose.Stop(); cancel.PerformClick();
            };
            using var menu = (ContextMenuStrip)typeof(MainWindow).GetMethod("SectorCommands",flags)!.Invoke(main,null)!;
            choose.Start(); menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Tag as string == second).PerformClick();
            Check(main.Project.SectorPath == first && main.Current.Path == first && main.Editor.Text.Contains("unsaved"),"Cancel keeps current sector and unsaved text");
            Check(new Preferences(settings).RecentSectors.SequenceEqual(new[] { first,second }) && !File.ReadAllText(first).Contains("unsaved"),"cancel does not promote history or save manual edits");
        });
        Run("IDE tabs switch restore selection close and retain map layers", () =>
        {
            string folder = Path.Combine(temp,"ide-tabs"); Directory.CreateDirectory(folder);
            string first = Path.Combine(folder,"first.geo"), second = Path.Combine(folder,"second.geo");
            File.WriteAllText(first, "// first\n55;37;56;38;APRON;\n"); File.WriteAllText(second, "// second\n54;36;55;37;APRON;\n");
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 };
            main.Show();
            var caption = (Label)typeof(DarkWindow).GetField("CaptionLabel",flags)!.GetValue(main)!;
            Check(main.Text == "TMP Sectorfile IDE" && caption.Text == main.Text,"desktop and editor titles use the new product name");
            Check(main.Editor.EmptyMessage == main.L.T("No file selected") && main.Editor.Text.Length == 0,"startup message is displayed without adding it to document text");
            main.OpenFile(first); Check(main.Editor.EmptyMessage.Length == 0,"opening a file hides the empty state"); var firstDoc = main.Current; main.Editor.Select(4,3);
            Check(caption.Text == "first.geo — TMP Sectorfile IDE","opening a file retains the product name in the caption");
            main.OpenFile(second); var secondDoc = main.Current;
            var tabs = (Panel)typeof(MainWindow).GetField("editorTabs",flags)!.GetValue(main)!;
            Check(tabs.Controls.Count == 2, "empty initial tab replaced with real files");
            typeof(MainWindow).GetMethod("CycleEditorTab",flags)!.Invoke(main,[false]); Check(main.Current == firstDoc,"Ctrl+Tab cycles file order");
            typeof(MainWindow).GetMethod("CycleEditorTab",flags)!.Invoke(main,[true]); Check(main.Current == secondDoc,"reverse tab cycle");
            typeof(MainWindow).GetMethod("SwitchDocument",flags)!.Invoke(main,[firstDoc]);
            Check(main.Current == firstDoc && main.Editor.SelectionStart == 4 && main.Editor.SelectionLength == 3,"tab restores caret and selection");
            main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "// saved when switching\n";
            typeof(MainWindow).GetMethod("SwitchDocument",flags)!.Invoke(main,[secondDoc]);
            Check(File.ReadAllText(first).Contains("saved when switching"), "tab switching retains autosave guard");
            typeof(MainWindow).GetMethod("CloseEditorTab",flags)!.Invoke(main,[secondDoc]);
            Check(main.Current == firstDoc && tabs.Controls.Count == 1,"closing active tab activates its neighbor");
            Check(main.Project.Documents[second].Visible && main.Project.Documents[second].InLayerList,"closing an editor tab retains its map layer");
            main.OpenFile(first); Check(tabs.Controls.Count == 1,"reopening same path replaces its tab without duplicates");
            typeof(MainWindow).GetMethod("CloseEditorTab",flags)!.Invoke(main,[main.Current]);
            Check(main.Current.Path == null && tabs.Controls.Count == 0 && main.Editor.EmptyMessage.Length > 0,"closing last tab shows no-file message without a fake new-file tab");
        });
        Run("IDE close tab preserves unsaved text when confirmation is cancelled", () =>
        {
            string folder = Path.Combine(temp,"ide-close-cancel"); Directory.CreateDirectory(folder);
            string path = Path.Combine(folder,"manual.geo"); File.WriteAllText(path,"55;37;56;38;APRON;\n");
            string settings = Path.Combine(folder,"settings.json"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(path); main.Editor.AppendText("// unsaved\n"); var doc = main.Current;
            using var choose = new System.Windows.Forms.Timer { Interval = 30 };
            choose.Tick += (_,_) =>
            {
                var dialog = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if(dialog == null) return;
                var cancel = dialog.Content.Controls.OfType<FlowLayoutPanel>().SelectMany(c => c.Controls.OfType<Button>()).FirstOrDefault(b => b.Tag as string == "Cancel");
                if(cancel == null) return; choose.Stop(); cancel.PerformClick();
            };
            choose.Start(); typeof(MainWindow).GetMethod("CloseEditorTab",flags)!.Invoke(main,[doc]);
            Check(main.Current == doc && doc.Dirty && main.Editor.Text.Contains("unsaved"),"Cancel keeps edited tab intact");
            Check(!File.ReadAllText(path).Contains("unsaved"),"manual mode does not save on cancelled close");
        });
        Run("IDE status displays cursor and translated chrome", () =>
        {
            string folder = Path.Combine(temp,"ide-status"); Directory.CreateDirectory(folder);
            string path = Path.Combine(folder,"example.geo"); File.WriteAllText(path,"// header\r\n55;37;56;38;APRON;\r\n");
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 };
            var language = (Button)typeof(MainWindow).GetField("language",flags)!.GetValue(main)!;
            Check(main.Preferences.Language == "en" && language.Text == "RUS", "first launch defaults to English and offers Russian");
            main.Show(); main.OpenFile(path); main.Editor.Select(main.Editor.GetFirstCharIndexFromLine(1) + 3,0);
            var metrics = (Label)typeof(MainWindow).GetField("editorMetrics",flags)!.GetValue(main)!;
            Check(metrics.Text == "2:4","status displays only the native line and character position");
            language.PerformClick(); Check(language.Text == "ENG" && main.L.T("Project") == "Проект" && main.L.T("Map Layers") == "Слои карты" && metrics.Text == "2:4","language button switches chrome to Russian and offers English");
            Check(new Preferences(main.Preferences.Path).Language == "ru","selected language persists for next launch");
            language.PerformClick(); Check(language.Text == "RUS" && main.L.T("Project") == "Project" && new Preferences(main.Preferences.Path).Language == "en","button switches back to English and persists it");
            var rail = (FlowLayoutPanel)typeof(MainWindow).GetField("toolRail",flags)!.GetValue(main)!;
            Check(rail.Controls.OfType<IconButton>().Count() == 3,"independent pane controls remain");
        });
    }

    static int RunStylePreview(bool russian = false, bool compact = false, bool problems = false)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles(); Theme.EnableNativeDarkMode();
        string folder = Path.Combine(Path.GetTempPath(),"Aurora-IDE-preview"); Directory.CreateDirectory(Path.Combine(folder,"Include"));
        string sector = Path.Combine(folder,"Aurora.isc"), tfl = Path.Combine(folder,"Include","Airport.tfl"), geo = Path.Combine(folder,"Include","Ground.geo"), fix = Path.Combine(folder,"Include","Waypoints.fix");
        File.WriteAllText(sector,"// Aurora sector project\n[DEFINE]\nRUNWAY;#626770;\nAPRON;#42464F;\nTAXI_CENTER;#C8A35D;\nRADARBACK;#1E1F22;\n[GEO]\nF;Include/Ground.geo;\n[FILLCOLOR]\nF;Include/Airport.tfl;\n[FIXES]\nF;Include/Waypoints.fix;\n[NDB]\nF;Include/Beacons.ndb;\n[VOR]\nF;Include/Navigation.vor;\n[GATES]\nF;Include/Stands.gts;\n");
        File.WriteAllText(Path.Combine(folder,"Include","Beacons.ndb"),"AB;345;55.501;37.503;\n");
        File.WriteAllText(Path.Combine(folder,"Include","Navigation.vor"),"ABC;113.5;55.502;37.504;\n");
        File.WriteAllText(Path.Combine(folder,"Include","Stands.gts"),"A1;UUEE;55.499;37.497;\n");
        var center = new GeoPoint(37.5,55.5);
        File.WriteAllText(tfl,Geometry.WrapObject(Geometry.Serialize(Figures.Rectangle(center,90,1600,25),true,"RUNWAY")) + Geometry.WrapObject(Geometry.Serialize(Figures.Rectangle(new(37.497,55.499),250,260,25),true,"APRON")));
        string lines = "// Ground layout · TMP Sectorfile IDE\n// Coordinates are WGS-84. Distances are in metres.\n\n" +
            "// Taxiway centreline\n" + Geometry.Serialize([new(37.496,55.498),new(37.498,55.499),new(37.501,55.502),new(37.504,55.504)],false,"TAXI_CENTER") +
            "\n// Runway centreline\n" + Geometry.Serialize([new(37.494,55.494),new(37.506,55.506)],false,"#9DA0A8") +
            "\n// Apron boundary\n" + Geometry.Serialize(Figures.Rectangle(new(37.497,55.499),250,260,25),false,"#6AAB73",true) +
            "\n// Edit coordinates here or select a vertex on the map.\n// Ctrl+S  Save    Ctrl+F  Find    Ctrl+/  Comment\n";
        File.WriteAllText(geo,lines); File.WriteAllText(fix,"LAM;55.503;37.502;\nARK;55.497;37.498;\n");
        if (problems) File.AppendAllText(geo,"\n55.501;37.501;55.502;37.502;APRON\n55.502;37.502;55.503;37.503;APRON\n");
        string settings = Path.Combine(folder,"settings.json"); new Preferences(settings) { Language = russian ? "ru" : "en", Autosave = !compact }.Save();
        using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 };
        main.Show(); Application.DoEvents(); main.WindowState = FormWindowState.Normal; main.Size = compact ? new Size(1000,750) : new Size(1440,900);
        main.OpenFile(sector,true); main.OpenFile(tfl); main.OpenFile(fix); main.OpenFile(geo);
        main.Map.Fit(); main.Editor.Select(0,0); Application.DoEvents();
        var watch = System.Diagnostics.Stopwatch.StartNew(); while (watch.ElapsedMilliseconds < 500) { Application.DoEvents(); Thread.Sleep(10); }
        using var bitmap = new Bitmap(main.Width,main.Height); main.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
        string output = Path.Combine(folder,russian ? "jetbrains-style-ru.png" : "jetbrains-style.png"); bitmap.Save(output); Console.WriteLine(output);
        return 0;
    }
}
