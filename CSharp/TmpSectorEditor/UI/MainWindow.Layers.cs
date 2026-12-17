using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    static readonly (string Code, string Label)[] layerModes = [("auto","Auto"),("mixed","Mixed"),("points","Points"),("lines","Lines"),("polygon","Polygon"),("none","Do not display")];
    string LayerModeLabel(string code) => L.T(layerModes.FirstOrDefault(m => m.Code == code).Label ?? code);
    string LayerModeHint(Document document) => L.T("Display") + ": " + LayerModeLabel(document.Mode) + "\n" + L.T("Click the display mode to change this layer");
    void SizeLayerColumns()
    {
        if (layers.Columns.Count < 2) return;
        int available = Math.Max(0,layers.ClientSize.Width - 2);
        int mode = Math.Min(Math.Max(Math.Max(92,TextRenderer.MeasureText(L.T("Display"),layers.Font).Width + 8),available / 3),Math.Max(0,available - 64));
        layers.Columns[0].Width = available - mode; layers.Columns[1].Width = mode;
    }

    void DrawLayerMode(Graphics graphics, Rectangle bounds, ListViewItem item)
    {
        float scale = DeviceDpi / 96f;
        var cell = Rectangle.Inflate(bounds,-1,-1);
        if (cell.Width < 16 || cell.Height < 4) return;
        using var fill = new SolidBrush(item.Selected ? Theme.Hover : Theme.Surface); graphics.FillRectangle(fill,cell);
        using var border = new Pen(Theme.Border); graphics.DrawRectangle(border,cell.X,cell.Y,cell.Width - 1,cell.Height - 1);
        var text = new Rectangle(cell.X + (int)(5 * scale),cell.Y,Math.Max(0,cell.Width - (int)(23 * scale)),cell.Height);
        TextRenderer.DrawText(graphics,item.SubItems[1].Text,layers.Font,text,Theme.Text,TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        float x = cell.Right - 9 * scale, y = cell.Top + cell.Height / 2f;
        using var arrow = new Pen(Theme.Muted,1.2f * scale);
        graphics.DrawLines(arrow,new PointF[] { new(x - 3 * scale,y - scale),new(x,y + 2 * scale),new(x + 3 * scale,y - scale) });
    }

    ContextMenuStrip LayerModeMenu(Document document)
    {
        var menu = Theme.Menu();
        foreach (var mode in layerModes)
        {
            if (mode.Code == "mixed" && Formats.Ext(document.Path) != ".isc") continue;
            var item = new ToolStripMenuItem(L.T(mode.Label)) { Tag = mode.Code, Checked = document.Mode == mode.Code };
            item.Click += (_, _) => SetLayerMode(document,mode.Code); menu.Items.Add(item);
        }
        return menu;
    }
    void ShowLayerModeMenu(ListViewItem item)
    {
        if (item.Tag is not Document document) return;
        var bounds = item.SubItems[1].Bounds;
        Theme.ShowMenu(LayerModeMenu(document),layers,new Point(bounds.Left,bounds.Bottom));
    }
    void LayerModeMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        var hit = layers.HitTest(e.Location);
        if (hit.Item != null && hit.SubItem == hit.Item.SubItems[1]) ShowLayerModeMenu(hit.Item);
    }
    void LayerModeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.F2 || layers.FocusedItem is not {} item) return;
        ShowLayerModeMenu(item); e.Handled = true; e.SuppressKeyPress = true;
    }
    void SetLayerMode(Document document, string mode)
    {
        if (!layerModes.Any(m => m.Code == mode) || mode == "mixed" && Formats.Ext(document.Path) != ".isc" || document.Mode == mode || document.Path == null ||
            !Project.Documents.TryGetValue(document.Path,out var active) || active != document) return;
        document.Mode = mode; document.GeometryText = null;
        foreach (ListViewItem item in layers.Items) if (item.Tag == document) { item.SubItems[1].Text = LayerModeLabel(mode); item.ToolTipText = LayerModeHint(document); }
        // Prepare the changed layer in the worker, retaining the current map
        // while large files are parsed. Other layers keep their mode and cache.
        CancelDocumentAnalysis(); refreshTimer.Stop(); StartDocumentAnalysis();
    }
}
