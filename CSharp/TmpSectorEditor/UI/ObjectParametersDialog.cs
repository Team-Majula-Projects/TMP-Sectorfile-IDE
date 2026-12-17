using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static void ObjectParametersEditor(IWin32Window owner,Localization l,MapCanvas source,ObjectParameters initial,bool changedVertices,Action<ObjectParameters> apply,bool chooseFormat = false)
    {
        if (initial.Kind == "SmoothProcedure") { SmoothProcedureEditor(owner,l,source,initial,changedVertices,apply,chooseFormat); return; }
        bool creatingText = chooseFormat && initial.Kind == "Text";
        using var window = new DialogWindow(l,creatingText ? "Draw text" : "Edit parameters…",1020,800);
        var project = new SectorProject();
        foreach (var color in source.Project.Colors) project.Scheme[color.Key] = color.Value;
        project.RefreshSymbols();
        using var preview = new MapCanvas(project,l) { Dock = DockStyle.Right,Width = 470 };
        window.Content.Parent!.Controls.Add(preview); window.Content.BringToFront();
        string F(double value) => value.ToString("G12",Coordinates.Invariant);
        string Pair(GeoPoint point) => point.Lat.ToString("G15",Coordinates.Invariant) + ";" + point.Lon.ToString("G15",Coordinates.Invariant);
        TextBox Field(string name,string label,double value)
        { var box = window.Field(label,F(value),435); box.Name = "parameter-" + name; return box; }
        CheckBox Check(string name,string label,bool value)
        { var box = new CheckBox { Name = "parameter-" + name,Text = l.T(label),Checked = value,AutoSize = true,ForeColor = Theme.Text }; window.Content.Controls.Add(box); return box; }
        var names = new Dictionary<string,string> { ["Circle"] = initial.Dashed ? "Dashed circle" : "Draw circle",["Rectangle"] = initial.Dashed ? "Dashed rectangle" : "Draw rectangle",["DashedLine"] = "Dashed line",["Holding"] = "Draw holding pattern",["Marking"] = "Runway and taxiway markings",["Text"] = "Text:",["LaunchLabel"] = "Launch point",["Point"] = "Add named point" };
        names["Line"] = "Draw line"; names["Polygon"] = "Draw polygon";
        window.Content.Controls.Add(Theme.Label(l,names[initial.Kind]));
        ComboBox? format = null;
        bool procedureHolding = initial.IsProcedureHolding;
        if (chooseFormat) { format = window.Choice("Figure format",procedureHolding ? ["SID","STAR"] : ["GEO","TFL"]); format.Name = "parameter-Format"; format.SelectedIndex = procedureHolding ? initial.ProcedureFormat == ".sid" ? 0 : 1 : initial.Tfl ? 1 : 0; }
        else window.Content.Controls.Add(new Label { Text = l.T("Figure format") + ": " + initial.Extension[1..].ToUpperInvariant(),ForeColor = Theme.Muted,AutoSize = true });
        TextBox? procedureName = null,procedureAirport = null,runways = null;
        if (procedureHolding)
        {
            procedureName = window.Field("Procedure name",initial.ProcedureName,435); procedureName.Name = "parameter-ProcedureName";
            procedureAirport = window.Field("ICAO:",initial.Airport,435); procedureAirport.Name = "parameter-ProcedureAirport";
            runways = window.Field("Runway(s), separated by :",initial.Runways,435); runways.Name = "parameter-Runways";
        }
        if (changedVertices) window.Content.Controls.Add(new Label { Text = l.T("Vertices were changed. Applying parameters will rebuild the figure."),ForeColor = Color.Salmon,Width = 435,Height = 52 });
        source.Project.RefreshSymbols();
        ComboBox? reference = null;
        if (initial.Kind == "Holding" && (source.EditMode == MapEditMode.Air || initial.ReferencePoint.Length > 0))
        {
            reference = window.Choice("Sector reference point",source.Project.References.Keys.Order(StringComparer.OrdinalIgnoreCase),435);
            reference.Name = "parameter-ReferencePoint"; reference.DropDownStyle = ComboBoxStyle.DropDown;
            reference.AutoCompleteMode = AutoCompleteMode.SuggestAppend; reference.AutoCompleteSource = AutoCompleteSource.ListItems;
            reference.Text = initial.ReferencePoint;
        }
        var position = initial.Kind is "DashedLine" or "Line" or "Polygon" ? null : window.Field(initial.Kind == "Rectangle" ? "Centre / first corner (latitude; longitude)" : "Position (latitude; longitude)",Pair(initial.Anchor),435);
        if (position != null) position.Name = "parameter-Anchor";
        if (reference != null && position != null)
        {
            position.ReadOnly = true;
            void ShowReference() { if (source.Project.References.TryGetValue(reference.Text.Trim(),out var point)) position.Text = Pair(point); }
            reference.TextChanged += (_,_) => ShowReference(); ShowReference();
        }
        var units = window.Choice("Units",["m","ft","NM"]); units.Name = "parameter-Units";
        if (initial.Kind == "Point") { int index = window.Content.Controls.GetChildIndex(units); window.Content.Controls[index - 1].Visible = units.Visible = false; }
        var dimensions = new List<TextBox>();
        TextBox Dimension(string name,string label,double value) { var box = Field(name,label,value); dimensions.Add(box); return box; }
        TextBox? radius = initial.Kind is "Circle" or "Holding" or "LaunchLabel" ? Dimension("Radius","Radius:",initial.Radius) : null;
        TextBox? width = initial.Kind == "Rectangle" ? Dimension("Width","Width:",initial.Width) : null;
        TextBox? height = initial.Kind is "Rectangle" or "Text" ? Dimension("Height",initial.Kind == "Text" ? "Text height:" : "Height:",initial.Height) : null;
        var rotation = initial.Kind is "DashedLine" or "Point" ? null : Field("Rotation",initial.Kind == "Holding" ? "Outbound magnetic track (°)" : "Rotation (°):",initial.Rotation);
        TextBox? start = null,end = null,first = null,last = null; ComboBox? arc = null;
        if (initial.Kind == "Circle")
        {
            arc = window.Choice("Shapes",[l.T("Full circle"),l.T("Arc by bearings"),l.T("Arc by coordinates")],300);
            arc.SelectedIndex = Math.Abs((initial.End - initial.Start) % 360) < 1e-9 ? 0 : 1;
            start = Field("Start","Start bearing (°):",initial.Start); end = Field("End","End bearing (°):",initial.End);
            first = window.Field("Arc start (latitude; longitude)","",435); last = window.Field("Arc end (latitude; longitude)","",435);
            void Visibility(TextBox field,bool visible)
            {
                int index = window.Content.Controls.GetChildIndex(field); window.Content.Controls[index - 1].Visible = field.Visible = visible;
            }
            void ArcFields() { Visibility(start,arc.SelectedIndex == 1); Visibility(end,arc.SelectedIndex == 1); Visibility(first,arc.SelectedIndex == 2); Visibility(last,arc.SelectedIndex == 2); }
            arc.SelectedIndexChanged += (_,_) => ArcFields(); ArcFields();
        }
        CheckBox? dashed = initial.Kind is "Circle" or "Rectangle" or "Holding" ? Check("Dashed","Dashed line",initial.Dashed) : null;
        NumericUpDown? count = null;
        if (initial.Kind is "Circle" or "Rectangle")
        {
            window.Content.Controls.Add(Theme.Label(l,"Number of dashes"));
            count = new NumericUpDown { Name = "parameter-Count",Minimum = 1,Maximum = 1000,Value = Math.Clamp(initial.Count,1,1000),Width = 200,BackColor = Theme.Background,ForeColor = Theme.Text,Enabled = initial.Dashed };
            window.Content.Controls.Add(count); dashed!.CheckedChanged += (_,_) => count.Enabled = dashed.Checked;
        }
        TextBox? dash = initial.Kind is "DashedLine" or "Holding" ? Dimension("Dash","Dash length:",initial.Dash) : null;
        TextBox? gap = initial.Kind is "DashedLine" or "Holding" ? Dimension("Gap","Gap length:",initial.Gap) : null;
        TextBox? leg = initial.Kind == "Holding" ? Dimension("Leg","Straight leg length",initial.Leg) : null;
        if (leg != null && radius != null) HoldingPresetControls(window,l,radius,leg,() => Figures.Units[units.Text],(Control?)format ?? (Control?)procedureName ?? (Control?)position ?? units);
        if (leg != null) window.Content.Controls.Add(new Label { Text = l.T("Set the straight leg to 0 for a circular holding pattern."),ForeColor = Theme.Muted,Width = 435,Height = 38 });
        TextBox? variation = initial.Kind == "Holding" ? Field("Variation","Magnetic variation (° east positive)",initial.Variation) : null;
        CheckBox? right = initial.Kind == "Holding" ? Check("RightTurns","Right turns",initial.RightTurns) : null;
        NumericUpDown? arrow = initial.Kind == "Holding" ? HoldingArrowCount(window,initial.EffectiveArrowCount) : null;
        TextBox? text = null;
        if (initial.Kind is "Text" or "LaunchLabel" or "Point")
        {
            text = window.Field(initial.Kind == "Point" ? "Point name" : "Text:",initial.Text,435); text.Name = "parameter-Text";
            if (initial.Kind != "Point") { text.Multiline = true; text.Height = 100; text.ScrollBars = ScrollBars.Vertical; }
        }
        var airport = initial.Kind == "Point" && initial.PointFormat != ".fix" ? window.Field("ICAO:",initial.Airport,435) : null;
        if (airport != null) airport.Name = "parameter-Airport";
        TextBox? points = null;
        if (initial.Kind is "DashedLine" or "Line" or "Polygon")
        {
            points = window.Field("Path vertices (latitude; longitude, one per line)",string.Join(Environment.NewLine,initial.Points.Select(Pair)),435);
            points.Name = "parameter-Points"; points.Multiline = true; points.Height = 160; points.ScrollBars = ScrollBars.Vertical;
        }
        ComboBox? markingKind = null; TextBox? markingLength = null,markingWidth = null,stroke = null,markingGap = null,number = null; NumericUpDown? markingCount = null;
        if (initial.Kind == "Marking")
        {
            var m = initial.Marking!;
            markingKind = window.Choice("Marking type",RunwayMarkings.Names.Select(l.T),435); markingKind.SelectedIndex = (int)m.Kind;
            number = window.Field("Runway number (01–36, L/C/R)",m.Number,435);
            markingLength = Dimension("Length","Length",m.Length); markingWidth = Dimension("MarkingWidth","Overall width",m.Width); stroke = Dimension("Stroke","Stripe / stroke width",m.Stroke); markingGap = Dimension("MarkingGap","Gap length:",m.Gap);
            window.Content.Controls.Add(Theme.Label(l,"Count")); markingCount = new NumericUpDown { Minimum = 1,Maximum = 200,Value = m.Count,Width = 200,BackColor = Theme.Background,ForeColor = Theme.Text }; window.Content.Controls.Add(markingCount);
        }
        string previousUnits = "m";
        units.SelectedIndexChanged += (_,_) =>
        {
            foreach (var field in dimensions) if (double.TryParse(field.Text.Replace(',','.'),Coordinates.Invariant,out double value)) field.Text = F(value * Figures.Units[previousUnits] / Figures.Units[units.Text]);
            previousUnits = units.Text;
        };
        if (initial.Kind == "Holding") units.SelectedItem = "NM";
        var colorChoice = window.Choice("Colour",source.Project.Colors.Keys.Append(initial.Color.Trim('<','>')).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase),435);
        colorChoice.Name = "parameter-Color"; colorChoice.DropDownStyle = ComboBoxStyle.DropDown; colorChoice.Text = initial.Color.Trim('<','>');
        if (initial.Kind == "Point" || procedureHolding) { int index = window.Content.Controls.GetChildIndex(colorChoice); window.Content.Controls[index - 1].Visible = colorChoice.Visible = false; }
        var feedback = new Label { Name = "parameter-Error",ForeColor = Color.Salmon,Width = 435,Height = 48 }; window.Content.Controls.Add(feedback);
        double Numeric(TextBox? box,double fallback,bool dimension = false) => box == null ? fallback : Coordinates.Numeric(box.Text) * (dimension ? Figures.Units[units.Text] : 1);
        ObjectParameters Read()
        {
            string color = colorChoice.Text.Trim().Trim('<','>');
            if (Formats.ColorValue(color) == null && !source.Project.Colors.ContainsKey(color) && !color.Equals(initial.Color.Trim('<','>'),StringComparison.OrdinalIgnoreCase)) throw new FormatException("Unknown colour: " + color);
            var anchor = initial.Anchor;
            if (reference != null)
            {
                source.Project.RefreshSymbols();
                if (!source.Project.References.TryGetValue(reference.Text.Trim(),out anchor)) throw new FormatException("Reference point not found: " + reference.Text.Trim());
            }
            else if (position != null) { var pairs = Conversion.ParseInput(position.Text); if (pairs.Count != 1) throw new FormatException("Enter one coordinate pair."); anchor = pairs[0]; }
            double r = Numeric(radius,initial.Radius,true),a = Numeric(start,initial.Start),b = Numeric(end,initial.End);
            if (arc?.SelectedIndex == 0) { a = 0; b = 360; }
            else if (arc?.SelectedIndex == 2)
            {
                var from = Conversion.ParseInput(first!.Text); var to = Conversion.ParseInput(last!.Text);
                if (from.Count != 1 || to.Count != 1) throw new FormatException("Enter one coordinate pair.");
                (a,r) = Coordinates.BearingDistance(anchor,from[0]); var finish = Coordinates.BearingDistance(anchor,to[0]); b = finish.Bearing;
                if (Math.Abs(r - finish.Distance) > Math.Max(1,r * .001)) throw new FormatException("Arc endpoints must be equally distant from the centre.");
            }
            return initial with { Anchor = anchor,Tfl = procedureHolding ? false : format?.SelectedItem is string selectedFormat ? selectedFormat == "TFL" : initial.Tfl,
                ProcedureFormat = procedureHolding ? format == null ? initial.ProcedureFormat : format.SelectedIndex == 0 ? ".sid" : ".str" : initial.ProcedureFormat,
                ProcedureName = procedureName?.Text.Trim() ?? initial.ProcedureName,Runways = runways?.Text.Trim() ?? initial.Runways,
                ReferencePoint = reference?.Text.Trim() ?? initial.ReferencePoint,Radius = r,Width = Numeric(width,initial.Width,true),Height = Numeric(height,initial.Height,true),Rotation = Numeric(rotation,initial.Rotation),Start = a,End = b,
                Dashed = dashed?.Checked ?? initial.Dashed,Count = (int?)count?.Value ?? initial.Count,Dash = Numeric(dash,initial.Dash,true),Gap = Numeric(gap,initial.Gap,true),Leg = Numeric(leg,initial.Leg,true),Variation = Numeric(variation,initial.Variation),RightTurns = right?.Checked ?? initial.RightTurns,Arrow = arrow == null ? initial.Arrow : arrow.Value > 0,ArrowCount = (int?)arrow?.Value ?? initial.ArrowCount,
                Text = text?.Text ?? initial.Text,Airport = procedureAirport?.Text.Trim().ToUpperInvariant() ?? airport?.Text ?? initial.Airport,Points = points == null ? initial.Points : ParseFigurePath(points.Text,source.Project.References),Color = color,
                Marking = markingKind == null ? initial.Marking : new((RunwayMarkingKind)markingKind.SelectedIndex,Numeric(markingLength,0,true),Numeric(markingWidth,0,true),Numeric(stroke,0,true),(int)markingCount!.Value,Numeric(markingGap,0,true),number!.Text) };
        }
        void ShowPreview(ObjectParameters p)
        {
            string value = p.Drawing(),path = "preview" + p.Extension;
            project.Documents.Clear(); project.Documents[path] = new Document { Text = value,GeometryText = value,Geometry = Geometry.Parse(value,path) };
            project.Colors["RADARBACK"] = Formats.ResolveColor(p.Color,source.Project.Colors).GetBrightness() < .3f ? "#a0a0a0" : "#171717";
            preview.Fit(); feedback.Text = "";
        }
        void Attempt(Action action)
        { try { action(); } catch (Exception error) when (error is FormatException or ArgumentException or InvalidOperationException or OverflowException) { feedback.Text = l.T(error.Message); } }
        window.Content.Controls.Add(Theme.Button(l,"Preview",() => Attempt(() => ShowPreview(Read())),160));
        window.Buttons(() => Attempt(() => { var value = Read(); ShowPreview(value); apply(value); window.Close(); }),"Apply");
        // Keep primary actions visible even when a marking/holding form scrolls.
        var buttons = window.Content.Controls[window.Content.Controls.Count - 1];
        buttons.Dock = DockStyle.Bottom; buttons.AutoSize = false; buttons.Height = 52; buttons.Padding = new Padding(12,5,0,0);
        var body = window.Content.Parent!; body.Controls.Add(buttons); window.Content.BringToFront();
        using var previewTimer = new System.Windows.Forms.Timer { Interval = 250 }; window.FormClosed += (_,_) => previewTimer.Stop();
        previewTimer.Tick += (_,_) => { previewTimer.Stop(); Attempt(() => ShowPreview(Read())); };
        IEnumerable<Control> Inputs(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => Inputs(child).Prepend(child));
        foreach (var input in Inputs(window.Content))
        {
            void Changed(object? sender,EventArgs e) { previewTimer.Stop(); previewTimer.Start(); }
            if (input is TextBox or ComboBox) input.TextChanged += Changed;
            if (input is CheckBox check) check.CheckedChanged += Changed;
            if (input is NumericUpDown numberInput) numberInput.ValueChanged += Changed;
        }
        window.Shown += (_,_) =>
        {
            if (creatingText && string.IsNullOrWhiteSpace(initial.Text)) text!.Focus();
            else Attempt(() => ShowPreview(Read()));
        };
        window.ShowDialog(owner);
    }
}
