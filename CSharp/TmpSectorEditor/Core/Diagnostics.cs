using System.Text.RegularExpressions;
using System.Text;

namespace TmpSectorEditor.Core;

public sealed record Problem(int Line, int Column, int Length, string Message, bool Warning = false);

public static class Diagnostics
{
    public const string MissingSemicolon = "A data row must end with a semicolon";
    public static (string Text, int[] Offsets) FixMissingSemicolons(string text, IEnumerable<Problem> issues)
    {
        var lines = issues.Where(p => !p.Warning && p.Message == MissingSemicolon).Select(p => p.Line).ToHashSet();
        if (lines.Count == 0) return (text,[]);
        var insertions = new List<int>();
        foreach (var row in Geometry.Rows(text))
        {
            if (!lines.Contains(row.Number)) continue;
            int comment = row.Text.IndexOf("//",StringComparison.Ordinal);
            var data = row.Text.AsSpan(0,comment < 0 ? row.Text.Length : comment).TrimEnd();
            if (data.Length == 0 || data[^1] == ';' || data.TrimStart().StartsWith(";")) continue;
            insertions.Add(row.Offset + data.Length);
        }
        if (insertions.Count == 0) return (text,[]);
        var output = new StringBuilder(text.Length + insertions.Count); int copied = 0;
        foreach (int offset in insertions) { output.Append(text.AsSpan(copied,offset - copied)); output.Append(';'); copied = offset; }
        output.Append(text.AsSpan(copied)); return (output.ToString(),insertions.ToArray());
    }
    public static List<Problem> Check(string path, string text, SectorProject? project = null, CancellationToken cancellationToken = default)
    {
        var result = new List<Problem>(); var known = Formats.StandardColors.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (project != null) known.UnionWith(project.Colors.Keys);
        if (Formats.Discouraged(path)) result.Add(new(1, 0, 1, Formats.FormatWarning, true));
        string section = "", ext = Formats.Ext(path); var sections = new Dictionary<string, int>();
        int polygonLine = 0, polygonCount = 0;
        void Report(int line, int column, int length, string message) => result.Add(new(line, Math.Max(0, column), Math.Max(1, length), message));
        void FinishPolygon() { if (polygonLine > 0 && polygonCount < 2) Report(polygonLine, 0, 1, "A polygon requires at least two vertices"); }
        foreach (var (row, _, _) in Geometry.Rows(text))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string line = row.Split("//", 2)[0].Trim(); if (line.StartsWith('[')) section = IscSections.TryHeader(row,out string headerName,out _,out _) ? headerName : line.Trim('[', ']').ToUpperInvariant();
            else if ((ext == ".def" || section == "DEFINE") && line.Contains(';')) known.Add(line.Split(';')[0].Trim('<', '>'));
        }
        section = "";
        foreach (var (row, number, offset) in Geometry.Rows(text))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string line = row.Split("//", 2)[0], stripped = line.Trim();
            if (stripped.Length == 0 || stripped.StartsWith(';')) continue;
            if (stripped.StartsWith('['))
            {
                FinishPolygon(); polygonLine = polygonCount = 0;
                if (!IscSections.TryHeader(row,out string name,out int column,out int length))
                { Report(number, 0, line.Length, "Invalid section header"); section = stripped.Trim('[', ']').ToUpperInvariant(); continue; }
                section = name;
                if (sections.TryGetValue(section, out var first)) Report(number, column, length, $"Duplicate section [{section}]; first declared on line {first}");
                else sections[section] = number;
                continue;
            }
            string effective = ext == ".isc" ? Formats.Sections.GetValueOrDefault(section, "") : ext;
            var fields = Regex.Matches(line, @"([^;]*)(?:;|$)").Cast<Match>().Select(m => m.Groups[1]).ToList();
            if (fields.Count > 0 && fields[^1].Length == 0) fields.RemoveAt(fields.Count - 1);
            var f = fields.Select(g => g.Value.Trim()).ToArray(); if (f.Length == 0) continue;
            if (Formats.IsRunwayRecord(effective,f)) effective = ".rw";
            if (effective is ".sid" or ".str" && !stripped.StartsWith("//",StringComparison.Ordinal) && f.Length > 2 && !Formats.IsProcedureHeader(f) && f[2].Contains("<br>",StringComparison.OrdinalIgnoreCase) && !f[2].Equals("<br>",StringComparison.OrdinalIgnoreCase))
                Report(number,fields[2].Index,fields[2].Length,"Path break <br> must be separate from waypoint information.");
            bool fileReference = Formats.IsFileReference(path,line);
            bool header = Formats.Polygon.Contains(effective) && f.Length >= 4 && Geometry.Field(line, number, offset, 0, project?.References) == null;
            int[] colorFields = fileReference ? [] : effective == ".def" && f.Length > 1 ? [1] : header ? [1, 3] : Formats.Lines.Contains(effective) && f.Length >= 5 ? [4] : [];
            foreach (int index in colorFields)
            {
                string color = f[index]; var span = fields[index];
                if (Formats.ColorValue(color) == null && !known.Contains(color.Trim('<', '>'))) Report(number, span.Index, span.Length, "Unknown colour: " + color);
                if (header && effective != ".fcl" && Formats.ColorValue(color) == null && !Regex.IsMatch(color, @"^<[A-Za-z_][A-Za-z0-9_.-]*>$")) Report(number, span.Index, span.Length, "Named polygon colour must use angle brackets, for example <BUILDING>");
            }
            if (fileReference)
            {
                if (f.Length < 2 || f[1].Length == 0) Report(number, 0, line.Length, "A file name is required after F;");
                else if (project?.ResolveReference(path, f[1].Trim('"')) == null && !File.Exists(Path.Combine(Path.GetDirectoryName(path) ?? ".", f[1].Trim('"')))) Report(number, fields[1].Index, fields[1].Length, "File not found: " + f[1]);
                continue;
            }
            int[] offsets = [];
            if (Formats.PointFields.TryGetValue(effective, out var pointOffset)) offsets = [pointOffset];
            else if (Formats.Tracks.Contains(effective))
            {
                if (f[0].ToUpperInvariant() is "T" or "L") offsets = [Geometry.Field(line, number, offset, 2, project?.References) != null ? 2 : 1];
                else Report(number, 0, line.Length, "Expected T; for a track or L; for a label");
            }
            else if (Formats.Polygon.Contains(effective))
            {
                if (header)
                {
                    FinishPolygon(); polygonLine = number; polygonCount = 0;
                    if (!double.TryParse(f[2], Coordinates.Invariant, out double width) || width < 0) Report(number, fields[2].Index, fields[2].Length, "Stroke width must be a non-negative number");
                }
                else { offsets = [0]; polygonCount += Geometry.Field(line,number,offset,0,project?.References) != null ? 1 : Coordinates.Pairs(line).Count; if (polygonLine == 0) Report(number, 0, line.Length, "A polygon header is required before its vertices"); }
            }
            else if (Formats.Lines.Contains(effective) && f[0] != "STATIC") offsets = f.Length >= 4 ? [0, 2] : [0];
            else if (effective == ".rw") offsets = [7, 9];
            else if (effective is ".sid" or ".str") offsets = Formats.IsProcedureHeader(f) ? [3] : [0];
            else if (effective == ".vrt") offsets = [Formats.VfrRouteCoordinateField(f,section)];
            else if (effective == ".hold") offsets = [1];
            if (offsets.Length > 0 && !stripped.EndsWith(';')) Report(number, Math.Max(0, line.TrimEnd().Length - 1), 1, MissingSemicolon);
            foreach (int start in offsets)
                for (int axis = 0; axis < 2; axis++)
                {
                    int index = start + axis; string name = axis == 0 ? "latitude" : "longitude";
                    if (index >= f.Length || f[index].Length == 0) { Report(number, 0, line.Length, "Missing required field: " + name); continue; }
                    string token = f[index];
                    // Known identifiers can contain spaces, hyphens or even look
                    // like DMS text. Match the same catalogue used for rendering.
                    bool knownReference = project?.References.ContainsKey(token) == true;
                    if (!knownReference && Coordinates.IsReferenceToken(token))
                    { if (project != null) Report(number, fields[index].Index, fields[index].Length, "Reference point not found: " + token); continue; }
                    try
                    {
                        var component = Coordinates.ResolveComponent(token,axis == 0,project?.References);
                        if (Math.Abs(component.Value) > (axis == 0 ? 90 : 180) || component.Axis == (axis == 0 ? "lon" : "lat")) throw new FormatException("Latitude and longitude are reversed or out of range");
                    }
                    catch (FormatException e) { Report(number, fields[index].Index, fields[index].Length, char.ToUpper(name[0]) + name[1..] + ": " + e.Message); }
                }
            if (effective is ".apt" or ".ap")
            {
                if (!Regex.IsMatch(f[0], @"^[A-Za-z0-9]{4}$")) Report(number, 0, fields[0].Length, "Airport identifier must contain four letters or digits");
                if (f.Length <= 5 || f[5].Length == 0) Report(number, 0, line.Length, "Airport name is required");
                else if (f[5].Length > 50) Report(number, fields[5].Index, fields[5].Length, "Airport name must not exceed 50 characters");
                foreach (var (index, label) in new[] { (1, "Elevation"), (2, "Transition altitude") })
                    if (f.Length > index && f[index].Length > 0 && !double.TryParse(f[index], Coordinates.Invariant, out _)) Report(number, fields[index].Index, fields[index].Length, label + " must be a number in feet, empty, or 0");
                if (f.Length > 6 && f[6].Length > 0 && f[6] is not "1" and not "2") Report(number, fields[6].Index, fields[6].Length, "Hide flag: use 1 (Hide) or 2 (Show)");
                if (f.Length > 7 && f[7].Length > 0 && (!int.TryParse(f[7], out int flag) || flag is < 0 or > 4)) Report(number, fields[7].Index, fields[7].Length, "Airport type must be between 0 and 4");
            }
            if (effective==".gts" && fields.Count>5)
            {
                foreach(Match slot in Regex.Matches(fields[5].Value,@"\S+"))
                {
                    string value=slot.Value;
                    string? message=Regex.IsMatch(value,@"^(?:[tc]_[A-Za-z0-9]+|d_[A-Za-z0-9]{4}|w_)$",RegexOptions.IgnoreCase)?null:
                        value.StartsWith("d_",StringComparison.OrdinalIgnoreCase)?"Gate departure filter: use d_ followed by a four-character ICAO code.":
                        value.StartsWith("w_",StringComparison.OrdinalIgnoreCase)?"Gate cargo filter must be exactly w_ without a value.":
                        Regex.IsMatch(value,@"^[tc]_",RegexOptions.IgnoreCase)?"Gate aircraft or callsign filter requires letters or digits after the underscore.":
                        "Unknown gate slot filter. Use t_A320, c_OAL, d_LGAV or w_, separated by spaces.";
                    if(message!=null) Report(number,fields[5].Index+slot.Index,slot.Length,message);
                }
            }
        }
        FinishPolygon(); return result.Distinct().ToList();
    }
}
