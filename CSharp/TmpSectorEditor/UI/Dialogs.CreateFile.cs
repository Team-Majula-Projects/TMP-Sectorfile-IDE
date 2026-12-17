using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static void CreateSectorFile(IWin32Window owner,Localization l,string root,string initialFolder,Func<string,CancellationToken,bool> create)
    {
        using var window = new DialogWindow(l,"Create file",720,710);
        using var pending = new CancellationTokenSource(); window.FormClosed += (_,_) => pending.Cancel();
        var sector = window.Field("Sector folder",root,630); sector.Name = "new-file-root"; sector.ReadOnly = true;
        var folders = new TreeView { Name = "new-file-folders",Width = 630,Height = 210,HideSelection = false,ShowLines = false,FullRowSelect = true,BackColor = Theme.Background,ForeColor = Theme.Text,BorderStyle = BorderStyle.FixedSingle }; window.Content.Controls.Add(folders);
        var folder = window.Field("Folder",Path.GetRelativePath(root,initialFolder),630); folder.Name = "new-file-folder";
        var name = window.Field("File name:","",630); name.Name = "new-file-name";
        var types = SectorFileDialogs.Extensions.ToArray();
        var type = window.Choice("File type",types.Select(ext => SectorFileDialogs.Caption(l,ext)),630); type.Name = "new-file-type";
        var preview = new Label { Name = "new-file-preview",Width = 630,Height = 44,ForeColor = Theme.Muted,AutoEllipsis = true }; window.Content.Controls.Add(preview);
        var error = new Label { Name = "new-file-error",Width = 630,Height = 42,ForeColor = Color.Salmon }; window.Content.Controls.Add(error);
        bool synchronizing = false,creating = false;
        string Target() => SectorFileDialogs.TargetPath(root,folder.Text,name.Text,type.SelectedIndex >= 0 ? types[type.SelectedIndex] : "");
        void Update()
        {
            if (synchronizing || creating) return;
            bool valid = false; error.Text = ""; preview.Text = "";
            try
            {
                string path = Target(); preview.Text = path;
                if (File.Exists(path) || Directory.Exists(path)) error.Text = l.T("A file or folder with this name already exists.");
                else valid = true;
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or IOException or UnauthorizedAccessException)
            { if (name.Text.Length > 0) error.Text = l.T(ex.Message); }
            if (window.AcceptButton is Control button) button.Enabled = valid;
        }
        void Populate(TreeNode node)
        {
            if (node.Tag is not string path || node.Nodes.Count != 1 || node.Nodes[0].Tag != null) return;
            node.Nodes.Clear();
            try
            {
                var options = new EnumerationOptions { IgnoreInaccessible = true,AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
                foreach (string directory in Directory.EnumerateDirectories(path,"*",options).Order(StringComparer.OrdinalIgnoreCase))
                { var child = new TreeNode(Path.GetFileName(directory)) { Tag = directory }; child.Nodes.Add(new TreeNode()); node.Nodes.Add(child); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error.Text = l.T(ex.Message); }
        }
        void Reload()
        {
            string selected;
            try { selected = Path.GetFullPath(Path.IsPathRooted(folder.Text) ? folder.Text : Path.Combine(root,folder.Text)); }
            catch (Exception ex) when (ex is ArgumentException or IOException) { selected = root; }
            folders.BeginUpdate();
            try
            {
                folders.Nodes.Clear(); var node = new TreeNode(Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) is { Length: > 0 } caption ? caption : root) { Tag = root };
                node.Nodes.Add(new TreeNode()); folders.Nodes.Add(node); node.Expand(); Populate(node);
                if (SectorFileDialogs.Within(root,selected))
                    foreach (string part in Path.GetRelativePath(root,selected).Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar).Where(part => part != "." && part.Length > 0))
                    { Populate(node); var child = node.Nodes.Cast<TreeNode>().FirstOrDefault(child => child.Text.Equals(part,StringComparison.OrdinalIgnoreCase)); if (child == null) break; node.Expand(); node = child; }
                folders.SelectedNode = node; node.EnsureVisible();
            }
            finally { folders.EndUpdate(); }
        }
        folders.BeforeExpand += (_,e) => { if (e.Node != null) Populate(e.Node); };
        folders.AfterSelect += (_,e) => { if (e.Node?.Tag is string path) folder.Text = Path.GetRelativePath(root,path); };
        folder.TextChanged += (_,_) => Update();
        name.TextChanged += (_,_) =>
        {
            if (synchronizing) return;
            int index = Array.FindIndex(types,ext => ext.Equals(Formats.Ext(name.Text.Trim()),StringComparison.OrdinalIgnoreCase));
            if (index >= 0) { synchronizing = true; try { type.SelectedIndex = index; } finally { synchronizing = false; } }
            Update();
        };
        type.SelectedIndexChanged += (_,_) =>
        {
            if (synchronizing) return;
            if (SectorFileDialogs.Extensions.Contains(Formats.Ext(name.Text.Trim()),StringComparer.OrdinalIgnoreCase))
            { synchronizing = true; try { name.Text = Path.ChangeExtension(name.Text.Trim(),types[type.SelectedIndex]); } finally { synchronizing = false; } }
            Update();
        };
        var refresh = Theme.Button(l,"Refresh folders",Reload,180); refresh.Name = "new-file-refresh"; window.Content.Controls.Add(refresh);
        window.Buttons(() =>
        {
            if (creating) return;
            try
            {
                string path = Target();
                if (File.Exists(path) || Directory.Exists(path)) { error.Text = l.T("A file or folder with this name already exists."); return; }
                creating = true; window.Content.Enabled = false;
                if (create(path,pending.Token)) window.Close();
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException) { error.Text = l.T(ex.Message); }
            finally { creating = false; if (!window.IsDisposed) window.Content.Enabled = true; }
        },"Create file");
        var buttons = window.Content.Controls[window.Content.Controls.Count - 1]; buttons.Dock = DockStyle.Bottom; buttons.AutoSize = false; buttons.Height = 52; buttons.Padding = new Padding(12,5,0,0);
        window.Content.Parent!.Controls.Add(buttons); window.Content.BringToFront();
        Reload(); Update(); window.Shown += (_,_) => name.Focus(); window.ShowDialog(owner);
    }
}
