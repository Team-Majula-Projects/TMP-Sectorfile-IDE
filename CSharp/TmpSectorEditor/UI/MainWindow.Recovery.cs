using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    RecoverySession? recoverySession;
    readonly System.Windows.Forms.Timer recoveryTimer = new() { Interval = 1000 };
    readonly Dictionary<Document,string> recoveryIds = [];
    bool offeringRecovery;
    string RecoveryId(Document document)
    {
        if (!recoveryIds.TryGetValue(document,out string? id)) recoveryIds[document] = id = Guid.NewGuid().ToString("N");
        return id;
    }
    public bool InitializeRecovery(bool offer = true)
    {
        if (recoverySession != null) return false;
        try
        {
            recoverySession = RecoverySession.Begin();
            recoveryTimer.Tick += (_, _) =>
            {
                QueueRecoveryCheckpoint();
                if (recoverySession?.LastError is {} error) SetStatus(L.T("Could not write the recovery backup:") + " " + error.Message);
            };
            recoveryTimer.Start(); QueueRecoveryCheckpoint();
            return offer && OfferRecovery();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Dialogs.Error(this,L,L.T("Could not write the recovery backup:") + " " + ex.Message); return false; }
    }
    RecoverySnapshot CaptureRecovery()
    {
        RememberEditorPosition();
        var tabs = documentTabs.Keys.ToHashSet();
        var documents = documentTabs.Keys.Concat(Project.Documents.Values.Where(document => document.Dirty))
            .Concat(linkedDocuments.Keys).Concat(linkedDocuments.Values.SelectMany(group => group)).Append(Current)
            .Distinct().Where(document => document.Path != null || document.Text.Length > 0).ToArray();
        var snapshots = documents.Select(document =>
        {
            editorPositions.TryGetValue(document,out var position);
            var info = new RecoveryFileInfo(RecoveryId(document),document.Path,document.Encoding.CodePage,document.Encoding.GetPreamble().Length > 0,
                document.Newline,document.DiskHash,document.Mode,document.Visible,document.InLayerList,document.SectorOverviewOnly,tabs.Contains(document),
                position.Start,position.Length,position.Scroll.X,position.Scroll.Y);
            bool content = document.Dirty || document.Path == null;
            return new RecoveryDocumentSnapshot(info,content ? document.Text : null,content ? document.Original : null);
        }).ToList();
        var groups = linkedDocuments.Select(pair => pair.Value.Append(pair.Key).Select(RecoveryId).Order(StringComparer.Ordinal).ToArray())
            .DistinctBy(group => string.Join('|',group)).ToList();
        return new(Project.SectorPath,documents.Contains(Current) ? RecoveryId(Current) : null,snapshots) { LinkedGroups = groups };
    }
    void QueueRecoveryCheckpoint() { recoverySession?.Request(CaptureRecovery()); }
    public bool OfferRecovery()
    {
        if (offeringRecovery) return false;
        offeringRecovery = true; var candidates = new List<RecoveryCandidate>();
        try
        {
            candidates = RecoverySession.FindPending(); if (candidates.Count == 0) return false;
            var chosen = Dialogs.ChooseRecovery(this,L,candidates); if (chosen == null) return false;
            var documents = chosen.LoadDocuments();
            if (!Guard()) return false;
            if (recoverySession == null) InitializeRecovery(false);
            if (recoverySession == null) return false;
            RestoreRecovery(chosen.Manifest,documents);
            QueueRecoveryCheckpoint(); recoverySession.Flush();
            chosen.Acknowledge(); SetStatus(L.T("The previous session has been restored. Changes have not been written to sector files.")); return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        { Dialogs.Error(this,L,L.T("Could not restore the session:") + " " + ex.Message); return false; }
        finally { foreach (var candidate in candidates) candidate.Dispose(); offeringRecovery = false; }
    }
    void RestoreRecovery(RecoveryManifest state, List<RecoveredDocument> restored)
    {
        CancelDocumentAnalysis(); refreshTimer.Stop(); highlightTimer.Stop(); viewportHighlightTimer.Stop(); autosaveTimer.Stop();
        foreach (var tab in documentTabs.Values) tab.Dispose(); documentTabs.Clear(); editorPositions.Clear(); history.Clear(); linkedDocuments.Clear(); recoveryIds.Clear();
        Project.Clear(); activeSector = null;
        if (state.SectorPath is {} sector)
        {
            var root = restored.Select(item => item.Document).FirstOrDefault(document => string.Equals(document.Path,sector,StringComparison.OrdinalIgnoreCase));
            if (root != null || File.Exists(sector)) activeSector = Project.OpenSector(sector,root);
        }
        var byId = new Dictionary<string,Document>();
        foreach (var item in restored)
        {
            var document = item.Document; var info = item.Info;
            document.Mode = info.Mode; document.Visible = info.Visible; document.InLayerList = info.InLayerList; document.SectorOverviewOnly = info.SectorOverviewOnly;
            if (document.Path != null) { Project.Documents[document.Path] = document; Project.Folder ??= Path.GetDirectoryName(document.Path); }
            byId[info.Id] = document; recoveryIds[document] = info.Id;
            editorPositions[document] = (info.SelectionStart,info.SelectionLength,new Point(info.ScrollX,info.ScrollY));
            if (document.Dirty) history[document] = (new Stack<string>([document.Original]),new Stack<string>());
            if (info.Tab) TrackEditorTab(document);
        }
        foreach (var group in state.LinkedGroups)
        {
            var members = group.Where(byId.ContainsKey).Select(id => byId[id]).ToHashSet();
            foreach (var document in members) linkedDocuments[document] = members.Where(other => other != document).ToHashSet();
        }
        Project.RefreshSymbols();
        var target = state.ActiveId != null && byId.TryGetValue(state.ActiveId,out var active) ? active : restored.FirstOrDefault()?.Document ?? new Document();
        SetDocument(target); BuildTree(); RefreshLayers(); Map.Fit(); Editor.Focus(); QueueRecoveryCheckpoint();
    }
    void CompleteRecovery()
    {
        recoveryTimer.Stop();
        try { QueueRecoveryCheckpoint(); recoverySession?.Complete(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetStatus(ex.Message); }
        finally { recoverySession = null; }
    }
    void DisposeRecovery()
    {
        recoveryTimer.Dispose();
        try { recoverySession?.Dispose(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        recoverySession = null;
    }
}
