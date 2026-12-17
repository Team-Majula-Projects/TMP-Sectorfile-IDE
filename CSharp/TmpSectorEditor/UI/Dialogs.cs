using System.Globalization;
using System.Text.Json;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class DialogWindow : DarkWindow
{
    public FlowLayoutPanel Content { get; } = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(12), BackColor = Theme.Panel };
    public Localization L { get; }
    protected override bool ProcessDialogKey(Keys keyData)
    {
        bool EditingMultiline(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (!child.ContainsFocus) continue;
                if (child is TextBoxBase { Multiline: true, ReadOnly: false, Focused: true } || EditingMultiline(child)) return true;
            }
            return false;
        }
        // RichEdit can pass Return to its parent when the form has a default
        // button. Let editable multiline controls receive the character instead.
        if (keyData == Keys.Enter && EditingMultiline(this)) return false;
        return base.ProcessDialogKey(keyData);
    }
    public DialogWindow(Localization l, string title, int width = 480, int height = 300) { L = l; Text = l.T(title); Size = new(width, height); Body.Controls.Add(Content); ShowInTaskbar = false; }
    public TextBox Field(string label, string value = "", int width = 400)
    {
        Content.Controls.Add(Theme.Label(L, label)); var box = new TextBox { Text = value, Width = width, BackColor = Theme.Background, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(3), Font = new Font("Segoe UI", 10) }; Content.Controls.Add(box); AddReverseCourse(box,label); return box;
    }
    public ComboBox Choice(string label, IEnumerable<string> values, int width = 200)
    { Content.Controls.Add(Theme.Label(L, label)); var box = Theme.Combo(values, width); Content.Controls.Add(box); return box; }
    public void Buttons(Action apply, string label = "OK")
    {
        var bar = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 12, 0, 0) };
        var confirm = Theme.Button(L,label,apply); var cancel = Theme.Button(L,"Cancel",Close);
        bar.Controls.Add(confirm); bar.Controls.Add(cancel); Content.Controls.Add(bar); AcceptButton = confirm; CancelButton = cancel;
    }
}

