using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunTreeSelectionTests(string temp)
    {
        Run("file tree selection paints consistent full rows for files folders and inactive focus",() =>
        {
            string folder = Path.Combine(temp,"tree-selection"),nested = Path.Combine(folder,"Include"); Directory.CreateDirectory(nested);
            string path = Path.Combine(folder,"sector.isc"); File.WriteAllText(path,"[GEO]\n"); File.WriteAllText(Path.Combine(nested,"lines.geo"),"55;37;56;38;APRON;\n");
            using var main = new MainWindow(Path.Combine(temp,"tree-selection.json")) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); Application.DoEvents();
            var tree = (TreeView)typeof(MainWindow).GetField("tree",BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!;
            var root = tree.Nodes[0]; root.Expand(); var include = root.Nodes.Cast<TreeNode>().Single(node => node.Tag as string == nested);
            foreach (var node in new[] { include,root.Nodes.Cast<TreeNode>().Single(node => node.Tag as string == path) })
            {
                tree.SelectedNode = node;
                foreach (bool focused in new[] { true,false })
                {
                    if (focused) tree.Focus(); else main.Editor.Focus(); Application.DoEvents(); tree.Refresh();
                    using var bitmap = new Bitmap(tree.Width,tree.Height); tree.DrawToBitmap(bitmap,tree.ClientRectangle);
                    bitmap.Save(Path.Combine(temp,$"tree-selection-{(node == include ? "folder" : "file")}-{focused}.png"));
                    var expected = focused ? Theme.Selected : Theme.InactiveSelection;
                    int y = node.Bounds.Top + 1;
                    foreach (int x in new[] { 1,Math.Max(1,node.Bounds.Left - 2),tree.ClientSize.Width - 6 })
                        Check(bitmap.GetPixel(x,y).ToArgb() == expected.ToArgb(),$"selection background uniform at {x},{y}, focused={focused}: {bitmap.GetPixel(x,y)}");
                    Check(Enumerable.Range(node.Bounds.Left,Math.Min(node.Bounds.Width,bitmap.Width - node.Bounds.Left)).Any(x => Enumerable.Range(node.Bounds.Top,node.Bounds.Height).Any(yy => bitmap.GetPixel(x,yy).ToArgb() == Theme.Text.ToArgb())),"selected filename remains readable on its background");
                    Check(tree.SelectedNode == node,"painting keeps selected node");
                }
            }
            int hitY = include.Bounds.Top + include.Bounds.Height / 2;
            var expander = Enumerable.Range(0,include.Bounds.Left).Where(x => tree.HitTest(x,hitY).Location.HasFlag(TreeViewHitTestLocations.PlusMinus)).ToArray();
            Check(expander.Length > 0,"native folder expander remains available");
            using (var bitmap = new Bitmap(tree.Width,tree.Height))
            {
                tree.DrawToBitmap(bitmap,tree.ClientRectangle);
                Check(expander.Any(x => Enumerable.Range(include.Bounds.Top,include.Bounds.Height).Any(y => bitmap.GetPixel(x,y).ToArgb() == Theme.Text.ToArgb())),"painted chevron matches the native expander hit area");
                Check(bitmap.GetPixel(tree.ClientSize.Width - 6,include.Bounds.Top + 1).ToArgb() == tree.BackColor.ToArgb(),"previous selected row is cleared completely");
            }
            include.Expand(); Application.DoEvents();
            var child = include.Nodes[0]; Check(child.IsVisible && tree.HitTest(child.Bounds.Left + 2,child.Bounds.Top + 12).Node == child,"expanded file uses native label hit testing");
            include.Collapse(); Check(!child.IsVisible,"folder collapse still hides children");
        });
    }
}
