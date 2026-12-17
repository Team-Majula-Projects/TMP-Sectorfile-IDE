using System.Text;
using System.Text.Json;

namespace TmpSectorEditor.Core;

public sealed record RecoveryFileInfo(string Id, string? Path, int CodePage, bool Bom, string Newline, byte[]? DiskHash,
    string Mode, bool Visible, bool InLayerList, bool SectorOverviewOnly, bool Tab, int SelectionStart, int SelectionLength, int ScrollX, int ScrollY);
public sealed record RecoveryDocumentSnapshot(RecoveryFileInfo Info, string? Text, string? Original);
public sealed record RecoverySnapshot(string? SectorPath, string? ActiveId, List<RecoveryDocumentSnapshot> Documents)
{ public List<string[]> LinkedGroups { get; init; } = []; }
public sealed record RecoveryStoredDocument(RecoveryFileInfo Info, string? TextFile, string? OriginalFile);
public sealed record RecoveryManifest(int Version, bool Clean, DateTime UpdatedUtc, string? SectorPath, string? ActiveId, List<RecoveryStoredDocument> Documents)
{ public List<string[]> LinkedGroups { get; init; } = []; }
public sealed record RecoveredDocument(RecoveryFileInfo Info, Document Document);

public sealed class RecoveryCandidate : IDisposable
{
    FileStream? lease;
    readonly string root;
    public string Directory { get; }
    public RecoveryManifest Manifest { get; }
    internal RecoveryCandidate(string directory, string root, RecoveryManifest manifest, FileStream lease)
    { Directory = directory; this.root = root; Manifest = manifest; this.lease = lease; }
    public List<RecoveredDocument> LoadDocuments()
    {
        string Read(string? name)
        {
            if (name == null || Path.GetFileName(name) != name || name is "." or "..") throw new IOException("Invalid recovery data file.");
            return File.ReadAllText(Path.Combine(Directory,name),new UTF8Encoding(false,true));
        }
        var result = new List<RecoveredDocument>();
        foreach (var saved in Manifest.Documents)
        {
            if (saved.TextFile != null) result.Add(new(saved.Info,Document.FromRecovery(saved.Info,Read(saved.TextFile),Read(saved.OriginalFile))));
            else if (saved.Info.Path is {} path && File.Exists(path)) result.Add(new(saved.Info,Document.Read(path)));
        }
        return result;
    }
    public void Acknowledge()
    {
        BackupStore.WriteJson(Path.Combine(Directory,"session.json"),Manifest with { Clean = true });
        Dispose(); RecoverySession.RemoveSessionDirectory(Directory,root);
    }
    public void Dispose() { lease?.Dispose(); lease = null; }
}

