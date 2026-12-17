using System.Security.Cryptography;
using System.Text;

namespace TmpSectorEditor.Core;

public sealed class Document
{
    public string? Path { get; private set; }
    public string Text { get; set; } = "";
    public string Original { get; private set; } = "";
    public Encoding Encoding { get; private set; } = new UTF8Encoding(false, true);
    public string Newline { get; private set; } = "\n";
    public bool Dirty => Text != Original;
    public bool Visible { get; set; } = true;
    public bool InLayerList { get; set; } = true;
    public bool SectorOverviewOnly { get; set; }
    public string Mode { get; set; } = "auto";
    readonly HashSet<string> hiddenRoutes = new(StringComparer.Ordinal);
    public int RouteVisibilityVersion { get; private set; }
    public bool IsRouteVisible(string key) => !hiddenRoutes.Contains(key);
    public bool SetRoutesVisible(IEnumerable<string> keys,bool visible)
    {
        bool changed = false;
        foreach (string key in keys) changed |= visible ? hiddenRoutes.Remove(key) : hiddenRoutes.Add(key);
        if (changed) RouteVisibilityVersion++;
        return changed;
    }
    public byte[]? DiskHash { get; private set; }
    public string? LastBackupPath { get; private set; }
    private readonly HashSet<string> backedUp = new(StringComparer.OrdinalIgnoreCase);
    public List<Shape>? Geometry { get; set; }
    public string? GeometryText { get; set; }
    internal Document Snapshot() => new() { Path = Path, Text = Text, Original = Original, Encoding = Encoding, Newline = Newline, DiskHash = DiskHash, Mode = Mode, Visible = Visible, InLayerList = InLayerList,
        SectorOverviewOnly = SectorOverviewOnly, Geometry = Geometry, GeometryText = GeometryText };

    public static Document Read(string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        byte[] raw = File.ReadAllBytes(path);
        if (raw.Contains((byte)0)) throw new IOException("Binary file or UTF-16; UTF-8 and Windows-1251 are supported.");
        Encoding encoding;
        string text;
        try { encoding = new UTF8Encoding(raw.AsSpan().StartsWith(new byte[] { 239, 187, 191 }), true); text = encoding.GetString(raw).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { encoding = Encoding.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback); text = encoding.GetString(raw); }
        var document = new Document { Path = System.IO.Path.GetFullPath(path), Encoding = encoding, Newline = text.Contains("\r\n") ? "\r\n" : "\n", DiskHash = SHA256.HashData(raw), Mode = Formats.DefaultMode(path) };
        document.Text = document.Original = text.Replace("\r\n", "\n"); return document;
    }
    public static string ReadText(string path) => Read(path).Text;
    internal static Document FromRecovery(RecoveryFileInfo info, string text, string original)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return new Document { Path = info.Path == null ? null : System.IO.Path.GetFullPath(info.Path), Text = text, Original = original,
            Encoding = info.CodePage == 65001 ? new UTF8Encoding(info.Bom,true) : Encoding.GetEncoding(info.CodePage,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback),
            Newline = info.Newline == "\r\n" ? "\r\n" : "\n", DiskHash = info.Path == null ? null : info.DiskHash ?? [], Mode = info.Mode ?? "auto",
            Visible = info.Visible, InLayerList = info.InLayerList, SectorOverviewOnly = info.SectorOverviewOnly };
    }
    public void Save(string? target = null, bool check = true)
    {
        string path = System.IO.Path.GetFullPath(target ?? Path ?? throw new InvalidOperationException("Choose a file name."));
        bool same = Path != null && path.Equals(Path, StringComparison.OrdinalIgnoreCase);
        byte[]? before = File.Exists(path) ? File.ReadAllBytes(path) : null;
        void ValidateDisk(byte[]? content)
        {
            if (check && same && DiskHash != null && (content == null || !SHA256.HashData(content).SequenceEqual(DiskHash)))
                throw new IOException("Another application changed this file. Save a copy with Ctrl+Shift+S or copy your edits before reopening it.");
        }
        ValidateDisk(before);
        byte[] bytes = Encoding.GetPreamble().Concat(Encoding.GetBytes(Text.Replace("\n", Newline))).ToArray();
        if (before != null && !backedUp.Contains(path)) { LastBackupPath = BackupStore.PreserveFile(path,before); backedUp.Add(path); }
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, bytes); if (check && same && DiskHash != null) ValidateDisk(File.Exists(path) ? File.ReadAllBytes(path) : null); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        Path = path; Original = Text; DiskHash = SHA256.HashData(bytes);
    }
    public void Relocate(string path) { Path = System.IO.Path.GetFullPath(path); }
}

