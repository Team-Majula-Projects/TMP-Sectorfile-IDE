using System.Text.Json;

namespace TmpSectorEditor.Core;

public sealed record FieldHelp(string English, string Russian, string EnglishNote, string RussianNote);
public sealed record FormatHint(List<FieldHelp> Fields, string Format, string Example, int ActiveField);
public static class FormatHelp
{
    static readonly Dictionary<string, (List<FieldHelp> Fields, string Format, string Example)> Hints = [];
    static FormatHelp()
    {
        using var json = JsonDocument.Parse(AppResources.ReadText("hints.json"));
        foreach (var entry in json.RootElement.EnumerateObject())
        {
            var value = entry.Value; var fields = new List<FieldHelp>();
            foreach (var field in value.GetProperty("fields").EnumerateArray()) { var a = field.EnumerateArray().Select(x => x.GetString() ?? "").ToArray(); fields.Add(new(a.ElementAtOrDefault(0) ?? "", a.ElementAtOrDefault(1) ?? "", a.ElementAtOrDefault(2) ?? "", a.ElementAtOrDefault(3) ?? "")); }
            Hints[entry.Name] = (fields, value.GetProperty("format").GetString() ?? "", value.GetProperty("example").GetString() ?? "");
        }
    }
    public static FormatHint? Get(string? path, string text, int line, int column, IReadOnlyDictionary<string,GeoPoint>? references = null)
    {
        var rows = text.Split('\n'); if (line < 1 || line > rows.Length) return null; string ext = Formats.Ext(path), section = "", key = "ext:" + ext; int sectionStart = 0;
        for (int i = 0; i < line; i++) if (rows[i].TrimStart().StartsWith('[') && IscSections.TryHeader(rows[i],out string name,out _,out _)) { section = name; sectionStart = i + 1; }
        string row = rows[line - 1], prefix = row[..Math.Clamp(column, 0, row.Length)];
        string trimmed = row.TrimStart(); int comment = row.IndexOf("//", StringComparison.Ordinal);
        if (trimmed.StartsWith('[') || trimmed.StartsWith("//") || trimmed.StartsWith(';') || (comment >= 0 && column >= comment)) return null;
        if (section.Length > 0) key = section;
        if (Formats.IsFileReference(path,row)) key = "REFERENCE";
        else if (ext == ".rwy" && Formats.IsRunwayRecord(ext,row.Split("//",2)[0].Split(';',StringSplitOptions.TrimEntries))) key = "ext:.rw";
        else if (section == "INFO") key = "INFO" + Math.Min(6, rows.Skip(sectionStart).Take(line - sectionStart - 1).Count(s => s.Trim().Length > 0 && !s.TrimStart().StartsWith("//")));
        else if (Formats.Polygon.Contains(ext) || section == "FILLCOLOR")
        {
            string data = comment < 0 ? row : row[..comment];
            bool header = string.IsNullOrWhiteSpace(data) || data.AsSpan().Count(';') >= 3 && Geometry.Field(data,line,0,0,references) == null;
            key = header ? ext == ".fcl" ? "ext:.fcl" : "POLYGON" : "VERTEX";
        }
        else if (Formats.Tracks.Contains(ext) || section is "AIRSPACE" or "ARTCC" or "ARTCC HIGH" or "ARTCC LOW" or "MVA") key = row.TrimStart().StartsWith("L;", StringComparison.OrdinalIgnoreCase) ? section == "MVA" ? "MVA_LABEL" : "LABEL" : "TRACK";
        else if (ext is ".sid" or ".str" || section is "SID" or "STAR") key = Formats.IsProcedureHeader(row.Split("//",2)[0].Split(';').Select(f => f.Trim()).ToArray()) ? "PROCEDURE" : "PROC_POINT";
        else if (ext == ".vrt" || section is "VFRROUTE" or "VFRRTEENR") key = Formats.VfrRouteCoordinateField(row.Split("//",2)[0].Split(';').Select(f => f.Trim()).ToArray(),section) == 2 ? "VFRRTEENR" : "VFRROUTE";
        if (!Hints.TryGetValue(key, out var hint) && !Hints.TryGetValue("ext:" + ext, out hint)) return null;
        return new(hint.Fields, hint.Format, hint.Example, Math.Clamp(prefix.Count(c => c == ';'), 0, Math.Max(0, hint.Fields.Count - 1)));
    }
}