public sealed class RecoverySession : IDisposable
{
    readonly object gate = new();
    readonly string root;
    FileStream? lease;
    RecoverySnapshot? pending, lastRequested;
    Task? worker;
    bool running, closed, disposed;
    Exception? lastError;
    RecoveryManifest manifest;
    sealed record Written(RecoveryDocumentSnapshot Snapshot, RecoveryStoredDocument Stored);
    Dictionary<string,Written> written = [];
    public string Directory { get; }
    public Exception? LastError { get { lock (gate) return lastError; } }
    RecoverySession(string root, string directory, FileStream lease)
    {
        this.root = root; Directory = directory; this.lease = lease;
        manifest = new(1,false,DateTime.UtcNow,null,null,[]);
        BackupStore.WriteJson(Path.Combine(directory,"session.json"),manifest);
    }
    public static RecoverySession Begin(string? backupRoot = null)
    {
        string root = Path.GetFullPath(Path.Combine(backupRoot ?? BackupStore.Root,"Recovery"));
        string directory = Path.Combine(root,Guid.NewGuid().ToString("N")); System.IO.Directory.CreateDirectory(directory);
        var lease = new FileStream(Path.Combine(directory,"active.lock"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
        try { return new(root,directory,lease); } catch { lease.Dispose(); throw; }
    }
    public static List<RecoveryCandidate> FindPending(string? backupRoot = null)
    {
        string root = Path.GetFullPath(Path.Combine(backupRoot ?? BackupStore.Root,"Recovery")); var result = new List<RecoveryCandidate>();
        if (!System.IO.Directory.Exists(root)) return result;
        foreach (string directory in System.IO.Directory.EnumerateDirectories(root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(directory),"N",out _)) continue;
            FileStream? reservation = null;
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
                // A live instance holds this handle exclusively. No PID or
                // timestamp heuristic can mistake another running editor for a crash.
                reservation = new(Path.Combine(directory,"active.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                var saved = JsonSerializer.Deserialize<RecoveryManifest>(File.ReadAllBytes(Path.Combine(directory,"session.json")));
                if (saved is { Version: 1, Clean: false, Documents.Count: > 0 })
                {
                    if (saved.Documents.Any(entry => entry?.Info == null || string.IsNullOrEmpty(entry.Info.Id)) || saved.Documents.Select(entry => entry.Info.Id).Distinct().Count() != saved.Documents.Count) continue;
                    result.Add(new(directory,root,saved with { LinkedGroups = saved.LinkedGroups ?? [] },reservation)); reservation = null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            finally { reservation?.Dispose(); }
        }
        return result.OrderByDescending(candidate => candidate.Manifest.UpdatedUtc).ToList();
    }
    public void Request(RecoverySnapshot snapshot)
    {
        lock (gate)
        {
            if (closed || lastError == null && Same(lastRequested,snapshot)) return;
            pending = lastRequested = snapshot;
            if (!running) { running = true; worker = Task.Run(Pump); }
        }
    }
    static bool Same(RecoverySnapshot? a, RecoverySnapshot b) => a != null && a.SectorPath == b.SectorPath && a.ActiveId == b.ActiveId &&
        a.LinkedGroups.Select(group => string.Join('|',group)).SequenceEqual(b.LinkedGroups.Select(group => string.Join('|',group))) &&
        a.Documents.Count == b.Documents.Count && a.Documents.Zip(b.Documents).All(pair => pair.First.Info == pair.Second.Info &&
            ReferenceEquals(pair.First.Text,pair.Second.Text) && ReferenceEquals(pair.First.Original,pair.Second.Original));
    void Pump()
    {
        while (true)
        {
            RecoverySnapshot snapshot;
            lock (gate) { if (pending == null) { running = false; return; } snapshot = pending; pending = null; }
            try { Write(snapshot); lock (gate) lastError = null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or EncoderFallbackException)
            { lock (gate) lastError = ex; }
        }
    }
    void Write(RecoverySnapshot snapshot)
    {
        string SaveText(string text)
        {
            string name = Guid.NewGuid().ToString("N") + ".txt";
            BackupStore.WriteBytes(Path.Combine(Directory,name),new UTF8Encoding(false,true).GetBytes(text)); return name;
        }
        var next = new Dictionary<string,Written>(); var entries = new List<RecoveryStoredDocument>();
        foreach (var document in snapshot.Documents)
        {
            written.TryGetValue(document.Info.Id,out var old); string? text = null, original = null;
            if (document.Text != null)
            {
                text = old != null && ReferenceEquals(old.Snapshot.Text,document.Text) ? old.Stored.TextFile : SaveText(document.Text);
                original = old != null && ReferenceEquals(old.Snapshot.Original,document.Original) ? old.Stored.OriginalFile : SaveText(document.Original ?? "");
            }
            var stored = new RecoveryStoredDocument(document.Info,text,original); entries.Add(stored); next[document.Info.Id] = new(document,stored);
        }
        var state = new RecoveryManifest(1,false,DateTime.UtcNow,snapshot.SectorPath,snapshot.ActiveId,entries) { LinkedGroups = snapshot.LinkedGroups };
        // Publish metadata only after every referenced content file is durable.
        // Until then the previous complete checkpoint remains recoverable.
        BackupStore.WriteJson(Path.Combine(Directory,"session.json"),state); manifest = state; written = next;
        var keep = entries.SelectMany(entry => new[] { entry.TextFile,entry.OriginalFile }).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string file in System.IO.Directory.EnumerateFiles(Directory,"*.txt"))
            if (!keep.Contains(Path.GetFileName(file))) try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    public void Flush()
    {
        while (true)
        {
            Task? task;
            lock (gate)
            {
                if (!running && pending == null) { if (lastError != null) throw new IOException("Could not write the recovery backup.",lastError); return; }
                task = worker;
            }
            task?.GetAwaiter().GetResult();
        }
    }
    public void Complete()
    {
        lock (gate) { if (disposed) return; closed = true; }
        bool clean = false;
        try { Flush(); BackupStore.WriteJson(Path.Combine(Directory,"session.json"),manifest with { Clean = true }); clean = true; }
        finally { lease?.Dispose(); lease = null; lock (gate) disposed = true; }
        if (clean) RemoveSessionDirectory(Directory,root);
    }
    internal static void RemoveSessionDirectory(string directory, string root)
    {
        var resolved = new DirectoryInfo(Path.GetFullPath(directory));
        if (resolved.Parent?.FullName.Equals(Path.GetFullPath(root),StringComparison.OrdinalIgnoreCase) != true || !Guid.TryParseExact(resolved.Name,"N",out _)) return;
        try { System.IO.Directory.Delete(resolved.FullName,true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    public void Dispose()
    {
        lock (gate) { if (disposed) return; closed = true; }
        try { Flush(); } finally { lease?.Dispose(); lease = null; lock (gate) disposed = true; }
    }
}
