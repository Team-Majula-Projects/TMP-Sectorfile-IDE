using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static void RunwayThresholdChooser(IWin32Window owner,Localization l,SectorProject project,string preferredAirport,Action<RunwayThreshold> insert)
    {
        using var window = new DialogWindow(l,"Insert runway threshold",640,530);
        var airport = window.Choice("Airport",[],220); airport.Name = "threshold-airport";
        var runway = window.Choice("Runway end",[],560); runway.Name = "threshold-runway";
        var coordinates = window.Field("Coordinates","",560); coordinates.Name = "threshold-coordinates"; coordinates.ReadOnly = true;
        var source = new Label { Name = "threshold-source",Width = 560,Height = 42,ForeColor = Theme.Muted }; window.Content.Controls.Add(source);
        var feedback = new Label { Name = "threshold-feedback",Width = 560,Height = 48,ForeColor = Color.Salmon }; window.Content.Controls.Add(feedback);
        IReadOnlyList<RunwayThreshold> catalog = []; RunwayThreshold[] choices = []; bool loading = false;
        void Selected()
        {
            var end = runway.SelectedIndex >= 0 && runway.SelectedIndex < choices.Length ? choices[runway.SelectedIndex] : null;
            coordinates.Text = end?.Point.Pair ?? ""; source.Text = end == null ? "" : (end.Document.Path ?? "") + ":" + end.Line;
            if (window.AcceptButton is Control button) button.Enabled = end != null;
        }
        void AirportChanged()
        {
            if (loading) return;
            choices = catalog.Where(end => end.Airport == airport.Text).ToArray(); runway.Items.Clear();
            runway.Items.AddRange(choices.Select(end => end.Runway + " — " + end.Point.Pair + " — " + Path.GetFileName(end.Document.Path)).ToArray());
            runway.Enabled = choices.Length > 0; runway.SelectedIndex = choices.Length > 0 ? 0 : -1; feedback.Text = ""; Selected();
        }
        void Reload()
        {
            string preferred = airport.Text.Length > 0 ? airport.Text : preferredAirport.Trim().ToUpperInvariant();
            catalog = RunwayThresholds.Read(project); loading = true;
            try
            {
                airport.Items.Clear(); airport.Items.AddRange(catalog.Select(end => end.Airport).Distinct().ToArray()); airport.Enabled = airport.Items.Count > 0;
                airport.SelectedIndex = airport.Items.Contains(preferred) ? airport.Items.IndexOf(preferred) : airport.Items.Count > 0 ? 0 : -1;
            }
            finally { loading = false; }
            AirportChanged();
            if (catalog.Count == 0) feedback.Text = l.T("No runway thresholds found. Open a sector with RUNWAY data or a .rw/.rwy file, then refresh the list.");
        }
        airport.SelectedIndexChanged += (_,_) => AirportChanged(); runway.SelectedIndexChanged += (_,_) => Selected();
        var refresh = Theme.Button(l,"Refresh runway list",Reload,220); refresh.Name = "threshold-refresh"; window.Content.Controls.Add(refresh);
        window.Buttons(() =>
        {
            if (runway.SelectedIndex < 0 || runway.SelectedIndex >= choices.Length) return;
            var selected = choices[runway.SelectedIndex];
            var matches = RunwayThresholds.Read(project).Where(end => end.Airport == selected.Airport && end.Runway == selected.Runway && end.Document == selected.Document).ToArray();
            if (matches.Length != 1) { feedback.Text = l.T("The selected runway threshold changed. Refresh the list and choose it again."); return; }
            try { insert(matches[0]); window.Close(); }
            catch (Exception error) when (error is InvalidOperationException or FormatException or ArgumentException) { feedback.Text = l.T(error.Message); }
        },"Insert");
        Reload(); window.ShowDialog(owner);
    }
}
