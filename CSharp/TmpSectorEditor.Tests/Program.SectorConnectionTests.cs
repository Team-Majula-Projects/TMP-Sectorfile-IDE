using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    const string ConnectionInfo = "[INFO]\nN053.30.19.991\nE050.09.51.990\n60.000\n35.600\n12.000\n";
    static void RunSectorConnectionTests(string temp)
    {
        Run("sector connections refresh INFO directories hidden points and recursive F references from unsaved ISC",() =>
        {
            string folder = Path.Combine(temp,"live-sector"),airport = Path.Combine(folder,"Include","UWWW"),empty = Path.Combine(folder,"EMPTY");
            Directory.CreateDirectory(airport); Directory.CreateDirectory(empty);
            string sector = Path.Combine(folder,"UWWW.isc"),points = Path.Combine(airport,"points.vfi"),geo = Path.Combine(airport,"shape.geo"),nested = Path.Combine(airport,"nested.isc");
            File.WriteAllText(sector,ConnectionInfo); File.WriteAllText(points,"DEMAK;;N054.41.36.000;E055.49.06.000;\n");
            File.WriteAllText(geo,"55;37;56;38;APRON;\n"); File.WriteAllText(nested,"[GEO]\nF;shape.geo\nF;UWWW.isc\n");
            var project = new SectorProject(); var root = project.OpenSector(sector); root.Visible = root.InLayerList = true;
            root.Text = ConnectionInfo + "UWWW;EMPTY;\n[GEO]\nF;nested.isc\nF;missing.geo\n";
            var snapshot = project.CreateSnapshot(); Check(snapshot.RefreshSectorConnections(),"structural edit triggers discovery"); snapshot.RefreshSymbols();
            Check(snapshot.Documents.ContainsKey(points) && snapshot.Documents.ContainsKey(geo) && snapshot.Documents.ContainsKey(nested) && snapshot.References.ContainsKey("DEMAK"),"nested links and all INFO point files are available without tabs");
            Check(snapshot.Documents.Where(pair => pair.Key != sector).All(pair => !pair.Value.Visible && !pair.Value.InLayerList && !pair.Value.Dirty),"new sources are clean hidden documents with disk metadata");
            Check(snapshot.Missing.Count == 1 && snapshot.Missing[0].Contains("missing.geo"),"cycles terminate and missing references are recorded");
            Check(project.TryApplySnapshot(snapshot) && ReferenceEquals(project.Documents[sector],root),"worker merges new membership without replacing existing documents");
            Check(root.Text.Contains("UWWW;EMPTY;") && File.ReadAllText(sector) == ConnectionInfo,"loading connections does not save the ISC");
            Check(project.Directories.Contains(airport) && project.Directories.Contains(empty) && project.ResolveReference(sector,"shape.geo") == geo,"search roots update with the tree membership");
            var noChange = project.CreateSnapshot(); Check(!noChange.RefreshSectorConnections(),"unchanged sources skip filesystem discovery");
            noChange.Documents[sector].Text += "// a normal comment\n"; Check(!noChange.RefreshSectorConnections(),"nonstructural ISC edits skip catalogue scanning");
            var token = new CancellationToken(true); var cancelled = project.CreateSnapshot(); cancelled.Documents[sector].Text += "UWWW;\n";
            bool stopped = false; try { cancelled.RefreshSectorConnections(token); } catch (OperationCanceledException) { stopped = true; }
            Check(stopped && project.Documents.Count == 4,"cancelled discovery cannot mutate the live project");
        });
        Run("sector connections reject stale membership and preserve dirty or newly opened documents",() =>
        {
            string folder = Path.Combine(temp,"live-membership"),data = Path.Combine(folder,"Include","DATA"); Directory.CreateDirectory(data);
            string sector = Path.Combine(folder,"sector.isc"),points = Path.Combine(data,"a.fix"); File.WriteAllText(sector,ConnectionInfo + "DATA;\n"); File.WriteAllText(points,"A;55;37;0;0;\n");
            var project = new SectorProject(); var root = project.OpenSector(sector); root.Text = ConnectionInfo;
            var stale = project.CreateSnapshot(); stale.RefreshSectorConnections(); stale.RefreshSymbols();
            var open = project.Open(points); open.Text += "B;56;38;0;0;\n";
            Check(!project.TryApplySnapshot(stale) && ReferenceEquals(project.Documents[points],open),"an edit while the worker runs rejects the entire stale result");
            var fresh = project.CreateSnapshot(); fresh.RefreshSectorConnections(); fresh.RefreshSymbols();
            Check(project.TryApplySnapshot(fresh) && ReferenceEquals(project.Documents[points],open) && open.Dirty && project.References.ContainsKey("B"),"removing an INFO directory preserves open dirty files and their latest text");
            open.Visible = false; open.InLayerList = false; open.Text = open.Original;
            // Start a new fully declared sector, then remove its declaration.
            File.WriteAllText(sector,ConnectionInfo + "DATA;\n"); root = project.OpenSector(sector); root.Text = ConnectionInfo;
            var remove = project.CreateSnapshot(); remove.RefreshSectorConnections(); remove.RefreshSymbols();
            Check(project.TryApplySnapshot(remove) && !project.Documents.ContainsKey(points) && !project.References.ContainsKey("A"),"removed declarations retire only unused clean automatic sources");
            root.Text = ConnectionInfo + "DATA;\n"; var add = project.CreateSnapshot(); add.RefreshSectorConnections(); add.RefreshSymbols();
            root.Text = ConnectionInfo + "// newer typing\n";
            Check(!project.TryApplySnapshot(add) && !project.Documents.ContainsKey(points),"newer ISC typing rejects stale discovered files too");
        });
        Run("sector connections native typing updates the tree catalogue empty folders and undo without reopening",() =>
        {
            string folder = Path.Combine(temp,"live-tree"),airport = Path.Combine(folder,"Include","UWWW"),empty = Path.Combine(folder,"Empty"); Directory.CreateDirectory(airport); Directory.CreateDirectory(empty);
            string sector = Path.Combine(folder,"UWWW.isc"),points = Path.Combine(airport,"a.vfi"),geo = Path.Combine(airport,"a.geo"),settings = Path.Combine(temp,"live-tree.json");
            File.WriteAllText(sector,ConnectionInfo); File.WriteAllText(points,"DEMAK;;54.693333;55.818333;\n"); File.WriteAllText(geo,"55;37;56;38;APRON;\n"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(sector,true); var root = main.Current;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var tree = (TreeView)typeof(MainWindow).GetField("tree",flags)!.GetValue(main)!;
            var nodes = (Dictionary<string,TreeNode>)typeof(MainWindow).GetField("treeNodesByPath",flags)!.GetValue(main)!;
            main.Editor.Focus(); main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "UWWW;Empty;\n"; int caret = main.Editor.SelectionStart;
            MapPumpUntil(() => nodes.ContainsKey(points) && nodes.ContainsKey(empty) && main.Project.References.ContainsKey("DEMAK"),"INFO edit dynamically populates folders and named points");
            Check(ReferenceEquals(main.Current,root) && main.Editor.SelectionStart == caret && main.Editor.SelectionLength == 0 && main.Editor.Focused,"tree refresh preserves document focus caret and selection");
            Check(!main.Project.Documents[points].Visible && !main.Project.Documents[points].InLayerList && !main.Project.Documents.ContainsKey(geo),"catalogue discovery does not open geometry tabs or layers");
            Check(File.ReadAllText(sector) == ConnectionInfo && tree.SelectedNode?.Tag as string == sector,"unsaved ISC stays selected in the rebuilt tree");
            typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[false]);
            MapPumpUntil(() => !nodes.ContainsKey(airport) && !main.Project.Documents.ContainsKey(points),"undo removes the retired folder and hidden catalogue dynamically");
            main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "UWWW;Empty;\n[GEO]\nF;a.geo\n";
            MapPumpUntil(() => main.Project.Documents.ContainsKey(geo) && main.Project.ResolveReference(sector,"a.geo") == geo,"new F link resolves against the new INFO directory immediately");
            Check(!main.Project.Documents[geo].Visible && !main.Project.Documents[geo].InLayerList && main.Map.Scene().All(entry => entry.Doc != main.Project.Documents[geo]),"new linked geometry is available without enabling its map layer");
        });
    }
}
