using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.Json;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class Preferences
{
    public string Language { get; set; } = "en";
    public bool Autosave { get; set; } = true;
    public string? ColorSchemePath { get; set; }
    public string MapSatelliteProvider { get; set; } = "Google";
    public string Path { get; }
    public Preferences(string? path = null)
    {
        Path = path ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AuroraSectorEditor", "settings.json");
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path));
            var settings = json.RootElement;
            if (settings.TryGetProperty("language",out var l)) Language = l.GetString() is "ru" ? "ru" : "en";
            if (settings.TryGetProperty("autosave",out var a)) Autosave = a.GetBoolean();
            if (settings.TryGetProperty("colorSchemePath",out var s) && s.ValueKind == JsonValueKind.String) ColorSchemePath = s.GetString();
            if (settings.TryGetProperty("mapSatelliteProvider",out var satellite) && satellite.ValueKind == JsonValueKind.String &&
                satellite.GetString() is string provider && TileLayer.Providers.Contains(provider))
                MapSatelliteProvider = provider;
            LoadRecentSectors(settings);
            LoadDrawing(settings);
            LoadConverter(settings);
        }
        catch (Exception e) when (e is IOException or JsonException) { }
    }
    public void Save()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var values = new Dictionary<string, JsonElement>();
        try { values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(Path)) ?? []; } catch (Exception e) when (e is IOException or JsonException) { }
        values["language"] = JsonSerializer.SerializeToElement(Language); values["autosave"] = JsonSerializer.SerializeToElement(Autosave);
        values["colorSchemePath"] = JsonSerializer.SerializeToElement(ColorSchemePath);
        values["mapSatelliteProvider"] = JsonSerializer.SerializeToElement(MapSatelliteProvider);
        values["recentSectors"] = JsonSerializer.SerializeToElement(RecentSectors);
        values["manualFigures"] = JsonSerializer.SerializeToElement(ManualFigures); values["manualFigureTfl"] = JsonSerializer.SerializeToElement(ManualFigureTfl);
        values["figureDashCount"] = JsonSerializer.SerializeToElement(FigureDashCount);
        values["converterBackground"] = JsonSerializer.SerializeToElement(ConverterBackground); values["converterSatelliteProvider"] = JsonSerializer.SerializeToElement(ConverterSatelliteProvider); values["littleNavmapAddress"] = JsonSerializer.SerializeToElement(LittleNavmapAddress);
        File.WriteAllText(Path + ".tmp", JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true })); File.Move(Path + ".tmp", Path, true);
    }
}