public sealed partial class SectorProject
{
    public string? SectorPath { get; private set; }
    public string? Folder { get; set; }
    public Dictionary<string, Document> Documents { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, GeoPoint> References { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Colors { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Directories { get; } = [];
    public List<string> Missing { get; } = [];
    public int SymbolRevision { get; private set; }
    public static readonly Dictionary<string, string> DefaultColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AIRPORT"] = "#3a6300",
        ["AIRPORTLABEL"] = "#b5b5b5",
        ["APRON"] = "#2a2a2a",
        ["BUILDING"] = "#00c7ff",
        ["COAST"] = "#272727",
        ["DANGER"] = "#c1ff00",
        ["PIER"] = "#002412",
        ["PROHIBIT"] = "#ff0000",
        ["RESTRICT"] = "#ffa300",
        ["RUNWAY"] = "#20201f",
        ["STOPBAR"] = "#ff0000",
        ["TAXI_CENTER"] = "#ffd200",
        ["TAXIWAY"] = "#ffba00",
        ["DEFA"] = "#65d6c2",
        ["RADARBACK"] = "#171717"
    };
    public Dictionary<string, string> Scheme { get; } = new(DefaultColors, StringComparer.OrdinalIgnoreCase);
    sealed record Symbols(string Text, string? Path, Dictionary<string, GeoPoint> References, Dictionary<string, string> Colors);
    readonly Dictionary<Document, Symbols> symbols = [];
    readonly Dictionary<string, string> lastScheme = new(StringComparer.OrdinalIgnoreCase);
    bool loadingSector;

    public Document Open(string path, bool reload = false)
    {
        path = Path.GetFullPath(path);
        if (Documents.TryGetValue(path, out var existing) && (!reload || existing.Dirty)) { existing.Visible = true; existing.InLayerList = true; return existing; }
        var doc = Document.Read(path); Documents[path] = doc; Folder ??= Path.GetDirectoryName(path); if (!loadingSector) RefreshSymbols(); return doc;
    }
    public void Clear()
    {
        Documents.Clear(); symbols.Clear(); lastScheme.Clear(); catalogFiles.Clear(); linkedSectorFiles.Clear(); connectionSources.Clear(); connectionSignature = null; Directories.Clear(); Missing.Clear();
        References.Clear(); Colors.Clear(); Folder = SectorPath = null; SymbolRevision++;
    }
    public Document OpenSector(string path, Document? recoveredRoot = null)
    {
        var root = recoveredRoot ?? Open(path, true); SectorPath = root.Path; Folder = Path.GetDirectoryName(path); Directories.Clear(); Missing.Clear(); catalogFiles.Clear(); linkedSectorFiles.Clear(); connectionSources.Clear(); connectionSignature = null; SymbolRevision++;
        Documents.Clear();Documents[root.Path!]=root;
        Directories.Add(Folder!); Directories.Add(Path.Combine(Folder!, "Include"));
        string section = ""; var declaredDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (row, _, _) in Geometry.Rows(root.Text))
        {
            string line = row.Split("//", 2)[0].Trim();
            if (line.StartsWith('[')) { section = line.ToUpperInvariant(); continue; }
            if (section != "[INFO]") continue;
            foreach (var entry in line.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                foreach (string basis in new[] { Folder!, Path.Combine(Folder!, "Include") })
                {
                    if (Path.IsPathRooted(entry)) continue;
                    string candidate;
                    try { candidate = Path.GetFullPath(Path.Combine(basis, entry.Replace('/', Path.DirectorySeparatorChar))); } catch (ArgumentException) { continue; }
                    if (Directory.Exists(candidate)) { declaredDirectories.Add(candidate); if (!Directories.Contains(candidate, StringComparer.OrdinalIgnoreCase)) Directories.Add(candidate); }
                }
        }
        var pending = new Queue<Document>(); var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase); pending.Enqueue(root);
        loadingSector = true;
        try
        {
        while (pending.TryDequeue(out var current))
        {
            if (!visited.Add(current.Path!)) continue;
            foreach (var (row, number, _) in Geometry.Rows(current.Text))
            {
                string line = row.Split("//", 2)[0].Trim();
                if (!Formats.IsFileReference(current.Path,line)) continue;
                var fields = line.Split(';'); if (fields.Skip(2).Any(s => !string.IsNullOrWhiteSpace(s))) continue;
                string? target = ResolveReference(current.Path!, fields.ElementAtOrDefault(1)?.Trim(' ', '"') ?? "");
                if (target == null) { Missing.Add($"{Path.GetFileName(current.Path)}:{number}: {fields.ElementAtOrDefault(1)}"); continue; }
                try { if (!visited.Contains(target)) pending.Enqueue(Open(target)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Missing.Add(e.Message); }
            }
        }
        LoadSectorPointFiles(declaredDirectories);
        }
        finally { loadingSector = false; }
        foreach(var document in Documents.Values) { document.Visible=false; document.InLayerList=false; }
        root.SectorOverviewOnly=true;root.GeometryText=null;
        linkedSectorFiles.UnionWith(visited.Where(file => !file.Equals(SectorPath,StringComparison.OrdinalIgnoreCase)));
        RememberConnectionSources(); connectionSignature = ConnectionSignature(Directories.Skip(2));
        RefreshSymbols(); return root;
    }
    public string? ResolveReference(string from, string name)
    {
        if (!Formats.SupportsFileReferences(from) || string.IsNullOrWhiteSpace(name)) return null;
        foreach (string basis in new[] { Path.GetDirectoryName(from)! }.Concat(Directories))
        {
            try { string path = Path.GetFullPath(Path.Combine(basis, name.Replace('/', Path.DirectorySeparatorChar))); if (File.Exists(path)) return path; }
            catch (ArgumentException) { }
        }
        return null;
    }
    public void RefreshSymbols(CancellationToken cancellationToken = default)
    {
        bool changed = !Same(lastScheme, Scheme);
        var active = Documents.Values.ToHashSet();
        foreach (var removed in symbols.Keys.Where(d => !active.Contains(d)).ToArray()) { symbols.Remove(removed); changed = true; }
        foreach (var doc in Documents.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (symbols.TryGetValue(doc, out var cached) && ReferenceEquals(cached.Text, doc.Text) && cached.Path == doc.Path) continue;
            changed = true;
            var references = new Dictionary<string, GeoPoint>(StringComparer.OrdinalIgnoreCase);
            var colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string ext = Formats.Ext(doc.Path), section = "";
            // Most geometry files have no symbol declarations. Explicit DEFINE
            // sections remain supported even in files with another extension.
            if (ext is ".isc" or ".def" || Formats.PointFields.ContainsKey(ext) || doc.Text.Contains("[DEFINE]", StringComparison.OrdinalIgnoreCase))
            foreach (var (row, number, offset) in Geometry.Rows(doc.Text))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string line = row.Split("//", 2)[0].Trim(); if (line.StartsWith('[')) { section = line.Trim('[', ']').ToUpperInvariant(); continue; }
                if (line.Length == 0 || line.StartsWith(';')) continue;
                var f = line.Split(';'); if (f.Length < 2) continue;
                if (ext == ".def" || section == "DEFINE")
                { if (Formats.ColorValue(f[1]) is { } color) colors[f[0].Trim().ToUpperInvariant()] = color; }
                string effective = ext == ".isc" ? Formats.Sections.GetValueOrDefault(section, "") : ext;
                if (Formats.PointFields.TryGetValue(effective, out var field) && Geometry.Field(row, number, offset, field, null) is { } vertex)
                    references[f[0].Trim().ToUpperInvariant()] = vertex.Point;
            }
            symbols[doc] = new(doc.Text, doc.Path, references, colors);
        }
        if (!changed) return;
        var nextReferences = new Dictionary<string, GeoPoint>(StringComparer.OrdinalIgnoreCase);
        var nextColors = new Dictionary<string, string>(Scheme, StringComparer.OrdinalIgnoreCase);
        IEnumerable<Document> ordered = catalogFiles.Count == 0 ? Documents.Values :
            Documents.Values.Where(IsCatalogFile).Concat(Documents.Values.Where(d => !IsCatalogFile(d)));
        foreach (var doc in ordered)
        {
            foreach (var pair in symbols[doc].References) nextReferences[pair.Key] = pair.Value;
            foreach (var pair in symbols[doc].Colors) nextColors[pair.Key] = pair.Value;
        }
        // A DEFINE colour change needs repainting, but does not change any vertices.
        bool referencesChanged = !Same(References, nextReferences);
        if (referencesChanged || !Same(Colors, nextColors)) SymbolRevision++;
        if (referencesChanged)
        { Copy(nextReferences, References); foreach (var doc in Documents.Values) doc.GeometryText = null; }
        Copy(nextColors, Colors); Copy(Scheme, lastScheme);
    }
    static bool Same<T>(Dictionary<string, T> a, Dictionary<string, T> b) => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var value) && EqualityComparer<T>.Default.Equals(p.Value, value));
    static void Copy<T>(Dictionary<string, T> source, Dictionary<string, T> target) { target.Clear(); foreach (var p in source) target[p.Key] = p.Value; }

    // Immutable text and completed geometry can be shared with the worker. Only the
    // worker's dictionaries/documents are mutated until the UI accepts its result.
    public SectorProject CreateSnapshot()
    {
        var snapshot = new SectorProject { Folder = Folder, SectorPath = SectorPath, SymbolRevision = SymbolRevision };
        Copy(Scheme, snapshot.Scheme); Copy(lastScheme, snapshot.lastScheme);
        Copy(Colors, snapshot.Colors); Copy(References, snapshot.References);
        snapshot.Directories.AddRange(Directories);
        snapshot.Missing.AddRange(Missing);
        snapshot.catalogFiles.UnionWith(catalogFiles);
        snapshot.linkedSectorFiles.UnionWith(linkedSectorFiles);
        snapshot.connectionSignature = connectionSignature;
        Copy(connectionSources,snapshot.connectionSources);
        snapshot.snapshotOrigin = new(SectorPath,Folder,new(Scheme,StringComparer.OrdinalIgnoreCase),Directories.ToArray(),new(catalogFiles,StringComparer.OrdinalIgnoreCase),
            Documents.ToDictionary(pair => pair.Key,pair => (pair.Value,pair.Value.Text,pair.Value.Path,pair.Value.Mode,pair.Value.SectorOverviewOnly),StringComparer.OrdinalIgnoreCase));
        foreach (var pair in Documents)
        {
            var clone = pair.Value.Snapshot(); snapshot.Documents[pair.Key] = clone;
            if (symbols.TryGetValue(pair.Value, out var cached)) snapshot.symbols[clone] = cached;
        }
        return snapshot;
    }
    public bool TryApplySnapshot(SectorProject snapshot)
    {
        if (snapshot.snapshotOrigin is {} origin)
        {
            if (SectorPath != origin.SectorPath || Folder != origin.Folder || !Same(Scheme,origin.Scheme) || Documents.Count != origin.Documents.Count || !Directories.SequenceEqual(origin.Directories) || !catalogFiles.SetEquals(origin.Catalog)) return false;
            foreach (var pair in Documents)
                if (!origin.Documents.TryGetValue(pair.Key,out var state) || !ReferenceEquals(pair.Value,state.Document) || !ReferenceEquals(pair.Value.Text,state.Text) || pair.Value.Path != state.Path || pair.Value.Mode != state.Mode || pair.Value.SectorOverviewOnly != state.Overview) return false;
        }
        else
        {
            if (!Same(Scheme, snapshot.Scheme) || Documents.Count != snapshot.Documents.Count || !Directories.SequenceEqual(snapshot.Directories) || !catalogFiles.SetEquals(snapshot.catalogFiles)) return false;
        }
        foreach (var pair in Documents)
            if (snapshot.Documents.TryGetValue(pair.Key,out var clone) ? !ReferenceEquals(pair.Value.Text,clone.Text) || pair.Value.Path != clone.Path || pair.Value.Mode != clone.Mode || pair.Value.SectorOverviewOnly != clone.SectorOverviewOnly : pair.Value.Visible || pair.Value.InLayerList || pair.Value.Dirty) return false;
        foreach (string removed in Documents.Keys.Where(path => !snapshot.Documents.ContainsKey(path)).ToArray()) Documents.Remove(removed);
        foreach (var pair in snapshot.Documents) if (!Documents.ContainsKey(pair.Key)) Documents.Add(pair.Key,pair.Value);
        SectorPath = snapshot.SectorPath; Folder = snapshot.Folder;
        Directories.Clear(); Directories.AddRange(snapshot.Directories);
        Missing.Clear(); Missing.AddRange(snapshot.Missing);
        catalogFiles.Clear(); catalogFiles.UnionWith(snapshot.catalogFiles);
        linkedSectorFiles.Clear(); linkedSectorFiles.UnionWith(snapshot.linkedSectorFiles);
        Copy(snapshot.connectionSources,connectionSources); connectionSignature = snapshot.connectionSignature;
        Copy(snapshot.References, References); Copy(snapshot.Colors, Colors); Copy(snapshot.lastScheme, lastScheme);
        SymbolRevision = Math.Max(SymbolRevision,snapshot.SymbolRevision);
        symbols.Clear();
        foreach (var pair in Documents)
        {
            var clone = snapshot.Documents[pair.Key];
            if (snapshot.symbols.TryGetValue(clone, out var cached)) symbols[pair.Value] = cached;
            pair.Value.Geometry = clone.Geometry; pair.Value.GeometryText = clone.GeometryText;
        }
        return true;
    }
    public List<Shape> Shapes(Document doc, CancellationToken cancellationToken = default)
    {
        if (doc.Geometry == null || doc.GeometryText != doc.Text)
        {
            doc.Geometry = Geometry.Parse(doc.Text, doc.Path ?? "new.isc", References, doc.Mode, cancellationToken);
            if(doc.SectorOverviewOnly && doc.Mode != "mixed")doc.Geometry=doc.Geometry.Where(s=>s.Role is ".apt" or ".ap" or ".rw").ToList();
            doc.GeometryText = doc.Text;
        }
        return doc.Geometry;
    }
    public double MagneticVariation
    {
        get
        {
            if (SectorPath == null || !Documents.TryGetValue(SectorPath, out var doc)) return 0;
            bool info = false; var rows = new List<string>();
            foreach (var (row, _, _) in Geometry.Rows(doc.Text))
            {
                string line = row.Split("//", 2)[0].Trim(); if (line.StartsWith('[')) { info = line.Equals("[INFO]", StringComparison.OrdinalIgnoreCase); continue; }
                if (info && line.Length > 0 && !line.StartsWith(';')) rows.Add(line.TrimEnd(';'));
            }
            return rows.Count > 4 && double.TryParse(rows[4].Replace(',', '.'), Coordinates.Invariant, out double d) && double.IsFinite(d) ? d : 0;
        }
    }
    public void ApplyScheme(string path)
    {
        string text=Document.ReadText(path);
        var selected=new Dictionary<string,string>(DefaultColors,StringComparer.OrdinalIgnoreCase);
        foreach (string row in text.Split('\n'))
        {
            var f = row.Split("//", 2)[0].Split('=', 2);
            if (f.Length == 2 && Formats.ColorValue(f[1]) is { } color) selected[f[0].Trim().ToUpperInvariant()] = color;
        }
        Scheme.Clear(); foreach(var item in selected) Scheme[item.Key]=item.Value;
        RefreshSymbols();
    }
}
