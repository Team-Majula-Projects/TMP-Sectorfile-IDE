using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunCompletionTests(string temp)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        object? Call(MainWindow main, string name, params object[] args) => typeof(MainWindow).GetMethod(name,flags)!.Invoke(main,args);
        ListBox Popup(MainWindow main) => (ListBox)typeof(MainWindow).GetField("colorCompletion",flags)!.GetValue(main)!;
        void CapturePopup(MainWindow main, string name)
        {
            var popup = Popup(main);
            Check(popup.IsHandleCreated,"suggestions have a native window");
            Check(popup.Parent!.ClientRectangle.Contains(popup.Bounds),"suggestions fit inside the editor: " + popup.Bounds + " in " + popup.Parent.ClientRectangle);
            Check(popup.Parent.Controls.GetChildIndex(popup) < popup.Parent.Controls.GetChildIndex(main.Editor),"suggestions appear above the native text surface");
            using var screenshot = new Bitmap(popup.Width,popup.Height);
            popup.DrawToBitmap(screenshot,new Rectangle(Point.Empty,screenshot.Size)); screenshot.Save(Path.Combine(temp,name));
        }
        void Wait(MainWindow main, string field)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 8000)
            {
                Application.DoEvents();
                object? value = typeof(MainWindow).GetField(field,flags)!.GetValue(main);
                if (value == null || value is false) return;
                Thread.Sleep(5);
            }
            Check(false,"completion preparation finishes: " + field);
        }
        bool Key(MainWindow main, Keys key)
        {
            object[] args = [Message.Create(main.Editor.Handle,0x100,(nint)key,0),key];
            return (bool)typeof(MainWindow).GetMethod("ProcessCmdKey",flags)!.Invoke(main,args)!;
        }
        Run("completion contexts follow coordinate fields and inline ISC sections", () =>
        {
            var references = new Dictionary<string,GeoPoint>(StringComparer.OrdinalIgnoreCase) { ["ALPHA"] = new(37,55), ["N55"] = new(38,56), ["55"] = new(39,57), ["STARAYA MATVEEVKA"] = new(40,58) };
            foreach (var (path,text,expected) in new (string,string,CompletionKind?)[]
            {
                ("x.geo","AL|;37;56;38;APRON;",CompletionKind.Point), ("x.geo","55;AL|;56;38;APRON;",CompletionKind.Point),
                ("x.geo","55;37;AL|;38;APRON;",CompletionKind.Point), ("x.geo","55;37;56;38;AL|;",null),
                ("x.ndb","BEACON;345;AL|;37;",CompletionKind.Point), ("x.ndb","BEACON;AL|;55;37;",null),
                ("x.fix","AL|;55;37;",null), ("x.vfi","Town;UWWW;55;AL|;",CompletionKind.Point),
                ("x.fir","T;GROUP;AL|;37;",CompletionKind.Point), ("x.fir","T;AL|;55;37;",null),
                ("x.fir","L;label;55;AL|;",CompletionKind.Point), ("x.str","UWKE;03;ROUTE;AL|;37;5;",CompletionKind.Point),
                ("x.str","UWKE;03;AL|;55;37;5;",null), ("x.sid","AL|;37;name;",CompletionKind.Point),
                ("x.vrt","Route1;AL|;ALPHA;",CompletionKind.Point), ("x.vrt","Rou|;ALPHA;ALPHA;",null),
                ("x.vrt","Route;1;ALPHA;|",CompletionKind.Point),
                ("x.hold","NAME;AL|;37;0;R;1;",CompletionKind.Point), ("x.tfl","STATIC;<APRON>;1;<AL|>;",CompletionKind.Colour),
                ("x.tfl","STATIC;APRON;AL|;APRON;",null), ("x.tfl","AL|;37;",CompletionKind.Point),
                ("x.isc","[FIXES]\nNAME;AL|;37;",CompletionKind.Point), ("x.isc","[INFO]\nAL|;",null),
                ("x.isc","[GEO]\nAL|;37;56;38;APRON;",CompletionKind.Point),
                ("x.isc","[FILLCOLOR]\nSTATIC;<APRON>;1;<APRON>;\n55;AL|;",CompletionKind.Point),
                ("x.isc","[VFRRTEENR]\nRoute;1;AL|;ALPHA;",CompletionKind.Point),
                ("x.isc","[AIRPORT]\nUWWW;0;0;AL|;37;Name;",CompletionKind.Point),
                ("x.isc","[RUNWAY]\nUWWW;03;21;0;0;0;0;55;37;AL|;38;",CompletionKind.Point),
                ("x.isc","[GEO]\n// [INFO]\nAL|;37;",CompletionKind.Point),
                ("x.geo","// AL|;37;",null), ("x.geo","55;37; // AL|",null), ("x.geo",";AL|",null),
                ("x.def","AL|;#123456;",null), ("x.geo","|",null), ("x.isc","F;\"Include/gr|OLD.geo\"; // keep",CompletionKind.File)
            })
            {
                int caret = text.IndexOf('|'); string source = text.Remove(caret,1);
                var context = EditorCompletion.Context(path,source,caret,references);
                Check(context?.Kind == expected,"completion context for " + path + ": " + text);
                if (context != null) Check(context.Start <= caret && context.End >= caret && context.End <= source.Length,"replacement contains the caret and stays in its field");
            }
            Check(EditorCompletion.PointValues(references,"sta").SequenceEqual(new[] { "STARAYA MATVEEVKA" }),"names with spaces complete case insensitively");
            Check(!EditorCompletion.PointValues(references,"").Contains("55") && EditorCompletion.PointValues(references,"").Contains("N55"),"numeric coordinates are not confused with numeric gate identifiers");
        });
        Run("completion file index includes unopened files and valid relative path spellings", () =>
        {
            string folder = Path.Combine(temp,"completion-index"), include = Path.Combine(folder,"Include"), airport = Path.Combine(include,"Airport"); Directory.CreateDirectory(airport);
            string target = Path.Combine(airport,"Ground layout.geo"), other = Path.Combine(folder,"other.fix");
            File.WriteAllText(target,"55;37;56;38;APRON;\n"); File.WriteAllText(other,"ALPHA;55;37;\n"); File.WriteAllText(Path.Combine(airport,"skip.exe"),"");
            var index = EditorCompletion.IndexFiles([folder,include,airport],[],default);
            Check(EditorCompletion.FileValues(index,"gr").Contains("Ground layout.geo"),"short reference searches declared sector directories");
            Check(EditorCompletion.FileValues(index,"Include/Airport/gr").Contains("Include/Airport/Ground layout.geo"),"an explicitly typed root-relative prefix is retained");
            Check(EditorCompletion.FileValues(index,"Include\\Airport\\gr").Contains("Include\\Airport\\Ground layout.geo"),"backslashes are retained");
            Check(EditorCompletion.FileValues(index,"Include/").Contains("Include/Airport/"),"folders can be accepted and continued with Tab");
            Check(!EditorCompletion.FileValues(index,"").Any(v => v.StartsWith("../") || v.EndsWith(".exe")),"empty-prefix results avoid parent folders and unsupported files");
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            bool cancelled = false; try { EditorCompletion.IndexFiles([folder],[],cancellation.Token); } catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled,"obsolete file indexing is cancellable");
        });
        Run("completion Tab inserts file paths preserves quotes comments and separate undo", () =>
        {
            string folder = Path.Combine(temp,"completion-path-ui"), airport = Path.Combine(folder,"Include","Airport"); Directory.CreateDirectory(airport);
            string sector = Path.Combine(folder,"main.isc"), settings = Path.Combine(folder,"settings.json");
            File.WriteAllText(Path.Combine(airport,"Ground layout.geo"),"55;37;56;38;APRON;\n");
            const string original = "[INFO]\nAirport;\n[GEO]\n"; File.WriteAllText(sector,original); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(sector,true); Wait(main,"completionIndexCancellation");
            int documents = main.Project.Documents.Count; main.Editor.Focus(); main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "F;gr"; Application.DoEvents();
            Check(Popup(main).Visible && Popup(main).Items.Contains("Ground layout.geo"),"typing an F reference shows existing unopened files");
            CapturePopup(main,"completion-file-popup.png");
            Popup(main).SelectedItem = "Ground layout.geo"; Check(Key(main,Keys.Tab),"Tab accepts the suggestion before focus traversal"); Application.DoEvents();
            Check(main.Current.Text == original + "F;Ground layout.geo" && main.Editor.Focused && !Popup(main).Visible,"Tab inserts a path with spaces and keeps editor focus");
            Call(main,"Undo",false); Check(main.Current.Text == original + "F;gr","completion is one undo step separate from typing");
            Call(main,"Undo",true); Check(main.Current.Text.EndsWith("F;Ground layout.geo"),"redo restores the completion");
            string quoted = original + "F;\"grOLD.geo\"; // keep"; main.ApplyText(main.Current,quoted); main.Editor.Select(quoted.IndexOf("grOLD",StringComparison.Ordinal) + 2,0); Call(main,"UpdateColorCompletion");
            Popup(main).SelectedItem = "Ground layout.geo"; Key(main,Keys.Tab); Application.DoEvents();
            Check(main.Current.Text == original + "F;\"Ground layout.geo\"; // keep","mid-field completion replaces the suffix and preserves quotes semicolon and comment");
            main.ApplyText(main.Current,original + "F;Incl"); main.Editor.Select(main.Editor.TextLength,0); Call(main,"UpdateColorCompletion");
            Check(Key(main,Keys.Tab) && main.Current.Text.EndsWith("F;Include/"),"Tab accepts a directory");
            Check(Key(main,Keys.Tab) && main.Current.Text.EndsWith("F;Include/Airport/"),"second Tab continues into a child directory");
            Check(Key(main,Keys.Tab) && main.Current.Text.EndsWith("F;Include/Airport/Ground layout.geo"),"next Tab accepts the file without repeating the directory");
            main.ApplyText(main.Current,original + "F;gr"); main.Editor.Select(main.Editor.TextLength,0); Call(main,"UpdateColorCompletion");
            Check(Key(main,Keys.Escape) && !Popup(main).Visible,"Escape closes suggestions without editing text");
            Check(main.Project.Documents.Count == documents && File.ReadAllText(sector) == original,"completion neither opens target files nor saves manual edits");
        });
        Run("completion Tab uses sector point catalogue without point tabs in VRT and inline ISC", () =>
        {
            string folder = Path.Combine(temp,"completion-points-ui"), airport = Path.Combine(folder,"Include","Airport"); Directory.CreateDirectory(airport);
            string sector = Path.Combine(folder,"main.isc"), route = Path.Combine(airport,"routes.vrt"), settings = Path.Combine(folder,"settings.json");
            File.WriteAllText(Path.Combine(airport,"towns.vfi"),"Staraya Matveevka;UWWW;55.5;37.5;\n");
            File.WriteAllText(sector,"[INFO]\nAirport;\n[GEO]\n"); File.WriteAllText(route,"Route1;;STARAYA MATVEEVKA; // keep\n"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(sector,true); main.OpenFile(route);
            var tabs = (Panel)typeof(MainWindow).GetField("editorTabs",flags)!.GetValue(main)!;
            Check(tabs.Controls.Count == 2 && main.Project.References.ContainsKey("STARAYA MATVEEVKA"),"known points are loaded without their own tabs");
            main.Editor.Focus(); main.Editor.Select("Route1;".Length,0); main.Editor.SelectedText = "sta"; Application.DoEvents();
            Check(Popup(main).Visible && Popup(main).Items.Contains("STARAYA MATVEEVKA"),"coordinate field offers a catalogue point with spaces");
            CapturePopup(main,"completion-point-popup.png");
            Key(main,Keys.Tab); Application.DoEvents();
            Check(main.Current.Text == "Route1;STARAYA MATVEEVKA;STARAYA MATVEEVKA; // keep\n" && tabs.Controls.Count == 2,"only the selected coordinate field is replaced");
            Call(main,"Undo",false); Call(main,"Undo",false); main.OpenFile(sector);
            main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "sta;STARAYA MATVEEVKA;55;37;APRON;\n";
            main.Editor.Select(main.Current.Text.IndexOf("sta;",StringComparison.Ordinal) + 3,0); Call(main,"UpdateColorCompletion"); Key(main,Keys.Tab);
            Check(main.Current.Text.Contains("[GEO]\nSTARAYA MATVEEVKA;"),"inline ISC section chooses the same point completion");
            main.Editor.Select(main.Current.Text.IndexOf("APRON",StringComparison.Ordinal) + 2,0); Call(main,"UpdateColorCompletion");
            Check(!Popup(main).Visible,"colour columns do not offer point names");
        });
        Run("mixed display is limited to ISC and retains inline points lines and polygons", () =>
        {
            string folder = Path.Combine(temp,"mixed-isc-ui"); Directory.CreateDirectory(folder);
            string sector = Path.Combine(folder,"inline.isc"), line = Path.Combine(folder,"line.geo"), settings = Path.Combine(folder,"settings.json");
            const string source = "[FIXES]\nALPHA;55;37;\nBRAVO;56;38;\nCHARLIE;55;38;\n[GEO]\nALPHA;ALPHA;BRAVO;BRAVO;APRON;\n[FILLCOLOR]\nSTATIC;<APRON>;1;<APRON>;\nALPHA;ALPHA;\nBRAVO;BRAVO;\nCHARLIE;CHARLIE;\n";
            File.WriteAllText(sector,source); File.WriteAllText(line,"55;37;56;38;APRON;\n");
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(sector,true);
            var root = main.Project.Open(sector); var other = main.Project.Open(line); var otherGeometry = main.Project.Shapes(other); string otherMode = other.Mode; Call(main,"RefreshLayers");
            using var menu = (ContextMenuStrip)Call(main,"LayerModeMenu",root)!;
            menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Tag as string == "mixed").PerformClick(); Wait(main,"analysisRunning");
            var shapes = main.Project.Shapes(root);
            Check(root.Mode == "mixed" && shapes.Count(s => s.Vertices.Count == 1) == 3 && shapes.Any(s => s.Polygon) && shapes.Any(s => s.Role == ".geo" && !s.Polygon),"mixed ISC preserves all inline object kinds and resolves inline point names");
            main.Map.Fit(); using (var screenshot = new Bitmap(main.Width,main.Height)) { main.DrawToBitmap(screenshot,new Rectangle(Point.Empty,screenshot.Size)); screenshot.Save(Path.Combine(temp,"mixed-isc-map.png")); }
            Check(ReferenceEquals(otherGeometry,main.Project.Shapes(other)) && other.Mode == otherMode,"other layers retain their geometry and mode");
            using var lineMenu = (ContextMenuStrip)Call(main,"LayerModeMenu",other)!;
            Check(!lineMenu.Items.OfType<ToolStripMenuItem>().Any(i => i.Tag as string == "mixed"),"non-ISC layers have no mixed option");
            Call(main,"SetLayerMode",other,"mixed"); Check(other.Mode == otherMode,"invalid mixed mode is rejected for a standalone file");
            main.L.Switch("ru"); using var russian = (ContextMenuStrip)Call(main,"LayerModeMenu",root)!;
            Check(russian.Items.OfType<ToolStripMenuItem>().Single(i => i.Checked).Text == "Смешанный","mixed mode is translated");
            Check(!root.Dirty && File.ReadAllText(sector) == source,"display mode does not rewrite the ISC source");
        });
    }
}
