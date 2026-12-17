using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    CancellationTokenSource? analysisCancellation;
    int analysisVersion;
    bool analysisRunning, analysisQueued;
    volatile bool analysisStopping;
    readonly Dictionary<string,(string Text,int Symbols)> checkedDocuments = new(StringComparer.OrdinalIgnoreCase);

    bool IsAnalysisCurrent(Document doc) => doc.Path == null || checkedDocuments.TryGetValue(doc.Path,out var state) && ReferenceEquals(state.Text,doc.Text) && state.Symbols == Project.SymbolRevision;
    List<Problem>? CurrentProblems() => Current.Path != null && IsAnalysisCurrent(Current) ? problems.GetValueOrDefault(Current.Path) : null;
    void StoreProblems(string path, string text, List<Problem> issues)
    {
        problems[path] = issues; checkedDocuments[path] = (text,Project.SymbolRevision);
    }

    void CancelDocumentAnalysis()
    {
        pendingSemicolonFix = null;
        analysisVersion++; analysisQueued = false;
        analysisCancellation?.Cancel();
    }

    void StartDocumentAnalysis()
    {
        if (analysisStopping || IsDisposed || Disposing) return;
        if (analysisRunning) { analysisQueued = true; return; }
        analysisRunning = true; analysisQueued = false;
        int version = analysisVersion;
        var current = Current; string text = current.Text; string? path = current.Path;
        var snapshot = Project.CreateSnapshot();
        string? sectorPath = activeSector?.Path;
        var cancellation = new CancellationTokenSource(); analysisCancellation = cancellation;
        _ = AnalyzeDocumentAsync(snapshot, current, text, path, sectorPath,version, cancellation);
    }
    async Task AnalyzeDocumentAsync(SectorProject snapshot, Document current, string text, string? path,string? sectorPath, int version, CancellationTokenSource cancellation)
    {
        List<Problem>? issues = null; Exception? error = null;
        try
        {
            issues = await Task.Run(() =>
            {
                var token = cancellation.Token;
                snapshot.RefreshSectorConnections(token,sectorPath);
                snapshot.RefreshSymbols(token);
                var result = path == null ? [] : Diagnostics.Check(path, text, snapshot, token);
                foreach (var doc in snapshot.Documents.Values) if (doc.Visible) snapshot.Shapes(doc, token);
                return result;
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { error = ex; }
        // Explicitly marshal to the owner handle. SynchronizationContext can be
        // absent after closing another WinForms window; UI work must never fall
        // back to a thread-pool continuation.
        if (analysisStopping || IsDisposed || Disposing) { cancellation.Dispose(); return; }
        try { BeginInvoke((Action)(() => FinishDocumentAnalysis(snapshot, current, text, path, version, cancellation, issues, error))); }
        catch (InvalidOperationException) { cancellation.Dispose(); }
    }
    void FinishDocumentAnalysis(SectorProject snapshot, Document current, string text, string? path, int version, CancellationTokenSource cancellation, List<Problem>? issues, Exception? error)
    {
        try
        {
            if (analysisStopping || IsDisposed || Disposing || cancellation.IsCancellationRequested || version != analysisVersion || Current != current || !ReferenceEquals(current.Text, text)) return;
            if (error != null) { SetStatus(error.Message); return; }
            if (issues == null) return;
            bool mapChanged = !Project.Colors.OrderBy(p => p.Key).SequenceEqual(snapshot.Colors.OrderBy(p => p.Key)) ||
                Project.Documents.Any(p => p.Value.Visible && (!snapshot.Documents.TryGetValue(p.Key, out var clone) || !ReferenceEquals(p.Value.Geometry, clone.Geometry)));
            bool connectionsChanged = Project.Folder != snapshot.Folder || !Project.Directories.SequenceEqual(snapshot.Directories) || !Project.Documents.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(snapshot.Documents.Keys);
            if (!Project.TryApplySnapshot(snapshot)) { analysisQueued = true; return; }
            if (connectionsChanged) { BuildTree(); RefreshLayers(); }
            if (path != null) StoreProblems(path,text,issues);
            UpdateDocumentView(mapChanged);
            RefreshRequestedCompletion();
            FinishPendingSemicolonFix(current,text,issues);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        { if (!IsDisposed && !Disposing && version == analysisVersion) SetStatus(ex.Message); }
        finally
        {
            analysisCancellation = null; analysisRunning = false; cancellation.Dispose();
            if (analysisQueued && !analysisStopping && !IsDisposed && !Disposing && !refreshTimer.Enabled) StartDocumentAnalysis();
        }
    }
}
