using System.Text.Json;
using System.Text.RegularExpressions;

namespace TmpSectorEditor.Core;

public static class Conversion
{
    public static List<GeoPoint> ParseInput(string input)
    {
        var result = new List<GeoPoint>(); string text = input.Trim().Replace('Е', 'E').Replace('е', 'E').Replace('Н', 'N').Replace('−', '-');
        void Add(double lon, double lat) { var p = new GeoPoint(lon, lat); if (!p.IsValid) throw new FormatException("Coordinate outside latitude/longitude bounds"); result.Add(p); }
        void ReadCoordinates(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Array) throw new FormatException("Invalid GeoJSON coordinates");
            var items = element.EnumerateArray().ToArray();
            if (items.Length >= 2 && items[0].ValueKind == JsonValueKind.Number && items[1].ValueKind == JsonValueKind.Number) Add(items[0].GetDouble(), items[1].GetDouble());
            else foreach (var item in items) ReadCoordinates(item);
        }
        void ReadGeometry(JsonElement item)
        {
            if (item.ValueKind == JsonValueKind.Array) { ReadCoordinates(item); return; }
            if (item.ValueKind != JsonValueKind.Object) throw new FormatException("Invalid GeoJSON geometry");
            if (item.TryGetProperty("crs", out _)) throw new FormatException("GeoJSON with an explicit CRS requires conversion to WGS-84 first");
            string type = item.GetProperty("type").GetString() ?? "";
            if (type == "FeatureCollection") foreach (var child in item.GetProperty("features").EnumerateArray()) ReadGeometry(child);
            else if (type == "Feature") ReadGeometry(item.GetProperty("geometry"));
            else if (type == "GeometryCollection") foreach (var child in item.GetProperty("geometries").EnumerateArray()) ReadGeometry(child);
            else ReadCoordinates(item.GetProperty("coordinates"));
        }
        if (text.StartsWith('{') || text.StartsWith('['))
        { try { using var json = JsonDocument.Parse(text); ReadGeometry(json.RootElement); } catch (JsonException e) { throw new FormatException("Invalid GeoJSON", e); } }
        else if (Regex.IsMatch(text, @"^(POINT|LINESTRING|POLYGON|MULTIPOINT|MULTILINESTRING|MULTIPOLYGON)\s*\(", RegexOptions.IgnoreCase))
        {
            foreach (Match pair in Regex.Matches(text, @"([+-]?\d+(?:\.\d+)?)\s+([+-]?\d+(?:\.\d+)?)(?=\s*[,\)])")) Add(Coordinates.Numeric(pair.Groups[1].Value), Coordinates.Numeric(pair.Groups[2].Value));
        }
        else foreach (var (row, number, _) in Geometry.Rows(text))
        {
            if (string.IsNullOrWhiteSpace(row) || row.TrimStart().StartsWith("//") || Regex.IsMatch(row, @"^\s*(lat(?:itude)?|широта)\s*[,;\t]\s*(lon(?:gitude)?|долгота)\s*$", RegexOptions.IgnoreCase)) continue;
            var pairs = Coordinates.Pairs(row,extendedHemispheres:true); if (pairs.Count == 0) throw new FormatException($"Line {number}: no valid coordinate pair");
            // Plain coordinate rows have no metadata fields. Do not silently
            // discard unparsed DMS numbers or an unsupported hemisphere suffix.
            // Structured sector records retain their existing field extraction.
            int limit = row.IndexOf("//",StringComparison.Ordinal); if (limit < 0) limit = row.Length;
            int contentEnd = limit; while (contentEnd > 0 && (char.IsWhiteSpace(row[contentEnd - 1]) || row[contentEnd - 1] == ';')) contentEnd--;
            if (row.AsSpan(0,contentEnd).Count(';') <= 1)
            {
                int span = 0;
                for (int i = 0; i < limit; i++)
                {
                    if (span < pairs.Count && i == pairs[span].Column) { i += pairs[span].Length - 1; span++; continue; }
                    if (char.IsDigit(row[i])) throw new FormatException($"Line {number}: incomplete coordinate pair or unrecognized numeric data");
                }
            }
            foreach (var pair in pairs) Add(pair.Point.Lon, pair.Point.Lat);
        }
        if (result.Count == 0) throw new FormatException("Enter at least one coordinate pair"); return result;
    }
    public static string ConvertCoordinates(string text, bool pz90 = false, double height = 0)
    {
        if (!double.IsFinite(height)) throw new FormatException("Height must be finite");
        return string.Join('\n', ParseInput(text).Select(p => (pz90 ? Pz90ToWgs84(p, height) : p).Pair + ";")) + "\n";
    }
    public static string ConvertCoordinates(string text,string sourceSystem,double height = 0)
    {
        if (!double.IsFinite(height)) throw new FormatException("Height must be finite");
        var system = CoordinateSystems.Get(sourceSystem);
        return string.Join('\n',ParseInput(text).Select(point => CoordinateSystems.ToWgs84(point,system,height).Pair + ";")) + "\n";
    }
    public static (double X, double Y, double Z) ToCartesian(GeoPoint point, double height, double a, double rf)
    {
        double f = 1 / rf, e2 = f * (2 - f), lon = point.Lon * Math.PI / 180, lat = point.Lat * Math.PI / 180;
        double n = a / Math.Sqrt(1 - e2 * Math.Pow(Math.Sin(lat), 2));
        return ((n + height) * Math.Cos(lat) * Math.Cos(lon), (n + height) * Math.Cos(lat) * Math.Sin(lon), (n * (1 - e2) + height) * Math.Sin(lat));
    }
    public static GeoPoint FromCartesian(double x, double y, double z, double a, double rf)
    {
        double f = 1 / rf, e2 = f * (2 - f), p = Math.Sqrt(x * x + y * y), lat = Math.Atan2(z, p * (1 - e2));
        for (int i = 0; i < 20; i++) { double n = a / Math.Sqrt(1 - e2 * Math.Pow(Math.Sin(lat), 2)); double next = Math.Atan2(z + e2 * n * Math.Sin(lat), p); if (Math.Abs(next - lat) < 1e-14) { lat = next; break; } lat = next; }
        return new(Math.Atan2(y, x) * 180 / Math.PI, lat * 180 / Math.PI);
    }
    public static GeoPoint Pz90ToWgs84(GeoPoint point, double height = 0)
    {
        var (x, y, z) = ToCartesian(point, height, 6378136, 298.25784);
        double rx = -.00230 * Math.PI / 648000, ry = .00354 * Math.PI / 648000, rz = -.00421 * Math.PI / 648000, scale = 1 - .008e-6;
        double[,] rows = { { scale, scale * rz, -scale * ry, x + .013 }, { -scale * rz, scale, scale * rx, y - .106 }, { scale * ry, -scale * rx, scale, z - .022 } };
        for (int i = 0; i < 3; i++)
        {
            double d = rows[i, i]; for (int j = 0; j < 4; j++) rows[i, j] /= d;
            for (int k = 0; k < 3; k++) if (k != i) { double factor = rows[k, i]; for (int j = 0; j < 4; j++) rows[k, j] -= factor * rows[i, j]; }
        }
        return FromCartesian(rows[0, 3], rows[1, 3], rows[2, 3], 6378137, 298.257223563);
    }
    public static string TflToGeo(string text)
    {
        var output = new List<string>(); var vertices = new List<GeoPoint>(); string color = "APRON";
        void Flush()
        {
            if (vertices.Count == 0) return;
            if (vertices.Count > 1 && vertices[0] == vertices[^1]) vertices.RemoveAt(vertices.Count - 1);
            if (vertices.Distinct().Count() < 3) throw new FormatException("A TFL polygon needs at least three distinct vertices");
            output.Add("// Converted polygon\n" + Geometry.Serialize(vertices, false, color, true)); vertices.Clear();
        }
        foreach (var (row, number, _) in Geometry.Rows(text))
        {
            string line = row.Split("//", 2)[0].Trim(); if (line.Length == 0) continue;
            var f = line.TrimEnd(';').Split(';'); var pairs = Coordinates.Pairs(line);
            if (f.Length >= 4 && pairs.Count == 0) { Flush(); color = (string.IsNullOrWhiteSpace(f[3]) ? f[1] : f[3]).Trim().Trim('<', '>'); continue; }
            if (pairs.Count != 1) throw new FormatException($"Line {number}: expected a TFL header or one coordinate pair");
            vertices.Add(pairs[0].Point);
        }
        Flush(); if (output.Count == 0) throw new FormatException("Enter TFL polygons"); return string.Concat(output);
    }
    public static string GeoToTfl(string text, string defaultColor = "APRON")
    {
        var output = new List<string>(); var segments = new List<(GeoPoint A, GeoPoint B)>(); string currentColor = defaultColor;
        GeoPoint Round(GeoPoint p) => new(Math.Round(p.Lon, 10), Math.Round(p.Lat, 10));
        void Flush()
        {
            if (segments.Count == 0) return;
            var adjacency = new Dictionary<GeoPoint, List<int>>();
            for (int i = 0; i < segments.Count; i++) foreach (var p in new[] { segments[i].A, segments[i].B }) { if (!adjacency.ContainsKey(p)) adjacency[p] = []; adjacency[p].Add(i); }
            if (adjacency.Values.Any(edges => edges.Count > 2)) throw new FormatException("Branching GEO lines cannot form a polygon");
            var unused = Enumerable.Range(0, segments.Count).ToHashSet();
            while (unused.Count > 0)
            {
                int first = unused.Min(); var component = new HashSet<int>(); var pending = new Stack<int>(); pending.Push(first);
                while (pending.TryPop(out int edge)) if (component.Add(edge)) foreach (var p in new[] { segments[edge].A, segments[edge].B }) foreach (int neighbour in adjacency[p]) if (!component.Contains(neighbour)) pending.Push(neighbour);
                var endpoints = adjacency.Where(item => item.Value.Count == 1 && component.Contains(item.Value[0])).Select(item => item.Key).ToArray();
                GeoPoint point = endpoints.Length > 0 ? endpoints[0] : segments[first].A;
                var chain = new List<GeoPoint> { point }; var remaining = component.ToHashSet();
                while (remaining.Count > 0)
                {
                    int edge = adjacency[point].FirstOrDefault(remaining.Contains, -1);
                    if (edge < 0) throw new FormatException("Disconnected polygon chain");
                    remaining.Remove(edge); var s = segments[edge]; point = s.A == point ? s.B : s.A; chain.Add(point);
                }
                unused.ExceptWith(component); if (chain[0] == chain[^1]) chain.RemoveAt(chain.Count - 1);
                if (chain.Distinct().Count() < 3) throw new FormatException("A TFL polygon needs at least three distinct vertices");
                output.Add(Geometry.Serialize(chain, true, currentColor));
            }
            segments.Clear();
        }
        foreach (var (row, number, _) in Geometry.Rows(text))
        {
            if (row.TrimStart().StartsWith("//")) { Flush(); continue; }
            string line = row.Split("//", 2)[0].Trim(); if (line.Length == 0) continue;
            var f = line.Split(';'); var a = Geometry.Field(line, number, 0, 0, null); var b = Geometry.Field(line, number, 0, 2, null);
            if (a == null || b == null) throw new FormatException($"Line {number}: expected two coordinate pairs");
            string color = f.Length > 4 && f[4].Trim().Length > 0 ? f[4].Trim() : defaultColor;
            if (color != currentColor) Flush(); currentColor = color;
            var first = Round(a.Point); var last = Round(b.Point); if (first == last) throw new FormatException($"Line {number}: zero-length segment");
            segments.Add((first, last));
        }
        Flush(); if (output.Count == 0) throw new FormatException("Enter GEO segments"); return string.Concat(output);
    }
}