public sealed class Localization
{
    readonly Dictionary<string, string> labels, fragments;
    static readonly string[] coordinateDiagnosticPrefixes = ["Latitude: ", "Longitude: "];
    static readonly string[] literalDiagnosticPrefixes = ["File not found: ", "Reference point not found: ", "Unknown colour: "];
    public Preferences Preferences { get; }
    public event Action? Changed;
    public Localization(Preferences preferences)
    {
        Preferences = preferences;
        using var file = JsonDocument.Parse(AppResources.ReadText("translations.json"));
        Dictionary<string, string> Read(string key) => file.RootElement.GetProperty(key).EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!);
        labels = Read("labels"); fragments = Read("fragments");
        foreach (var (en, ru) in new[] { ("Metres", "Метры"), ("Feet", "Футы"), ("Nautical miles", "Морские мили"), ("Error", "Ошибка"), ("OK", "ОК"), ("Yes", "Да"), ("No", "Нет"), ("Source", "Исходные данные"), ("Result", "Результат"), ("Move object", "Переместить объект"), ("Find next", "Найти далее"), ("Replace all", "Заменить всё"), ("View", "Просмотр"), ("Edit", "Редактирование"), ("Apply", "Применить"), ("Unsaved changes", "Несохранённые изменения"), ("New file", "Новый файл"), ("Width:", "Ширина:"), ("Confirm deletion", "Подтвердить удаление"), ("No object selected", "Объект не выбран"), ("Height:", "Высота:"), ("Colour scheme", "Цветовая схема"), ("Focus coordinate", "Приблизить к координате"), ("Syntax checks", "Проверка синтаксиса"), ("Selection only", "Только выделение"), ("Enter text", "Введите текст"), ("Save changes before continuing?", "Сохранить изменения перед продолжением?"), ("Hold Ctrl to select a chain", "Ctrl — выбрать цепочку"), ("Open folder", "Открыть папку"), ("Default colour", "Цвет по умолчанию"), ("Loading tiles…", "Загрузка снимков…"), ("Open", "Открыть"), ("File name:", "Имя файла:"), ("Template", "Шаблон"), ("Insert template", "Вставить шаблон") }) labels[en] = ru;
    }
    public string T(string text)
    {
        if (Preferences.Language != "ru") return text;
        if (labels.TryGetValue(text, out var result)) return result;
        // Coordinate diagnostics prepend the field name to an independently
        // translated parser error. Translate the complete reason before fragments.
        foreach (string prefix in coordinateDiagnosticPrefixes)
            if (text.StartsWith(prefix, StringComparison.Ordinal)) return fragments[prefix] + T(text[prefix.Length..]);
        // File names and user-defined point/colour identifiers are data.
        foreach (string prefix in literalDiagnosticPrefixes)
            if (text.StartsWith(prefix, StringComparison.Ordinal)) return fragments[prefix] + text[prefix.Length..];
        const string duplicatePrefix = "Duplicate section [", duplicateSeparator = "]; first declared on line ";
        if (text.StartsWith(duplicatePrefix, StringComparison.Ordinal))
        {
            int separator = text.LastIndexOf(duplicateSeparator, StringComparison.Ordinal);
            if (separator >= duplicatePrefix.Length)
                return string.Format(labels["Duplicate section [{0}]; first declared on line {1}"],
                    text[duplicatePrefix.Length..separator], text[(separator + duplicateSeparator.Length)..]);
        }
        foreach (var pair in fragments.OrderByDescending(p => p.Key.Length)) text = text.Replace(pair.Key, pair.Value); return text;
    }
    public void Switch(string code) { Preferences.Language = code; Preferences.Save(); Changed?.Invoke(); }
    public void Bind(Control control, string key)
    {
        control.Tag = key; control.Text = T(key);
        void Update() { if (!control.IsDisposed) control.Text = T(key); }
        Changed += Update; control.Disposed += (_, _) => Changed -= Update;
    }
    public void Bind(ToolStripItem item, string key) { item.Text = T(key); void Update() { if (!item.IsDisposed) item.Text = T(key); } Changed += Update; item.Disposed += (_, _) => Changed -= Update; }
}

