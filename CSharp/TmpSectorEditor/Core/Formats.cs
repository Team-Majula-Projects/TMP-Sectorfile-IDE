using System.Text.Json;
using System.Text.RegularExpressions;

namespace TmpSectorEditor.Core;

public static class Formats
{
    public static readonly HashSet<string> Extensions;
    public static readonly Dictionary<string, string> Modes, Sections, NamedColors, SchemeRoles;
    public static readonly Dictionary<string, int> PointFields;
    public static readonly HashSet<string> Polygon = [".tfl", ".plf", ".fcl"];
    public static readonly HashSet<string> Tracks = [".fir", ".artcc", ".hartcc", ".lartcc", ".airspace", ".hairspace", ".lairspace", ".awy", ".awh", ".awl", ".hairway", ".lairway", ".mva"];
    public static readonly HashSet<string> Routes = [".sid", ".str", ".vrt", ".hold"];
    public static string? FigureFormat(string? path) => Polygon.Contains(Ext(path)) ? ".tfl" : Lines.Contains(Ext(path)) ? ".geo" : null;
    static readonly Regex procedureRunways = new(@"^\d{1,2}\s*[LRC]?(?:\s*:\s*\d{1,2}\s*[LRC]?)*$",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    public static bool IsProcedureHeader(IReadOnlyList<string> fields) => fields.Count >= 5 && fields[0].Length == 4 &&
        fields[0].All(char.IsAsciiLetterOrDigit) && procedureRunways.IsMatch(fields[1]);
    public static int VfrRouteCoordinateField(IReadOnlyList<string> fields, string section = "")
    {
        if (section == "VFRRTEENR") return 2;
        if (section == "VFRROUTE") return 1;
        // Bare VRT supports Group;Lat;Lon and Route;Group;Lat;Lon.
        // A group name such as Route1 does not add another coordinate prefix.
        return fields.Count > 3 && fields[3].Length > 0 && !int.TryParse(fields[0],out _) && int.TryParse(fields[1],out _) ? 2 : 1;
    }
    public static readonly HashSet<string> Lines = [".geo", ".rwy", ".txo", ".txc", ".stp", ".apr", ".pier", ".bld", ".danger", ".restrict", ".restricted", ".prohibit", ".prohibited"];
    public static readonly string[] StandardColors = ["AIRPORT", "APRON", "BUILDING", "COAST", "DANGER", "PIER", "PROHIBIT", "RESTRICT", "RUNWAY", "STOPBAR", "TAXI_CENTER", "TAXIWAY"];
    static Formats()
    {
        using var file = JsonDocument.Parse(AppResources.ReadText("formats.json"));
        var root = file.RootElement;
        Extensions = root.GetProperty("extensions").EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> Read(string key) => root.GetProperty(key).EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!, StringComparer.OrdinalIgnoreCase);
        Modes = Read("modes"); Sections = Read("sections"); NamedColors = Read("namedColors"); SchemeRoles = Read("schemeRoles");
        PointFields = root.GetProperty("pointFields").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetInt32(), StringComparer.OrdinalIgnoreCase);
    }
    public static string Ext(string? path) => Path.GetExtension(path ?? "").ToLowerInvariant();
    public static bool IsRunwayFile(string extension) => extension is ".rw" or ".rwy";
    public static bool IsRunwayRecord(string extension,IReadOnlyList<string> fields)
        // RWY also contains legacy GEO outlines, which have no runway header.
        => extension == ".rw" || extension == ".rwy" && fields.Count >= 7 &&
            fields[0].Length == 4 && fields[0].All(char.IsAsciiLetterOrDigit);
    public static bool SupportsFileReferences(string? path) => path != null && Path.GetExtension(path.AsSpan()).Equals(".isc",StringComparison.OrdinalIgnoreCase);
    public static bool IsFileReference(string? path, ReadOnlySpan<char> row)
    {
        if (!SupportsFileReferences(path)) return false;
        int comment = row.IndexOf("//"); if (comment >= 0) row = row[..comment];
        row = row.Trim();
        if (!row.StartsWith("F;",StringComparison.OrdinalIgnoreCase)) return false;
        int separator = row[2..].IndexOf(';');
        if (separator < 0) return true;
        foreach (char character in row[(separator + 3)..])
            if (character != ';' && !char.IsWhiteSpace(character)) return false;
        return true;
    }
    public static string DefaultMode(string path) => Modes.GetValueOrDefault(Ext(path), "auto");
    public static bool Discouraged(string path) => Ext(path) is ".plf" or ".txt";
    public const string FormatWarning = "PLF and TXT formats are not recommended. Use a supported sector format such as TFL or GEO.";
    public static bool IsHex(string value) => Regex.IsMatch(value.Trim('<', '>'), @"^(?:#[\da-f]+|\$[\da-f]+|0x[\da-f]+)$", RegexOptions.IgnoreCase);
    public static string? ColorValue(string input)
    {
        var value = input.Trim().Trim('<', '>');
        if (value.StartsWith("cl", StringComparison.OrdinalIgnoreCase))
        {
            if (NamedColors.TryGetValue(value[2..], out var known)) return "#" + known;
            var color = Color.FromName(value[2..]); return color.IsKnownColor ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : null;
        }
        if (Regex.IsMatch(value, @"^#[\da-f]{3}$", RegexOptions.IgnoreCase)) return "#" + string.Concat(value[1..].Select(c => new string(c, 2)));
        if (Regex.IsMatch(value, @"^#[\da-f]{6}(?:[\da-f]{2})?$", RegexOptions.IgnoreCase)) return "#" + value[^6..];
        if (Regex.IsMatch(value, @"^0x[\da-f]{6}$", RegexOptions.IgnoreCase)) return "#" + value[2..];
        if (Regex.IsMatch(value, @"^\$[\da-f]{6}(?:[\da-f]{2})?$", RegexOptions.IgnoreCase))
        {
            string rgb = value[^6..];
            return "#" + (value.StartsWith("$FF", StringComparison.OrdinalIgnoreCase) && value.Length == 9 ? rgb : rgb[4..6] + rgb[2..4] + rgb[..2]);
        }
        if (value.StartsWith('%') || value.AsSpan().Count(',') == 2)
        {
            var parts = value.StartsWith('%') ? value[1..].Split(':').Select(x => x.Trim().TrimStart('%')).ToArray() : value.Split(',').Select(x => x.Trim()).ToArray();
            if (parts.Length == 3 && parts.All(p => byte.TryParse(p, out _))) return "#" + string.Concat(parts.Select(p => byte.Parse(p).ToString("X2")));
        }
        return null;
    }
    public static Color ResolveColor(string token, IReadOnlyDictionary<string, string> colors, string fallback = "#65d6c2")
    {
        string? value = ColorValue(token) ?? colors.GetValueOrDefault(token.Trim('<', '>').ToUpperInvariant());
        try { return ColorTranslator.FromHtml(value ?? fallback); } catch { return ColorTranslator.FromHtml(fallback); }
    }
}

