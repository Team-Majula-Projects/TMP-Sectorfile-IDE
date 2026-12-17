using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    sealed record RecoveryChoice(RecoveryCandidate Candidate, string Label) { public override string ToString() => Label; }
    public static RecoveryCandidate? ChooseRecovery(IWin32Window owner, Localization l, IReadOnlyList<RecoveryCandidate> candidates)
    {
        using var window = new DialogWindow(l,"Session recovery",720,450);
        window.Content.Controls.Add(new Label { Text = l.T("The previous session ended unexpectedly. Restore files from the last recovery checkpoint?"), ForeColor = Theme.Text, Width = 660, Height = 44 });
        var sessions = new ComboBox { Width = 660, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Background, ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
        foreach (var candidate in candidates)
            sessions.Items.Add(new RecoveryChoice(candidate,$"{candidate.Manifest.UpdatedUtc.ToLocalTime():g} — {Path.GetFileName(candidate.Manifest.SectorPath) ?? l.T("Open tabs")} ({candidate.Manifest.Documents.Count})"));
        window.Content.Controls.Add(sessions);
        var files = new ListView { Width = 660, Height = 228, View = View.Details, FullRowSelect = true, ShowItemToolTips = true, BackColor = Theme.Background, ForeColor = Theme.Text };
        files.Columns.Add(l.T("File"),200); files.Columns.Add(l.T("Folder"),250); files.Columns.Add(l.T("State"),180); window.Content.Controls.Add(files);
        sessions.SelectedIndexChanged += (_, _) =>
        {
            files.Items.Clear(); if (sessions.SelectedItem is not RecoveryChoice choice) return;
            foreach (var file in choice.Candidate.Manifest.Documents)
            {
                var row = new ListViewItem(file.Info.Path == null ? l.T("Untitled") : Path.GetFileName(file.Info.Path)) { ToolTipText = file.Info.Path ?? l.T("Untitled") };
                row.SubItems.Add(file.Info.Path == null ? "" : Path.GetDirectoryName(file.Info.Path));
                row.SubItems.Add(l.T(file.TextFile == null ? "Saved file" : "Unsaved changes")); files.Items.Add(row);
            }
        };
        sessions.SelectedIndex = 0;
        RecoveryCandidate? selected = null;
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0,8,0,0) };
        var restore = Theme.Button(l,"Restore",() => { selected = (sessions.SelectedItem as RecoveryChoice)?.Candidate; window.Close(); },150); restore.Tag = "Restore";
        var later = Theme.Button(l,"Not now",window.Close,150); later.Tag = "Not now";
        buttons.Controls.Add(restore); buttons.Controls.Add(later); window.Content.Controls.Add(buttons);
        window.AcceptButton = restore; window.CancelButton = later;
        window.ShowDialog(owner); return selected;
    }
}
