namespace TmpSectorEditor.Core;

public enum CompletionKind { Colour, File, Point, Section }
public sealed record CompletionContext(CompletionKind Kind, int Start, int End, string Prefix);
public sealed record CompletionFile(string[] Names);

public static class EditorCompletion
{
    public static CompletionContext? Context(string? path, string text, int caret, IReadOnlyDictionary<string,GeoPoint> references)
    {
        if (caret < 0 || caret > text.Length) return null;
        int lineStart = caret == 0 ? 0 : text.LastIndexOf('\n',caret - 1) + 1;
        int lineEnd = text.IndexOf('\n',caret); if (lineEnd < 0) lineEnd = text.Length;
        string row = text[lineStart..lineEnd]; int column = caret - lineStart;
        int comment = row.IndexOf("//",StringComparison.Ordinal);
        if (row.TrimStart().StartsWith(';') || comment >= 0 && column >= comment) return null;
        if (comment >= 0) row = row[..comment];
        if (row.TrimStart().StartsWith('['))
        {
            if (Formats.Ext(path) != ".isc") return null;
            int bracket = row.IndexOf('['),close = row.IndexOf(']',bracket + 1);
            if (column <= bracket || close >= 0 && (column > close || row.AsSpan(close + 1).Trim().Length > 0)) return null;
            int end = close >= 0 ? close : row.EndsWith('\r') ? row.Length - 1 : row.Length;
            if (column > end) return null;
            if (row.AsSpan(bracket + 1,end - bracket - 1).ContainsAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz ")) return null;
            int sectionFinish = close >= 0 ? close + 1 : Math.Max(column,row.TrimEnd().Length);
            return new(CompletionKind.Section,lineStart + bracket,lineStart + sectionFinish,row[(bracket + 1)..column]);
        }
        int colourStart = column - 1;
        while (colourStart >= 0 && (char.IsLetterOrDigit(row[colourStart]) || row[colourStart] is '_' or '-' or '.')) colourStart--;
        if (colourStart >= 0 && row[colourStart] == '<')
        {
            int end = column;
            while (end < row.Length && (char.IsLetterOrDigit(row[end]) || row[end] is '_' or '-' or '.')) end++;
            if (end < row.Length && row[end] == '>') end++;
            return new(CompletionKind.Colour,lineStart + colourStart,lineStart + end,row[(colourStart + 1)..column]);
        }
        int previous = column == 0 ? -1 : row.LastIndexOf(';',column - 1), next = row.IndexOf(';',column);
        if (next < 0) next = row.Length;
        int field = row.AsSpan(0,column).Count(';'), start = previous + 1, finish = next;
        while (start < column && char.IsWhiteSpace(row[start])) start++;
        while (finish > column && char.IsWhiteSpace(row[finish - 1])) finish--;
        var fields = row.Split(';').Select(f => f.Trim()).ToArray();
        if (Formats.IsFileReference(path,row))
        {
            if (field != 1) return null;
            if (start < row.Length && row[start] == '"') { start++; if (finish > start && row[finish - 1] == '"') finish--; }
            return column < start || column > finish ? null : new(CompletionKind.File,lineStart + start,lineStart + finish,row[start..column]);
        }
        string effective = Formats.Ext(path), section = effective is ".isc" or ".vrt" ? SectionBefore(text,lineStart) : "";
        if (effective == ".isc") effective = Formats.Sections.GetValueOrDefault(section,"");
        if (!CoordinateField(effective,section,fields,field,references)) return null;
        // An untouched empty line still accepts ordinary indentation with Tab.
        if (row.Length == 0) return null;
        return new(CompletionKind.Point,lineStart + start,lineStart + finish,row[start..column]);
    }
    internal static string SectionBefore(string text,int before) => SectionBefore(text,before,out _);
    internal static string SectionBefore(string text, int before,out int bodyStart)
    {
        bodyStart = 0;
        int position = before - 1;
        while (position >= 0)
        {
            int bracket = text.LastIndexOf('[',position); if (bracket < 0) break;
            int start = bracket == 0 ? 0 : text.LastIndexOf('\n',bracket - 1) + 1;
            int close = text.IndexOf(']',bracket);
            if (text.AsSpan(start,bracket - start).Trim().Length == 0 && close >= 0 && close < before && !text.AsSpan(bracket,close - bracket).Contains('\n'))
            {
                int newline = text.IndexOf('\n',close);
                bodyStart = newline < 0 ? before : newline + 1;
                return text[(bracket + 1)..close].Trim().ToUpperInvariant();
            }
            position = bracket - 1;
        }
        return "";
    }
    static bool CoordinateField(string ext, string section, string[] fields, int index, IReadOnlyDictionary<string,GeoPoint> references)
    {
        bool Pair(int start) => index == start || index == start + 1;
        if (Formats.PointFields.TryGetValue(ext,out int point)) return Pair(point);
        if (Formats.Tracks.Contains(ext))
        {
            if (fields[0].Equals("L",StringComparison.OrdinalIgnoreCase)) return Pair(2);
            if (!fields[0].Equals("T",StringComparison.OrdinalIgnoreCase)) return false;
            // Grouped tracks are the standard spelling; bare T;Lat;Lon is
            // also supported when the first component already identifies it.
            bool bare = fields.Length > 1 && (references.ContainsKey(fields[1]) || CanParse(fields[1]));
            return Pair(fields.Length > 3 && fields[3].Length > 0 ? 2 : bare ? 1 : 2);
        }
        if (fields[0].Equals("STATIC",StringComparison.OrdinalIgnoreCase)) return false;
        if (Formats.Polygon.Contains(ext))
        {
            if (fields.Length >= 4 && (fields[1].StartsWith('<') || Formats.ColorValue(fields[1]) != null) && double.TryParse(fields[2],Coordinates.Invariant,out _)) return false;
            return Pair(0);
        }
        if (Formats.IsRunwayRecord(ext,fields)) return Pair(7) || Pair(9);
        if (Formats.Lines.Contains(ext)) return Pair(0) || Pair(2);
        if (ext is ".sid" or ".str")
        {
            var header = fields.Length >= 5 ? fields : fields.Concat(Enumerable.Repeat("",5 - fields.Length)).ToArray();
            return Pair(Formats.IsProcedureHeader(header) ? 3 : 0);
        }
        if (ext == ".vrt") return Pair(Formats.VfrRouteCoordinateField(fields,section)) ||
            index == 3 && section != "VFRROUTE" && fields.Length > 1 && !int.TryParse(fields[0],out _) && int.TryParse(fields[1],out _);
        return ext == ".hold" && Pair(1);
    }
    static bool CanParse(string text) { try { Coordinates.Parse(text); return true; } catch (FormatException) { return false; } }
    public static string[] PointValues(IReadOnlyDictionary<string,GeoPoint> references, string prefix) => references.Keys
        .Where(name => name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && !(name.Length > 0 && (char.IsDigit(name[0]) || name[0] is '+' or '-') && CanParse(name)))
        .Order(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();

    public static CompletionFile[] IndexFiles(IEnumerable<string> searchBases, IEnumerable<string> knownFiles, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var bases = searchBases.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var paths = new HashSet<string>(knownFiles.Where(path => !BackupStore.Contains(path)),StringComparer.OrdinalIgnoreCase);
        var roots = new List<string>();
        bool Within(string path, string root) => path.Equals(root,StringComparison.OrdinalIgnoreCase) || path.StartsWith(root.TrimEnd('\\','/') + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        foreach (string basis in bases.OrderBy(p => p.Length)) if (!roots.Any(root => Within(basis,root))) roots.Add(basis);
        foreach (string root in roots)
        {
            if (paths.Count >= 20000) break;
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
                foreach (string path in Directory.EnumerateFiles(root,"*",options))
                {
                    token.ThrowIfCancellationRequested();
                    if (!BackupStore.Contains(path) && Formats.Extensions.Contains(Formats.Ext(path))) paths.Add(path);
                    if (paths.Count >= 20000) break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in paths)
        {
            token.ThrowIfCancellationRequested();
            for (string? parent = Path.GetDirectoryName(file); parent != null && roots.Any(root => Within(parent,root)); parent = Path.GetDirectoryName(parent))
                if (!folders.Add(parent)) break;
        }
        return paths.Select(path => (Path: path, Directory: false)).Concat(folders.Select(path => (Path: path, Directory: true)))
            .Select(entry =>
            {
                token.ThrowIfCancellationRequested();
                string suffix = entry.Directory ? "/" : "";
                var names = bases.Where((basis,index) => index == 0 || Within(entry.Path,basis))
                    .Select(basis => Path.GetRelativePath(basis,entry.Path).Replace('\\','/')).Where(name => name != ".")
                    .Append(entry.Path.Replace('\\','/')).Distinct(StringComparer.OrdinalIgnoreCase).Select(name => name + suffix)
                    .OrderBy(name => name.Length).ThenBy(name => name,StringComparer.OrdinalIgnoreCase).ToArray();
                return new CompletionFile(names);
            }).Where(entry => entry.Names.Length > 0).OrderBy(entry => entry.Names[0],StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static string[] FileValues(IEnumerable<CompletionFile> index, string prefix)
    {
        string match = prefix.Replace('\\','/'); bool backslash = prefix.Contains('\\') && !prefix.Contains('/');
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in index)
        {
            string? name = entry.Names.FirstOrDefault(name => name.StartsWith(match,StringComparison.OrdinalIgnoreCase) &&
                !(name.EndsWith('/') && name.Equals(match,StringComparison.OrdinalIgnoreCase)) &&
                (match.StartsWith("..",StringComparison.Ordinal) || !name.StartsWith("../",StringComparison.Ordinal)) &&
                (match.Contains(':') || !name.Contains(':')));
            if (name != null) result.Add(backslash ? name.Replace('/','\\') : name);
            if (result.Count == 100) break;
        }
        return result.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