public sealed class Shape
{
    public string PointName { get; set; } = "";
    public List<WaypointLabel> WaypointLabels { get; } = [];
    public MapRoute? Route { get; set; }
    public List<Vertex> Vertices { get; } = [];
    public bool Polygon { get; set; }
    public string Fill { get; set; } = "";
    public string Outline { get; set; } = "";
    public float Width { get; set; } = 1;
    public bool TranslucentFill { get; set; }
    public string Label { get; set; } = "";
    public float FontSize { get; set; } = 10;
    public string Role { get; set; } = "";
}

public sealed record WaypointLabel(Vertex Vertex,string Text);

public sealed record ObjectRange(string Id, int Start, int End, int FirstLine, int LastLine);

public static class Geometry
{
    public static List<ObjectRange> Objects(string text)
    {
        var result = new List<ObjectRange>(); (string Id, int Offset, int Line)? start = null;
        foreach (var row in Rows(text))
        {
            if (row.Text.StartsWith("// @object begin ")) start = (row.Text.Split(' ')[^1].Trim(), row.Offset, row.Number);
            else if (start is { } s && row.Text.TrimEnd() == "// @object end " + s.Id)
            { result.Add(new(s.Id, s.Offset, Math.Min(text.Length, row.Offset + row.Text.Length + 1), s.Line, row.Number)); start = null; }
        }
        return result;
    }
    public static IEnumerable<(string Text, int Number, int Offset)> Rows(string text)
    {
        int number = 1, offset = 0;
        while (offset <= text.Length)
        {
            int end = text.IndexOf('\n', offset); if (end < 0) end = text.Length;
            int contentEnd = end; while (contentEnd > offset && text[contentEnd - 1] == '\r') contentEnd--;
            yield return (text[offset..contentEnd], number++, offset);
            if (end == text.Length) yield break;
            offset = end + 1;
        }
    }
    public static Vertex? Field(string row, int number, int offset, int field, IReadOnlyDictionary<string, GeoPoint>? references)
    {
        int limit = row.IndexOf("//", StringComparison.Ordinal); if (limit < 0) limit = row.Length;
        int startField = 0;
        for (int i = 0; i < field; i++)
        { int separator = row.IndexOf(';', startField, limit - startField); if (separator < 0) return null; startField = separator + 1; }
        int aEnd = row.IndexOf(';', startField, limit - startField); if (aEnd < 0) return null;
        int bStart = aEnd + 1, bEnd = row.IndexOf(';', bStart, limit - bStart); if (bEnd < 0) bEnd = limit;
        var a = row.AsSpan(startField, aEnd - startField); var b = row.AsSpan(bStart, bEnd - bStart);
        try
        {
            Component Parse(string value, bool latitude) => Coordinates.ResolveComponent(value,latitude,references);
            var lat = Parse(a.ToString(), true); var lon = Parse(b.ToString(), false); var point = new GeoPoint(lon.Value, lat.Value);
            if (!point.IsValid || lat.Axis == "lon" || lon.Axis == "lat") return null;
            int start = startField + a.Length - a.TrimStart().Length;
            int end = bStart + b.TrimEnd().Length;
            return new(point, number, start, end - start, offset + start, row[start..end]);
        }
        catch (FormatException) { return null; }
    }