public static partial class Dialogs
{
    public static void Holding(IWin32Window owner, Localization l, MapCanvas source, GeoPoint fix, Action<string, string> create)
    {
        using var window = new DialogWindow(l, "Draw holding pattern", 1050, 820);
        var previewProject = new SectorProject();
        foreach (var color in source.Project.Colors) previewProject.Scheme[color.Key] = color.Value;
        previewProject.RefreshSymbols();
        using var preview = new MapCanvas(previewProject, l) { Dock = DockStyle.Right, Width = 480 };
        window.Content.Parent!.Controls.Add(preview); window.Content.BringToFront();
        var position = window.Field("Hold fix (latitude; longitude)", $"{fix.Lat.ToString("F8", Coordinates.Invariant)};{fix.Lon.ToString("F8", Coordinates.Invariant)}", 440);
        var turns = window.Choice("Turn direction", [l.T("Right turns"), l.T("Left turns")]);
        var track = window.Field("Outbound magnetic track (°)", "0");
        var variation = window.Field("Magnetic variation (° east positive)", source.Project.MagneticVariation.ToString(Coordinates.Invariant));
        var leg = window.Field("Straight leg length (NM)", (Figures.DefaultHoldingLeg / 1852).ToString(Coordinates.Invariant));
        var radius = window.Field("Turn radius (NM)", (Figures.DefaultHoldingRadius / 1852).ToString(Coordinates.Invariant));
        HoldingPresetControls(window,l,radius,leg,() => 1852,position);
        var colorChoice = window.Choice("Colour", source.Project.Colors.Keys.Append(source.DrawingColor).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase), 300);
        colorChoice.DropDownStyle = ComboBoxStyle.DropDown; colorChoice.Text = source.DrawingColor;
        var format = window.Choice("Figure format", ["GEO", "TFL"]);
        var arrow = HoldingArrowCount(window,1);
        var dashed = new CheckBox { Text = l.T("Dashed line"), AutoSize = true, ForeColor = Theme.Text };
        window.Content.Controls.Add(dashed);
        var dash = window.Field("Dash length (NM)", "0.2");
        var gap = window.Field("Gap length (NM)", "0.1");
        void PairFields(Control first, Control second)
        {
            int index = window.Content.Controls.GetChildIndex(first) - 1;
            var firstLabel = window.Content.Controls[index];
            var secondLabel = window.Content.Controls[window.Content.Controls.GetChildIndex(second) - 1];
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            foreach (var (label, field) in new[] { (firstLabel, first), (secondLabel, second) })
            {
                var column = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
                label.AutoSize = false; label.Size = new Size(210, 32); field.Width = 210;
                column.Controls.Add(label); column.Controls.Add(field); if (window.ReverseCourseButton(field) is {} reverse) column.Controls.Add(reverse); row.Controls.Add(column);
            }
            window.Content.Controls.Add(row); window.Content.Controls.SetChildIndex(row, index);
        }
        PairFields(track, variation); PairFields(leg, radius); PairFields(colorChoice, format); PairFields(dash, gap);
        dash.Enabled = gap.Enabled = false;
        dashed.CheckedChanged += (_, _) => dash.Enabled = gap.Enabled = dashed.Checked;
        window.Content.Controls.Add(new Label { Text = l.T("Fix is the end of the inbound leg. Length is the straight segment between turns."), ForeColor = Theme.Muted, Width = 440, Height = 42 });
        string Drawing()
        {
            var origin = Conversion.ParseInput(position.Text);
            if (origin.Count != 1) throw new FormatException("Enter one coordinate pair.");
            return Figures.HoldingDrawing(origin[0], Coordinates.Numeric(track.Text), Coordinates.Numeric(variation.Text), Coordinates.Numeric(leg.Text) * 1852, Coordinates.Numeric(radius.Text) * 1852,
                turns.SelectedIndex == 0, (int)arrow.Value, dashed.Checked, dashed.Checked ? Coordinates.Numeric(dash.Text) * 1852 : 1, dashed.Checked ? Coordinates.Numeric(gap.Text) * 1852 : 1, format.Text == "TFL", colorChoice.Text);
        }
        void Preview()
        {
            try
            {
                string value = Drawing(); previewProject.Documents.Clear();
                previewProject.Colors["RADARBACK"] = Formats.ResolveColor(colorChoice.Text, source.Project.Colors).GetBrightness() < .3f ? "#a0a0a0" : "#171717";
                string path = Path.Combine(Path.GetTempPath(), "holding-preview." + format.Text.ToLowerInvariant());
                previewProject.Documents[path] = new Document { Text = value, GeometryText = value, Geometry = Geometry.Parse(value, path), Visible = true };
                preview.Fit();
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException) { Error(window, l, ex.Message); }
        }
        window.Content.Controls.Add(Theme.Button(l, "Preview", Preview, 160));
        window.Buttons(() =>
        {
            try { string value = Drawing(); create(value, format.Text == "TFL" ? ".tfl" : ".geo"); window.Close(); }
            catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException) { Error(window, l, ex.Message); }
        }, "Draw");
        window.Shown += (_, _) => Preview();
        window.ShowDialog(owner);
    }
    public static bool DrawingOptions(IWin32Window owner, Localization l, MapCanvas map, bool launch)
    {
        using var window = new DialogWindow(l, launch ? "Launch point" : "Dashed line", 480, launch ? 630 : 470);
        TextBox? name = launch ? window.Field("Text:", map.LaunchName) : null;
        ComboBox? format = launch ? null : window.Choice("Figure format", ["GEO", "TFL"]);
        if (format != null) format.SelectedItem = map.DashedTfl ? "TFL" : "GEO";
        ComboBox? textColor = launch ? window.Choice("Text colour", map.Project.Colors.Keys.Append(map.LaunchTextColor).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase), 300) : null;
        if (textColor != null) textColor.SelectedItem = map.LaunchTextColor;
        var units = window.Choice("Units", ["m", "ft", "NM"]);
        double firstMeters = launch ? map.LaunchRadius : map.DashLength, gapMeters = map.DashGap;
        var first = window.Field(launch ? "Radius:" : "Dash length:", firstMeters.ToString(Coordinates.Invariant));
        TextBox? gap = launch ? null : window.Field("Gap length:", gapMeters.ToString(Coordinates.Invariant));
        ComboBox FileChoice(string label, string extension, string? selected)
        {
            window.Content.Controls.Add(Theme.Label(l, label));
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var choice = new ComboBox { Width = 300, DropDownStyle = ComboBoxStyle.DropDown, BackColor = Theme.Background, ForeColor = Theme.Text };
            choice.Items.AddRange(map.Project.Documents.Keys.Where(path => Formats.Ext(path) == extension).Order(StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
            choice.Text = selected ?? (Formats.Ext(map.Current?.Path) == extension ? map.Current!.Path! : "");
            row.Controls.Add(choice);
            row.Controls.Add(Theme.Button(l, "Choose file…", () =>
            {
                using var picker = new SaveFileDialog { Filter = extension.TrimStart('.').ToUpperInvariant() + "|*" + extension, DefaultExt = extension.TrimStart('.'), AddExtension = true, OverwritePrompt = false, InitialDirectory = map.Project.Folder, FileName = choice.Text, Title = l.T(label) };
                if (NativeDialogs.Show(picker,window) == DialogResult.OK) choice.Text = picker.FileName;
            }, 95));
            window.Content.Controls.Add(row); return choice;
        }
        ComboBox? tflFile = launch ? FileChoice("TFL file for circle", ".tfl", map.LaunchTflPath) : null;
        ComboBox? geoFile = launch ? FileChoice("GEO file for text", ".geo", map.LaunchGeoPath) : null;
        string previousUnits = "m";
        units.SelectedIndexChanged += (_, _) =>
        {
            if (double.TryParse(first.Text.Replace(',', '.'), Coordinates.Invariant, out double a)) first.Text = (a * Figures.Units[previousUnits] / Figures.Units[units.Text]).ToString("G12", Coordinates.Invariant);
            if (gap != null && double.TryParse(gap.Text.Replace(',', '.'), Coordinates.Invariant, out double b)) gap.Text = (b * Figures.Units[previousUnits] / Figures.Units[units.Text]).ToString("G12", Coordinates.Invariant);
            previousUnits = units.Text;
        };
        bool accepted = false;
        window.Buttons(() =>
        {
            try
            {
                double a = Coordinates.Numeric(first.Text) * Figures.Units[units.Text], b = gap == null ? 1 : Coordinates.Numeric(gap.Text) * Figures.Units[units.Text];
                if (!double.IsFinite(a + b) || a <= 0 || b <= 0) throw new FormatException("Dimensions must be positive.");
                if (launch)
                {
                    if (string.IsNullOrWhiteSpace(name!.Text)) throw new FormatException("Invalid text or height");
                    string PathFor(ComboBox box, string extension)
                    {
                        if (string.IsNullOrWhiteSpace(box.Text)) throw new FormatException("Choose both TFL and GEO destination files.");
                        string path = Path.GetFullPath(box.Text, map.Project.Folder ?? Environment.CurrentDirectory);
                        if (Formats.Ext(path) != extension || !Directory.Exists(Path.GetDirectoryName(path))) throw new FormatException("Choose both TFL and GEO destination files.");
                        return path;
                    }
                    string tflPath = PathFor(tflFile!, ".tfl"), geoPath = PathFor(geoFile!, ".geo");
                    map.LaunchName = name.Text.Trim(); map.LaunchRadius = a; map.LaunchTextColor = textColor!.Text;
                    map.LaunchTflPath = tflPath; map.LaunchGeoPath = geoPath;
                }
                else { map.DashLength = a; map.DashGap = b; map.DashedTfl = format!.Text == "TFL"; }
                accepted = true; window.Close();
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or NotSupportedException or PathTooLongException) { Error(window, l, ex.Message); }
        });
        window.ShowDialog(owner); return accepted;
    }
    public static DialogResult Confirm(IWin32Window? owner, Localization l, string message, bool allowCancel = true)
    {
        using var window = new DialogWindow(l, "Confirm deletion", 460, 210); window.Content.Controls.Add(new Label { Text = l.T(message), ForeColor = Theme.Text, Width = 415, Height = 65 });
        var bar = new FlowLayoutPanel { AutoSize = true };
        foreach (var (key, result) in new[] { ("Yes", DialogResult.Yes), ("No", DialogResult.No), ("Cancel", DialogResult.Cancel) })
        { if (!allowCancel && result == DialogResult.Cancel) continue; bar.Controls.Add(Theme.Button(l, key, () => { window.DialogResult = result; window.Close(); })); }
        window.Content.Controls.Add(bar); return window.ShowDialog(owner);
    }
    public static void Error(IWin32Window? owner, Localization l, string message) => Info(owner, l, "Error", message);
    public static void Info(IWin32Window? owner, Localization l, string title, string message)
    {
        using var window = new DialogWindow(l, title, 600, 300) { BlockEditor = title == "Error" }; var text = new TextBox { Multiline = true, ReadOnly = true, Text = l.T(message), Width = 550, Height = 160, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Background, ForeColor = Theme.Text, BorderStyle = BorderStyle.None }; window.Content.Controls.Add(text); var close = Theme.Button(l,"Close",window.Close); window.Content.Controls.Add(close); window.AcceptButton = close; window.ShowDialog(owner);
    }
    public static string? Input(IWin32Window? owner, Localization l, string title, string label, string value = "")
    {
        using var window = new DialogWindow(l, title, 480, 220); var input = window.Field(label, value); string? result = null;
        window.Buttons(() => { result = input.Text; window.DialogResult = DialogResult.OK; window.Close(); }); window.Shown += (_, _) => { input.SelectAll(); input.Focus(); }; window.ShowDialog(owner); return result;
    }
    public static double? Number(IWin32Window? owner, Localization l, string title, string label, double value)
    {
        using var window = new DialogWindow(l, title, 480, 230); var input = window.Field(label, value.ToString(Coordinates.Invariant)); double? result = null;
        window.Buttons(() => { if (!double.TryParse(input.Text.Replace(',', '.'), Coordinates.Invariant, out double number) || !double.IsFinite(number)) { Error(window, l, "Enter finite numbers."); return; } result = number; window.DialogResult = DialogResult.OK; window.Close(); }); window.ShowDialog(owner); return result;
    }
    public static void Figure(IWin32Window owner, Localization l, GeoPoint center, bool rectangle, Action<string, string> create, string color, bool dashed = false)
    {
        using var window = new DialogWindow(l, dashed ? rectangle ? "Dashed rectangle" : "Dashed circle" : rectangle ? "Draw rectangle" : "Draw circle", 560, 740);
        var format = window.Choice("Figure format", ["TFL", "GEO"]); var units = window.Choice("Units", ["m", "ft", "NM"]);
        var position = window.Field("Centre / first corner (latitude; longitude)", $"{center.Lat.ToString("F8", Coordinates.Invariant)};{center.Lon.ToString("F8", Coordinates.Invariant)}", 490);
        var radius = window.Field(rectangle ? "Width:" : "Radius:", "100"); TextBox? height = rectangle ? window.Field("Height:", "100") : null;
        var rotation = window.Field("Rotation (°):", "0"); ComboBox? arc = null; TextBox? start = null, end = null, first = null, last = null;
        if (!rectangle)
        {
            arc = window.Choice("Shapes", new[] { l.T("Full circle"), l.T("Arc by bearings"), l.T("Arc by coordinates") }, 300);
            start = window.Field("Start bearing (°):", "0"); end = window.Field("End bearing (°):", "90"); first = window.Field("Arc start (latitude; longitude)"); last = window.Field("Arc end (latitude; longitude)");
            window.Content.Controls.Add(new Label { Text = l.T("Bearings: 0° north, 90° east; clockwise. TFL closes an arc with a chord; GEO leaves it open."), ForeColor = Theme.Muted, Width = 490, Height = 50 });
        }
        window.Buttons(() =>
        {
            try
            {
                var origin = Conversion.ParseInput(position.Text); if (origin.Count != 1) throw new FormatException("Enter one coordinate pair."); var anchor = origin[0];
                double size = Coordinates.Numeric(radius.Text) * Figures.Units[units.Text], angle = Coordinates.Numeric(rotation.Text), a = 0, b = 360; List<GeoPoint> points;
                if (rectangle) points = Figures.Rectangle(anchor, size, Coordinates.Numeric(height!.Text) * Figures.Units[units.Text], angle);
                else
                {
                    if (arc!.SelectedIndex == 1) { a = Coordinates.Numeric(start!.Text); b = Coordinates.Numeric(end!.Text); }
                    else if (arc.SelectedIndex == 2)
                    {
                        var from = Conversion.ParseInput(first!.Text).Single(); var to = Conversion.ParseInput(last!.Text).Single(); (a, size) = Coordinates.BearingDistance(anchor, from); var finish = Coordinates.BearingDistance(anchor, to); b = finish.Bearing;
                        if (Math.Abs(size - finish.Distance) > Math.Max(1, size * .001)) throw new FormatException("Arc endpoints must be equally distant from the centre.");
                    }
                    points = Figures.Circle(anchor, size, a, b).Select(p => Coordinates.Rotate(p, anchor, angle)).ToList();
                }
                if (points.Any(p => !p.IsValid || Math.Abs(p.Lat) > 85)) throw new FormatException("Figure is outside map bounds.");
                bool tfl = format.Text == "TFL", closed = rectangle || arc?.SelectedIndex == 0;
                int count = l.Preferences.FigureDashCount;
                if (dashed)
                {
                    int? chosen = DashCount(window,l,count,null,rectangle,chosenCount => Figures.DashedOutline(points,chosenCount,tfl,color,closed)); if (chosen == null) return;
                    count = chosen.Value; l.Preferences.FigureDashCount = count; l.Preferences.Save();
                }
                string extension = tfl ? ".tfl" : ".geo";
                var parameters = new ObjectParameters { Kind = rectangle ? "Rectangle" : "Circle", Anchor = anchor, Radius = size, Width = size, Height = rectangle ? Coordinates.Numeric(height!.Text) * Figures.Units[units.Text] : 100, Rotation = angle, Start = a, End = b, Dashed = dashed, Count = count, Color = color, Tfl = tfl };
                create(parameters.Drawing(),extension); window.Close();
            }
            catch (Exception e) when (e is FormatException or InvalidOperationException) { Error(window, l, e.Message); }
        }, "Draw");
        window.ShowDialog(owner);
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MapCanvas,DialogWindow> mapSettingsWindows = new();
    public static DialogWindow MapSettings(IWin32Window owner, Localization l, MapCanvas map, Action restoreScheme, Action? loadScheme = null)
    {
        if (mapSettingsWindows.TryGetValue(map,out var existing) && !existing.IsDisposed)
        {
            if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
            existing.Show(); existing.Activate(); return existing;
        }
        var window = new DialogWindow(l, "Map settings", 480, 660);
        mapSettingsWindows.Remove(map); mapSettingsWindows.Add(map,window);
        EventHandler mapDisposed = (_,_) => { if (!window.IsDisposed) window.Close(); };
        map.Disposed += mapDisposed;
        window.Disposed += (_,_) => { map.Disposed -= mapDisposed; mapSettingsWindows.Remove(map); };
        l.Bind(window,"Map settings");
        window.Content.Controls.Add(Theme.Label(l,"Figure drawing"));
        l.Bind(window.Content.Controls[window.Content.Controls.Count - 1],"Figure drawing");
        var drawingMode = window.Choice("Drawing mode",[l.T("Enter parameters"),l.T("Draw on map")],410); drawingMode.SelectedIndex = l.Preferences.ManualFigures ? 1 : 0;
        var formatInfo = new Label { Width = 410,Height = 50,ForeColor = Theme.Muted,Margin = new Padding(3,8,3,8) };
        l.Bind(formatInfo,"Manual figure format follows the current file. If it cannot be determined, the figure dialog opens."); window.Content.Controls.Add(formatInfo);
        l.Bind(window.Content.Controls[window.Content.Controls.GetChildIndex(drawingMode) - 1],"Drawing mode");
        bool translating = false;
        void TranslateMode()
        {
            translating = true; int index = drawingMode.SelectedIndex;
            drawingMode.Items[0] = l.T("Enter parameters"); drawingMode.Items[1] = l.T("Draw on map"); drawingMode.SelectedIndex = index; translating = false;
        }
        l.Changed += TranslateMode; window.Disposed += (_,_) => l.Changed -= TranslateMode;
        drawingMode.SelectedIndexChanged += (_, _) => { if (translating) return; map.Cancel(); l.Preferences.ManualFigures = drawingMode.SelectedIndex == 1; l.Preferences.Save(); };
        var vertices = new CheckBox { Text = l.T("Show vertices"), Checked = map.ShowVertices, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(4, 6, 4, 10) }; vertices.CheckedChanged += (_, _) => { map.ShowVertices = vertices.Checked; map.RefreshScene(); }; window.Content.Controls.Add(vertices);
        l.Bind(vertices,"Show vertices");
        window.Content.Controls.Add(Theme.Button(l, "Restore default colour scheme", restoreScheme, 370));
        if(loadScheme!=null) window.Content.Controls.Add(Theme.Button(l,"Load colour scheme…",loadScheme,370));
        var satellite = new CheckBox { Text = l.T("Satellite imagery"), Checked = map.Satellite, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(4, 15, 4, 8) }; satellite.CheckedChanged += (_, _) => map.Satellite = satellite.Checked; window.Content.Controls.Add(satellite);
        l.Bind(satellite,"Satellite imagery");
        var provider = window.Choice("Satellite provider",TileLayer.Providers,370);
        provider.Name = "map-satellite-provider";
        provider.SelectedItem = map.Tiles.Provider;
        l.Bind(window.Content.Controls[window.Content.Controls.GetChildIndex(provider) - 1],"Satellite provider");
        provider.SelectedIndexChanged += (_,_) =>
        {
            if (provider.SelectedItem is not string selected || selected == map.Tiles.Provider) return;
            map.ChangeProvider(selected);
            l.Preferences.MapSatelliteProvider = selected;
            l.Preferences.Save();
        };
        window.Content.Controls.Add(Theme.Label(l, "Satellite contrast")); var amount = new Label { Text = $"{map.Tiles.Contrast:P0}", ForeColor = Theme.Text, AutoSize = true }; window.Content.Controls.Add(amount);
        l.Bind(window.Content.Controls[window.Content.Controls.GetChildIndex(amount) - 1],"Satellite contrast");
        var slider = new TrackBar { Minimum = 25, Maximum = 2000, Value = (int)(map.Tiles.Contrast * 100), Width = 370, TickStyle = TickStyle.None, BackColor = Theme.Panel }; slider.ValueChanged += (_, _) => { map.Tiles.Contrast = slider.Value / 100f; amount.Text = $"{map.Tiles.Contrast:P0}"; map.RefreshScene(); }; window.Content.Controls.Add(slider);
        window.Content.Controls.Add(Theme.Button(l, "Reset contrast", () => slider.Value = 100, 370)); var close = Theme.Button(l,"Close",window.Close,370); window.Content.Controls.Add(close); window.AcceptButton = close; window.CancelButton = close;
        window.Show(owner); return window;
    }
    public static void Converter(IWin32Window owner, Localization l, Document? source, string initialMode, Action<string> insert,HttpClient? tileHttp = null)
    {
        using var window = new DialogWindow(l, "Coordinate converter", 1100, 730); window.Content.Visible = false;
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, BackColor = Theme.Panel }; var mode = Theme.Combo(["Coordinates", "GEO → TFL", "TFL → GEO"], 180); mode.SelectedItem = initialMode;
        var systems = CoordinateSystems.All;
        var datum = Theme.Combo(new[] { l.T("Choose system") }.Concat(systems.Select(system => l.T(system.Name))),230); datum.Name = "converter-coordinate-system"; datum.DropDownWidth = 350; datum.MaxDropDownItems = 18;
        var height = new TextBox { Text = "0", Width = 60, Margin = new Padding(4, 8, 4, 0), BackColor = Theme.Background, ForeColor = Theme.Text }; top.Controls.Add(mode); top.Controls.Add(datum); var heightLabel = Theme.Label(l, "Ellipsoidal height (m)"); top.Controls.Add(heightLabel); top.Controls.Add(height);
        var systemInfo = new Label { Name = "converter-coordinate-system-info", Dock = DockStyle.Top, Height = 44, Padding = new Padding(6,2,6,2), ForeColor = Theme.Muted, BackColor = Theme.Panel };
        void UpdateSystemInfo()
        {
            bool coordinates = mode.Text == "Coordinates"; datum.Enabled = height.Enabled = heightLabel.Enabled = coordinates; systemInfo.Visible = coordinates;
            if (datum.SelectedIndex < 1) { systemInfo.Text = l.T("Input: latitude; longitude in degrees or DMS. Output: WGS-84."); return; }
            var system = systems[datum.SelectedIndex - 1];
            string accuracy = system.AccuracyMeters is {} meters ? l.T("Transformation accuracy:") + " ≈ " + meters.ToString("0.###",Coordinates.Invariant) + " m" : l.T("Static transformation; no epoch adjustment.");
            systemInfo.Text = l.T("Input: latitude; longitude in degrees or DMS. Output: WGS-84.") + (system.Mode == "helmert" ? " " + l.T("Static transformation; no epoch adjustment.") : "") + "\n" + l.T(system.Name) + " · EPSG:" + system.Epsg + " · " + l.T(system.Region) + " · " + accuracy + (system.Operation > 0 ? " · " + l.T("Operation:") + " EPSG:" + system.Operation + (system.Inverse ? " (" + l.T("inverse") + ")" : "") : "");
        }
        datum.SelectedIndexChanged += (_,_) => UpdateSystemInfo(); mode.SelectedIndexChanged += (_,_) => UpdateSystemInfo(); UpdateSystemInfo();
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, BackColor = Theme.Border, SplitterWidth = 5 };
        var editorSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Theme.Panel, SplitterWidth = 5 }; split.Panel1.Controls.Add(editorSplit);
        RichTextBox Box() => new() { Dock = DockStyle.Fill, BackColor = Theme.Background, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 10), WordWrap = false };
        var input = Box(); var output = Box(); output.ReadOnly = true; input.Text = source?.Text ?? ""; editorSplit.Panel1.Controls.Add(input); editorSplit.Panel2.Controls.Add(output);
        var previewProject = new SectorProject(); var mapPane = new ConverterMapPane(previewProject,l,tileHttp); var preview = mapPane.Map; split.Panel2.Controls.Add(mapPane);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 76, BackColor = Theme.Panel }; var status = new Label { ForeColor = Theme.Muted, AutoSize = false, Width = 1000, Height = 26 };
        void Convert(bool report)
        {
            try
            {
                string result = mode.Text switch { "GEO → TFL" => Conversion.GeoToTfl(input.Text), "TFL → GEO" => Conversion.TflToGeo(input.Text), _ => datum.SelectedIndex < 1 ? throw new FormatException("Choose the source coordinate system.") : Conversion.ConvertCoordinates(input.Text,systems[datum.SelectedIndex - 1].Id,Coordinates.Numeric(height.Text)) };
                output.Text = result; string path = Path.Combine(Path.GetTempPath(), "preview" + (mode.Text == "GEO → TFL" ? ".tfl" : mode.Text == "TFL → GEO" ? ".geo" : ".txt")); var doc = new Document { Text = result, Visible = true }; doc.Relocate(path); previewProject.Documents.Clear(); previewProject.Documents[path] = doc; previewProject.RefreshSymbols();
                var points = previewProject.Shapes(doc).SelectMany(shape => shape.Vertices).Select(vertex => vertex.Point).Distinct().ToArray();
                mapPane.SetHasResult(points.Length > 0); if (points.Length == 1) preview.FocusPoint(points[0]); else preview.Fit(); status.Text = l.T("Points:") + " " + previewProject.Shapes(doc).Sum(s => s.Vertices.Count);
            }
            catch (Exception e) when (e is FormatException or InvalidOperationException or JsonException) { status.Text = l.T(e.Message); output.Clear(); previewProject.Documents.Clear(); mapPane.SetHasResult(false); preview.RefreshScene(); if (report) Error(window, l, e.Message); }
        }
        var convert = Theme.Button(l,"Convert",() => Convert(true)); footer.Controls.Add(convert); window.AcceptButton = convert;
        footer.Controls.Add(Theme.Button(l, "Copy result", () => { if (output.TextLength > 0) Clipboard.SetText(output.Text); })); footer.Controls.Add(Theme.Button(l, "Insert into editor", () => { insert(output.Text); window.Close(); }, 160)); footer.Controls.Add(status);
        window.BodyForDialog().Controls.Add(split); window.BodyForDialog().Controls.Add(systemInfo); window.BodyForDialog().Controls.Add(top); window.BodyForDialog().Controls.Add(footer);
        using var timer = new System.Windows.Forms.Timer { Interval = 400 }; window.FormClosed += (_,_) => timer.Stop(); timer.Tick += (_, _) => { timer.Stop(); if (input.TextLength > 0) Convert(false); }; void Changed(object? s, EventArgs e) { timer.Stop(); timer.Start(); }
        input.TextChanged += Changed; mode.SelectedIndexChanged += Changed; datum.SelectedIndexChanged += Changed; height.TextChanged += Changed;
        window.Shown += (_, _) => { split.SplitterDistance = 680; editorSplit.SplitterDistance = 260; }; window.ShowDialog(owner);
    }
}
