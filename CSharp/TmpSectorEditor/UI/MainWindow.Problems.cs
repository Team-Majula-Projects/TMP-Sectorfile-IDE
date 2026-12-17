using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    readonly Button fileProblemCounter = new ChromeButton { Width = 68, Height = 30, BackColor = Color.Transparent, Margin = new Padding(1,3,1,0) };
    (Document Document, string Text)? pendingSemicolonFix;

    void UpdateFileProblemCounter()
    {
        fileProblemCounter.Visible = HasEditorDocument && Current.Path != null;
        var issues = CurrentProblems();
        int count = issues?.Count(p => !p.Warning) ?? 0;
        fileProblemCounter.Text = issues == null ? "…" : count == 0 ? "✓ 0" : "⚠ " + count;
        fileProblemCounter.Width = Math.Max(52,TextRenderer.MeasureText(fileProblemCounter.Text,fileProblemCounter.Font).Width + 16);
        fileProblemCounter.ForeColor = issues == null ? Theme.Muted : count == 0 ? Theme.String : Color.Salmon;
        string hint = issues == null ? L.T("Checking current file…") : string.Format(L.T("Errors in current file: {0}"),count);
        fileProblemCounter.AccessibleName = hint; tooltips.SetToolTip(fileProblemCounter,hint);
    }
    void QuickFixCurrentFile()
    {
        if (Current.Path == null) return;
        var issues = CurrentProblems();
        if (issues == null)
        {
            pendingSemicolonFix = (Current,Current.Text); refreshTimer.Stop(); StartDocumentAnalysis(); return;
        }
        ApplySemicolonFix(issues);
    }
    void ApplySemicolonFix(List<Problem> issues)
    {
        var fix = Diagnostics.FixMissingSemicolons(Current.Text,issues);
        if (fix.Offsets.Length == 0) return;
        int start = Editor.SelectionStart, end = start + Editor.SelectionLength;
        var scroll = Point.Empty; SendMessage(Editor.Handle,EM_GETSCROLLPOS,IntPtr.Zero,ref scroll);
        ApplyText(Current,fix.Text);
        int Shift(int position) => position + fix.Offsets.Count(offset => offset < position);
        int adjusted = Shift(start); Editor.Select(adjusted,Shift(end) - adjusted);
        SendMessage(Editor.Handle,EM_SETSCROLLPOS,IntPtr.Zero,ref scroll);
        SetStatus(string.Format(L.T("Added missing semicolons: {0}"),fix.Offsets.Length));
        BeginInvoke((Action)(() => { if (!IsDisposed && !Disposing) Editor.Focus(); }));
    }
    void FinishPendingSemicolonFix(Document document, string text, List<Problem> issues)
    {
        var pending = pendingSemicolonFix; pendingSemicolonFix = null;
        if (pending is {} request && request.Document == document && ReferenceEquals(request.Text,text)) ApplySemicolonFix(issues);
    }
}
