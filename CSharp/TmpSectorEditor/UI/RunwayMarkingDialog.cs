using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static void RunwayMarking(IWin32Window owner, Localization l, MapCanvas source, GeoPoint anchor, Action<string, string> create)
    {
        using var window = new DialogWindow(l, "Runway and taxiway markings", 1100, 860);
        var project = new SectorProject();
        foreach (var entry in source.Project.Colors) project.Scheme[entry.Key] = entry.Value;
        project.RefreshSymbols();
        using var preview = new MapCanvas(project, l) { Dock = DockStyle.Right, Width = 500 };
        window.Content.Parent!.Controls.Add(preview); window.Content.BringToFront();
        var kind = window.Choice("Marking type", RunwayMarkings.Names.Select(l.T), 450);
        var position = window.Field("Marking start (latitude; longitude)", $"{anchor.Lat.ToString("F8", Coordinates.Invariant)};{anchor.Lon.ToString("F8", Coordinates.Invariant)}", 450);
        var direction = window.Field("Direction (° true)", "0");
        var number = window.Field("Runway number (01–36, L/C/R)", "36");
        var length = window.Field("Length (m)");
        var width = window.Field("Overall width (m)");
        var stroke = window.Field("Stripe / stroke width (m)");
        var count = window.Field("Count");
        var gap = window.Field("Gap (m)");
        var color = window.Choice("Colour", source.Project.Colors.Keys.Append("#FFFFFF").Append("#FFD200").Order(StringComparer.OrdinalIgnoreCase), 210);
        color.DropDownStyle = ComboBoxStyle.DropDown;
        var format = window.Choice("Figure format", ["TFL", "GEO"], 210);
        void Pair(Control first, Control second)
        {
            int index = window.Content.Controls.GetChildIndex(first) - 1;
            Control labelA = window.Content.Controls[index], labelB = window.Content.Controls[window.Content.Controls.GetChildIndex(second) - 1];
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            foreach (var (label, field) in new[] { (labelA, first), (labelB, second) })
            {
                var column = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
                label.AutoSize = false; label.Size = new Size(220, 30); field.Width = 220;
                column.Controls.Add(label); column.Controls.Add(field); if (window.ReverseCourseButton(field) is {} reverse) column.Controls.Add(reverse); row.Controls.Add(column);
            }
            window.Content.Controls.Add(row); window.Content.Controls.SetChildIndex(row, index);
        }
        Pair(direction, number); Pair(length, width); Pair(stroke, count); Pair(gap, color);
        var explanation = new Label { ForeColor = Theme.Muted, Width = 450, Height = 60 };
        window.Content.Controls.Add(explanation);
        var feedback = new Label { ForeColor = Color.Salmon, Width = 450, Height = 42 };
        window.Content.Controls.Add(feedback);
        string Drawing()
        {
            var origin = Conversion.ParseInput(position.Text);
            if (origin.Count != 1) throw new FormatException("Enter one coordinate pair.");
            if (!int.TryParse(count.Text, out int n)) throw new FormatException("Count must be a whole number between 1 and 200.");
            string token = color.Text.Trim();
            if (Formats.ColorValue(token) == null && !source.Project.Colors.ContainsKey(token.Trim('<', '>'))) throw new FormatException("Unknown colour: " + token);
            var options = new RunwayMarkingOptions((RunwayMarkingKind)kind.SelectedIndex, Coordinates.Numeric(length.Text), Coordinates.Numeric(width.Text), Coordinates.Numeric(stroke.Text), n, Coordinates.Numeric(gap.Text), number.Text);
            return RunwayMarkings.Drawing(origin[0], Coordinates.Numeric(direction.Text), options, format.Text == "TFL", token);
        }
        void UpdatePreview()
        {
            try
            {
                string value = Drawing(), path = "marking." + format.Text.ToLowerInvariant();
                project.Documents.Clear();
                project.Documents[path] = new Document { Text = value, GeometryText = value, Geometry = Geometry.Parse(value, path) };
                project.Colors["RADARBACK"] = Formats.ResolveColor(color.Text, source.Project.Colors).GetBrightness() < .3f ? "#a0a0a0" : "#171717";
                preview.Fit(); feedback.Text = "";
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
            {
                project.Documents.Clear(); preview.RefreshScene(); feedback.Text = l.T(ex.Message);
            }
        }
        bool applyingPreset = false;
        void Preset()
        {
            applyingPreset = true;
            var selected = (RunwayMarkingKind)kind.SelectedIndex;
            var preset = RunwayMarkingOptions.Defaults(selected);
            length.Text = preset.Length.ToString(Coordinates.Invariant); width.Text = preset.Width.ToString(Coordinates.Invariant);
            stroke.Text = preset.Stroke.ToString(Coordinates.Invariant); count.Text = preset.Count.ToString(); gap.Text = preset.Gap.ToString(Coordinates.Invariant);
            number.Enabled = selected == RunwayMarkingKind.Numbers;
            count.Enabled = selected != RunwayMarkingKind.Numbers;
            stroke.Enabled = selected != RunwayMarkingKind.Centerline;
            gap.Enabled = selected != RunwayMarkingKind.Numbers;
            bool yellow = selected is RunwayMarkingKind.Chevrons or RunwayMarkingKind.ClosedTaxiway;
            color.Text = format.Text == "TFL" ? yellow ? "#FFD200" : "#FFFFFF" : yellow ? "TAXI_CENTER" : "DEFA";
            explanation.Text = l.T(selected is RunwayMarkingKind.Threshold ? "Count is the total stripe count (even). Gap is between stripes; the centre stays clear." :
                selected is RunwayMarkingKind.Touchdown or RunwayMarkingKind.SideBars ? "Count is the number of bars on EACH side. Gap is between bars. Overall width spans both groups." :
                selected == RunwayMarkingKind.Numbers ? "The start is the bottom centre of the number. Direction points towards the top of the digits." :
                "The start is on the axis at the near end. Copies extend in the chosen direction; gap is between copies.");
            applyingPreset = false; UpdatePreview();
        }
        using var timer = new System.Windows.Forms.Timer { Interval = 250 }; window.FormClosed += (_,_) => timer.Stop();
        timer.Tick += (_, _) => { timer.Stop(); UpdatePreview(); };
        void Changed(object? sender, EventArgs e) { if (applyingPreset) return; timer.Stop(); timer.Start(); }
        foreach (var input in new Control[] { position, direction, number, length, width, stroke, count, gap, color, format }) input.TextChanged += Changed;
        kind.SelectedIndexChanged += (_, _) => { timer.Stop(); Preset(); };
        format.SelectedIndexChanged += (_, _) =>
        {
            if (format.Text == "GEO" && Formats.IsHex(color.Text)) color.Text = "DEFA";
        };
        window.Content.Controls.Add(Theme.Button(l, "Preview", UpdatePreview, 160));
        window.Buttons(() =>
        {
            try { string value = Drawing(); create(value, format.Text == "TFL" ? ".tfl" : ".geo"); window.Close(); }
            catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException) { Error(window, l, ex.Message); }
        }, "Draw");
        window.Shown += (_, _) => Preset();
        window.ShowDialog(owner);
    }
}