    public static List<Shape> Parse(string text, string path, IReadOnlyDictionary<string, GeoPoint>? references = null, string mode = "auto", CancellationToken cancellationToken = default)
    {
        if (mode == "none") return [];
        var result = new List<Shape>(); string ext = Formats.Ext(path), section = "", lastGroup = "";
        Shape? block = null; bool polygonSection = false; string effective = ext;
        MapRoute? procedure = null;
        var routes = new Dictionary<string,MapRoute>(StringComparer.Ordinal);
        var declarations = new Dictionary<string,int>(StringComparer.Ordinal);
        MapRoute Route(string name,string category,string airport = "",string runways = "",string group = "",GeoPoint? label = null,int type = 0,bool declaration = false)
        {
            string key = JsonSerializer.Serialize(new[] { category,airport,runways,name,group }).ToUpperInvariant();
            if (declaration) { int occurrence = declarations.GetValueOrDefault(key); declarations[key] = occurrence + 1; key += "|" + occurrence; }
            if (!routes.TryGetValue(key,out var route)) routes[key] = route = new(key,name,category,airport,runways,group,label,type);
            return route;
        }
        void AddPoint(Vertex? point, string caption = "") { if (point != null) { var s = new Shape { Label = caption, Role = effective }; s.Vertices.Add(point); result.Add(s); } }
        string WaypointCaption(string[] fields,int field,string information = "")
        {
            if (references == null) return information;
            string referenceName = "";
            for (int i = field; i < Math.Min(fields.Length,field + 2); i++)
            {
                string token = fields[i];
                if (!references.TryGetValue(token,out var reference)) continue;
                bool latitude = i == field;
                var component = Coordinates.ResolveComponent(token,latitude,references);
                if (component.Axis != null || component.Value != (latitude ? reference.Lat : reference.Lon)) continue;
                if (referenceName.Length == 0) referenceName = token;
                else if (!referenceName.Equals(token,StringComparison.OrdinalIgnoreCase)) referenceName += " / " + token;
            }
            bool alreadyNamed = information.StartsWith(referenceName,StringComparison.OrdinalIgnoreCase) && (information.Length == referenceName.Length || referenceName.Length < information.Length && !char.IsLetterOrDigit(information[referenceName.Length]));
            return referenceName.Length == 0 || alreadyNamed ? information : information.Length == 0 ? referenceName : referenceName + "\n" + information;
        }
        foreach (var (row, number, offset) in Rows(text))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stripped = row.Trim();
            if (stripped.Length == 0) { if (block is not { Polygon: true }) block = null; continue; }
            if (stripped.StartsWith("//") || stripped.StartsWith(';')) { if (Formats.Lines.Contains(effective) && block is not { Polygon: true }) block = null; continue; }
            if (stripped.StartsWith('['))
            {
                section = IscSections.TryHeader(row,out string name,out _,out _) ? name : stripped.Trim('[', ']', ' ').ToUpperInvariant(); block = null; lastGroup = ""; procedure = null;
                effective = ext == ".isc" ? Formats.Sections.GetValueOrDefault(section, "") : ext;
                polygonSection = section is "FILLCOLOR" or "POLYGONS" or "POLYGON" or "REGIONS"; continue;
            }
            if (effective == "" || Formats.Modes.GetValueOrDefault(effective) == "none") continue;
            var f = row.Split("//", 2)[0].Split(';').Select(x => x.Trim()).ToArray();
            if (Formats.IsFileReference(path,row)) continue;
            Vertex? Get(int index) => Field(row, number, offset, index, references);
            if (Formats.PointFields.TryGetValue(effective, out int pointField))
            {
                string caption = effective is ".gts" or ".txi" ? f[0] : pointField == 3 && f.Length > 5 ? f[0] + " — " + f[5] : "";
                int before = result.Count; AddPoint(Get(pointField), caption);
                if (result.Count > before) result[^1].PointName = f[0];
                continue;
            }
            if (Formats.IsRunwayRecord(effective,f))
            {
                block = null;
                var s = new Shape { Role = ".rw" }; if (Get(7) is { } a) s.Vertices.Add(a); if (Get(9) is { } b) s.Vertices.Add(b);
                if (s.Vertices.Count > 0) result.Add(s); continue;
            }
            if (Formats.Tracks.Contains(effective))
            {
                if (f[0].Equals("L", StringComparison.OrdinalIgnoreCase))
                { int before = result.Count; AddPoint(Get(2), f.Length > 1 ? f[1] : ""); if (result.Count > before) { if (MapRoute.IsAirway(effective)) result[^1].Route = Route(f[1],effective == ".awy" ? "Airway" : effective is ".awh" or ".hairway" ? "High airway" : "Low airway"); if (f.Length > 4 && float.TryParse(f[4], out var size)) result[^1].FontSize = Math.Clamp(size, 7, 48); } continue; }
                if (!f[0].Equals("T", StringComparison.OrdinalIgnoreCase)) { block = null; continue; }
                var v = Get(2); int coordinateField = 2;
                if (v == null) { v = Get(1); coordinateField = 1; }
                if (v == null) { block = null; continue; }
                string group = f.Length > 1 ? f[1] : "";
                if (block == null || group != lastGroup) { block = new() { Role = effective, Route = MapRoute.IsAirway(effective) ? Route(group,effective == ".awy" ? "Airway" : effective is ".awh" or ".hairway" ? "High airway" : "Low airway") : null }; result.Add(block); }
                block.Vertices.Add(v);
                if (MapRoute.IsAirway(effective) && WaypointCaption(f,coordinateField) is { Length: > 0 } caption) block.WaypointLabels.Add(new(v,caption));
                lastGroup = group; continue;
            }
            if (Formats.Routes.Contains(effective))
            {
                // Airport/runway/label declarations delimit procedures. Looking
                // them up as coordinates can turn UWKE;03 into airport-latitude/3E.
                if (effective is ".sid" or ".str" && Formats.IsProcedureHeader(f))
                {
                    int type = f.Length > 5 && int.TryParse(f[5],out int value) ? value : 0;
                    procedure = Route(f[2],effective == ".sid" ? "SID" : "STAR",f[0],f[1],label:Get(3)?.Point,type:type,declaration:true);
                    block = null; lastGroup = ""; continue;
                }
                int field = effective is ".sid" or ".str" ? 0 : effective == ".hold" ? 1 : Formats.VfrRouteCoordinateField(f,section);
                var v = Get(field); if (v == null) { block = null; continue; }
                string group = string.Join(';', f.Take(field));
                var route = effective is ".sid" or ".str" ? procedure : Route(f[0],effective == ".hold" ? "Holding" : field == 2 ? "VFR ENR" : "VFR",group:field == 2 ? f[1] : "");
                bool pathBreak = f.Length > field + 2 && f[field + 2].Equals("<br>",StringComparison.OrdinalIgnoreCase);
                if (block == null || group != lastGroup || pathBreak) { block = new() { Role = effective, Route = route }; result.Add(block); }
                block.Vertices.Add(v);
                string information = effective is ".sid" or ".str" && f.Length > 2 && !pathBreak ? f[2].Replace(':','\n') : "";
                string label = WaypointCaption(f,field,information);
                if (label.Length > 0) block.WaypointLabels.Add(new(v,label));
                lastGroup = group; continue;
            }
            // Identify polygon declarations from their fields before scanning
            // coordinates: comma-separated RGB is not a coordinate sequence.
            bool header = f.Length >= 4 && (Formats.Polygon.Contains(effective) || polygonSection || f[0].Equals("STATIC", StringComparison.OrdinalIgnoreCase)) && Get(0) == null;
            if (header)
            {
                float strokeWidth = float.TryParse(f[2],Coordinates.Invariant,out var width) && float.IsFinite(width) ? Math.Clamp(width,0,10) : 1;
                block = new Shape { Polygon = !Formats.Lines.Contains(effective), Fill = f[1], Outline = f[3], Role = effective, Width = strokeWidth };
                block.TranslucentFill = effective == ".fcl" && f.Length > 4 && f[4] == "1";
                result.Add(block); continue;
            }
            List<Vertex> points;
            if (Formats.Polygon.Contains(effective) || polygonSection)
            { points = Get(0) is {} vertex ? [vertex] : []; }
            else if (Formats.Lines.Contains(effective))
            {
                points = new(2); if (Get(0) is {} first) points.Add(first); if (Get(2) is {} second) points.Add(second);
                if (points.Count == 0) points = Coordinates.Pairs(row, number, offset);
            }
            else points = Coordinates.Pairs(row, number, offset);
            if (points.Count == 0) continue;
            if (block != null && (block.Polygon || points.Count == 1 && Formats.Lines.Contains(effective))) block.Vertices.AddRange(points);
            else
            {
                var s = new Shape { Role = effective, Outline = Formats.Lines.Contains(effective) && f.Length > 4 ? f[4] : "" };
                s.Vertices.AddRange(points); result.Add(s);
                if (Formats.Lines.Contains(effective)) block = points.Count == 1 ? s : null;
            }
        }
        result.RemoveAll(s => s.Vertices.Count == 0);
        if (mode == "auto" && Formats.Modes.TryGetValue(ext, out string? defaultMode)) mode = defaultMode;
        if (mode == "none") return [];
        if (mode == "points") return result.SelectMany(s => s.Vertices.Select(v => { var p = new Shape { Label = s.Label, PointName = s.PointName, Role = s.Role, Outline = s.Outline, Route = s.Route }; p.Vertices.Add(v); p.WaypointLabels.AddRange(s.WaypointLabels.Where(label => label.Vertex.Offset == v.Offset)); return p; })).ToList();
        if (mode == "polygon" && !Formats.Polygon.Contains(ext))
        {
            var grouped = GroupRows(result, text, true); return grouped;
        }
        if (mode == "lines" && !Formats.Lines.Contains(ext) && !Formats.Tracks.Contains(ext) && !Formats.Routes.Contains(ext))
        {
            return GroupRows(result, text, false);
        }
        return result;
    }

    static List<Shape> GroupRows(List<Shape> input, string text, bool polygon)
    {
        var rows = text.Split('\n'); var result = new List<Shape>(); Shape? chain = null; int lastLine = 0;
        foreach (var s in input)
        {
            int line = s.Vertices[0].Line;
            bool gap = lastLine > 0 && Enumerable.Range(lastLine, Math.Max(0, line - lastLine - 1)).Any(i => i < rows.Length && (string.IsNullOrWhiteSpace(rows[i]) || rows[i].TrimStart().StartsWith('[')));
            if (gap) chain = null;
            if (s.Vertices.Count > 1)
            {
                bool join = polygon && !Formats.Routes.Contains(s.Role) && chain != null && chain.Role == s.Role && chain.Outline == s.Outline && chain.Width == s.Width && chain.Vertices[^1].Point == s.Vertices[0].Point;
                if (join) { chain!.Vertices.AddRange(s.Vertices.Skip(1)); chain.WaypointLabels.AddRange(s.WaypointLabels); }
                else { s.Polygon = polygon; if (polygon && s.Fill.Length == 0) s.Fill = s.Outline; result.Add(s); chain = s; }
            }
            else
            {
                if (chain == null || Formats.Routes.Contains(s.Role) || chain.Role != s.Role || chain.Outline != s.Outline)
                    { chain = new() { Role = s.Role, Polygon = polygon, Outline = s.Outline, Fill = polygon ? s.Outline : s.Fill, Width = s.Width, Label = s.Label, PointName = s.PointName, Route = s.Route }; result.Add(chain); }
                chain.Vertices.AddRange(s.Vertices);
                chain.WaypointLabels.AddRange(s.WaypointLabels);
                if (s.PointName.Length > 0 && s.Vertices.Count == 1)
                {
                    chain.WaypointLabels.Add(new(s.Vertices[0],s.Label.Length > 0 ? s.Label : s.PointName));
                    chain.PointName = chain.Label = "";
                }
            }
            lastLine = s.Vertices[^1].Line;
        }
        return result;
    }

    public static string Serialize(IEnumerable<GeoPoint> input, bool polygon, string color = "APRON", bool closed = false)
    {
        var points = input.ToList(); if (points.Count == 0) return "";
        string token = Formats.ColorValue(color) != null ? color : "<" + color.Trim('<', '>') + ">";
        if (polygon) return $"// Drawn polygon\nSTATIC;{token};1;{token};\n" + string.Join('\n', points.Select(p => p.Pair + ";")) + "\n";
        if (closed && points[^1] != points[0]) points.Add(points[0]);
        return "//\n" + string.Join('\n', points.Zip(points.Skip(1), (a, b) => a.Pair + ";" + b.Pair + ";" + color.Trim('<', '>') + ";")) + "\n";
    }
    public static string WrapObject(string value) { string id = Guid.NewGuid().ToString("N"); return $"// @object begin {id}\n{value.TrimEnd()}\n// @object end {id}\n"; }
    public static string ReplaceVertices(string text, IEnumerable<(Vertex Vertex, GeoPoint Point)> changes)
    {
        var output = new System.Text.StringBuilder(text.Length); int position = 0;
        foreach (var (vertex, point) in changes.DistinctBy(c => c.Vertex.Offset).OrderBy(c => c.Vertex.Offset))
        {
            if (!point.IsValid || Math.Abs(point.Lat) > 85) throw new FormatException("Figure is outside map bounds.");
            if (vertex.Offset < 0 || vertex.Offset + vertex.Length > text.Length || text.Substring(vertex.Offset, vertex.Length) != vertex.Literal) throw new InvalidOperationException("The coordinate changed; the map was refreshed. Select the point again.");
            output.Append(text, position, vertex.Offset - position); output.Append(point.Pair); position = vertex.Offset + vertex.Length;
        }
        output.Append(text, position, text.Length - position); return output.ToString();
    }
}
