using System.Runtime.InteropServices;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    DialogWindow? routeWindow;
    sealed record RouteRow(Document Document,MapRoute Route);
    sealed record RouteFile(Document? Document,string Label) { public override string ToString() => Label; }
    [DllImport("user32.dll",EntryPoint = "GetScrollPos")]
    static extern int RouteScrollPosition(IntPtr window,int bar);
    void ShowRoutes(Document? scope = null)
    {
        if (routeWindow is { IsDisposed: false }) { routeWindow.Activate(); return; }
        bool Candidate(Document doc) => Formats.Routes.Contains(Formats.Ext(doc.Path)) || MapRoute.IsAirway(Formats.Ext(doc.Path)) || Formats.Ext(doc.Path) == ".isc" || doc.Geometry?.Any(shape => shape.Route != null) == true;
        foreach (var doc in Project.Documents.Values.Where(Candidate)) Map.Routes(doc);
        var window = routeWindow = new DialogWindow(L,"Routes…",940,650);
        window.Content.Visible = false;
        var body = window.Content.Parent!;
        var top = new FlowLayoutPanel { Dock = DockStyle.Top,Height = 42,WrapContents = false,Padding = new Padding(6) };
        var files = Theme.Combo([],280); files.Name = "route-files";
        var search = new TextBox { Name = "route-search",Width = 300,PlaceholderText = L.T("Find route…"),BackColor = Theme.Background,ForeColor = Theme.Text,BorderStyle = BorderStyle.FixedSingle,Margin = new Padding(5,6,3,3) };
        top.Controls.Add(files); top.Controls.Add(search);
        var list = new ListView { Name = "route-list",Dock = DockStyle.Fill,View = View.Details,FullRowSelect = true,HideSelection = false,CheckBoxes = true,ShowItemToolTips = true,BackColor = Theme.Panel,ForeColor = Theme.Text,BorderStyle = BorderStyle.None,OwnerDraw = true };
        list.Columns.Add(L.T("Route"),260); list.Columns.Add(L.T("Type"),100); list.Columns.Add(L.T("Airport"),75); list.Columns.Add(L.T("Runway(s)"),95); list.Columns.Add(L.T("File"),250);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom,Height = 48,WrapContents = false,Padding = new Padding(6) };
        var summary = new Label { ForeColor = Theme.Muted,AutoSize = true,Margin = new Padding(8,10,3,3) };
        bool updating = false;
        var rows = new List<RouteRow>();
        string Kind(MapRoute route) => route.Category == "STAR" ? route.Type switch { 1 => L.T("Transition"),2 => L.T("Holding"),3 => "IAP",4 => "FAP",5 => L.T("Go around"),_ => "STAR" } : route.Category == "SID" && route.Type == 1 ? L.T("Transition") : L.T(route.Category);
        IEnumerable<RouteRow> FileRows() => files.SelectedItem is RouteFile { Document: {} doc } ? rows.Where(row => row.Document == doc) : rows;
        bool LayerEnabled(Document doc) => doc.InLayerList && doc.Visible && doc.Mode != "none" && (!doc.SectorOverviewOnly || doc.Mode == "mixed");
        bool ActualVisible(RouteRow row) => LayerEnabled(row.Document) && row.Document.IsRouteVisible(row.Route.Key);
        void Summary() { var scoped = FileRows().ToArray(); summary.Text = L.T("Visible routes") + $": {scoped.Count(ActualVisible)}/{scoped.Length}"; }
        void Fill(bool resetScroll = false)
        {
            string query = search.Text.Trim();
            var visible = FileRows().Where(row => query.Length == 0 || string.Join(' ',row.Route.Name,row.Route.Airport,row.Route.Runways,row.Route.Group,Kind(row.Route),row.Document.Path).Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
            (Document Document,string Key)? Identity(ListViewItem? item) => item?.Tag is RouteRow row ? (row.Document,row.Route.Key) : null;
            bool rebuild = list.Items.Count != visible.Length || visible.Where((row,index) => Identity(list.Items[index]) != (row.Document,row.Route.Key)).Any();
            var selected = list.SelectedItems.Cast<ListViewItem>().Select(Identity).ToHashSet();
            var focused = Identity(list.FocusedItem);
            var topItem = list.TopItem; var anchor = Identity(topItem);
            int topIndex = topItem?.Index ?? 0,topY = topItem?.Bounds.Top ?? 0;
            int scrollX = list.IsHandleCreated ? RouteScrollPosition(list.Handle,0) : 0;
            updating = true;
            try
            {
                list.BeginUpdate();
                try
                {
                    // Checkbox/layer changes and a fresh geometry cache do not
                    // replace native items: doing so scrolls to the selection.
                    if (rebuild) list.Items.Clear();
                    for (int i = 0; i < visible.Length; i++)
                    {
                        var row = visible[i]; var route = row.Route;
                        var item = rebuild ? new ListViewItem(new string[5]) : list.Items[i];
                        string[] cells = [route.Name + (route.Group.Length > 0 ? " [" + route.Group + "]" : ""),Kind(route),route.Airport,route.Runways,Path.GetFileName(row.Document.Path) ?? ""];
                        for (int column = 0; column < cells.Length; column++) if (item.SubItems[column].Text != cells[column]) item.SubItems[column].Text = cells[column];
                        item.Tag = row;
                        item.Checked = ActualVisible(row);
                        string hint = row.Document.Path + "\n" + route.Name + " " + route.Airport + " " + route.Runways;
                        if (item.ToolTipText != hint) item.ToolTipText = hint;
                        if (rebuild)
                        {
                            list.Items.Add(item);
                            item.Selected = selected.Contains((row.Document,route.Key));
                            item.Focused = focused == (row.Document,route.Key);
                        }
                    }
                }
                finally { list.EndUpdate(); }
                // EndUpdate commits delayed native insertions and can reveal a
                // selected row. Restore the viewport only after that commit.
                if (list.Items.Count > 0 && (rebuild || resetScroll))
                {
                    int index = resetScroll ? 0 : Array.FindIndex(visible,row => anchor == (row.Document,row.Route.Key));
                    if (index < 0) index = Math.Min(topIndex,list.Items.Count - 1);
                    var item = list.Items[index]; list.TopItem = item;
                    int x = resetScroll ? 0 : scrollX;
                    SendMessage(list.Handle,0x1014,(IntPtr)(x - RouteScrollPosition(list.Handle,0)),(IntPtr)(resetScroll ? 0 : item.Bounds.Top - topY)); // LVM_SCROLL, pixels
                }
                Summary();
            }
            finally { updating = false; }
        }
        void Apply(IEnumerable<RouteRow> targets,bool visible,bool single = false)
        {
            foreach (var group in targets.ToArray().GroupBy(row => row.Document))
            {
                var doc = group.Key;
                if (visible && !LayerEnabled(doc))
                {
                    if (single) doc.SetRoutesVisible(rows.Where(row => row.Document == doc).Select(row => row.Route.Key),false);
                    doc.Visible = true;
                    doc.InLayerList = true;
                    if (doc.Mode == "none" || doc.SectorOverviewOnly && doc.Mode != "mixed") { doc.Mode = Formats.Ext(doc.Path) == ".isc" ? "mixed" : "auto"; doc.GeometryText = null; }
                }
                Map.SetRouteVisibility(doc,group.Select(row => row.Route.Key),visible);
            }
            Map.RefreshScene(); RefreshLayers();
            updating = true;
            foreach (ListViewItem item in list.Items) if (item.Tag is RouteRow row) item.Checked = ActualVisible(row);
            Summary();
            updating = false;
        }
        footer.Controls.Add(Theme.Button(L,"Show all",() => Apply(FileRows(),true),140));
        footer.Controls.Add(Theme.Button(L,"Hide all",() => Apply(FileRows(),false),140));
        foreach (Control button in footer.Controls) tooltips.SetToolTip(button,L.T("Apply to all routes in the selected file, regardless of search. Choose All files to apply globally."));
        var close = Theme.Button(L,"Close",window.Close,100); footer.Controls.Add(close); footer.Controls.Add(summary); window.CancelButton = close;
        list.ItemChecked += (_,e) => { if (!updating && e.Item.Tag is RouteRow row) Apply([row],e.Item.Checked,true); };
        list.DoubleClick += (_,_) =>
        {
            if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not RouteRow row) return;
            var point = row.Route.LabelPosition ?? row.Document.Geometry?.FirstOrDefault(shape => shape.Route?.Key == row.Route.Key)?.Vertices.FirstOrDefault()?.Point;
            if (point is {} target) Map.FocusPoint(target);
        };
        list.DrawColumnHeader += (_,e) => { using var fill = new SolidBrush(Theme.Surface); e.Graphics.FillRectangle(fill,e.Bounds); TextRenderer.DrawText(e.Graphics,e.Header?.Text ?? "",list.Font,e.Bounds,Theme.Text,TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix); };
        list.DrawItem += (_,e) => { if (list.View != View.Details) e.DrawDefault = true; };
        list.DrawSubItem += (_,e) =>
        {
            if (e.Item == null || e.SubItem == null) return;
            using var fill = new SolidBrush(e.Item.Selected ? Theme.Selected : Theme.Panel); e.Graphics.FillRectangle(fill,e.Bounds);
            var bounds = e.Bounds; float scale = window.DeviceDpi / 96f;
            if (e.ColumnIndex == 0 && e.Item.Tag is RouteRow row)
            {
                int size = (int)(12 * scale),x = bounds.Left + 4,y = bounds.Top + (bounds.Height - size) / 2;
                using var pen = new Pen(Theme.Muted); e.Graphics.DrawRectangle(pen,x,y,size,size);
                if (e.Item.Checked) { using var tick = new Pen(Theme.Accent,2 * scale); e.Graphics.DrawLines(tick,[new(x + 2,y + size / 2),new(x + size / 2 - 1,y + size - 2),new(x + size - 1,y + 2)]); }
                using var color = new SolidBrush(Map.RouteColor(row.Document,row.Route.Key)); e.Graphics.FillRectangle(color,x + size + 8,y,size,size);
                bounds.X += size * 2 + 20; bounds.Width -= size * 2 + 20;
            }
            TextRenderer.DrawText(e.Graphics,e.SubItem.Text,list.Font,bounds,Theme.Text,TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        (Document Doc,List<Shape>? Shapes,int Version,bool Visible,bool InLayerList,string Mode)[] previous = [];
        void Refresh(bool force = false)
        {
            if (!force && (analysisRunning || refreshTimer.Enabled)) return;
            var state = Project.Documents.Values.Where(Candidate).Select(doc => (Doc:doc,Shapes:doc.Geometry,Version:doc.RouteVisibilityVersion,Visible:doc.Visible,InLayerList:doc.InLayerList,Mode:doc.Mode)).ToArray();
            if (!force && previous.SequenceEqual(state)) return;
            previous = state;
            rows = state.SelectMany(entry => Map.Routes(entry.Doc).Select(route => new RouteRow(entry.Doc,route))).ToList();
            var selectedFile = (files.SelectedItem as RouteFile)?.Document ?? scope;
            updating = true; files.Items.Clear(); files.Items.Add(new RouteFile(null,L.T("All files")));
            foreach (var doc in rows.Select(row => row.Document).Distinct()) files.Items.Add(new RouteFile(doc,Project.Folder == null ? doc.Path ?? "" : Path.GetRelativePath(Project.Folder,doc.Path ?? "")));
            files.SelectedIndex = 0;
            for (int i = 1; i < files.Items.Count; i++) if (files.Items[i] is RouteFile option && option.Document == selectedFile) { files.SelectedIndex = i; break; }
            updating = false; scope = null; Fill();
        }
        files.SelectedIndexChanged += (_,_) => { if (!updating) Fill(true); }; search.TextChanged += (_,_) => Fill(true);
        body.Controls.Add(list); body.Controls.Add(top); body.Controls.Add(footer); list.BringToFront();
        var timer = new System.Windows.Forms.Timer { Interval = 500 }; timer.Tick += (_,_) => Refresh();
        window.FormClosed += (_,_) => { timer.Dispose(); routeWindow = null; };
        window.Shown += (_,_) => { Refresh(true); timer.Start(); }; window.Show(this);
    }
}
