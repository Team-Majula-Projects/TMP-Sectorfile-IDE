using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    Button? runwayThresholdButton;
    bool ProcedureFile => Formats.Ext(Current.Path) is ".sid" or ".str";
    void InsertRunwayThreshold()
    {
        if (!ProcedureFile) return; var document = Current;
        string preferred = RunwayThresholds.PreferredAirport(document.Text,Editor.SelectionStart,document.Path);
        Dialogs.RunwayThresholdChooser(this,L,Project,preferred,end =>
        {
            if (Current != document) throw new InvalidOperationException("Return to the original SID/STAR file to insert the threshold.");
            var edit = RunwayThresholds.Insert(document.Text,Editor.SelectionStart,Editor.SelectionLength,end.Point);
            ApplyText(document,document.Text.Remove(edit.Start,edit.Length).Insert(edit.Start,edit.Value));
            Editor.Select(edit.Start + edit.Value.Length,0); Editor.ScrollToCaret(); Editor.Focus();
        });
    }
}
