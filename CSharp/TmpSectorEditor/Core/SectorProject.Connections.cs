namespace TmpSectorEditor.Core;

public sealed partial class SectorProject
{
    readonly HashSet<string> linkedSectorFiles = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> connectionSources = new(StringComparer.OrdinalIgnoreCase);
    string? connectionSignature;
    sealed record SnapshotOrigin(string? SectorPath,string? Folder,Dictionary<string,string> Scheme,string[] Directories,HashSet<string> Catalog,
        Dictionary<string,(Document Document,string Text,string? Path,string Mode,bool Overview)> Documents);
    SnapshotOrigin? snapshotOrigin;

    void RememberConnectionSources()
    {
        connectionSources.Clear();
        foreach (var pair in Documents.Where(pair => Formats.SupportsFileReferences(pair.Key))) connectionSources[pair.Key] = pair.Value.Text;
    }
    string ConnectionSignature(IEnumerable<string> directories)
    {
        var lines = directories.Order(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var pair in Documents.Where(pair => Formats.SupportsFileReferences(pair.Key)).OrderBy(pair => pair.Key,StringComparer.OrdinalIgnoreCase))
            foreach (var row in Geometry.Rows(pair.Value.Text))
            {
                string text = row.Text.Split("//",2)[0].Trim();
                if (Formats.IsFileReference(pair.Key,text)) lines.Add(pair.Key + ":" + row.Number + ":" + text);
            }
        return string.Join('\n',lines);
    }
    HashSet<string> ReadSectorDirectories(Document root,CancellationToken token)
    {
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase); bool info = false;
        foreach (var row in Geometry.Rows(root.Text))
        {
            token.ThrowIfCancellationRequested(); string line = row.Text.Split("//",2)[0].Trim();
            if (line.StartsWith('[')) { info = line.Equals("[INFO]",StringComparison.OrdinalIgnoreCase); continue; }
            if (!info) continue;
            foreach (string entry in line.Split(';',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                foreach (string basis in new[] { Folder!,Path.Combine(Folder!,"Include") })
                {
                    if (Path.IsPathRooted(entry)) continue;
                    try
                    {
                        string path = Path.GetFullPath(Path.Combine(basis,entry.Replace('/',Path.DirectorySeparatorChar)));
                        if (Directory.Exists(path)) directories.Add(path);
                    }
                    catch (ArgumentException) { }
                }
        }
        return directories;
    }

    // Called on the analysis worker's private snapshot, never on a typing event.
    public bool RefreshSectorConnections(CancellationToken token = default,string? rootPath = null)
    {
        string? path = SectorPath ?? rootPath;
        if (path == null || !Documents.TryGetValue(path,out var root) || !Formats.SupportsFileReferences(path)) return false;
        var sources = Documents.Where(pair => Formats.SupportsFileReferences(pair.Key)).ToArray();
        if (SectorPath != null && sources.Length == connectionSources.Count && sources.All(pair => connectionSources.TryGetValue(pair.Key,out string? text) && ReferenceEquals(pair.Value.Text,text))) return false;
        SectorPath = path; Folder = Path.GetDirectoryName(path);
        var declared = ReadSectorDirectories(root,token);
        var directories = new[] { Folder!,Path.Combine(Folder!,"Include") }.Concat(declared.Where(directory => !directory.Equals(Folder,StringComparison.OrdinalIgnoreCase) && !directory.Equals(Path.Combine(Folder!,"Include"),StringComparison.OrdinalIgnoreCase))).ToArray();
        string signature = ConnectionSignature(directories.Skip(2));
        if (signature == connectionSignature) { RememberConnectionSources(); return false; }
        var before = Documents.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var automatic = linkedSectorFiles.Concat(catalogFiles).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Directories.Clear(); Directories.AddRange(directories); Missing.Clear();
        var linked = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<Document>(); pending.Enqueue(root); loadingSector = true;
        try
        {
            while (pending.TryDequeue(out var document))
            {
                token.ThrowIfCancellationRequested(); if (!visited.Add(document.Path!)) continue;
                foreach (var row in Geometry.Rows(document.Text))
                {
                    token.ThrowIfCancellationRequested(); string line = row.Text.Split("//",2)[0].Trim();
                    if (!Formats.IsFileReference(document.Path,line)) continue;
                    var fields = line.Split(';'); if (fields.Skip(2).Any(field => !string.IsNullOrWhiteSpace(field))) continue;
                    string? target = ResolveReference(document.Path!,fields.ElementAtOrDefault(1)?.Trim(' ','"') ?? "");
                    if (target == null) { Missing.Add($"{Path.GetFileName(document.Path)}:{row.Number}: {fields.ElementAtOrDefault(1)}"); continue; }
                    try
                    {
                        if (!Documents.TryGetValue(target,out var child)) { child = Document.Read(target); Documents.Add(target,child); }
                        if (!target.Equals(SectorPath,StringComparison.OrdinalIgnoreCase)) linked.Add(target);
                        if (!visited.Contains(target)) pending.Enqueue(child);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Missing.Add(ex.Message); }
                }
            }
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            LoadSectorPointFiles(declared,token,found,linked.Append(path));
            catalogFiles.UnionWith(found.Where(automatic.Contains)); catalogFiles.IntersectWith(found);
            linkedSectorFiles.Clear(); linkedSectorFiles.UnionWith(linked);
            foreach (string retired in automatic.Where(file => !linked.Contains(file) && !catalogFiles.Contains(file)))
                if (Documents.TryGetValue(retired,out var document) && !document.Visible && !document.InLayerList && !document.Dirty) Documents.Remove(retired);
            foreach (var pair in Documents.Where(pair => !before.Contains(pair.Key))) { pair.Value.Visible = false; pair.Value.InLayerList = false; }
            RememberConnectionSources(); connectionSignature = ConnectionSignature(directories.Skip(2));
            return true;
        }
        finally { loadingSector = false; }
    }
}
