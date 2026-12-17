using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static void SmoothProcedureEditor(IWin32Window owner,Localization l,MapCanvas source,ObjectParameters initial,bool changedVertices,Action<ObjectParameters> apply,bool chooseFormat = false)
    {
        using var window = new DialogWindow(l,"Procedure with automatic turns",1080,860);
        var project = new SectorProject(); foreach (var color in source.Project.Colors) project.Scheme[color.Key] = color.Value; project.RefreshSymbols();
        var previewDocument = new Document();
        var right = new Panel { Dock = DockStyle.Right,Width = 500 };
        using var preview = new MapCanvas(project,l) { Dock = DockStyle.Fill };
        var turns = new ListView { Name = "smooth-turns",Dock = DockStyle.Bottom,Height = 190,View = View.Details,FullRowSelect = true,BackColor = Theme.Background,ForeColor = Theme.Text,BorderStyle = BorderStyle.FixedSingle };
        foreach (var (label,width) in new[] { ("Point name",100),("Turn type",130),("Turn (°)",75),("Radius (NM)",85),("TAS at this radius (kt)",100) }) turns.Columns.Add(l.T(label),width);
        var summary = new Label { Name = "smooth-summary",Dock = DockStyle.Bottom,Height = 56,Padding = new Padding(6),ForeColor = Theme.Muted };
        right.Controls.Add(preview); right.Controls.Add(turns); right.Controls.Add(summary); window.Content.Parent!.Controls.Add(right); window.Content.BringToFront();
        var format = window.Choice("Figure format",["SID","STAR"],210); format.Name = "smooth-format"; format.SelectedIndex = initial.ProcedureFormat == ".sid" ? 0 : 1; format.Enabled = chooseFormat;
        var name = window.Field("Procedure name",initial.ProcedureName,460); name.Name = "smooth-name";
        var airport = window.Field("ICAO:",initial.Airport,460); airport.Name = "smooth-airport";
        var runways = window.Field("Runway(s), separated by :",initial.Runways,460); runways.Name = "smooth-runways";
        var options = initial.SmoothRoute ?? new SmoothProcedureOptions();
        string Script() => options.Input.Length > 0 ? options.Input : string.Join(Environment.NewLine,options.Waypoints.Select(point => point.Reference ? point.Name : (point.Name.Length > 0 ? point.Name + ";" : "") + point.Point.Pair));
        window.Content.Controls.Add(Theme.Label(l,"Route points (one per line)"));
        var input = new RichTextBox { Name = "smooth-points",Text = Script(),Width = 460,Height = 155,WordWrap = false,DetectUrls = false,ScrollBars = RichTextBoxScrollBars.Both,BackColor = Theme.Background,ForeColor = Theme.Text,BorderStyle = BorderStyle.FixedSingle,Font = new Font("Consolas",10),HideSelection = false }; window.Content.Controls.Add(input);
        var thresholdButton = Theme.Button(l,"Insert runway threshold",() => RunwayThresholdChooser(window,l,source.Project,airport.Text,end =>
        {
            var edit = RunwayThresholds.Insert(input.Text,input.SelectionStart,input.SelectionLength,end.Point);
            input.Select(edit.Start,edit.Length); input.SelectedText = edit.Value; input.Focus();
        }),280); thresholdButton.Name = "smooth-runway-threshold"; window.Content.Controls.Add(thresholdButton);
        window.Content.Controls.Add(new Label { Text = l.T("Point name, latitude;longitude, or name;latitude;longitude. Choose fly-by or fly-over for each intermediate point."),Width = 460,Height = 64,ForeColor = Theme.Muted });
        var turnPoint = window.Choice("Turn at point",[],460); turnPoint.Name = "smooth-turn-point";
        var turnType = window.Choice("Turn type",[l.T("Before the point (fly-by)"),l.T("After the point (fly-over)")],460); turnType.Name = "smooth-turn-type";
        var rejoin = new CheckBox { Name = "smooth-rejoin-track",Text = l.T("Rejoin the outbound track"),Checked = true,AutoSize = true,ForeColor = Theme.Text }; window.Content.Controls.Add(rejoin);
        bool updatingTurns = false;
        var turnPoints = options.Waypoints.ToList();
        void SelectTurn()
        {
            updatingTurns = true;
            try
            {
                var point = turnPoint.SelectedIndex >= 0 ? turnPoints[turnPoint.SelectedIndex + 1] : null;
                turnType.SelectedIndex = point?.FlyOver == true ? 1 : 0;
                rejoin.Checked = point?.RejoinTrack ?? true; rejoin.Enabled = point?.FlyOver == true;
            }
            finally { updatingTurns = false; }
        }
        List<ProcedureWaypoint> TurnPoints(List<ProcedureWaypoint> parsed)
        {
            // Named fixes keep their mode when the sector supplies refreshed
            // coordinates; inserting a row must not shift modes to other fixes.
            (string,string,bool) Key(ProcedureWaypoint point) => (point.Name.ToUpperInvariant(),point.Name.Length > 0 ? "" : point.Point.Pair,point.Reference);
            int oldSelection = turnPoint.SelectedIndex < 0 ? -1 : turnPoint.SelectedIndex + 1;
            var previous = turnPoints;
            var positions = previous.Select((point,index) => (point,index)).GroupBy(entry => Key(entry.point)).ToDictionary(group => group.Key,group => new Queue<int>(group.Select(entry => entry.index)));
            var matched = Enumerable.Repeat(-1,parsed.Count).ToArray(); var used = new bool[previous.Count];
            for (int i = 0; i < parsed.Count; i++)
                if (positions.TryGetValue(Key(parsed[i]),out var values) && values.Count > 0) { matched[i] = values.Dequeue(); used[matched[i]] = true; }
            // Editing a coordinate or name on the same row keeps its choice.
            // Exact matches take priority, so reordering or inserting points
            // keeps the settings attached to their original points instead.
            if (parsed.Count == previous.Count)
                for (int i = 0; i < parsed.Count; i++) if (matched[i] < 0 && !used[i]) { matched[i] = i; used[i] = true; }
            turnPoints = parsed.Select((point,index) => point with { FlyOver = matched[index] >= 0 && previous[matched[index]].FlyOver,RejoinTrack = matched[index] < 0 || previous[matched[index]].RejoinTrack }).ToList();
            var items = turnPoints.Skip(1).SkipLast(1).Select((point,index) => (index + 2) + ". " + (point.Name.Length > 0 ? point.Name : "P" + (index + 2))).ToArray();
            updatingTurns = true;
            try
            {
                if (!turnPoint.Items.Cast<string>().SequenceEqual(items)) { turnPoint.Items.Clear(); turnPoint.Items.AddRange(items); }
                int selected = oldSelection < 0 ? -1 : Array.IndexOf(matched,oldSelection) - 1;
                turnPoint.SelectedIndex = items.Length == 0 ? -1 : selected >= 0 && selected < items.Length ? selected : 0;
                turnPoint.Enabled = turnType.Enabled = items.Length > 0;
            }
            finally { updatingTurns = false; }
            SelectTurn(); return turnPoints;
        }
        turnPoint.SelectedIndexChanged += (_,_) => { if (!updatingTurns) SelectTurn(); };
        turnType.SelectedIndexChanged += (_,_) => { if (!updatingTurns && turnPoint.SelectedIndex >= 0) { int index = turnPoint.SelectedIndex + 1; turnPoints[index] = turnPoints[index] with { FlyOver = turnType.SelectedIndex == 1 }; rejoin.Enabled = turnPoints[index].FlyOver; } };
        rejoin.CheckedChanged += (_,_) => { if (!updatingTurns && turnPoint.SelectedIndex >= 0) { int index = turnPoint.SelectedIndex + 1; turnPoints[index] = turnPoints[index] with { RejoinTrack = rejoin.Checked }; } };
        TurnPoints(options.Waypoints);
        var labelLeg = window.Choice("Section for the procedure name",[l.T("Automatic (longest section)")],460); labelLeg.Name = "smooth-label-leg";
        bool updatingLabels = false;
        void LabelSections(IReadOnlyList<ProcedureWaypoint> points,int selection)
        {
            string Caption(int i) => (i + 1) + ". " + (points[i].Name.Length > 0 ? points[i].Name : "P" + (i + 1));
            var items = new[] { l.T("Automatic (longest section)") }.Concat(Enumerable.Range(0,Math.Max(0,points.Count - 1)).Select(i => Caption(i) + " → " + Caption(i + 1))).ToArray();
            if (labelLeg.Items.Cast<string>().SequenceEqual(items)) return;
            updatingLabels = true;
            try { labelLeg.Items.Clear(); labelLeg.Items.AddRange(items); labelLeg.SelectedIndex = selection >= 0 && selection < items.Length ? selection : 0; }
            finally { updatingLabels = false; }
        }
        LabelSections(options.Waypoints,options.LabelLeg is {} savedLeg ? savedLeg + 1 : 0);
        window.Content.Controls.Add(Theme.Label(l,"Name position along section (%)"));
        var labelPositionRow = new FlowLayoutPanel { Width = 460,Height = 42,WrapContents = false,Margin = Padding.Empty };
        var labelPercent = new NumericUpDown { Name = "smooth-label-percent",Width = 80,Minimum = 0,Maximum = 100,DecimalPlaces = 1,Value = (decimal)(double.IsFinite(options.LabelPercent) ? Math.Clamp(options.LabelPercent,0,100) : 50),BackColor = Theme.Background,ForeColor = Theme.Text };
        var labelSlider = new TrackBar { Name = "smooth-label-slider",Width = 280,Height = 32,Minimum = 0,Maximum = 100,TickFrequency = 25,Value = (int)labelPercent.Value };
        labelSlider.ValueChanged += (_,_) => { if ((int)labelPercent.Value != labelSlider.Value) labelPercent.Value = labelSlider.Value; };
        labelPercent.ValueChanged += (_,_) => { int value = (int)labelPercent.Value; if (labelSlider.Value != value) labelSlider.Value = value; };
        labelPositionRow.Controls.Add(labelSlider); labelPositionRow.Controls.Add(labelPercent);
        labelPositionRow.Controls.Add(Theme.Button(l,"Centre",() => labelPercent.Value = 50,80)); window.Content.Controls.Add(labelPositionRow);
        var mode = window.Choice("Turn radius",[l.T("From TAS and bank (no wind)"),l.T("Set radius")],320); mode.Name = "smooth-radius-mode"; mode.SelectedIndex = options.RadiusFromSpeed ? 0 : 1;
        string F(double value) => value.ToString("G12",Coordinates.Invariant);
        var speed = window.Field("TAS (kt, no wind)",F(options.SpeedKnots),460); speed.Name = "smooth-speed";
        var bank = window.Field("Bank angle (°)",F(options.BankDegrees),460); bank.Name = "smooth-bank";
        var radius = window.Field("Radius (NM)",F(options.Radius / 1852),460); radius.Name = "smooth-radius";
        var fit = new CheckBox { Name = "smooth-fit",Text = l.T("Reduce radius on short legs"),Checked = options.FitRadius,AutoSize = true,ForeColor = Theme.Text }; window.Content.Controls.Add(fit);
        var tolerance = window.Field("Curve tolerance (m)",F(options.Tolerance),460); tolerance.Name = "smooth-tolerance";
        if (changedVertices) window.Content.Controls.Add(new Label { Text = l.T("Vertices were changed. Applying parameters will rebuild the figure."),ForeColor = Color.Salmon,Width = 460,Height = 48 });
        void Pair(Control first,Control second)
        {
            int index = window.Content.Controls.GetChildIndex(first) - 1;
            var firstLabel = window.Content.Controls[index]; var secondLabel = window.Content.Controls[window.Content.Controls.GetChildIndex(second) - 1];
            var row = new FlowLayoutPanel { AutoSize = true,WrapContents = false,Margin = Padding.Empty };
            foreach (var (label,field) in new[] { (firstLabel,first),(secondLabel,second) })
            {
                var column = new FlowLayoutPanel { AutoSize = true,FlowDirection = FlowDirection.TopDown,WrapContents = false,Margin = Padding.Empty };
                label.AutoSize = false; label.Size = new(225,27); field.Width = 225; column.Controls.Add(label); column.Controls.Add(field); row.Controls.Add(column);
            }
            window.Content.Controls.Add(row); window.Content.Controls.SetChildIndex(row,index);
        }
        Pair(airport,runways); Pair(speed,bank); Pair(radius,tolerance);
        var error = new Label { Name = "smooth-error",Dock = DockStyle.Bottom,Visible = false,ForeColor = Color.Salmon,Height = 64,Padding = new Padding(12,5,12,5) }; window.Content.Parent!.Controls.Add(error); window.Content.BringToFront();
        void Mode() { speed.Enabled = bank.Enabled = mode.SelectedIndex == 0; radius.Enabled = mode.SelectedIndex == 1; } mode.SelectedIndexChanged += (_,_) => Mode(); Mode();
        ObjectParameters Read()
        {
            source.Project.RefreshSymbols();
            var references = new Dictionary<string,GeoPoint>(StringComparer.OrdinalIgnoreCase);
            foreach (var saved in options.Waypoints.Where(point => point.Reference)) references[saved.Name] = saved.Point;
            foreach (var entry in source.Project.References) references[entry.Key] = entry.Value;
            var points = TurnPoints(SmoothProcedure.Parse(input.Text,references));
            LabelSections(points,labelLeg.SelectedIndex);
            return initial with { Kind = "SmoothProcedure",ProcedureFormat = format.SelectedIndex == 0 ? ".sid" : ".str",ProcedureName = name.Text.Trim(),Airport = airport.Text.Trim().ToUpperInvariant(),Runways = runways.Text.Trim(),Anchor = points[0].Point,
                SmoothRoute = new() { Input = input.Text,Waypoints = points,RadiusFromSpeed = mode.SelectedIndex == 0,SpeedKnots = mode.SelectedIndex == 0 ? Coordinates.Numeric(speed.Text) : options.SpeedKnots,BankDegrees = mode.SelectedIndex == 0 ? Coordinates.Numeric(bank.Text) : options.BankDegrees,Radius = mode.SelectedIndex == 1 ? Coordinates.Numeric(radius.Text) * 1852 : options.Radius,FitRadius = fit.Checked,Tolerance = Coordinates.Numeric(tolerance.Text),LabelLeg = labelLeg.SelectedIndex > 0 ? labelLeg.SelectedIndex - 1 : null,LabelPercent = (double)labelPercent.Value } };
        }
        void Show(ObjectParameters p)
        {
            string value = p.Drawing(),path = "preview" + p.Extension; error.Text = ""; error.Visible = false;
            previewDocument.Text = previewDocument.GeometryText = value; previewDocument.Geometry = Geometry.Parse(value,path); previewDocument.Visible = true;
            project.Documents.Clear(); project.Documents[path] = previewDocument; preview.Fit();
            var result = SmoothProcedure.Build(p.SmoothRoute!); turns.BeginUpdate(); turns.Items.Clear();
            foreach (var turn in result.Turns)
            {
                string pointName = p.SmoothRoute!.Waypoints[turn.Index].Name; if (pointName.Length == 0) pointName = "P" + (turn.Index + 1);
                var item = new ListViewItem(pointName) { ForeColor = turn.Adjusted ? Color.Gold : Theme.Text };
                item.SubItems.Add(turn.FlyOver ? turn.RejoinTrack ? "fly-over" : l.T("fly-over (direct)") : "fly-by");
                item.SubItems.Add((Math.Abs(turn.Angle)).ToString("F1",Coordinates.Invariant) + " " + l.T(turn.Angle < 0 ? "Right" : "Left"));
                item.SubItems.Add((turn.Radius / 1852).ToString("F3",Coordinates.Invariant));
                item.SubItems.Add(p.SmoothRoute.RadiusFromSpeed ? SmoothProcedure.SpeedForRadius(turn.Radius,p.SmoothRoute.BankDegrees).ToString("F1",Coordinates.Invariant) : "—"); turns.Items.Add(item);
            }
            turns.EndUpdate();
            summary.Text = l.T("Turns") + $": {result.Turns.Count}. " + l.T("Adjusted radii") + $": {result.Turns.Count(turn => turn.Adjusted)}.\n" + l.T("Geometry for the sector display; wind and roll transitions are not modelled."); error.Text = "";
        }
        void Attempt(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or OverflowException)
            { previewDocument.Visible = false; preview.RefreshScene(); turns.Items.Clear(); summary.Text = ""; error.Text = l.T(ex.Message); error.Visible = true; }
        }
        window.Content.Controls.Add(Theme.Button(l,"Preview",() => Attempt(() => Show(Read())),150));
        window.Buttons(() => Attempt(() => { var p = Read(); Show(p); apply(p); window.Close(); }),"Apply");
        var buttons = window.Content.Controls[window.Content.Controls.Count - 1]; buttons.Dock = DockStyle.Bottom; buttons.AutoSize = false; buttons.Height = 52; buttons.Padding = new Padding(12,5,0,0);
        window.Content.Parent!.Controls.Add(buttons); window.Content.BringToFront();
        using var timer = new System.Windows.Forms.Timer { Interval = 300 }; window.FormClosed += (_,_) => timer.Stop(); timer.Tick += (_,_) => { timer.Stop(); Attempt(() => Show(Read())); };
        IEnumerable<Control> Inputs(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => Inputs(child).Prepend(child));
        foreach (var control in Inputs(window.Content))
        {
            void Changed(object? sender,EventArgs e) { if (updatingLabels || updatingTurns) return; timer.Stop(); timer.Start(); }
            if (control is TextBoxBase) control.TextChanged += Changed;
            // Native DropDownList selections report SelectedIndexChanged;
            // they need not raise TextChanged like programmatic edits do.
            if (control is ComboBox choice) choice.SelectedIndexChanged += Changed;
            if (control is CheckBox box) box.CheckedChanged += Changed;
            if (control is NumericUpDown number) number.ValueChanged += Changed;
        }
        window.Shown += (_,_) => { if (input.Text.Trim().Length > 0) Attempt(() => Show(Read())); };
        window.ShowDialog(owner);
    }
}
