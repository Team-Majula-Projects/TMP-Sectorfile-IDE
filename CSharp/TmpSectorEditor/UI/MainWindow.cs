using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow : DarkWindow
{
    public Preferences Preferences { get; }
    public Localization L { get; }
    public SectorProject Project { get; } = new();
    public MapCanvas Map { get; }
    public SectorTextBox Editor { get; } = new() { Dock = DockStyle.Fill, AcceptsTab = true, WordWrap = false, DetectUrls = false, HideSelection = false, BorderStyle = BorderStyle.None, BackColor = Theme.Background, ForeColor = Theme.Text, Font = new Font("Consolas", 11) };
    public Document Current { get; private set; } = new();
    readonly TreeView tree = new ProjectTreeView() { Dock = DockStyle.Fill, HideSelection = false, BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, ShowLines = false, FullRowSelect = true, Indent = 18, ItemHeight = 24 };
    readonly ListView layers = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None };
    readonly FlowLayoutPanel headerControls = new IdeToolbarGroup { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Padding = new Padding(0, 3, 8, 0) };
    readonly Panel filePane = new() { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Theme.Panel }, textPane = new() { Dock = DockStyle.Fill, Margin = Padding.Empty }, mapPane = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    readonly TableLayoutPanel workspace = new() { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 3, BackColor = Theme.Divider, Padding = Padding.Empty };
    readonly Label status = new() { Dock = DockStyle.Fill, Height = 26, ForeColor = Theme.Text, BackColor = Theme.Panel, Padding = new Padding(12, 4, 0, 0), AutoEllipsis = true };
    readonly Label warning = new() { Dock = DockStyle.Top, Height = 29, ForeColor = Color.Gold, BackColor = Theme.Panel, Visible = false };
    readonly Panel gutter = new() { Dock = DockStyle.Left, Width = 48, BackColor = Theme.Background };
    readonly CheckBox autosave = new() { AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(8, 9, 3, 3) };
    readonly Button manualSave;
    readonly Button language;
    readonly ComboBox colorChoice;
    readonly Panel colorSwatch = new() { Width = 22, Height = 24, Margin = new Padding(4, 7, 4, 0), BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
    readonly System.Windows.Forms.Timer autosaveTimer = new() { Interval = 500 }, refreshTimer = new() { Interval = 250 };
    readonly System.Windows.Forms.Timer highlightTimer = new() { Interval = 150 };
    readonly System.Windows.Forms.Timer viewportHighlightTimer = new() { Interval = 32 };
    readonly System.Windows.Forms.Timer hintTimer = new() { Interval = 350 };
    Point hintLocation;
    int hintOffset = -1;
    readonly ToolTip editorHint = new() { AutoPopDelay = 15000, ShowAlways = true };
    readonly ToolTip tooltips = new() { AutoPopDelay = 15000, InitialDelay = 500 };
    readonly Dictionary<MapTool, IconButton> toolButtons = [];
    readonly Dictionary<string, IconButton> panelButtons = [];
    readonly Dictionary<Document, (Stack<string> Undo, Stack<string> Redo)> history = [];
    readonly Dictionary<Document, HashSet<Document>> linkedDocuments = [];
    readonly Dictionary<string, List<Problem>> problems = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> treeFilePaths = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,TreeNode> treeNodesByPath = new(StringComparer.OrdinalIgnoreCase);
    int treeCheckVersion;
    readonly ListBox colorCompletion = new() { Visible = false, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Surface, ForeColor = Theme.Text, IntegralHeight = false, TabStop = false };
    int colorCompletionStart = -1;
    readonly ErrorScrollMarkers errorMarkers = new();
    bool loading, updatingLayers, highlighting;
    (Document? Document, string? Text, List<Problem>? Issues, int Begin, int End) highlighted;
    DateTime lastTyping = DateTime.MinValue;
    bool filesVisible = true, textVisible = true, mapVisible = true;
    readonly float[] paneWeights = [22, 46, 32];
    readonly Panel[] paneGrips = [new(), new()];
    Form? findWindow;
    const int WM_SETREDRAW = 0xB, EM_GETSCROLLPOS = 0x4DD, EM_SETSCROLLPOS = 0x4DE;
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int message, IntPtr w, ref Point l);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int message, ref Point w, IntPtr l);

    public MainWindow(string? settingsPath = null)
    {
        Preferences = new(settingsPath); L = new(Preferences); Text = "TMP Sector Editor"; Size = new(1440, 900); MinimumSize = new(850, 500); StartPosition = FormStartPosition.CenterScreen;
        if (Preferences.ColorSchemePath is {} scheme && File.Exists(scheme)) try { Project.ApplyScheme(scheme); } catch (Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        CaptionLabel.TextAlign = ContentAlignment.MiddleCenter; CaptionLabel.Padding = new Padding(34, 0, 0, 0); var brand = new PictureBox { Width = 20, Height = 20, Location = new(9, 7), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Caption.BackColor, Image = Icon?.ToBitmap() }; CaptionLabel.Controls.Add(brand);
        var maximize = new ChromeButton { WindowStateIcon = true, Dock = DockStyle.Right, Width = 36, FlatStyle = FlatStyle.Flat, BackColor = Caption.BackColor, ForeColor = Theme.Text }; maximize.FlatAppearance.BorderSize = 0; maximize.Click += (_, _) => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        void UpdateMaximizeButton()
        {
            maximize.AccessibleName = L.T(WindowState == FormWindowState.Maximized ? "Restore window" : "Maximize window");
            tooltips.SetToolTip(maximize,maximize.AccessibleName); maximize.Invalidate();
        }
        Resize += (_, _) => UpdateMaximizeButton(); L.Changed += UpdateMaximizeButton; UpdateMaximizeButton();
        var minimize = new ChromeButton { Text = "—", Dock = DockStyle.Right, Width = 36, FlatStyle = FlatStyle.Flat, BackColor = Caption.BackColor, ForeColor = Theme.Text }; minimize.FlatAppearance.BorderSize = 0; minimize.Click += (_, _) => WindowState = FormWindowState.Minimized; Caption.Controls.Add(maximize); Caption.Controls.Add(minimize); CaptionLabel.BringToFront();
        Caption.Controls.SetChildIndex(minimize, 1); Caption.Controls.SetChildIndex(maximize, 2);
        Caption.Controls.SetChildIndex(Caption.Controls.OfType<Button>().First(b => b != minimize && b != maximize), 3);
        language = new ChromeButton { Width = 54, Height = 30, Margin = new Padding(4,3,4,0), BackColor = Theme.Surface, ForeColor = Theme.Text };
        language.FlatAppearance.BorderSize = 1; language.FlatAppearance.BorderColor = Theme.Border; language.FlatAppearance.MouseOverBackColor = Theme.Hover;
        language.Click += (_, _) => L.Switch(Preferences.Language == "ru" ? "en" : "ru");
        void UpdateLanguageButton()
        {
            bool russian = Preferences.Language == "ru";
            language.Text = russian ? "ENG" : "RUS";
            language.AccessibleName = russian ? "Переключить на английский" : "Switch to Russian";
            tooltips.SetToolTip(language,language.AccessibleName);
        }
        L.Changed += UpdateLanguageButton; language.Disposed += (_, _) => L.Changed -= UpdateLanguageButton;
        UpdateLanguageButton(); headerControls.Controls.Add(language);
        L.Bind(autosave, "Autosave"); autosave.Checked = Preferences.Autosave; autosave.CheckedChanged += (_, _) => { Preferences.Autosave = autosave.Checked; Preferences.Save(); if (manualSave != null) manualSave.Visible = !autosave.Checked; autosaveTimer.Stop(); if (autosave.Checked && Current.Dirty) autosaveTimer.Start(); }; headerControls.Controls.Add(autosave);
        manualSave = Theme.Button(L, "Save", () => Save(), 86); manualSave.Visible = !Preferences.Autosave; headerControls.Controls.Add(manualSave);
        foreach (var (key, label) in new[] { ("files", "Show file structure"), ("text", "Text editor only"), ("map", "Map only") })
        { var button = new IconButton(key) { Checked = true }; panelButtons[key] = button; tooltips.SetToolTip(button, L.T(label)); button.Click += (_, _) => { button.Checked = !button.Checked; if (key == "files") filesVisible = button.Checked; else if (key == "text") textVisible = button.Checked; else mapVisible = button.Checked; UpdateLayout(); }; toolRail.Controls.Add(button); }
        workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Body.Controls.Add(workspace); workspace.Controls.Add(filePane, 0, 0); workspace.Controls.Add(textPane, 1, 0); workspace.Controls.Add(mapPane, 2, 0);
        BuildFiles(); BuildText(); Map = new(Project, L) { Current = Current, ShowVertices = false };
        Map.ChangeProvider(Preferences.MapSatelliteProvider);
        BuildMap();
        BuildIdeChrome();
        BuildPaneGrips();
        Editor.Parent!.Controls.Add(colorCompletion); colorCompletion.Font = Editor.Font;
        colorCompletion.DrawItem += DrawSectionCompletion; colorCompletion.MouseMove += SectionCompletionHint;
        Editor.ScrollBars = RichTextBoxScrollBars.ForcedBoth;
        Editor.Parent.Controls.Add(errorMarkers);
        errorMarkers.LineSelected += line =>
        {
            int index = Editor.GetFirstCharIndexFromLine(line - 1);
            if (index >= 0) { Editor.Select(index, 0); Editor.ScrollToCaret(); Editor.Focus(); }
        };
        Editor.Resize += (_, _) => PositionErrorMarkers();
        Editor.LocationChanged += (_, _) => PositionErrorMarkers();
        Editor.SelectionChanged += (_, _) => { if (!loading && !highlighting) { UpdateCaretStatus(); gutter.Invalidate(); if (colorCompletion.Visible) UpdateColorCompletion(); } };
        colorCompletion.MouseClick += (_, e) =>
        {
            int index = colorCompletion.IndexFromPoint(e.Location); if (index < 0) return;
            if (completionContext?.Kind == CompletionKind.Section && SectionUnavailable((string)colorCompletion.Items[index])) { Editor.Focus(); return; }
            colorCompletion.SelectedIndex = index; AcceptColorCompletion();
        };
        Editor.LostFocus += (_, _) => { if (!colorCompletion.ContainsFocus) DismissEditorCompletion(); };
        Editor.VScroll += (_, _) => DismissEditorCompletion(); Editor.HScroll += (_, _) => DismissEditorCompletion();
        Editor.MouseDown += (_, _) => DismissEditorCompletion();
        Map.Edited += (doc, value) => { if (SwitchDocument(doc)) ApplyText(doc, value); }; Map.SourceSelected += (doc,v) => SelectMapSource(doc,v.Offset,v.Length); Map.SourceRangeSelected += SelectMapSource;
        Map.RunwayMarkingRequested += anchor => Dialogs.RunwayMarking(this, L, Map, anchor, CaptureAppendTarget()); Map.HoldingRequested += OpenHolding; Map.ParameterFigureRequested += OpenAirFigure; Map.Drawn += AppendGeometry; Map.DrawnToDocument += (doc,value,ext) => AppendGeometryCore(value,ext,false,doc); Map.NamedPointRequested += AddNamedPoint; Map.Status += message => status.Text = message; Map.ToolChanged += tool => { foreach (var item in toolButtons) item.Value.Checked = item.Key == tool; };
        Map.LaunchDrawn += (circle, text) => AppendLaunchGeometry(circle, text, Map.LaunchTflPath, Map.LaunchGeoPath);
        colorChoice = new ComboBox { Width = 135, DropDownStyle = ComboBoxStyle.DropDown, BackColor = Theme.Background, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat, Margin = new Padding(5, 7, 0, 0), Text = "<APRON>" };
        mapTools.Controls.Add(colorChoice); mapTools.Controls.Add(colorSwatch); colorChoice.DropDown += (_, _) => RefreshColors(); colorChoice.TextChanged += (_, _) => UpdateDrawingColor();
        Map.ObjectSelectionChanged += SyncSelectedObjectColor;
        colorChoice.SelectionChangeCommitted += (_,_) => CommitMapColor(); colorChoice.Validated += (_,_) => CommitMapColor();
        colorChoice.KeyDown += (_,e) => { if (e.KeyCode == Keys.Enter) { CommitMapColor(); e.SuppressKeyPress = true; } };
        colorSwatch.Cursor = Cursors.Hand; colorSwatch.Click += (_,_) => ChooseMapColor(); tooltips.SetToolTip(colorSwatch,L.T("Choose colour"));
        autosaveTimer.Tick += (_, _) => { autosaveTimer.Stop(); if (Preferences.Autosave) SaveAutomatic(); }; refreshTimer.Tick += (_, _) => { refreshTimer.Stop(); StartDocumentAnalysis(); };
        highlightTimer.Tick += (_, _) => { highlightTimer.Stop(); HighlightVisible(); };
        viewportHighlightTimer.Tick += (_, _) => { viewportHighlightTimer.Stop(); HighlightVisible(); };
        hintTimer.Tick += (_, _) => { hintTimer.Stop(); UpdateEditorHint(); };
        Editor.MouseLeave += (_, _) => ClearEditorHint();
        Editor.MouseDown += (_, _) => ClearEditorHint();
        Editor.TextChanged += (_, _) => ClearEditorHint();
        Editor.VScroll += (_, _) => ClearEditorHint();
        Editor.HScroll += (_, _) => ClearEditorHint();
        Editor.TextChanged += OnEditorChanged; Editor.KeyDown += EditorKeyDown; Editor.VScroll += (_, _) => { gutter.Invalidate(); QueueViewportHighlight(); }; Editor.MouseMove += EditorMouseMove;
        Editor.Resize += (_, _) => { gutter.Invalidate(); QueueViewportHighlight(); };
        Editor.MouseDown += (_, e) => { if ((ModifierKeys & Keys.Control) == 0 || e.Button != MouseButtons.Left) return; FollowReference(Editor.GetCharIndexFromPosition(e.Location)); };
        gutter.Paint += DrawGutter; gutter.Resize += (_, _) => gutter.Invalidate();
        gutter.MouseMove += GutterMouseMove; gutter.MouseDown += GutterMouseDown;
        gutter.MouseLeave += (_, _) => { gutter.Cursor = Cursors.Default; gutterColorTip = ""; tooltips.SetToolTip(gutter, ""); };
        L.Changed += () => { ClearEditorHint(); layers.Columns[0].Text = L.T("File"); layers.Columns[1].Text = L.T("Display"); RefreshDocument(); BuildTree(); RefreshLayers(); };
        FormClosing += (_, e) => { if (!Guard()) e.Cancel = true; }; FormClosed += (_, _) => CompleteRecovery(); Shown += (_, _) => { WindowState = FormWindowState.Maximized; UpdateLayout(); Map.Fit(); Editor.Focus(); };
        RefreshDocument(); UpdateLayout(); EnableFileDrop(this);
    }
    readonly FlowLayoutPanel mapTools = new() { Dock = DockStyle.Top, Height = 42, MinimumSize = new Size(0, 40), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, BackColor = Theme.Panel };
    void BuildFiles()
    {
        var open = ActionIcon("folder", "Open single file", () => ChooseFile());
        var create = ActionIcon("add", "Create file", () => { });
        create.Click += (_, _) => { var menu = Theme.Menu(); Command(menu, "Create file", CreateFile); Command(menu, "Create folder", CreateFolder); Theme.ShowMenu(menu, create, new Point(0, create.Height)); };
        var more = ActionIcon("more", "File", () => { }); more.Click += (_, _) => Theme.ShowMenu(FileCommands(), more, new Point(0, more.Height));
        var actions = PaneHeader("Project", open, create, more);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Theme.Divider, SplitterWidth = 3 };
        bool sized = false; split.SizeChanged += (_, _) => { if (!sized && split.Height > 350) { split.SplitterDistance = (int)(split.Height * .73); sized = true; } };
        split.Panel1.Controls.Add(tree); split.Panel2.Controls.Add(layers); split.Panel2.Controls.Add(PaneHeader("Map Layers",Theme.Button(L,"Routes…",() => ShowRoutes(),96))); filePane.Controls.Add(split); filePane.Controls.Add(actions);
        layers.Columns.Add(L.T("File"), 180); layers.Columns.Add(L.T("Display"), 80); layers.ItemChecked += (_, e) => { if (updatingLayers || e.Item == null || e.Item.Tag is not Document d) return; d.Visible = e.Item.Checked; Map?.RefreshScene(); };
        layers.MouseDoubleClick += (_, e) => { var hit = layers.HitTest(e.Location); if (hit.Item?.Tag is Document d && hit.SubItem != hit.Item.SubItems[1]) SwitchDocument(d); };
        layers.MouseDown += LayerModeMouseDown; layers.KeyDown += LayerModeKeyDown; layers.ShowItemToolTips = true;
        layers.OwnerDraw = true; layers.DrawColumnHeader += (_, e) => { using var brush = new SolidBrush(Theme.Panel); e.Graphics.FillRectangle(brush, e.Bounds); TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "", layers.Font, e.Bounds, Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter); };
        layers.DrawItem += (_, e) => { if (layers.View != View.Details) e.DrawDefault = true; };
        layers.DrawSubItem += (_, e) =>
        {
            var color = e.Item?.Selected == true ? Theme.Selected : Theme.Panel; using var brush = new SolidBrush(color); e.Graphics.FillRectangle(brush, e.Bounds); var bounds = e.Bounds; float scale = DeviceDpi / 96f;
            if (e.ColumnIndex == 1 && e.Item != null) { DrawLayerMode(e.Graphics,bounds,e.Item); return; }
            if (e.ColumnIndex == 0 && e.Item != null) { var check = new Rectangle(bounds.X + (int)(3 * scale), bounds.Y + (bounds.Height - (int)(12 * scale)) / 2, (int)(12 * scale), (int)(12 * scale)); e.Graphics.DrawRectangle(Pens.Gray, check); if (e.Item.Checked) { using var pen = new Pen(Theme.Accent, 2 * scale); e.Graphics.DrawLines(pen, new PointF[] { new(check.Left + 2 * scale, check.Top + 6 * scale), new(check.Left + 5 * scale, check.Bottom - 2 * scale), new(check.Right - 2 * scale, check.Top + 2 * scale) }); } bounds.X += check.Width + (int)(8 * scale); bounds.Width -= check.Width + (int)(8 * scale); }
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? "", layers.Font, bounds, e.Item?.ForeColor ?? Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        layers.Resize += (_, _) => SizeLayerColumns();
        tree.NodeMouseDoubleClick += (_, e) => { if (e.Node?.Tag is string path && File.Exists(path)) OpenFile(path, false); }; tree.NodeMouseClick += (_, e) => { if (e.Button == MouseButtons.Right) { tree.SelectedNode = e.Node; FileMenu(e.Node?.Tag as string, e.Location); } };
        layers.MouseDown += (_, e) => { if (e.Button == MouseButtons.Right) LayerMenu(e.Location); };
    }
    void BuildText()
    {
        var tools = new Panel { Dock = DockStyle.Top, Height = 36, BackColor = Theme.Panel };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.Panel };
        runwayThresholdButton = Theme.Button(L,"Runway end",InsertRunwayThreshold,112); runwayThresholdButton.Name = "insert-runway-threshold"; runwayThresholdButton.Height = 28; runwayThresholdButton.Margin = new Padding(2,4,2,2); runwayThresholdButton.Visible = false; actions.Controls.Add(runwayThresholdButton);
        fileProblemCounter.FlatAppearance.BorderSize = 0;
        fileProblemCounter.Click += (_, _) => ShowProblems(false); actions.Controls.Add(fileProblemCounter);
        actions.Controls.Add(ActionIcon("search", "Find", () => ShowFind(false)));
        var more = ActionIcon("more", "Tools", () => { }); more.Click += (_, _) => Theme.ShowMenu(ToolCommands(), more, new Point(0, more.Height)); actions.Controls.Add(more);
        var tabViewport = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel }; tabViewport.Controls.Add(editorTabs);
        tools.Controls.Add(tabViewport); tools.Controls.Add(actions);
        var editHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background }; editHost.Controls.Add(Editor); editHost.Controls.Add(gutter); textPane.Controls.Add(editHost); textPane.Controls.Add(warning); textPane.Controls.Add(tools);
        var editorMenu = Theme.Menu(); editorMenu.ShowItemToolTips = true; void Item(string key, Action action) { var item = new ToolStripMenuItem(L.T(key)); item.Click += (_, _) => action(); L.Bind(item, key); editorMenu.Items.Add(item); }
        Item("Copy", () => Editor.Copy()); Item("Paste", () => Editor.Paste(DataFormats.GetFormat(DataFormats.UnicodeText))); Item("Focus coordinate", FocusCoordinate); Item("Check syntax", () => ShowProblems(false)); Item("Check entire sector", () => ShowProblems(true)); Item("Insert template", InsertTemplate); Editor.ContextMenuStrip = editorMenu;
    }
    void BuildMap()
    {
        var edit = BuildMapEditModes();
        var outer = PaneHeader("Map", edit, ActionIcon("fit", "Fit map", () => Map.Fit()), ActionIcon("settings", "Map settings", () => Dialogs.MapSettings(this, L, Map, RestoreColorScheme, ChooseColorScheme)));
        foreach (var (tool, kind, key) in new[] { (MapTool.Pan, "pan", "Pan"), (MapTool.Select, "select", "Transform object"), (MapTool.Edit, "edit", "Edit vertices"), (MapTool.Line, "line", "Draw line"), (MapTool.DashedLine, "dashed", "Dashed line"), (MapTool.LaunchPoint, "launch", "Launch point"), (MapTool.Polygon, "polygon", "Draw polygon"), (MapTool.RunwayMarking, "runway", "Runway and taxiway markings"), (MapTool.Holding, "holding", "Draw holding pattern"), (MapTool.SmoothProcedure, "smooth-route", "Procedure with automatic turns"), (MapTool.Circle, "circle", "Draw circle"), (MapTool.DashedCircle, "circle-dashed", "Dashed circle"), (MapTool.Rectangle, "rectangle", "Draw rectangle"), (MapTool.DashedRectangle, "rectangle-dashed", "Dashed rectangle"), (MapTool.Text, "text", "Draw text"), (MapTool.Point, "point", "Add named point"), (MapTool.Insert, "insert", "Insert vertex on line or polygon"), (MapTool.AiracImport, "airac", "Import AIRAC within FIR"), (MapTool.ZonesImport, "dangerzones", "Special use airspace") })
        {
            var button = new IconButton(kind) { Checked = tool == MapTool.Pan }; toolButtons[tool] = button; mapToolLabels[tool] = key; tooltips.SetToolTip(button, L.T(key)); button.Click += (_, _) => ActivateMapTool(tool); mapTools.Controls.Add(button);
        }
        foreach (var (kind, key, action) in new[] { ("finish", "Finish drawing", (Action)(() => Map.FinishDrawing())), ("undo", "Undo vertex", () => Map.UndoDraft()), ("cancel", "Cancel drawing", () => Map.Cancel()), ("delete", "Delete vertex or selected chain", () => Map.DeleteSelected()) })
        { var button = new IconButton(kind) { Tag = kind }; tooltips.SetToolTip(button, L.T(key)); button.Click += (_, _) => action(); mapTools.Controls.Add(button); }
        mapTools.Visible = false; mapPane.Controls.Add(Map); mapPane.Controls.Add(mapTools); mapPane.Controls.Add(outer); RefreshMapEditMode();
    }
    void UpdateLayout()
    {
        workspace.SuspendLayout(); filePane.Visible = filesVisible; textPane.Visible = textVisible; mapPane.Visible = mapVisible;
        paneGrips[0].Visible = filesVisible && (textVisible || mapVisible); paneGrips[1].Visible = textVisible && mapVisible;
        workspace.ColumnStyles.Clear(); workspace.ColumnStyles.Add(new(SizeType.Percent, filesVisible ? paneWeights[0] : 0)); workspace.ColumnStyles.Add(new(SizeType.Percent, textVisible ? paneWeights[1] : 0)); workspace.ColumnStyles.Add(new(SizeType.Percent, mapVisible ? paneWeights[2] : 0)); workspace.ResumeLayout(); Map?.RefreshScene();
    }
    void BuildPaneGrips()
    {
        for (int i = 0; i < paneGrips.Length; i++)
        {
            int index = i; var grip = paneGrips[i];
            grip.Dock = DockStyle.Right; grip.Width = 3; grip.Cursor = Cursors.VSplit; grip.BackColor = Theme.Divider;
            (i == 0 ? filePane : textPane).Controls.Add(grip); grip.SendToBack();
            int lastX = 0;
            grip.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { lastX = Cursor.Position.X; grip.Capture = true; } };
            grip.MouseMove += (_, _) =>
            {
                if (!grip.Capture) return;
                int x = Cursor.Position.X; int delta = x - lastX; lastX = x;
                ResizePane(index, delta);
            };
            grip.MouseUp += (_, _) => grip.Capture = false;
            grip.MouseEnter += (_, _) => { if (!grip.Capture) grip.BackColor = Theme.Selected; };
            grip.MouseLeave += (_, _) => grip.BackColor = Theme.Divider;
        }
    }
    void ResizePane(int index, int delta)
    {
        int next = index == 0 && !textVisible ? 2 : index + 1;
        var panes = new[] { filePane, textPane, mapPane };
        int available = panes[index].Width + panes[next].Width;
        int minimum = Math.Min((int)(120 * DeviceDpi / 96f), available / 3);
        int width = Math.Clamp(panes[index].Width + delta, minimum, available - minimum);
        float total = paneWeights[index] + paneWeights[next];
        paneWeights[index] = total * width / Math.Max(1, available); paneWeights[next] = total - paneWeights[index];
        UpdateLayout();
    }
    void ChooseFile(bool sector = false)
    {
        using var dialog = new OpenFileDialog { Multiselect = !sector, Filter = sector ? L.T("Aurora sector") + "|*.isc" : L.T("Supported files") + "|" + string.Join(';', Formats.Extensions.Order().Select(ext => "*" + ext)) + "|" + L.T("All files") + "|*.*", Title = L.T(sector ? "Open full sector" : "Open single file") };
        if (NativeDialogs.Show(dialog,this) != DialogResult.OK) return; if (!OpenFile(dialog.FileNames[0], sector || Formats.Ext(dialog.FileNames[0]) == ".isc")) return;
        foreach (string path in dialog.FileNames.Skip(1)) try { Project.Open(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SetStatus(e.Message); }
        RefreshLayers(); Map.Fit();
    }
    public bool OpenFile(string path, bool sector = false)
    {
        if (!Guard()) return false;
        try
        {
            var doc = sector ? Project.OpenSector(path) : Project.Open(path, true);
            bool openedSector = sector || Formats.Ext(doc.Path) == ".isc" && (Project.SectorPath == null || string.Equals(doc.Path, Project.SectorPath, StringComparison.OrdinalIgnoreCase));
            if (openedSector) activeSector = doc;
            SetDocument(doc); BuildTree(); RefreshLayers(); Map.Fit();
            if (Formats.Ext(path) == ".clr" && Dialogs.Confirm(this, L, "Apply the selected colour scheme?", false) == DialogResult.Yes) ApplyColorScheme(path);
            if (sector && Project.Missing.Count > 0) Dialogs.Info(this, L, "Missing files", string.Join('\n', Project.Missing));
            if (openedSector && doc.Path != null)
                try { Preferences.RememberSector(doc.Path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetStatus(L.T("Could not save recent sectors") + ": " + ex.Message); }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Dialogs.Error(this, L, e.Message); return false; }
    }
    bool SwitchDocument(Document doc) { if (doc == Current) return true; if (!Guard(true)) return false; ActivateDocument(doc,true); return true; }
    void SetDocument(Document doc) => ActivateDocument(doc,false);
    void ActivateDocument(Document doc, bool switchingTab)
    {
        bool pending = refreshTimer.Enabled || analysisRunning || analysisQueued || !IsAnalysisCurrent(Current);
        CancelDocumentAnalysis(); refreshTimer.Stop(); highlightTimer.Stop(); viewportHighlightTimer.Stop();
        DismissEditorCompletion(); completionContext = null; completionText = null; acceptedCompletionText = null;
        RememberEditorPosition();
        Current = doc; loading = true;
        SendMessage(Editor.Handle,WM_SETREDRAW,IntPtr.Zero,IntPtr.Zero);
        try { Editor.Text = doc.Text; Editor.ClearUndo(); RestoreEditorPosition(doc); }
        finally { SendMessage(Editor.Handle,WM_SETREDRAW,(IntPtr)1,IntPtr.Zero); Editor.Invalidate(); loading = false; }
        Map.Current = doc; TrackEditorTab(doc);
        if (switchingTab)
        {
            RefreshFileCompletionIndex(false);
            UpdateEditorView(); Map.Invalidate();
            if (pending || !IsAnalysisCurrent(doc)) StartDocumentAnalysis();
        }
        else { RefreshDocument(); RefreshLayers(); }
        SelectCurrentTreeNode();
        QueueRecoveryCheckpoint();
    }
    bool guardRunning;
    bool Guard(bool switchingTab = false)
    {
        if (guardRunning) return false;
        guardRunning = true;
        try { return GuardCore(switchingTab); }
        finally { guardRunning = false; }
    }
    bool GuardCore(bool switchingTab)
    {
        autosaveTimer.Stop();
        var pending = (switchingTab ? linkedDocuments.GetValueOrDefault(Current, []).Append(Current) :
            Project.Documents.Values.Concat(documentTabs.Keys).Concat(linkedDocuments.Values.SelectMany(group => group)).Append(Current)).Distinct().Where(document => document.Dirty).ToArray();
        if (pending.Length == 0) return true;
        if (Preferences.Autosave && pending.All(document => document.Path != null))
        {
            try { foreach (var document in pending) document.Save(); QueueRecoveryCheckpoint(); RefreshIdeChrome(); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.EncoderFallbackException) { SetStatus(ex.Message); }
        }
        var versions = pending.ToDictionary(document => document,document => document.Text);
        var answer = Dialogs.Confirm(this, L, "Save changes before continuing?");
        if (IsDisposed || versions.Any(pair => pair.Key.Text != pair.Value)) { SetStatus(L.T("Files changed while the dialog was open. Try the action again.")); return false; }
        if (answer == DialogResult.Cancel || answer == DialogResult.None) return false;
        if (answer == DialogResult.Yes)
        {
            try
            {
                foreach (var document in pending)
                {
                    if (!document.Dirty) continue;
                    if (document == Current || document.Path == null) { if (document != Current) ActivateDocument(document,true); if (!SaveDocument(false,switchingTab)) return false; }
                    else document.Save();
                }
                QueueRecoveryCheckpoint(); return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.EncoderFallbackException) { Dialogs.Error(this,L,ex.Message); return false; }
        }
        foreach (var doc in pending) { doc.Text = doc.Original; doc.GeometryText = null; } QueueRecoveryCheckpoint(); return true;
    }
    public bool Save(bool saveAs = false) => SaveDocument(saveAs,false);
    bool SaveDocument(bool saveAs, bool switchingTab)
    {
        var document = Current;
        string? target = null;
        if (Current.Path == null || saveAs)
        {
            using var dialog = new SaveFileDialog { FileName = Current.Path == null ? "sector.isc" : Path.GetFileName(Current.Path), Filter = L.T("All files") + "|*.*", DefaultExt = "isc" }; if (NativeDialogs.Show(dialog,this) != DialogResult.OK) return false; target = dialog.FileName; if (Current != document) { SetStatus(L.T("The active file changed. Save it again.")); return false; }
        }
        try
        {
            bool newPath = target != null;
            Current.Save(target, target == null); SaveLinkedDocuments();
            if (Current.Path != null) Project.Documents[Current.Path] = Current;
            if (!switchingTab) RefreshDocument();
            if (!switchingTab || newPath) { BuildTree(); RefreshLayers(); }
            QueueRecoveryCheckpoint(); SetStatus(L.T("Project saved")); return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.EncoderFallbackException) { Dialogs.Error(this, L, e.Message); return false; }
    }
    bool SaveAutomatic()
    {
        if (!Preferences.Autosave || !Current.Dirty && !linkedDocuments.GetValueOrDefault(Current, []).Any(d => d.Dirty)) return true; if (Current.Path == null) return false;
        try { Current.Save(); SaveLinkedDocuments(); QueueRecoveryCheckpoint(); RefreshIdeChrome(); SetStatus(L.T("Project saved")); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.EncoderFallbackException) { SetStatus(L.T("Project not saved") + " · " + L.T(e.Message)); return false; }
    }
    void SaveLinkedDocuments() { foreach (var doc in linkedDocuments.GetValueOrDefault(Current, [])) if (doc.Dirty) doc.Save(); }
    public void AppendLaunchGeometry(string circle, string text, string? circlePath = null, string? textPath = null)
    {
        circlePath ??= Formats.Ext(Current.Path) == ".tfl" ? Current.Path : null;
        if (circlePath == null)
        {
            using var save = new SaveFileDialog { DefaultExt = "tfl", Filter = "TFL|*.tfl", InitialDirectory = Project.Folder, FileName = "launch-points.tfl", Title = L.T("Save drawn geometry") };
            if (NativeDialogs.Show(save,this) != DialogResult.OK) return; circlePath = save.FileName;
        }
        if (!Guard()) return;
        textPath ??= Path.ChangeExtension(circlePath, ".geo");
        try
        {
            foreach (string path in new[] { circlePath, textPath }) if (!File.Exists(path)) File.WriteAllText(path, "");
            var circleDoc = Project.Open(circlePath); var textDoc = Project.Open(textPath);
            var linked = linkedDocuments.GetValueOrDefault(circleDoc, []).Concat(linkedDocuments.GetValueOrDefault(textDoc, [])).Append(circleDoc).Append(textDoc).ToHashSet();
            foreach (var doc in linked) linkedDocuments[doc] = linked.Where(d => d != doc).ToHashSet();
            string id = Guid.NewGuid().ToString("N");
            foreach (var (doc, value) in new[] { (circleDoc, circle), (textDoc, text) })
            {
                string wrapped = $"// @object begin {id}\n{value.TrimEnd()}\n// @object end {id}\n";
                ApplyText(doc, doc.Text + (doc.Text.Length > 0 && !doc.Text.EndsWith('\n') ? "\n" : "") + wrapped);
            }
            SetDocument(circleDoc); Map.SelectLastObject(circleDoc); BuildTree(); RefreshLayers();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialogs.Error(this, L, ex.Message); }
    }
    void Remember(Document doc, bool coalesce = false)
    {
        if (!history.TryGetValue(doc, out var stacks)) { stacks = (new(), new()); history[doc] = stacks; }
        if (!coalesce || (DateTime.UtcNow - lastTyping).TotalMilliseconds > 500 || stacks.Undo.Count == 0) stacks.Undo.Push(doc.Text);
        stacks.Redo.Clear(); lastTyping = coalesce ? DateTime.UtcNow : DateTime.MinValue;
        if (stacks.Undo.Count > 100) { var keep = stacks.Undo.Take(100).Reverse().ToArray(); stacks.Undo.Clear(); foreach (string value in keep) stacks.Undo.Push(value); }
    }
    public void ApplyText(Document doc, string text, bool record = true)
    {
        text = text.Replace("\r\n", "\n"); if (text == doc.Text) return; if (record) Remember(doc);
        doc.Text = text; doc.GeometryText = null;
        if (doc == Current) { int caret = Editor.SelectionStart; loading = true; Editor.Text = text; Editor.SelectionStart = Math.Min(caret, Editor.TextLength); loading = false; ScheduleRefresh(); }
        else { Project.RefreshSymbols(); Map.RefreshScene(); if (Preferences.Autosave && doc.Path != null) try { doc.Save(); } catch (IOException e) { SetStatus(e.Message); } }
    }
    void OnEditorChanged(object? sender, EventArgs e)
    {
        if (loading || highlighting) return; Remember(Current, true); Current.Text = Editor.GetDocumentText(); Current.GeometryText = null; Editor.ClearUndo(); ScheduleRefresh();
        // RichEdit completes caret/selection updates after TextChanged returns.
        if (IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed && !Disposing && Editor.Focused) RequestEditorCompletion(); }));
    }
    void ScheduleRefresh()
    {
        CancelDocumentAnalysis();
        refreshTimer.Stop(); refreshTimer.Start(); viewportHighlightTimer.Stop(); highlightTimer.Stop(); highlightTimer.Start(); gutter.Invalidate();
        autosaveTimer.Stop(); if (Preferences.Autosave && Current.Dirty && Current.Path != null) autosaveTimer.Start();
        RefreshIdeChrome(); UpdateFileProblemCounter();
    }
    void Undo(bool redo = false)
    {
        if (!history.TryGetValue(Current, out var stacks)) return; var source = redo ? stacks.Redo : stacks.Undo; var target = redo ? stacks.Undo : stacks.Redo; if (!source.TryPop(out string? value)) return; target.Push(Current.Text); ApplyText(Current, value, false); lastTyping = DateTime.MinValue;
    }
    void InsertAtCaret(string value)
    {
        string text = Current.Text.Remove(Editor.SelectionStart, Editor.SelectionLength).Insert(Editor.SelectionStart, value); ApplyText(Current, text);
    }
    void RefreshDocument()
    {
        CancelDocumentAnalysis(); refreshTimer.Stop();
        Project.RefreshSymbols(); if (Current.Path != null) StoreProblems(Current.Path,Current.Text,Diagnostics.Check(Current.Path, Current.Text, Project));
        UpdateDocumentView();
    }
    void UpdateDocumentView(bool refreshMap = true)
    {
        UpdateEditorView(); RefreshColors(); if (refreshMap) Map.RefreshScene(); UpdateTreeIcons();
    }
    void UpdateEditorView()
    {
        RefreshIdeChrome(); UpdateFileProblemCounter();
        warning.Visible = Current.Path != null && Formats.Discouraged(Current.Path); warning.Text = "⚠ " + L.T(Formats.FormatWarning); tooltips.SetToolTip(warning, L.T(Formats.FormatWarning));
        HighlightVisible(); gutter.Invalidate();
        errorMarkers.UpdateErrors(CurrentProblems() ?? [], (int)SendMessage(Editor.Handle, 0xBA, IntPtr.Zero, IntPtr.Zero));
        PositionErrorMarkers();
    }
    void PositionErrorMarkers()
    {
        if (!HasEditorDocument) { errorMarkers.Hide(); return; }
        if (!Editor.IsHandleCreated) return;
        int barWidth = Editor.Width - Editor.ClientSize.Width;
        int arrow = SystemInformation.VerticalScrollBarArrowHeight;
        int stripe = Math.Max(4, (int)(4 * DeviceDpi / 96f));
        // Reserve the marker lane: RichEdit's native non-client painting must not cover it.
        if (Editor.Parent!.Padding.Right != stripe)
        { Editor.Parent.Padding = new Padding(0, 0, stripe, 0); }
        errorMarkers.Visible = barWidth > 0;
        errorMarkers.Bounds = new Rectangle(Editor.Right, Editor.Top + arrow, stripe, Math.Max(1, Editor.ClientSize.Height - 2 * arrow));
        errorMarkers.BringToFront();
    }
    void SetStatus(string message) => status.Text = L.T(message);
    void RefreshColors()
    {
        if (colorChoice == null) return; Project.RefreshSymbols(); string selected = colorChoice.Text; var values = Project.Colors.Keys.Where(k => Formats.StandardColors.Contains(k) || !SectorProject.DefaultColors.ContainsKey(k)).Order().Select(k => "<" + k + ">").ToArray();
        if (!colorChoice.Items.Cast<string>().SequenceEqual(values)) { colorChoice.Items.Clear(); colorChoice.Items.AddRange(values); colorChoice.Text = selected; }
        UpdateDrawingColor();
    }
    void UpdateDrawingColor()
    {
        if (syncingMapColor) return; string token = MapColorToken();
        if (!Map.HasSelectedObject) Map.DrawingColor = token;
        colorSwatch.BackColor = Formats.ResolveColor(token, Project.Colors, "#808080"); Map.Invalidate();
    }
    public void AppendGeometry(string value, string suffix)
        => AppendGeometryCore(value, suffix, false);
    void AppendImportedGeometry(string value, string suffix)
        => AppendGeometryCore(value, suffix, true);
    Action<string,string> CaptureAppendTarget(bool grouped = false)
    {
        var document = Current;
        return (value,suffix) => AppendGeometryCore(value,suffix,grouped,document);
    }
    void AppendGeometryCore(string value, string suffix, bool grouped,Document? document = null)
    {
        document ??= Current;
        if (document != Current && !Project.Documents.Values.Contains(document) && !documentTabs.ContainsKey(document)) { SetStatus(L.T("The target file is no longer open.")); return; }
        if (document.Path == null || Formats.Ext(document.Path) != suffix && Formats.FigureFormat(document.Path) != suffix)
        {
            using var dialog = new SaveFileDialog { DefaultExt = suffix.TrimStart('.'), Filter = "Aurora geometry|*" + suffix, InitialDirectory = Project.Folder, Title = L.T("Save drawn geometry") }; if (NativeDialogs.Show(dialog,this) != DialogResult.OK) return;
            if (!Guard()) return;
            try { if (!File.Exists(dialog.FileName)) File.WriteAllText(dialog.FileName, ""); document = Project.Open(dialog.FileName); SetDocument(document); BuildTree(); RefreshLayers(); } catch (IOException e) { Dialogs.Error(this, L, e.Message); return; }
        }
        string separator = document.Text.Length > 0 && !document.Text.EndsWith('\n') ? "\n" : ""; ApplyText(document, document.Text + separator + (grouped ? value : Geometry.WrapObject(value))); Map.SelectLastObject(document); RefreshLayers();
    }
    void AddNamedPoint(GeoPoint point)
    {
        if (Map.EditMode == MapEditMode.Air) { var append = CaptureAppendTarget(); Dialogs.PointEditor(this,L,Map,point,null,(row,ext) => append(row + "\n",ext)); return; }
        var target = Current;
        string? name = Dialogs.Input(this, L, "Add named point", "Point name (optional; blank = automatic):"); if (name == null) return;
        if (Current != target) { SetStatus(L.T("The active file changed. Try the action again.")); return; }
        name = name.Trim();
        string ext = Formats.Ext(Current.Path); if (ext is not ".fix" and not ".gts" and not ".txi")
        { using var save = new SaveFileDialog { Filter = "FIX|*.fix|Gates|*.gts|Taxiway labels|*.txi", DefaultExt = "fix" }; if (NativeDialogs.Show(save,this) != DialogResult.OK || !Guard()) return; if (!File.Exists(save.FileName)) File.WriteAllText(save.FileName, ""); SetDocument(Project.Open(save.FileName)); ext = Formats.Ext(Current.Path); }
        if (name.Contains(';') || name.Contains('\n') || name.Contains('\r') || name.Contains("//")) { Dialogs.Error(this, L, "Use Latin letters, digits, _ or -."); return; }
        if (name.Length == 0) { int i = 1; string prefix = ext == ".fix" ? "FIX" : ext == ".gts" ? "GATE" : "TAXI"; var names = Current.Text.Split('\n').Select(r => r.Split(';')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase); while (names.Contains(prefix + i)) i++; name = prefix + i; }
        target = Current;
        string airportCode = "";
        if (ext != ".fix") { string? airport = Dialogs.Input(this, L, "Add named point", "ICAO:"); if (airport == null || !Regex.IsMatch(airport, "^[A-Za-z0-9]{4}$")) return; airportCode = airport.ToUpperInvariant(); }
        if (Current != target) { SetStatus(L.T("The active file changed. Try the action again.")); return; }
        string value = Geometry.WrapObject(new ObjectParameters { Kind = "Point",Anchor = point,Text = name,Airport = airportCode,PointFormat = ext }.Drawing());
        ApplyText(Current, Current.Text.TrimEnd('\n') + "\n" + value); RefreshLayers();
    }
    void RefreshLayers()
    {
        updatingLayers = true; layers.BeginUpdate(); layers.Items.Clear(); foreach (var doc in Project.Documents.Values.Where(d => d.InLayerList))
        { var item = new ListViewItem((Formats.Discouraged(doc.Path ?? "") ? "⚠ " : "") + Path.GetFileName(doc.Path)) { Tag = doc, Checked = doc.Visible, ForeColor = Formats.Discouraged(doc.Path ?? "") ? Color.Gold : Theme.Text, ToolTipText = LayerModeHint(doc) }; item.SubItems.Add(LayerModeLabel(doc.Mode)); layers.Items.Add(item); }
        SizeLayerColumns();
        layers.EndUpdate(); updatingLayers = false;
    }
    void BuildTree()
    {
        string? topPath = tree.TopNode?.Tag as string;
        tree.BeginUpdate(); var expanded = new HashSet<string>(); void Get(TreeNodeCollection nodes) { foreach (TreeNode n in nodes) { if (n.IsExpanded && n.Tag is string p) expanded.Add(p); Get(n.Nodes); } }
        Get(tree.Nodes); tree.Nodes.Clear(); treeFilePaths.Clear(); treeNodesByPath.Clear(); string? folder = Project.Folder;
        if (folder == null || !Directory.Exists(folder)) { tree.EndUpdate(); RefreshFileCompletionIndex(); return; }
        var root = new TreeNode(Path.GetFileName(folder)) { Tag = folder, ImageKey = "Folder", SelectedImageKey = "Folder" }; tree.Nodes.Add(root); treeNodesByPath[folder] = root; var nodes = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase) { { folder, root } };
        void Ensure(string directory)
        { if (nodes.ContainsKey(directory) || !directory.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return; string? parent = Path.GetDirectoryName(directory); if (parent == null) return; Ensure(parent); if (nodes.TryGetValue(parent, out var parentNode)) { var node = new TreeNode(Path.GetFileName(directory)) { Tag = directory, ImageKey = "Folder", SelectedImageKey = "Folder" }; parentNode.Nodes.Add(node); nodes[directory] = node; treeNodesByPath[directory] = node; } }
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            // Folder and Include are reference search roots shared by many sectors.
            // Only explicit INFO directories belong to this sector's file tree.
            var directories = (Project.SectorPath == null ? new[] { folder } : Project.Directories.Skip(2).Where(Directory.Exists)).ToArray();
            foreach (string directory in directories) Ensure(directory);
            var files = directories.SelectMany(d => Directory.EnumerateFiles(d, "*", options)).Where(p => !BackupStore.Contains(p) && Formats.Extensions.Contains(Formats.Ext(p))).Take(20000).Concat(Project.Documents.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
            foreach (string path in files) { string? parent = Path.GetDirectoryName(path); if (parent == null) continue; Ensure(parent); if (nodes.TryGetValue(parent, out var parentNode)) { treeFilePaths.Add(path); string image = FileImageKey(path); var node = new TreeNode(Path.GetFileName(path)) { Tag = path, ForeColor = Formats.Discouraged(path) ? Color.Gold : FileTypeColor(path), ImageKey = image, SelectedImageKey = image }; parentNode.Nodes.Add(node); treeNodesByPath[path] = node; } }
        }
        catch (IOException e) { SetStatus(e.Message); }
        foreach (var item in nodes) if (expanded.Contains(item.Key) || item.Key == folder) item.Value.Expand(); tree.EndUpdate(); UpdateTreeIcons();
        SelectCurrentTreeNode();
        if (topPath != null && treeNodesByPath.TryGetValue(topPath,out var top)) tree.TopNode = top;
        CheckTreeFiles();
        RefreshFileCompletionIndex();
    }
    async void CheckTreeFiles()
    {
        _ = Handle; // Create the marshaling handle on the UI thread, including before Show().
        int version = ++treeCheckVersion;
        var paths = new List<string>();
        void Collect(TreeNodeCollection nodes) { foreach (TreeNode node in nodes) { if (node.Tag is string path && File.Exists(path)) paths.Add(path); Collect(node.Nodes); } }
        Collect(tree.Nodes);
        var texts = Project.Documents.ToDictionary(p => p.Key, p => p.Value.Text, StringComparer.OrdinalIgnoreCase);
        int symbols = Project.SymbolRevision;
        var snapshot = new SectorProject();
        foreach (var pair in Project.Colors) snapshot.Colors[pair.Key] = pair.Value;
        foreach (var pair in Project.References) snapshot.References[pair.Key] = pair.Value;
        snapshot.Directories.AddRange(Project.Directories);
        var results = await Task.Run(() =>
        {
            var checkedFiles = new List<(string Path, string Text, List<Problem> Issues)>();
            foreach (string path in paths)
            {
                if (version != Volatile.Read(ref treeCheckVersion)) break;
                try { string text = texts.GetValueOrDefault(path) ?? Document.ReadText(path); checkedFiles.Add((path, text, Diagnostics.Check(path, text, snapshot))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return checkedFiles;
        }).ConfigureAwait(false);
        if (IsDisposed || Disposing || version != Volatile.Read(ref treeCheckVersion)) return;
        try { BeginInvoke((Action)(() =>
        {
            if (IsDisposed || Disposing || version != treeCheckVersion || symbols != Project.SymbolRevision) return;
            foreach (var result in results)
            {
                if (Project.Documents.TryGetValue(result.Path, out var doc) && doc.Text != result.Text) continue;
                StoreProblems(result.Path,doc?.Text ?? result.Text,result.Issues);
            }
            UpdateTreeIcons();
        })); } catch (InvalidOperationException) { /* Window closed before the result was dispatched. */ }
    }
    static Color FileTypeColor(string path) => FileVisuals.ColorFor(FileVisuals.Kind(path));
    void UpdateTreeIcons()
    {
        tree.ShowNodeToolTips = true;
        bool Visit(TreeNodeCollection nodes)
        {
            bool anyBad = false;
            foreach (TreeNode node in nodes)
            {
                bool childBad = Visit(node.Nodes);
                if (node.Tag is not string path) continue;
                bool file = treeFilePaths.Contains(path), warn = file && Formats.Discouraged(path);
                var errors = problems.GetValueOrDefault(path)?.Where(p => !p.Warning).ToArray() ?? [];
                bool bad = file ? errors.Length > 0 : childBad;
                string text = (bad || warn ? "⚠ " : "") + Path.GetFileName(path);
                var color = bad ? Color.Salmon : warn ? Color.Gold : file ? FileTypeColor(path) : Theme.Text;
                string hint = errors.Length > 0 ? string.Join("\n", errors.Take(5).Select(p => $"{p.Line}: {L.T(p.Message)}")) : warn ? L.T(Formats.FormatWarning) : "";
                if (node.Text != text) node.Text = text;
                if (node.ForeColor != color) node.ForeColor = color;
                if (node.ToolTipText != hint) node.ToolTipText = hint;
                anyBad |= bad;
            }
            return anyBad;
        }
        Visit(tree.Nodes);
    }
    void FileMenu(string? path, Point location)
    {
        var menu = Theme.Menu(); void Item(string key, Action action) { var item = new ToolStripMenuItem(L.T(key)); item.Click += (_, _) => action(); menu.Items.Add(item); }
        if (path != null && File.Exists(path))
        {
            Item("Open in editor", () => OpenFile(path)); Item("Add selected to map", () => { try { Project.Open(path).Visible = true; RefreshLayers(); Map.Fit(); } catch (IOException e) { Dialogs.Error(this, L, e.Message); } });
            Item("Rename file…", () => RenameFile(path)); Item("Delete file…", () => DeleteFile(path)); Item("Copy path", () => Clipboard.SetText(path));
            var extensions = new ToolStripMenuItem(L.T("Change extension")); foreach (string ext in Formats.Extensions.Order()) { var item = new ToolStripMenuItem(ext); item.Click += (_, _) => RenameFile(path, Path.GetFileNameWithoutExtension(path) + ext); extensions.DropDownItems.Add(item); }
            menu.Items.Add(extensions);
            Item("Check syntax", () => { if (OpenFile(path)) ShowProblems(false); });
        }
        if (path != null && Directory.Exists(path)) Item("Add folder files to map", () => { foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Where(p => Formats.Extensions.Contains(Formats.Ext(p)))) try { Project.Open(file); } catch (IOException) { } RefreshLayers(); Map.Fit(); });
        Item("Add files to map…", ChooseLayers); Item("Create file", () => CreateFileIn(path)); Item("Create folder", CreateFolder); Theme.ShowMenu(menu, tree, location);
    }
    void LayerMenu(Point location)
    {
        var menu = Theme.Menu(); void Item(string key, Action action) { var item = new ToolStripMenuItem(L.T(key)); item.Click += (_, _) => action(); menu.Items.Add(item); }
        var selected = layers.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<Document>().ToArray();
        Item("Routes…",() => ShowRoutes(selected.Length == 1 ? selected[0] : null));
        Item("Show selected", () => { foreach (var d in selected) d.Visible = true; RefreshLayers(); Map.RefreshScene(); }); Item("Hide selected", () => { foreach (var d in selected) d.Visible = false; RefreshLayers(); Map.RefreshScene(); });
        Item("Remove selected from map", () => { foreach (var d in selected) { d.Visible = false; d.InLayerList = false; } RefreshLayers(); Map.RefreshScene(); }); Item("Add files to map…", ChooseLayers); Item("Polygon colours", ShowPolygonFilter); Theme.ShowMenu(menu, layers, location);
    }
    void ChooseLayers()
    { using var dialog = new OpenFileDialog { Multiselect = true, Filter = L.T("All files") + "|*.*" }; if (NativeDialogs.Show(dialog,this) != DialogResult.OK) return; foreach (string path in dialog.FileNames) try { Project.Open(path).Visible = true; } catch (IOException e) { SetStatus(e.Message); } RefreshLayers(); Map.Fit(); }
    void RenameFile(string path, string? proposed = null)
    {
        string? name = proposed ?? Dialogs.Input(this, L, "Rename file…", "New file name:", Path.GetFileName(path)); if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name) return;
        string target = Path.Combine(Path.GetDirectoryName(path)!, name); try
        { if (Current.Path == path && !Guard()) return; File.Move(path, target); if (Project.Documents.Remove(path, out var doc)) { doc.Relocate(target); Project.Documents[target] = doc; } BuildTree(); RefreshLayers(); RefreshDocument(); SetStatus(L.T("File renamed. Update F; references to this file in the sector.")); }
        catch (IOException e) { Dialogs.Error(this, L, e.Message); }
    }
    void DeleteFile(string path)
    {
        if (Dialogs.Confirm(this, L, L.T("Delete this file permanently?") + "\n" + path, false) != DialogResult.Yes) return;
        if ((Current.Path == path || Project.Documents.TryGetValue(path,out var pending) && pending.Dirty) && !Guard()) return; try { File.Delete(path); Project.Documents.Remove(path); if (Current.Path == path) SetDocument(new()); BuildTree(); RefreshLayers(); Map.RefreshScene(); } catch (IOException e) { Dialogs.Error(this, L, e.Message); }
    }
    void CreateFile() => CreateFileIn(tree.SelectedNode?.Tag as string);
    void CreateFileIn(string? selectedPath)
    {
        string? projectFolder = Project.Folder,sectorPath = Project.SectorPath;
        string root = projectFolder ?? Path.GetDirectoryName(Current.Path) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(root)) root = Environment.CurrentDirectory;
        root = Path.GetFullPath(root);
        string preferred = selectedPath == null ? root : Directory.Exists(selectedPath) ? selectedPath : Path.GetDirectoryName(selectedPath) ?? root;
        if (!SectorFileDialogs.Within(root,preferred)) preferred = root;
        Dialogs.CreateSectorFile(this,L,root,preferred,(path,token) =>
        {
            void CheckSector()
            { if (!string.Equals(Project.Folder,projectFolder,StringComparison.OrdinalIgnoreCase) || !string.Equals(Project.SectorPath,sectorPath,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The active sector changed. Reopen Create file."); }
            CheckSector(); if (!Guard() || token.IsCancellationRequested) return false; CheckSector();
            using (File.Open(path,FileMode.CreateNew)) { }
            SetDocument(Project.Open(path)); BuildTree(); RefreshLayers(); return true;
        });
    }
    void CreateFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = L.T("Create folder"), InitialDirectory = Project.Folder ?? "" }; if (NativeDialogs.Show(dialog,this) != DialogResult.OK) return; Project.Folder ??= dialog.SelectedPath; BuildTree();
    }
    void ShowPolygonFilter()
    {
        using var window = new DialogWindow(L, "Polygon colours", 350, 450);
        foreach (var token in Map.Scene().Where(p => p.Shape.Polygon).Select(p => p.Shape.Fill).Distinct())
        { var c = new CheckBox { Text = token, Checked = !Map.HiddenPolygonColors.Contains(token), AutoSize = true, ForeColor = Formats.ResolveColor(token, Project.Colors) }; c.CheckedChanged += (_, _) => { if (c.Checked) Map.HiddenPolygonColors.Remove(token); else Map.HiddenPolygonColors.Add(token); Map.RefreshScene(); }; window.Content.Controls.Add(c); }
        window.ShowDialog(this);
    }
    void ShowProblems(bool sector)
    {
        using var window = new DialogWindow(L, sector ? "Sector problems" : "File problems", 1000, 430) { BlockEditor = true }; window.Content.Visible = false;
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BackColor = Theme.Background, ForeColor = Theme.Text }; list.Columns.Add(L.T("File"), 230); list.Columns.Add(L.T("Line"), 55); list.Columns.Add(L.T("Problem"), 650);
        foreach (var doc in sector ? (IEnumerable<Document>)Project.Documents.Values : new[] { Current })
            foreach (var issue in Diagnostics.Check(doc.Path ?? "new.isc", doc.Text, Project))
            { var item = new ListViewItem(Path.GetFileName(doc.Path)) { Tag = (doc, issue), ForeColor = issue.Warning ? Color.Gold : Color.Salmon }; item.SubItems.Add(issue.Line.ToString()); item.SubItems.Add(L.T(issue.Message)); list.Items.Add(item); }
        list.DoubleClick += (_, _) => { if (list.SelectedItems.Count == 0) return; var (doc, issue) = ((Document, Problem))list.SelectedItems[0].Tag!; if (SwitchDocument(doc)) { int start = Editor.GetFirstCharIndexFromLine(issue.Line - 1); Editor.Select(Math.Clamp(start + issue.Column, 0, Editor.TextLength), Math.Min(issue.Length, Math.Max(0, Editor.TextLength - start - issue.Column))); Editor.ScrollToCaret(); window.Close(); } };
        window.BodyForDialog().Controls.Add(list);
        if (!sector)
        {
            var all = Theme.Button(L,"Quick fix all semicolons",() => { window.Close(); QuickFixCurrentFile(); },270); all.Dock = DockStyle.Bottom;
            all.Enabled = list.Items.Cast<ListViewItem>().Any(item => item.Tag is ValueTuple<Document,Problem> pair && !pair.Item2.Warning && pair.Item2.Message == Diagnostics.MissingSemicolon);
            tooltips.SetToolTip(all,L.T("Add missing semicolons in the current file")); window.BodyForDialog().Controls.Add(all);
        }
        window.ShowDialog(this);
    }
    void ShowFind(bool replace, bool selectionOnly = false)
    {
        if (selectionOnly && Editor.SelectionLength == 0) { Dialogs.Info(this, L, "Search", "Select text in the editor first."); return; }
        if (findWindow != null && !findWindow.IsDisposed) { findWindow.Activate(); return; }
        var window = new DialogWindow(L, replace ? "Find and replace" : "Find", 500, replace ? 310 : 230); findWindow = window;
        var query = window.Field("Search text:", Editor.SelectedText); TextBox? replacement = replace ? window.Field("Replace with:") : null; int rangeStart = selectionOnly ? Editor.SelectionStart : 0, rangeLength = selectionOnly ? Editor.SelectionLength : Current.Text.Length;
        var bar = new FlowLayoutPanel { AutoSize = true }; bar.Controls.Add(Theme.Button(L, "Find next", () => { if (query.TextLength == 0) return; int start = Editor.SelectionStart + Editor.SelectionLength; int found = Current.Text.IndexOf(query.Text, Math.Min(start, Current.Text.Length), StringComparison.OrdinalIgnoreCase); if (found < 0) found = Current.Text.IndexOf(query.Text, StringComparison.OrdinalIgnoreCase); if (found >= 0) { Editor.Select(found, query.TextLength); Editor.ScrollToCaret(); } else SetStatus(L.T("No matches found")); }));
        if (replace) bar.Controls.Add(Theme.Button(L, "Replace all", () => { if (query.TextLength == 0) return; string input = Current.Text.Substring(rangeStart, Math.Min(rangeLength, Current.Text.Length - rangeStart)); string output = Regex.Replace(input, Regex.Escape(query.Text), _ => replacement!.Text, RegexOptions.IgnoreCase); ApplyText(Current, Current.Text.Remove(rangeStart, input.Length).Insert(rangeStart, output)); rangeLength = output.Length; })); window.Content.Controls.Add(bar); window.Show(this);
        window.AcceptButton = (Button)bar.Controls[0];
    }
    void EditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (!e.Control) return;
        switch (e.KeyCode)
        { case Keys.Z: Undo(e.Shift); break; case Keys.Y: Undo(true); break; case Keys.F: ShowFind(false); break; case Keys.H: ShowFind(true); break; case Keys.S: Save(e.Shift); break; case Keys.O: ChooseFile(); break; case Keys.N: if (Guard()) SetDocument(new()); break; case Keys.A: Editor.SelectAll(); break; default: return; }
        e.SuppressKeyPress = true;
    }
    public void ToggleComments()
    {
        int first = Editor.GetLineFromCharIndex(Editor.SelectionStart), last = Editor.GetLineFromCharIndex(Editor.SelectionStart + Editor.SelectionLength);
        if (Editor.SelectionLength > 0 && Editor.GetFirstCharIndexFromLine(last) == Editor.SelectionStart + Editor.SelectionLength && last > first) last--;
        var rows = Current.Text.Split('\n'); var selected = rows.Skip(first).Take(last - first + 1).ToArray(); bool remove = selected.Where(r => r.Trim().Length > 0).All(r => r.TrimStart().StartsWith("//"));
        for (int i = first; i <= last; i++) { string row = rows[i]; if (string.IsNullOrWhiteSpace(row)) continue; int indent = row.Length - row.TrimStart().Length; rows[i] = remove ? row.Remove(indent, 2) : row.Insert(indent, "//"); }
        ApplyText(Current, string.Join('\n', rows)); int start = Editor.GetFirstCharIndexFromLine(first), end = Editor.GetFirstCharIndexFromLine(last) + rows[last].Length; Editor.Select(start, end - start);
    }
    void FocusCoordinate() { int line = Editor.GetLineFromCharIndex(Editor.SelectionStart) + 1; var row = Geometry.Rows(Current.Text).FirstOrDefault(r => r.Number == line); var pairs = Coordinates.Pairs(row.Text ?? "", line, row.Offset); if (pairs.Count > 0) Map.FocusPoint(pairs.MinBy(v => Math.Abs(v.Offset - Editor.SelectionStart))!.Point); }
    void FollowReference(int offset)
    {
        var row = Geometry.Rows(Current.Text).FirstOrDefault(r => offset >= r.Offset && offset <= r.Offset + r.Text.Length); if (row.Text == null) return;
        if (Formats.IsFileReference(Current.Path,row.Text) && Current.Path != null) { string reference = row.Text.Split(';').ElementAtOrDefault(1)?.Trim(' ', '"') ?? ""; string? path = Project.ResolveReference(Current.Path, reference); if (path != null) OpenFile(path); return; }
        var pairs = Coordinates.Pairs(row.Text, row.Number, row.Offset); var point = pairs.FirstOrDefault(v => offset >= v.Offset && offset <= v.Offset + v.Length); if (point != null) Map.FocusPoint(point.Point);
    }
    void DrawGutter(object? sender, PaintEventArgs e)
    {
        // RichEdit already knows the line count; Lines would split the entire document on every paint.
        int count = (int)SendMessage(Editor.Handle, 0xBA, IntPtr.Zero, IntPtr.Zero);
        int padding = Math.Max(4, DeviceDpi / 16);
        int width = TextRenderer.MeasureText(count.ToString(), Editor.Font).Width + padding * 2 + ColorGutterWidth;
        if (gutter.Width != width) { gutter.Width = width; return; }
        int first = (int)SendMessage(Editor.Handle, 0xCE, IntPtr.Zero, IntPtr.Zero);
        int currentLine = Editor.GetLineFromCharIndex(Editor.SelectionStart);
        int height = TextRenderer.MeasureText("0", Editor.Font).Height;
        for (int line = first; line < count; line++)
        {
            int index = (int)SendMessage(Editor.Handle, 0xBB, (IntPtr)line, IntPtr.Zero); if (index < 0) break;
            Point p = Point.Empty; SendMessage(Editor.Handle, 0xD6, ref p, (IntPtr)index); if (p.Y > Editor.Height) break;
            TextRenderer.DrawText(e.Graphics, (line + 1).ToString(), Editor.Font,
                new Rectangle(ColorGutterWidth, p.Y, gutter.Width - ColorGutterWidth - padding, height), line == currentLine ? Theme.Text : Theme.Gutter,
                TextFormatFlags.Right | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            DrawColorSwatches(e.Graphics, index, p.Y, height);
        }
    }
    void QueueViewportHighlight()
    {
        // Coalesce scroll events without restarting the deadline: the next
        // viewport must be coloured even while the scrollbar is still moving.
        if (!loading && !highlighting && !viewportHighlightTimer.Enabled) viewportHighlightTimer.Start();
    }
    void HighlightVisible()
    {
        if (loading || highlighting || !Editor.IsHandleCreated) return;
        int first = Editor.GetLineFromCharIndex(Editor.GetCharIndexFromPosition(Point.Empty)); int last = Editor.GetLineFromCharIndex(Editor.GetCharIndexFromPosition(new Point(Editor.Width, Editor.Height))) + 2;
        int visibleBegin = Math.Max(0, Editor.GetFirstCharIndexFromLine(first)), visibleEnd = Editor.GetFirstCharIndexFromLine(last);
        if (visibleEnd <= visibleBegin) visibleEnd = Current.Text.Length;
        var issues = CurrentProblems();
        bool reuse = highlighted.Document == Current && ReferenceEquals(highlighted.Text, Current.Text) && ReferenceEquals(highlighted.Issues, issues);
        if (reuse && highlighted.Begin <= visibleBegin && highlighted.End >= visibleEnd) return;
        // A small margin keeps ordinary wheel steps coloured before they enter
        // the viewport, while formatting remains bounded to nearby lines.
        int firstPaintLine = Math.Max(0, first - 8), lastPaintLine = last + 8;
        int begin = Math.Max(0, Editor.GetFirstCharIndexFromLine(firstPaintLine)), end = Editor.GetFirstCharIndexFromLine(lastPaintLine);
        if (end <= begin) end = Editor.TextLength;
        end = Math.Min(end, Current.Text.Length); if (begin > end) return;
        int coverageBegin = begin, coverageEnd = end;
        // Retain the already formatted overlap. Wheel steps usually expose
        // just a few lines, so only those lines need another native RTF update.
        if (reuse && begin >= highlighted.Begin && begin < highlighted.End && end > highlighted.End) begin = highlighted.End;
        else if (reuse && end <= highlighted.End && end > highlighted.Begin && begin < highlighted.Begin) end = highlighted.Begin;
        highlighting = true;
        var scroll = Point.Empty; SendMessage(Editor.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref scroll); SendMessage(Editor.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        var events = SendMessage(Editor.Handle, 0x43B /* EM_GETEVENTMASK */, IntPtr.Zero, IntPtr.Zero);
        SendMessage(Editor.Handle, 0x445 /* EM_SETEVENTMASK */, IntPtr.Zero, IntPtr.Zero);
        try
        {
            string text = Current.Text[begin..end];
            var foreground = Enumerable.Repeat(Theme.Text, text.Length).ToArray();
            var background = Enumerable.Repeat(Theme.Background, text.Length).ToArray();
            void PaintSpan(int index, int count, Color color, Color? back = null)
            {
                if (index < 0 || index >= text.Length) return; count = Math.Min(count, text.Length - index);
                foreground.AsSpan(index, count).Fill(color); if (back is {} value) background.AsSpan(index, count).Fill(value);
            }
            void Paint(string regex, Color color) { foreach (Match match in Regex.Matches(text, regex, RegexOptions.Multiline | RegexOptions.IgnoreCase)) PaintSpan(match.Index, match.Length, color); }
            Paint(@"\b(?:STATIC|L|T)\b", Theme.Keyword); Paint(@"\[[^\]]+\]", Theme.Keyword); Paint(@"\b\d+(?:\.\d+)?\b", Theme.SyntaxAttribute);
            Paint(@"<[A-Za-z_][A-Za-z0-9_.-]*>", Theme.String);
            string extension = Formats.Ext(Current.Path);
            bool sector = extension == ".isc";
            int bodyStart = 0;
            string section = sector ? EditorCompletion.SectionBefore(Current.Text,begin,out bodyStart) : "";
            int infoField = 0;
            if (section == "INFO" && bodyStart < begin)
            {
                foreach (var previous in Geometry.Rows(Current.Text[bodyStart..begin]))
                {
                    if (DataRow(previous.Text.AsSpan().TrimStart())) infoField++;
                    if (infoField >= SectorSyntaxColors.Info.Length) break;
                }
            }
            string effective = SectorSyntaxColors.EffectiveFormat(extension,section);
            foreach (var row in Geometry.Rows(text))
            {
                if (sector && row.Text.AsSpan().TrimStart().StartsWith("["))
                {
                    if (!IscSections.TryHeader(row.Text,out section,out _,out _)) section = "";
                    effective = SectorSyntaxColors.EffectiveFormat(extension,section);
                    infoField = 0;
                    continue;
                }
                if (!DataRow(row.Text.AsSpan().TrimStart())) continue;
                if (!PaintStructuredRow(row.Text,row.Offset))
                {
                    foreach (var vertex in Coordinates.Pairs(row.Text)) PaintSpan(row.Offset + vertex.Column,vertex.Length,Theme.Number);
                    foreach (var component in Coordinates.ComponentSpans(row.Text)) PaintSpan(row.Offset + component.Column,component.Length,Theme.Number);
                }
                foreach (var literal in ColorLiterals.InRow(row.Text,row.Offset,Current.Path))
                    PaintLiteral(literal.Offset,literal.Length,literal.Color);
            }
            static bool DataRow(ReadOnlySpan<char> row) => !row.IsEmpty && row[0] is not (';' or '[') && !row.StartsWith("//");
            void PaintLiteral(int offset,int length,Color value)
            {
                Color color = Color.FromArgb(value.R,value.G,value.B);
                // Keep very dark colours readable while preserving their foreground RGB.
                PaintSpan(offset,length,color,.2126 * color.R + .7152 * color.G + .0722 * color.B < 65
                    ? Color.FromArgb(220,220,220) : Theme.Background);
            }
            bool PaintStructuredRow(string row,int offset)
            {
                int comment = row.IndexOf("//",StringComparison.Ordinal);
                string data = comment < 0 ? row : row[..comment];
                if (extension == ".clr" && data.IndexOf('=') is int equals && equals >= 0)
                {
                    PaintSpan(offset,data.Length,Theme.Text);
                    var value = data.AsSpan(equals+1);
                    var token = value.Trim();
                    if (Formats.ColorValue(token.ToString()) is string color)
                        PaintLiteral(offset+data.Length-value.TrimStart().Length,token.Length,ColorTranslator.FromHtml(color));
                    return true;
                }
                bool reference = Formats.IsFileReference(Current.Path,row);
                var fields = data.Split(';');
                var tokens = fields.Select(field => field.Trim()).ToArray();
                SectorField[]? styles;
                if (reference) styles = SectorSyntaxColors.Reference;
                else if (sector && section == "INFO" && infoField < SectorSyntaxColors.Info.Length)
                {
                    var style = SectorSyntaxColors.Info[infoField++];
                    PaintSpan(offset,data.Length,Theme.Text);
                    foreach (var range in data.AsSpan().Split(';'))
                    {
                        var field = data.AsSpan()[range];
                        var token = field.Trim();
                        PaintSpan(offset+range.Start.Value+field.Length-field.TrimStart().Length,token.Length,
                            SectorSyntaxColors.ColorFor(style,token.ToString(),Project.References));
                    }
                    return true;
                }
                else styles = SectorSyntaxColors.Fields(effective,section,data,tokens,Project.References);
                if (styles == null) return false;
                PaintSpan(offset,data.Length,Theme.Text);
                int position = offset;
                for (int index = 0; index < Math.Min(fields.Length,styles.Length); index++)
                {
                    var field = fields[index].AsSpan();
                    if (tokens[index].Length > 0)
                        PaintSpan(position+field.Length-field.TrimStart().Length,tokens[index].Length,
                            SectorSyntaxColors.ColorFor(styles[index],tokens[index],Project.References));
                    position += field.Length + 1;
                }
                return true;
            }
            Paint(@"//.*$|^\s*;.*$", Theme.Comment);
            if (issues != null) foreach (var issue in issues)
            {
                if (issue.Warning || issue.Line <= firstPaintLine || issue.Line > lastPaintLine) continue;
                int pos = Editor.GetFirstCharIndexFromLine(issue.Line - 1) + issue.Column; if (pos < begin || pos >= end) continue;
                PaintSpan(pos - begin, Math.Min(issue.Length, end - pos), Color.Salmon);
            }
            EditorFormatting.Apply(Editor, begin, text, foreground, background);
            highlighted = (Current, Current.Text, issues, coverageBegin, coverageEnd);
        }
        finally { SendMessage(Editor.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref scroll); SendMessage(Editor.Handle, 0x445, IntPtr.Zero, events); SendMessage(Editor.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero); Editor.Invalidate(); highlighting = false; Editor.ClearUndo(); }
    }
    void EditorMouseMove(object? sender, MouseEventArgs e)
    {
        int offset = Editor.GetCharIndexFromPosition(e.Location);
        hintLocation = e.Location;
        if (offset == hintOffset) return;
        editorHint.Hide(Editor);
        hintOffset = offset;
        hintTimer.Stop(); hintTimer.Start();
    }
    void ClearEditorHint()
    {
        hintTimer.Stop(); hintOffset = -1; editorHint.Hide(Editor);
    }
    void UpdateEditorHint()
    {
        if (hintOffset < 0 || !Editor.ClientRectangle.Contains(Editor.PointToClient(Cursor.Position))) return;
        int offset = Editor.GetCharIndexFromPosition(hintLocation);
        string text = EditorHintText(offset);
        if (string.IsNullOrWhiteSpace(text)) { editorHint.Hide(Editor); return; }
        editorHint.Show(text, Editor, new Point(hintLocation.X + 12, hintLocation.Y + 22), 15000);
    }
    string EditorHintText(int offset)
    {
        int line = Editor.GetLineFromCharIndex(offset) + 1;
        string? sectionHint = null;
        if (Formats.SupportsFileReferences(Current.Path) && IscSections.HeaderAt(Current.Text,offset) is {} section)
        {
            string format = section.FileFormats is string extensions
                ? string.Format(L.T("File formats · {0}"),extensions)
                : L.T("Written directly in the .isc file.");
            sectionHint = section.Header + "\n" + L.T(section.Description) + "\n" + format;
        }
        if (CurrentProblems() is {} list)
        {
            int col = offset - Editor.GetFirstCharIndexFromLine(line - 1);
            var matching = list.Where(p => !p.Warning && p.Line == line && col >= p.Column && col < p.Column + p.Length).ToArray();
            var messages = matching.Select(p => L.T(p.Message)).Distinct().ToArray();
            if (messages.Length > 0)
            {
                string errors = string.Join("\n",messages);
                return sectionHint == null ? errors : errors + "\n\n" + sectionHint;
            }
        }
        return sectionHint ?? FormatHint(line, offset);
    }
    string FormatHint(int line, int offset)
    {
        int column = offset - Math.Max(0, Editor.GetFirstCharIndexFromLine(line - 1));
        var hint = FormatHelp.Get(Current.Path, Current.Text, line, column, Project.References); if (hint == null) return "";
        string field = "";
        if (hint.Fields.Count > 0) { var f = hint.Fields[hint.ActiveField]; field = Preferences.Language == "ru" ? f.Russian + " · " + f.RussianNote : f.English + " · " + f.EnglishNote; }
        return field + "\n" + hint.Format + "\n" + hint.Example;
    }
    void InsertTemplate()
    {
        int line = Editor.GetLineFromCharIndex(Editor.SelectionStart) + 1; var row = Geometry.Rows(Current.Text).First(r => r.Number == line); if (!string.IsNullOrWhiteSpace(row.Text)) return;
        var hint = FormatHelp.Get(Current.Path, Current.Text, line, 0, Project.References); if (hint != null && hint.Example.Length > 0) ApplyText(Current, Current.Text.Insert(row.Offset, hint.Example));
    }
    protected override void Dispose(bool disposing)
    { if (disposing) { DisposeRecovery(); CancelDocumentAnalysis(); analysisCancellation = null; analysisStopping = true; completionIndexCancellation?.Cancel(); completionIndexCancellation = null; Interlocked.Increment(ref treeCheckVersion); autosaveTimer.Dispose(); refreshTimer.Dispose(); highlightTimer.Dispose(); viewportHighlightTimer.Dispose(); hintTimer.Dispose(); editorHint.Dispose(); tooltips.Dispose(); fileImages.Dispose(); findWindow?.Dispose(); } base.Dispose(disposing); }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (ColorCompletionKey(keyData)) return true;
        if (SelectedColorShortcut(keyData)) return true;
        if (Map.Focused || mapTools.Controls.OfType<Button>().Any(button => button.ContainsFocus))
        {
            if (keyData == Keys.Delete) { Map.DeleteSelected(); return true; }
            if (keyData is (Keys.Control | Keys.Z) or (Keys.Control | Keys.Y) or (Keys.Control | Keys.Shift | Keys.Z))
            { Map.Cancel(); Undo(keyData != (Keys.Control | Keys.Z)); Map.RefreshScene(); return true; }
        }
        if (Editor.ContainsFocus && keyData == (Keys.Control | Keys.OemQuestion)) { ToggleComments(); return true; }
        if (keyData == (Keys.Control | Keys.W)) { CloseEditorTab(Current); return true; }
        if (keyData == (Keys.Control | Keys.Tab)) { CycleEditorTab(false); return true; }
        if (keyData == (Keys.Control | Keys.Shift | Keys.Tab)) { CycleEditorTab(true); return true; }
        if (keyData == (Keys.Control | Keys.S)) { Save(); return true; }
        if (keyData == (Keys.Control | Keys.Shift | Keys.S)) { Save(true); return true; }
        if (keyData == (Keys.Control | Keys.O)) { ChooseFile(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