public static class Theme
{
    public static void EnableNativeDarkMode()
    {
#pragma warning disable WFO5001
        Application.SetColorMode(SystemColorMode.Dark);
#pragma warning restore WFO5001
    }
    public static readonly Color Brand = Color.FromArgb(0, 208, 255);
    public static readonly Color Background = Color.FromArgb(22, 23, 26), Panel = Color.FromArgb(32, 33, 36), Surface = Color.FromArgb(39, 40, 44), Divider = Color.FromArgb(48, 49, 54), Border = Color.FromArgb(57, 59, 65), Text = Color.FromArgb(188, 190, 196), Muted = Color.FromArgb(134, 138, 145), Accent = Color.FromArgb(53, 116, 240), Selected = Color.FromArgb(46, 67, 110), Hover = Color.FromArgb(48, 49, 54), InactiveSelection = Color.FromArgb(52, 54, 60);
    public static readonly Color Comment = Color.FromArgb(122, 126, 133), Keyword = Color.FromArgb(207, 142, 109), Number = Color.FromArgb(42, 172, 184), String = Color.FromArgb(106, 171, 115), Gutter = Color.FromArgb(75, 80, 89);
    public static readonly Color RunwayDesignator = Color.FromArgb(231, 190, 103),
        RunwayElevation = Color.FromArgb(195, 156, 229),
        RunwayHeading = Color.FromArgb(140, 193, 111),
        RunwaySecondThreshold = Color.FromArgb(126, 172, 246);
    public static readonly Color SyntaxAttribute = Color.FromArgb(170, 172, 211),
        SyntaxFrequency = Color.FromArgb(233, 142, 194);
    public static readonly Color ToolbarTint = Color.FromArgb(
        (Panel.R * 78 + Brand.R * 22 + 50) / 100,
        (Panel.G * 78 + Brand.G * 22 + 50) / 100,
        (Panel.B * 78 + Brand.B * 22 + 50) / 100);
    public static void Apply(Control c)
    {
        c.BackColor = Panel; c.ForeColor = Text; c.Font = new Font("Segoe UI", 9);
        if (c is TextBoxBase text) { text.BackColor = Background; text.ForeColor = Text; text.BorderStyle = BorderStyle.FixedSingle; }
        if (c is ComboBox combo) { combo.BackColor = Background; combo.ForeColor = Text; combo.FlatStyle = FlatStyle.Flat; }
        if (c is Button b) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Border; b.BackColor = Surface; }
        if (c is ListView list) { list.BackColor = Background; list.ForeColor = Text; list.BorderStyle = BorderStyle.FixedSingle; }
        if (c is TreeView tree) { tree.BackColor = Background; tree.ForeColor = Text; tree.BorderStyle = BorderStyle.FixedSingle; tree.LineColor = Border; }
        foreach (Control child in c.Controls) Apply(child);
    }
    public static Button Button(Localization l, string key, Action action, int width = 110)
    {
        var button = new ChromeButton { AutoSize = false, Width = width, Height = 30, Margin = new Padding(3), FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = Text }; button.FlatAppearance.BorderColor = Border; button.FlatAppearance.MouseOverBackColor = Hover; l.Bind(button, key); button.Click += (_, _) => action(); return button;
    }
    public static Label Label(Localization l, string key) => new() { Text = l.T(key), AutoSize = true, ForeColor = Text, Margin = new Padding(3, 9, 3, 3) };
    public static ComboBox Combo(IEnumerable<string> items, int width = 90)
    { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width, Margin = new Padding(4, 6, 4, 4), BackColor = Background, ForeColor = Text, FlatStyle = FlatStyle.Flat }; c.Items.AddRange(items.Cast<object>().ToArray()); if (c.Items.Count > 0) c.SelectedIndex = 0; return c; }
    public static ContextMenuStrip Menu() => new() { BackColor = Surface, ForeColor = Text, Renderer = new DarkMenuRenderer() };
    public static void ShowMenu(ContextMenuStrip menu, Control owner, Point location)
    {
        EventHandler cleanup = (_, _) => menu.Dispose();
        owner.Disposed += cleanup;
        menu.Disposed += (_, _) => owner.Disposed -= cleanup;
        menu.Closed += (_, _) =>
        {
            // WinForms continues dispatching the item click after Closed returns.
            // Dispose only once that message has finished, including submenu handling.
            if (!owner.IsDisposed && owner.IsHandleCreated)
                owner.BeginInvoke((Action)(() => menu.Dispose()));
        };
        menu.Show(owner, location);
    }
    class DarkMenuRenderer : ToolStripProfessionalRenderer { public DarkMenuRenderer() : base(new DarkColors()) { } }
    class DarkColors : ProfessionalColorTable
    {
        public DarkColors() { UseSystemColors = false; }
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuItemSelected => Selected;
        public override Color MenuItemSelectedGradientBegin => Selected;
        public override Color MenuItemSelectedGradientEnd => Selected;
        public override Color MenuItemPressedGradientBegin => Selected;
        public override Color MenuItemPressedGradientMiddle => Selected;
        public override Color MenuItemPressedGradientEnd => Selected;
        public override Color MenuItemBorder => Border;
        public override Color CheckBackground => Selected;
        public override Color CheckSelectedBackground => Selected;
        public override Color CheckPressedBackground => Selected;
        public override Color MenuBorder => Border;
    }
}

public class DarkWindow : Form
{
    public Panel Caption { get; } = new() { Dock = DockStyle.Top, Height = 34, BackColor = Theme.Panel };
    protected readonly Label CaptionLabel = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 0, 0), ForeColor = Theme.Text, Font = new Font("Segoe UI", 9) };
    protected readonly Panel Body = new() { Dock = DockStyle.Fill, BackColor = Theme.Background };
    public Panel BodyForDialog() => Body;
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    public DarkWindow()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None; Padding = new Padding(1); BackColor = Theme.Border; ForeColor = Theme.Text; Font = new Font("Segoe UI", 9); StartPosition = FormStartPosition.CenterParent; MinimumSize = new Size(300, 150);
        Controls.Add(Body); Controls.Add(Caption); Caption.Controls.Add(CaptionLabel);
        var close = new ChromeButton { Dock = DockStyle.Right, Width = 40, Text = "×", FlatStyle = FlatStyle.Flat, BackColor = Caption.BackColor, ForeColor = Theme.Text, Font = new Font("Segoe UI", 15), TabStop = false }; close.FlatAppearance.BorderSize = 0; close.FlatAppearance.MouseOverBackColor = Color.FromArgb(168, 50, 50); close.Click += (_, _) => Close(); Caption.Controls.Add(close);
        MouseEventHandler drag = (_, e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); } }; Caption.MouseDown += drag; CaptionLabel.MouseDown += drag;
        TextChanged += (_, _) => CaptionLabel.Text = Text;
        using var icon = AppResources.Open("assets", "tmp_icon.ico");
        Icon = new Icon(icon);
        KeyPreview = true;
    }
    bool dpiScaled;
    protected override void OnLoad(EventArgs e)
    {
        if (!dpiScaled)
        {
            dpiScaled = true; float scale = DeviceDpi / 96f;
            if (Math.Abs(scale - 1) > .01f) Scale(new SizeF(scale, scale));
            Padding = new Padding(1);
            var area = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            if (Owner != null) Location = new Point(Owner.Left + (Owner.Width - Width) / 2, Owner.Top + (Owner.Height - Height) / 2);
        }
        base.OnLoad(e);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84 && WindowState == FormWindowState.Normal)
        {
            base.WndProc(ref m); var p = PointToClient(new Point((short)(m.LParam.ToInt64() & 65535), (short)((m.LParam.ToInt64() >> 16) & 65535)));
            const int edge = 5; bool left = p.X < edge, right = p.X >= Width - edge, top = p.Y < edge, bottom = p.Y >= Height - edge;
            if (top && left) m.Result = (IntPtr)13; else if (top && right) m.Result = (IntPtr)14; else if (bottom && left) m.Result = (IntPtr)16; else if (bottom && right) m.Result = (IntPtr)17; else if (left) m.Result = (IntPtr)10; else if (right) m.Result = (IntPtr)11; else if (top) m.Result = (IntPtr)12; else if (bottom) m.Result = (IntPtr)15; return;
        }
        base.WndProc(ref m);
    }
}

