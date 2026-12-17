using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static void SpecialUseAirspace(IWin32Window owner, Localization l, MapCanvas source, Action<string, string> create, OpenAipAirspaces? onlineSource = null)
    {
        using var window = new DialogWindow(l, "Special use airspace", 1100, 830);
        var project = new SectorProject(); foreach (var color in source.Project.Colors) project.Scheme[color.Key] = color.Value; project.RefreshSymbols();
        using var preview = new MapCanvas(project, l) { Dock = DockStyle.Right, Width = 500 };
        window.Content.Parent!.Controls.Add(preview); window.Content.BringToFront();
        var firPath = window.Choice("FIR boundary file", source.Project.Documents.Values.Where(d => Formats.Ext(d.Path) == ".fir").Select(d => d.Path!), 450);
        firPath.DropDownStyle = ComboBoxStyle.DropDown;
        var firChoice = window.Choice("FIR contour", Array.Empty<string>(), 450);
        var feedback = new Label { Width = 450, Height = 65, ForeColor = Theme.Muted };
        List<AirspaceArea> boundaries = [];
        string ReadText(string path) => source.Project.Documents.TryGetValue(Path.GetFullPath(path), out var doc) ? doc.Text : Document.ReadText(path);
        void ReadFir()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(firPath.Text)) return;
                boundaries = DangerZoneImport.Read(ReadText(firPath.Text), firPath.Text, source.Project.References, true);
                firChoice.Items.Clear(); firChoice.Items.AddRange(boundaries.Select((b, i) => $"{i + 1}. {b.Name}").ToArray()); firChoice.SelectedIndex = 0; feedback.Text = "";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException or ArgumentException)
            { boundaries.Clear(); firChoice.Items.Clear(); feedback.Text = l.T(ex.Message); }
        }
        window.Content.Controls.Add(Theme.Button(l, "Choose FIR file…", () =>
        {
            using var picker = new OpenFileDialog { Filter = "FIR / ISC / TFL / GeoJSON|*.fir;*.isc;*.tfl;*.geojson;*.json|All files|*.*", InitialDirectory = source.Project.Folder };
            if (NativeDialogs.Show(picker,window) == DialogResult.OK) { firPath.Text = picker.FileName; ReadFir(); }
        }, 200));
        var sourceChoice = window.Choice("Zone source", ["openAIP (Internet)", l.T("Local files")], 450);
        var countries = window.Field("Countries (ISO codes, e.g. RU or RU,KZ)", "RU", 220);
        var filesLabel = Theme.Label(l, "Zone source files (one per line)"); window.Content.Controls.Add(filesLabel);
        var paths = new TextBox { Multiline = true, AcceptsReturn = true, Width = 450, Height = 100, ScrollBars = ScrollBars.Vertical, BackColor = Theme.Background, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle };
        paths.Lines = source.Project.Documents.Keys.Where(p => Formats.Ext(p) is ".danger" or ".restrict" or ".restricted" or ".prohibit" or ".prohibited").ToArray();
        window.Content.Controls.Add(paths);
        var filesButton = Theme.Button(l, "Choose zone files…", () =>
        {
            using var picker = new OpenFileDialog { Multiselect = true, Filter = "Zones / GEO / TFL / GeoJSON|*.danger;*.restrict;*.restricted;*.prohibit;*.prohibited;*.geo;*.tfl;*.geojson;*.json|All files|*.*", InitialDirectory = source.Project.Folder };
            if (NativeDialogs.Show(picker,window) == DialogResult.OK) paths.Lines = picker.FileNames;
        }, 200); window.Content.Controls.Add(filesButton);
        var filter = window.Choice("FIR spatial filter", [l.T("Entirely inside FIR"), l.T("Inside or intersecting FIR")], 450);
        var height = window.Field("Label height (m)", "500", 220);
        var colorChoice = window.Choice("Colour", source.Project.Colors.Keys.Order(StringComparer.OrdinalIgnoreCase), 220); colorChoice.SelectedItem = "DANGER";
        // Keep both output controls on one row so import stays visible on laptop screens.
        int heightIndex = window.Content.Controls.GetChildIndex(height) - 1;
        Control heightLabel = window.Content.Controls[heightIndex], colorLabel = window.Content.Controls[window.Content.Controls.GetChildIndex(colorChoice) - 1];
        var outputRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        foreach (var (label, control) in new[] { (heightLabel, (Control)height), (colorLabel, (Control)colorChoice) })
        {
            var column = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
            column.Controls.Add(label); column.Controls.Add(control); outputRow.Controls.Add(column);
        }
        window.Content.Controls.Add(outputRow); window.Content.Controls.SetChildIndex(outputRow, heightIndex);
        window.Content.Controls.Add(new Label { Text = l.T("Contours and names are exported as GEO lines. Intersecting zones are kept whole, without clipping. Each zone and its label form one object."), Width = 450, Height = 60, ForeColor = Theme.Muted });
        window.Content.Controls.Add(feedback);
        var attribution = new Label { Text = "openAIP · CC BY-NC 4.0", ForeColor = Theme.Muted, Width = 450, Height = 22 }; window.Content.Controls.Add(attribution);
        using var online = onlineSource ?? new OpenAipAirspaces();
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        window.FormClosing += (_, _) => cancellation.Cancel();
        bool busy = false;
        string? prepared = null;
        void InvalidateImport() { prepared = null; project.Documents.Clear(); preview.RefreshScene(); }
        async Task<string> Prepare(bool refresh)
        {
            if (boundaries.Count == 0 || firChoice.SelectedIndex < 0) throw new FormatException("Select a closed FIR boundary first.");
            List<AirspaceArea> zones; string metadata = "";
            if (sourceChoice.SelectedIndex == 0)
            {
                feedback.Text = l.T("Downloading openAIP airspaces…");
                var download = await online.LoadAsync(countries.Text, refresh, token);
                zones = download.Zones;
                metadata = "// " + OpenAipAirspaces.Attribution + "\n// Downloaded UTC: " + download.DownloadedUtc.ToString("O") + "\n";
                token.ThrowIfCancellationRequested();
            }
            else
            {
                var sources = paths.Lines.Select(p => p.Trim().Trim('"')).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (sources.Length == 0) throw new FormatException("Choose zone source files.");
                zones = sources.SelectMany(p => DangerZoneImport.Read(ReadText(p), p, source.Project.References)).ToList();
            }
            if (!source.Project.Colors.ContainsKey(colorChoice.Text)) throw new FormatException("Choose a named GEO colour and positive text height.");
            var boundary = boundaries[firChoice.SelectedIndex];
            bool fullyInside = filter.SelectedIndex == 0;
            var matched = await Task.Run(() => zones.Where(z => { token.ThrowIfCancellationRequested(); return DangerZoneImport.Matches(z, boundary, fullyInside); }).ToList(), token);
            token.ThrowIfCancellationRequested();
            if (matched.Count == 0) throw new FormatException("No zones match the selected FIR filter.");
            double textHeight = Coordinates.Numeric(height.Text); string color = colorChoice.Text;
            feedback.Text = l.T("Building GEO labels…");
            string value = await Task.Run(() => DangerZoneImport.Drawing(matched, boundary, fullyInside, textHeight, color, token), token);
            token.ThrowIfCancellationRequested();
            feedback.ForeColor = Theme.Muted; feedback.Text = l.T("Zones selected:") + $" {matched.Count} / {zones.Count}";
            return metadata + value;
        }
        async Task<bool> ShowPreview(bool refresh = false)
        {
            if (busy) return false;
            try
            {
                busy = true; window.UseWaitCursor = true; window.Content.Enabled = false;
                if (refresh) prepared = null;
                prepared ??= await Prepare(refresh); project.Documents.Clear();
                if (window.IsDisposed) return false;
                var border = string.Concat(boundaries[firChoice.SelectedIndex].Rings.Select(r => Geometry.Serialize(r, false, "DEFA", true)));
                project.Documents["fir.geo"] = new Document { Text = border, GeometryText = border, Geometry = Geometry.Parse(border, "fir.geo") };
                project.Documents["danger.geo"] = new Document { Text = prepared, GeometryText = prepared, Geometry = Geometry.Parse(prepared, "danger.geo") };
                preview.Fit(); return true;
            }
            catch (OperationCanceledException)
            { if (!window.IsDisposed && !cancellation.IsCancellationRequested) { InvalidateImport(); feedback.Text = l.T("Airspace download timed out. Try again."); } return false; }
            catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException or FormatException or OverflowException or System.Text.Json.JsonException or ArgumentException)
            { if (!window.IsDisposed) { InvalidateImport(); feedback.ForeColor = Color.Salmon; feedback.Text = l.T(ex.Message); } return false; }
            finally { busy = false; if (!window.IsDisposed) { window.UseWaitCursor = false; window.Content.Enabled = true; } }
        }
        firPath.SelectedIndexChanged += (_, _) => { InvalidateImport(); ReadFir(); };
        firPath.Validated += (_, _) => { InvalidateImport(); ReadFir(); };
        foreach (Control control in new Control[] { paths, height, colorChoice, filter, firChoice, countries }) control.TextChanged += (_, _) => InvalidateImport();
        void SourceChanged()
        {
            bool internet = sourceChoice.SelectedIndex == 0;
            filesLabel.Visible = paths.Visible = filesButton.Visible = !internet;
            countries.Visible = attribution.Visible = internet;
            window.Content.Controls[window.Content.Controls.GetChildIndex(countries) - 1].Visible = internet;
            InvalidateImport();
        }
        sourceChoice.SelectedIndexChanged += (_, _) => SourceChanged(); SourceChanged();
        var actions = new FlowLayoutPanel { AutoSize = true };
        actions.Controls.Add(Theme.Button(l, "Download / preview", async () => await ShowPreview(), 200));
        actions.Controls.Add(Theme.Button(l, "Refresh online data", async () => await ShowPreview(true), 200));
        window.Content.Controls.Add(actions);
        window.Buttons(async () => { if (await ShowPreview() && !window.IsDisposed) { create(prepared!, ".geo"); window.Close(); } }, "Import GEO");
        window.Shown += (_, _) => ReadFir();
        window.ShowDialog(owner);
    }
}
