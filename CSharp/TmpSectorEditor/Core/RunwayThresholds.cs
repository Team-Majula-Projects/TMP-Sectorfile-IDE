using System.Text.RegularExpressions;

namespace TmpSectorEditor.Core;

public sealed record RunwayThreshold(string Airport,string Runway,GeoPoint Point,Document Document,int Line);
public readonly record struct CoordinateInsertion(int Start,int Length,string Value);

public static class RunwayThresholds
{
    static readonly Regex designator = new(@"^(0?[1-9]|[12]\d|3[0-6])([LRC]?)$",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    public static IReadOnlyList<RunwayThreshold> Read(SectorProject project)
    {
        project.RefreshSymbols(); var result = new List<RunwayThreshold>();
        foreach (var document in project.Documents.Values)
        {
            string extension = Formats.Ext(document.Path); if (extension != ".isc" && !Formats.IsRunwayFile(extension)) continue;
            string effective = extension;
            foreach (var (row,line,offset) in Geometry.Rows(document.Text))
            {
                string text = row.Split("//",2)[0].Trim(); if (text.Length == 0) continue;
                if (text.StartsWith('[')) { if (extension == ".isc") effective = Formats.Sections.GetValueOrDefault(text.Trim('[',']',' ').ToUpperInvariant(),""); continue; }
                if (!Formats.IsRunwayFile(effective)) continue;
                var fields = text.Split(';',StringSplitOptions.TrimEntries);
                if (!Formats.IsRunwayRecord(effective,fields) || fields.Length < 3 || fields[0].Length != 4 || !fields[0].All(char.IsAsciiLetterOrDigit)) continue;
                void End(int nameField,int coordinateField)
                {
                    var match = designator.Match(fields[nameField]); if (!match.Success) return;
                    if (Geometry.Field(row,line,offset,coordinateField,project.References) is not {} vertex) return;
                    string runway = match.Groups[1].Value.PadLeft(2,'0') + match.Groups[2].Value.ToUpperInvariant();
                    result.Add(new(fields[0].ToUpperInvariant(),runway,vertex.Point,document,line));
                }
                End(1,7); End(2,9);
            }
        }
        return result.DistinctBy(end => (end.Airport,end.Runway,end.Point)).OrderBy(end => end.Airport,StringComparer.Ordinal).ThenBy(end => end.Runway,StringComparer.Ordinal).ThenBy(end => end.Document.Path,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static string PreferredAirport(string text,int caret,string? path = null)
    {
        string first = "",current = "";
        foreach (var row in Geometry.Rows(text))
        {
            var fields = row.Text.Split("//",2)[0].Split(';',StringSplitOptions.TrimEntries);
            if (!Formats.IsProcedureHeader(fields)) continue;
            if (first.Length == 0) first = fields[0]; if (row.Offset <= caret) current = fields[0];
        }
        if (current.Length > 0) return current.ToUpperInvariant(); if (first.Length > 0) return first.ToUpperInvariant();
        string filename = Path.GetFileNameWithoutExtension(path ?? ""); return filename.Length >= 4 ? filename[..4].ToUpperInvariant() : "";
    }
    public static CoordinateInsertion Insert(string text,int start,int length,GeoPoint point)
    {
        if (!point.IsValid) throw new FormatException("Invalid runway threshold coordinate.");
        start = Math.Clamp(start,0,text.Length); length = Math.Clamp(length,0,text.Length - start);
        string newline = text.Contains("\r\n",StringComparison.Ordinal) ? "\r\n" : "\n";
        if (length > 0)
        {
            int end = start + length; string value = point.Pair + (end < text.Length && text[end] == ';' ? "" : ";");
            if (text[end - 1] == '\n') value += newline;
            return new(start,length,value);
        }
        int rowStart = start == 0 ? 0 : text.LastIndexOf('\n',start - 1) + 1;
        int rowEnd = text.IndexOf('\n',start); if (rowEnd < 0) rowEnd = text.Length;
        if (rowEnd > rowStart && text[rowEnd - 1] == '\r') rowEnd--;
        if (text.AsSpan(rowStart,rowEnd - rowStart).Trim().Length == 0) return new(start,0,point.Pair + ";");
        return new(rowEnd,0,newline + point.Pair + ";");
    }
}