public sealed class IconButton : Button
{
    public string Kind { get; }
    bool selected, hovered;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Checked { get => selected; set { selected = value; Invalidate(); } }
    public IconButton(string kind) { Kind = kind; Size = new Size(32, 32); Margin = new Padding(2); FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; BackColor = Theme.Panel; TabStop = true; AccessibleName = kind; SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true); }
    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (Checked || hovered) { using var fill = new SolidBrush(Checked ? Theme.InactiveSelection : Theme.Surface); e.Graphics.FillRoundedRectangle(fill, new RectangleF(2, 2, Width - 4, Height - 4), 5); }
        float side = 24 * DeviceDpi / 96f * .8f; var g = e.Graphics;
        g.TranslateTransform((Width - side) / 2,(Height - side) / 2); g.ScaleTransform(side / 24,side / 24);
        using var p = new Pen(Enabled ? Theme.Text : Theme.Muted, 1.65f) { LineJoin = LineJoin.Round };
        void Line(params PointF[] points) => g.DrawLines(p, points);
        switch (Kind)
        {
            case "files": case "folder": Line(new(2, 6), new(2, 21), new(22, 21), new(22, 5), new(11, 5), new(8, 2), new(2, 2), new(2, 6)); break;
            case "search": g.DrawEllipse(p, 3, 3, 13, 13); Line(new(14, 14), new(22, 22)); break;
            case "menu": Line(new(3, 5), new(21, 5)); Line(new(3, 12), new(21, 12)); Line(new(3, 19), new(21, 19)); break;
            case "more": for(int y=5;y<=19;y+=7) { using var dot = new SolidBrush(Theme.Text); g.FillEllipse(dot,11,y,2,2); } break;
            case "add": Line(new(12, 4), new(12, 20)); Line(new(4, 12), new(20, 12)); break;
            case "problems": g.DrawEllipse(p, 2, 2, 20, 20); Line(new(12, 6), new(12, 14)); g.FillEllipse(Brushes.Gold, 11, 17, 2, 2); break;
            case "fit": Line(new(3, 9), new(3, 3), new(9, 3)); Line(new(15, 3), new(21, 3), new(21, 9)); Line(new(21, 15), new(21, 21), new(15, 21)); Line(new(9, 21), new(3, 21), new(3, 15)); break;
            case "text": Line(new(3, 4), new(21, 4)); Line(new(12, 4), new(12, 21)); Line(new(8, 21), new(16, 21)); break;
            case "map": Line(new(2, 5), new(8, 2), new(16, 5), new(22, 2), new(22, 19), new(16, 22), new(8, 19), new(2, 22), new(2, 5)); Line(new(8, 2), new(8, 19)); Line(new(16, 5), new(16, 22)); break;
            case "select": Line(new(5, 2), new(5, 21), new(10, 15), new(14, 22), new(17, 20), new(13, 14), new(21, 14), new(5, 2)); break;
            case "pan": Line(new(7, 13), new(7, 5), new(10, 5), new(10, 12), new(10, 2), new(13, 2), new(13, 12), new(13, 4), new(16, 4), new(16, 13), new(16, 8), new(19, 8), new(19, 17), new(15, 22), new(9, 22), new(3, 13), new(5, 11), new(7, 13)); break;
            case "edit": Line(new(3, 20), new(9, 8), new(21, 18)); g.FillEllipse(Brushes.Orange, 6, 5, 6, 6); Line(new(12, 10), new(20, 2), new(23, 5), new(15, 13), new(12, 14), new(12, 10)); break;
            case "line": Line(new(3, 21), new(21, 3)); break;
            case "dashed": Line(new(3,21),new(7,17)); Line(new(10,14),new(14,10)); Line(new(17,7),new(21,3)); break;
            case "launch": g.DrawEllipse(p,2,2,20,20); Line(new(8,17),new(12,6),new(16,17)); Line(new(10,13),new(14,13)); break;
            case "polygon": Line(new(3, 18), new(7, 3), new(22, 7), new(18, 22), new(3, 18)); break;
            case "freehand": Line(new(3, 18), new(4, 10), new(8, 4), new(12, 7), new(17, 3), new(22, 9), new(19, 15), new(21, 20), new(12, 22), new(3, 18)); break;
            case "rectangle": g.DrawRectangle(p, 2, 6, 20, 12); break;
            case "rectangle-dashed": p.DashStyle = DashStyle.Dash; g.DrawRectangle(p,2,6,20,12); break;
            case "circle-dashed": p.DashStyle = DashStyle.Dash; g.DrawEllipse(p,3,3,18,18); break;
            case "circle": g.DrawEllipse(p, 3, 3, 18, 18); g.DrawLine(p, 12, 12, 21, 12); break;
            case "holding": g.DrawArc(p, 3, 2, 18, 10, 180, 180); g.DrawArc(p, 3, 12, 18, 10, 0, 180); Line(new(3, 7), new(3, 17)); Line(new(21, 7), new(21, 17)); Line(new(18, 11), new(21, 15), new(24, 11)); break;
            case "smooth-route": Line(new(2, 21),new(2, 12)); g.DrawArc(p,2,2,18,18,180,90); Line(new(11,2),new(22,2),new(18,6)); break;
            case "runway": Line(new(5, 22), new(5, 2)); Line(new(19, 22), new(19, 2)); Line(new(12, 3), new(12, 7)); Line(new(12, 10), new(12, 14)); Line(new(12, 17), new(12, 21)); Line(new(8, 4), new(8, 9)); Line(new(16, 4), new(16, 9)); break;
            case "dangerzones": Line(new(12, 2), new(23, 22), new(1, 22), new(12, 2)); Line(new(12, 8), new(12, 15)); g.FillEllipse(Brushes.Gold, 11, 18, 2, 2); break;
            case "airac": g.DrawEllipse(p,3,2,18,18); Line(new(12,5),new(12,16),new(8,12)); Line(new(12,16),new(16,12)); Line(new(3,23),new(21,23)); break;
            case "point": case "insert": if (Kind == "insert") Line(new(2, 20), new(22, 4)); g.DrawLine(Pens.LightGreen, 16, 8, 16, 20); g.DrawLine(Pens.LightGreen, 10, 14, 22, 14); g.FillEllipse(Brushes.White, 4, 10, 4, 4); break;
            case "finish": p.Color = Color.LightGreen; Line(new(3, 12), new(10, 19), new(22, 4)); break;
            case "cancel": p.Color = Color.Salmon; Line(new(5, 5), new(19, 19)); Line(new(19, 5), new(5, 19)); break;
            case "undo": Line(new(9, 4), new(3, 10), new(9, 16)); Line(new(3, 10), new(17, 10), new(21, 14), new(21, 19), new(16, 22)); break;
            case "refresh": g.DrawArc(p,3,3,18,18,45,290); Line(new(22,3),new(22,10),new(15,10)); break;
            case "delete": Line(new(4, 6), new(20, 6)); Line(new(8, 6), new(8, 3), new(16, 3), new(16, 6)); Line(new(6, 6), new(8, 22), new(16, 22), new(18, 6)); break;
            case "settings":
                var gear=new List<PointF>();
                for(int tooth=0;tooth<8;tooth++)
                {
                    foreach(var (offset,radius)in new[]{(-.5,8d),(-.26,8d),(-.26,10.5),(.26,10.5),(.26,8d),(.5,8d)})
                    {double angle=(tooth+offset)*Math.PI/4;gear.Add(new(12+(float)(Math.Cos(angle)*radius),12+(float)(Math.Sin(angle)*radius)));}
                }
                g.DrawPolygon(p,gear.ToArray());g.DrawEllipse(p,8.5f,8.5f,7,7);break;
        }
    }
}
