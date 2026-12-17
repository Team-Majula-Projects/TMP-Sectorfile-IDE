namespace TmpSectorEditor;

// Paint the entire item so native selection/focus borders do not compete with
// the dark background behind the label. TreeView still owns layout and input.
internal sealed class ProjectTreeView : TreeView
{
    public ProjectTreeView() { DrawMode = TreeViewDrawMode.OwnerDrawAll; SetStyle(ControlStyles.ResizeRedraw,true); }
    protected override void OnDrawNode(DrawTreeNodeEventArgs e)
    {
        if (e.Node == null || e.Bounds.Height <= 0) return;
        bool selected = e.Node == SelectedNode;
        var row = new Rectangle(0,e.Bounds.Top,ClientSize.Width,e.Bounds.Height);
        using (var fill = new SolidBrush(selected ? Focused ? Theme.Selected : Theme.InactiveSelection : BackColor)) e.Graphics.FillRectangle(fill,row);
        var label = e.Node.Bounds;
        int iconWidth = ImageList?.ImageSize.Width ?? 0;
        int iconLeft = label.Left - iconWidth - 3;
        if (ImageList is {} images)
        {
            string key = selected ? e.Node.SelectedImageKey : e.Node.ImageKey;
            int index = key.Length > 0 ? images.Images.IndexOfKey(key) : selected ? e.Node.SelectedImageIndex : e.Node.ImageIndex;
            if (index < 0) index = selected ? SelectedImageIndex : ImageIndex;
            if (index >= 0 && index < images.Images.Count) images.Draw(e.Graphics,iconLeft,row.Top + (row.Height - images.ImageSize.Height) / 2,index);
        }
        if (ShowPlusMinus && e.Node.Nodes.Count > 0 && (ShowRootLines || e.Node.Parent != null))
        {
            float radius = Math.Max(3,3 * DeviceDpi / 96f),cx = iconLeft - Indent / 2f - 2,cy = row.Top + row.Height / 2f;
            using var pen = new Pen(Theme.Text,Math.Max(1,DeviceDpi / 96f));
            PointF[] points = e.Node.IsExpanded ? [new(cx - radius,cy - radius / 2),new(cx,cy + radius / 2),new(cx + radius,cy - radius / 2)] : [new(cx - radius / 2,cy - radius),new(cx + radius / 2,cy),new(cx - radius / 2,cy + radius)];
            e.Graphics.DrawLines(pen,points);
        }
        var textBounds = new Rectangle(label.Left,row.Top,Math.Max(0,ClientSize.Width - label.Left),row.Height);
        Color textColor = e.Node.ForeColor.IsEmpty ? ForeColor : e.Node.ForeColor;
        // Type colours remain on icons; selected labels need enough contrast
        // against the blue row. Keep diagnostic red/yellow visible as well.
        if (selected && textColor != Color.Salmon && textColor != Color.Gold) textColor = Theme.Text;
        TextRenderer.DrawText(e.Graphics,e.Node.Text,e.Node.NodeFont ?? Font,textBounds,textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }
    protected override void OnAfterSelect(TreeViewEventArgs e) { base.OnAfterSelect(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
