using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    readonly FlowLayoutPanel toolRail = new() { Dock = DockStyle.Left, Width = 42, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel, Padding = new Padding(3, 3, 0, 0) };
    readonly EditorTabStrip editorTabs = new() { Dock = DockStyle.Fill, BackColor = Theme.Panel, Margin = Padding.Empty, Padding = Padding.Empty };
    readonly Label editorMetrics = new() { Dock = DockStyle.Right, Width = 120, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 0, 12, 0), ForeColor = Theme.Text };
    readonly Button projectSelector = new ChromeButton { Width = 180, Height = 30, TextAlign = ContentAlignment.MiddleLeft, FlatStyle = FlatStyle.Flat, BackColor = Color.Transparent, ForeColor = Theme.Text, Margin = new Padding(5, 5, 12, 0) };
    readonly Dictionary<Document, EditorTab> documentTabs = [];
    readonly Dictionary<Document, (int Start, int Length, Point Scroll)> editorPositions = [];
    readonly ImageList fileImages = new() { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(16, 16) };
    Document? visibleTab;
    Document? activeSector;
    string? ActiveSectorPath => activeSector?.Path ?? Project.SectorPath;
    bool HasEditorDocument => Current.Path != null || Current.Text.Length > 0;

    void BuildIdeChrome()
    {
        var toolbar = new IdeToolbar { Dock = DockStyle.Top, Height = 42 };
        var menus = new IdeToolbarGroup { Dock = DockStyle.Left, Width = 520, WrapContents = false };
        projectSelector.FlatAppearance.BorderSize = 0; projectSelector.FlatAppearance.MouseOverBackColor = Theme.Surface;
        projectSelector.Click += (_, _) => Theme.ShowMenu(SectorCommands(), projectSelector, new Point(0, projectSelector.Height)); menus.Controls.Add(projectSelector);
        void Menu(string label, Func<ContextMenuStrip> create)
        {
            var button = Theme.Button(L, label, () => { }, label == "Tools" ? 70 : 58);
            button.Height = 30; button.Margin = new Padding(0, 5, 0, 0); button.BackColor = Color.Transparent; button.FlatAppearance.BorderSize = 0;
            button.Click += (_, _) => Theme.ShowMenu(create(), button, new Point(0, button.Height)); menus.Controls.Add(button);
            void TranslateMenu()
            {
                button.Text = label == "Edit" && Preferences.Language == "ru" ? "Правка" : L.T(label);
                button.Width = Math.Clamp(TextRenderer.MeasureText(button.Text, button.Font).Width + 20, 58, 125);
            }
            L.Changed += TranslateMenu; button.Disposed += (_, _) => L.Changed -= TranslateMenu; TranslateMenu();
        }
        Menu("File", FileCommands); Menu("Edit", EditCommands); Menu("Tools", ToolCommands);
        toolbar.Controls.Add(menus); toolbar.Controls.Add(headerControls);
        Body.Controls.Add(toolRail);
        var statusBar = new Panel { Dock = DockStyle.Bottom, Height = 26, BackColor = Theme.Panel };
        statusBar.Controls.Add(status); statusBar.Controls.Add(editorMetrics); Body.Controls.Add(statusBar); Body.Controls.Add(toolbar);
        _ = fileImages.Handle;
        foreach (var kind in Enum.GetValues<FileIconKind>())
        {
            using var bitmap = new Bitmap(16, 16); using var g = Graphics.FromImage(bitmap); g.Clear(Color.Transparent);
            FileVisuals.DrawIcon(g, new Rectangle(0, 0, 16, 16), kind); fileImages.Images.Add(FileVisuals.Key(kind), bitmap);
        }
        tree.ImageList = fileImages;
        L.Changed += RefreshIdeChrome;
        editorTabs.SizeChanged += (_, _) => { if (documentTabs.TryGetValue(Current, out var tab)) editorTabs.ScrollControlIntoView(tab); };
        TrackEditorTab(Current); RefreshIdeChrome();
    }
    Panel PaneHeader(string label, params Control[] actions)
    {
        var row = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = Theme.Panel };
        var title = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 0, 0), ForeColor = Theme.Text };
        L.Bind(title, label); row.Controls.Add(title);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Theme.Panel };
        buttons.Controls.AddRange(actions); row.Controls.Add(buttons);
        row.Paint += (_, e) => { using var pen = new Pen(Theme.Divider); e.Graphics.DrawLine(pen, 0, row.Height - 1, row.Width, row.Height - 1); };
        return row;
    }
    IconButton ActionIcon(string icon, string label, Action action)
    {
        var button = new IconButton(icon); button.AccessibleName = L.T(label); tooltips.SetToolTip(button, L.T(label)); button.Click += (_, _) => action(); return button;
    }
    void Command(ContextMenuStrip menu, string key, Action action, Keys shortcut = Keys.None, string? shortcutText = null)
    {
        var item = new ToolStripMenuItem { ShortcutKeys = shortcut }; if (shortcutText != null) item.ShortcutKeyDisplayString = shortcutText; L.Bind(item, key); item.Click += (_, _) => action(); menu.Items.Add(item);
    }
    ContextMenuStrip FileCommands()
    {
        var menu = Theme.Menu();
        Command(menu, "Open full sector", () => ChooseFile(true)); Command(menu, "Open single file", () => ChooseFile(), Keys.Control | Keys.O);
        menu.Items.Add(new ToolStripSeparator()); Command(menu, "Create file", CreateFile); Command(menu, "Create folder", CreateFolder);
        menu.Items.Add(new ToolStripSeparator()); Command(menu, "Save", () => Save(), Keys.Control | Keys.S); Command(menu, "Save a copy", () => Save(true), Keys.Control | Keys.Shift | Keys.S);
        return menu;
    }
    ContextMenuStrip SectorCommands()
    {
        var menu = Theme.Menu(); menu.ShowItemToolTips = true;
        Command(menu, "Open full sector", () => ChooseFile(true)); menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(L.T("Recent sectors")) { Enabled = false });
        if (Preferences.RecentSectors.Count == 0) menu.Items.Add(new ToolStripMenuItem(L.T("No recent sectors")) { Enabled = false });
        foreach (string path in Preferences.RecentSectors)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (Preferences.RecentSectors.Count(p => string.Equals(Path.GetFileNameWithoutExtension(p), name, StringComparison.OrdinalIgnoreCase)) > 1)
                name += " — " + Path.GetDirectoryName(path);
            var item = new ToolStripMenuItem(name.Replace("&", "&&")) { Tag = path, ToolTipText = path, Checked = string.Equals(path, ActiveSectorPath, StringComparison.OrdinalIgnoreCase) };
            item.Click += (_, _) => OpenFile(path, true); menu.Items.Add(item);
        }
        return menu;
    }
    ContextMenuStrip EditCommands()
    {
        var menu = Theme.Menu(); Command(menu, "Undo", () => Undo(), Keys.Control | Keys.Z); Command(menu, "Redo", () => Undo(true), Keys.Control | Keys.Y);
        menu.Items.Add(new ToolStripSeparator()); Command(menu, "Copy", () => Editor.Copy(), Keys.Control | Keys.C); Command(menu, "Paste", () => Editor.Paste(DataFormats.GetFormat(DataFormats.UnicodeText)), Keys.Control | Keys.V);
        menu.Items.Add(new ToolStripSeparator()); Command(menu, "Find", () => ShowFind(false), Keys.Control | Keys.F); Command(menu, "Find and replace", () => ShowFind(true), Keys.Control | Keys.H);
        Command(menu, "Find and replace in selection", () => ShowFind(true, true)); Command(menu, "Toggle line comments", ToggleComments, Keys.Control | Keys.OemQuestion, "Ctrl+/");
        return menu;
    }
    ContextMenuStrip ToolCommands()
    {
        var menu = Theme.Menu();
        if (ProcedureFile) { Command(menu,"Insert runway threshold",InsertRunwayThreshold); menu.Items.Add(new ToolStripSeparator()); }
        if (Map.EditMode == MapEditMode.Air) { Command(menu,"Procedure with automatic turns",() => ActivateMapTool(MapTool.SmoothProcedure)); menu.Items.Add(new ToolStripSeparator()); }
        var tabs = new ToolStripMenuItem(L.T("Open tabs"));
        foreach (var pair in documentTabs)
        { var item = new ToolStripMenuItem(pair.Value.Label) { Checked = pair.Key == Current }; var doc = pair.Key; item.Click += (_, _) => { if (SwitchDocument(doc)) Editor.Focus(); }; tabs.DropDownItems.Add(item); }
        menu.Items.Add(tabs); menu.Items.Add(new ToolStripSeparator());
        Command(menu, "Coordinate converter", () => Dialogs.Converter(this, L, new Document { Text = Editor.SelectedText }, "Coordinates", InsertAtCaret));
        foreach (string mode in new[] { "TFL → GEO", "GEO → TFL" }) Command(menu, mode, () => Dialogs.Converter(this, L, new Document { Text = Editor.SelectedText }, mode, InsertAtCaret));
        menu.Items.Add(new ToolStripSeparator()); Command(menu, "Insert template", InsertTemplate); Command(menu, "Focus coordinate", FocusCoordinate);
        menu.Items.Add(new ToolStripSeparator()); Command(menu, "Check syntax", () => ShowProblems(false)); Command(menu, "Check entire sector", () => ShowProblems(true));
        menu.Items.Add(new ToolStripSeparator()); Command(menu,"Recover after a crash",() => OfferRecovery());
        return menu;
    }
    static string FileImageKey(string path) => FileVisuals.Key(FileVisuals.Kind(path));

    void TrackEditorTab(Document doc)
    {
        if (doc.Path == null && doc.Text.Length == 0) return;
        if (documentTabs.ContainsKey(doc)) return;
        int position = editorTabs.Controls.Count;
        foreach (var pair in documentTabs.ToArray())
        {
            if (pair.Key.Path == null && pair.Key.Text.Length == 0 || doc.Path != null && string.Equals(pair.Key.Path, doc.Path, StringComparison.OrdinalIgnoreCase))
            { position = Math.Min(position, editorTabs.Controls.GetChildIndex(pair.Value)); editorTabs.Controls.Remove(pair.Value); pair.Value.Dispose(); documentTabs.Remove(pair.Key); editorPositions.Remove(pair.Key); }
        }
        var tab = new EditorTab(doc, () => { if (SwitchDocument(doc)) Editor.Focus(); }, () => CloseEditorTab(doc)) { Font = Font, TabStop = false };
        documentTabs[doc] = tab; editorTabs.Controls.Add(tab); editorTabs.Controls.SetChildIndex(tab, position);
        tooltips.SetToolTip(tab, doc.Path ?? L.T("Untitled"));
    }
    void CloseEditorTab(Document doc)
    {
        if (!documentTabs.TryGetValue(doc, out var tab)) return;
        if (doc != Current && doc.Dirty && !SwitchDocument(doc)) return;
        if (doc == Current && !Guard(true)) return;
        int index = editorTabs.Controls.GetChildIndex(tab);
        documentTabs.Remove(doc); editorPositions.Remove(doc); editorTabs.Controls.Remove(tab); tab.Dispose();
        if (doc == Current)
        {
            var next = editorTabs.Controls.OfType<EditorTab>().ElementAtOrDefault(Math.Max(0, index - 1));
            ActivateDocument(next?.Document ?? new Document(),true);
        }
        else RefreshIdeChrome();
    }
    void CycleEditorTab(bool backwards)
    {
        var tabs = editorTabs.Controls.OfType<EditorTab>().ToArray(); if (tabs.Length < 2) return;
        int current = Array.FindIndex(tabs, t => t.Document == Current);
        int next = (current + (backwards ? tabs.Length - 1 : 1)) % tabs.Length;
        if (SwitchDocument(tabs[next].Document)) Editor.Focus();
    }
    void RememberEditorPosition()
    {
        if (!Editor.IsHandleCreated || !documentTabs.ContainsKey(Current)) return;
        var scroll = Point.Empty; SendMessage(Editor.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref scroll);
        editorPositions[Current] = (Editor.SelectionStart, Editor.SelectionLength, scroll);
    }
    void SelectCurrentTreeNode()
    {
        if (Current.Path == null) return;
        if (treeNodesByPath.TryGetValue(Current.Path,out var selected)) { tree.SelectedNode = selected; selected.EnsureVisible(); }
    }
    void RestoreEditorPosition(Document doc)
    {
        if (!editorPositions.TryGetValue(doc, out var position)) return;
        Editor.Select(position.Start, position.Length); var scroll = position.Scroll; SendMessage(Editor.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref scroll);
    }
    void RefreshIdeChrome()
    {
        if (runwayThresholdButton != null) runwayThresholdButton.Visible = ProcedureFile;
        if (Project.SectorPath == null && Formats.Ext(Current.Path) == ".isc") activeSector = Current;
        bool selected = HasEditorDocument;
        if (selected) TrackEditorTab(Current);
        else if (documentTabs.Remove(Current, out var emptyTab))
        { editorTabs.Controls.Remove(emptyTab); emptyTab.Dispose(); editorPositions.Remove(Current); }
        Editor.SetEmptyMessage(selected ? "" : L.T("No file selected"));
        gutter.Visible = selected;
        if (!selected) { errorMarkers.Hide(); colorCompletion.Hide(); }
        CaptionLabel.Text = selected ? (Current.Dirty ? "* " : "") + (Current.Path == null ? L.T("Untitled") : Path.GetFileName(Current.Path)) + " — " + Program.ProductName : Program.ProductName;
        foreach (var pair in documentTabs)
        {
            var tab = pair.Value; string label = pair.Key.Path == null ? L.T("Untitled") : Path.GetFileName(pair.Key.Path);
            if (tab.Label != label) { tab.Label = label; tab.Width = Math.Clamp(TextRenderer.MeasureText(label, tab.Font).Width + (int)(67 * DeviceDpi / 96f), (int)(140 * DeviceDpi / 96f), (int)(240 * DeviceDpi / 96f)); tab.AccessibleName = label; tooltips.SetToolTip(tab, pair.Key.Path ?? label); }
            tab.Active = pair.Key == Current; tab.Invalidate();
        }
        if (visibleTab != Current && documentTabs.TryGetValue(Current, out var active)) { visibleTab = Current; editorTabs.ScrollControlIntoView(active); }
        string project = Project.Folder == null ? L.T("Sector") : Path.GetFileName(Project.Folder);
        string? sectorPath = ActiveSectorPath;
        string sectorName = sectorPath == null ? L.T("Sector") : Path.GetFileNameWithoutExtension(sectorPath);
        projectSelector.Text = sectorName + "  ▾";
        if (projectSelector.AccessibleDescription != (sectorPath ?? ""))
        { projectSelector.AccessibleDescription = sectorPath ?? ""; tooltips.SetToolTip(projectSelector, sectorPath ?? L.T("Open full sector")); }
        string name = Current.Path == null ? L.T("Untitled") : Project.Folder == null ? Path.GetFileName(Current.Path) : string.Join("   ›   ",Path.GetRelativePath(Project.Folder, Current.Path).Split(Path.DirectorySeparatorChar));
        status.Text = selected ? project + "   ›   " + name : L.T("No file selected");
        UpdateCaretStatus();
    }
    void UpdateCaretStatus()
    {
        if (!HasEditorDocument) { editorMetrics.Text = ""; return; }
        if (!Editor.IsHandleCreated) return;
        int caret = Editor.SelectionStart, line = Editor.GetLineFromCharIndex(caret);
        int column = caret - Math.Max(0, Editor.GetFirstCharIndexFromLine(line)) + 1;
        editorMetrics.Text = $"{line + 1}:{column}";
    }
}
