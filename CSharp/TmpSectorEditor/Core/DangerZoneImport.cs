using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TmpSectorEditor.Core;

public sealed record AirspaceArea(string Name, List<List<GeoPoint>> Rings);

public static class DangerZoneImport
{
    public static List<AirspaceArea> Read(string text, string path, IReadOnlyDictionary<string, GeoPoint>? references = null, bool fir = false)
    {
        var result = new List<AirspaceArea>();
        if (Formats.Ext(path) is ".json" or ".geojson")
        {
            using var json = JsonDocument.Parse(text);
            void Geometry(JsonElement item, string name)
            {
                if (item.TryGetProperty("crs", out _)) throw new FormatException("GeoJSON with an explicit CRS requires conversion to WGS-84 first");
                string type = item.GetProperty("type").GetString() ?? "";
                if (type == "FeatureCollection") { foreach (var child in item.GetProperty("features").EnumerateArray()) Geometry(child, name); return; }
                if (type == "Feature")
                {
                    if (item.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
                        foreach (string key in new[] { "designator", "ref", "name", "id" })
                            if (props.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number && !string.IsNullOrWhiteSpace(value.ToString())) { name = value.ToString(); break; }
                    if (item.GetProperty("geometry").ValueKind != JsonValueKind.Null) Geometry(item.GetProperty("geometry"), name);
                    return;
                }
                if (type == "GeometryCollection") { foreach (var child in item.GetProperty("geometries").EnumerateArray()) Geometry(child, name); return; }
                if (type is not "Polygon" and not "MultiPolygon") return;
                void Polygon(JsonElement polygon)
                {
                    var rings = polygon.EnumerateArray().Select(r => r.EnumerateArray().Select(p => new GeoPoint(p[0].GetDouble(), p[1].GetDouble())).ToList()).ToList();
                    Add(name, rings);
                }
                if (type == "Polygon") Polygon(item.GetProperty("coordinates"));
                else foreach (var polygon in item.GetProperty("coordinates").EnumerateArray()) Polygon(polygon);
            }
            Geometry(json.RootElement, Path.GetFileNameWithoutExtension(path));
        }
        else if (fir)
        {
            var shapes = Core.Geometry.Parse(text, path, references).Where(s => s.Role == ".fir" || s.Polygon).ToArray();
            var rows = Core.Geometry.Rows(text).ToArray();
            FormatException? rejectedContour = null;
            foreach (var shape in shapes.Where(s => s.Vertices.Count >= 3))
            {
                var fields = rows[shape.Vertices[0].Line - 1].Text.Split(';');
                string name = shape.Role == ".fir" && fields.Length > 1 ? fields[1].Trim() : Path.GetFileNameWithoutExtension(path);
                var ring = shape.Vertices.Select(v => v.Point).ToList();
                if (shape.Polygon && ring[0] != ring[^1]) ring.Add(ring[0]);
                // FIR files also carry open tracks for neighbouring sectors.
                // A rejected track should not discard a valid closed boundary.
                try { Add(name, [ring]); }
                catch (FormatException error) { rejectedContour ??= error; }
            }
            if (result.Count == 0 && rejectedContour != null) throw rejectedContour;
        }
        else if (Formats.Polygon.Contains(Formats.Ext(path)))
        {
            foreach (var shape in Core.Geometry.Parse(text, path, references).Where(s => s.Polygon && s.Vertices.Count >= 3))
                Add(Path.GetFileNameWithoutExtension(path), [shape.Vertices.Select(v => v.Point).ToList()]);
        }
        else
        {
            string label = Path.GetFileNameWithoutExtension(path); var block = new StringBuilder();
            void Flush()
            {
                if (block.Length == 0) return;
                var shapes = Core.Geometry.Parse(block.ToString(), path, references);
                var segments = shapes.Where(s => s.Vertices.Count >= 2).SelectMany(s => s.Vertices.Zip(s.Vertices.Skip(1), (a, b) => (A: a.Point, B: b.Point))).ToList();
                if (segments.Count > 0)
                {
                    GeoPoint Key(GeoPoint p) => new(Math.Round(p.Lon, 8), Math.Round(p.Lat, 8));
                    var degrees = segments.SelectMany(s => new[] { Key(s.A), Key(s.B) }).GroupBy(p => p);
                    if (degrees.Any(g => g.Count() != 2)) throw new FormatException("Zone contours must be closed and must not branch.");
                    string geo = string.Concat(segments.Select(s => s.A.Pair + ";" + s.B.Pair + ";DANGER;\n"));
                    foreach (var shape in Core.Geometry.Parse(Conversion.GeoToTfl(geo, "DANGER"), "zones.tfl")) Add(label, [shape.Vertices.Select(v => v.Point).ToList()]);
                }
                block.Clear();
            }
            foreach (var (row, _, _) in Core.Geometry.Rows(text))
            {
                string line = row.Trim();
                if (line.StartsWith("//"))
                {
                    // Standard Aurora special-area comments carry the zone identifier.
                    var match = Regex.Match(line, @"^//\s*(?:SPECIAL\s+AREA\s+)?(.+?)\s*(?:-\s*)?(START|END)\s*$", RegexOptions.IgnoreCase);
                    if (match.Success) { Flush(); if (match.Groups[2].Value.Equals("START", StringComparison.OrdinalIgnoreCase)) label = match.Groups[1].Value.Trim().TrimEnd('-').Trim(); }
                    else if (block.Length == 0 && line.Length > 2 && !line.StartsWith("// @object")) label = line[2..].Trim();
                    continue;
                }
                if (line.Length == 0) { Flush(); continue; }
                block.AppendLine(row);
            }
            Flush();
        }
        if (result.Count == 0) throw new FormatException("No closed area contours found in the selected file.");
        return result;

        void Add(string name, List<List<GeoPoint>> rings)
        {
            foreach (var ring in rings)
            {
                if (ring.Any(p => !p.IsValid || Math.Abs(p.Lat) > 85) || ring.Distinct().Count() < 3) throw new FormatException("Invalid area boundary coordinates.");
                if (fir && Coordinates.BearingDistance(ring[0], ring[^1]).Distance > 50) throw new FormatException("FIR boundary must be closed. Select a complete FIR contour.");
                if (ring[0] == ring[^1]) ring.RemoveAt(ring.Count - 1);
            }
            if (rings.Count > 0) result.Add(new(string.IsNullOrWhiteSpace(name) ? "ZONE " + (result.Count + 1) : name.Replace('\r', ' ').Replace('\n', ' '), rings));
        }
    }

    static double X(double lon, double origin) => ((lon - origin + 540) % 360) - 180;
    public static bool Contains(AirspaceArea area, GeoPoint point)
    {
        bool inside = false;
        foreach (var ring in area.Rings)
        {
            double origin = ring[0].Lon, px = X(point.Lon, origin);
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                double ax = X(ring[j].Lon, origin) - px, ay = ring[j].Lat - point.Lat, bx = X(ring[i].Lon, origin) - px, by = ring[i].Lat - point.Lat;
                double cross = ax * by - ay * bx;
                if (Math.Abs(cross) < 1e-10 && Math.Min(ax, bx) <= 0 && Math.Max(ax, bx) >= 0 && Math.Min(ay, by) <= 0 && Math.Max(ay, by) >= 0) return true;
                if ((ay > 0) != (by > 0) && ax + (bx - ax) * -ay / (by - ay) > 0) inside = !inside;
            }
        }
        return inside;
    }
    static IEnumerable<(GeoPoint A, GeoPoint B)> Edges(AirspaceArea area) => area.Rings.SelectMany(r => r.Zip(r.Skip(1).Append(r[0]), (a, b) => (a, b)));
    public static double DistanceToBoundary(AirspaceArea area,GeoPoint point)
    {
        double result=double.PositiveInfinity,scale=Coordinates.Unit*Coordinates.Factor(point.Lat);
        foreach(var (a,b) in Edges(area))
        {
            double ax=X(a.Lon,point.Lon)*scale,ay=(a.Lat-point.Lat)*Coordinates.Unit;
            double bx=ax+X(b.Lon,a.Lon)*scale,by=(b.Lat-point.Lat)*Coordinates.Unit;
            double dx=bx-ax,dy=by-ay,length=dx*dx+dy*dy;
            double t=length>0?Math.Clamp(-(ax*dx+ay*dy)/length,0,1):0;
            result=Math.Min(result,Math.Sqrt(Math.Pow(ax+t*dx,2)+Math.Pow(ay+t*dy,2)));
        }
        return result;
    }
    static double? Crossing(GeoPoint a, GeoPoint b, GeoPoint c, GeoPoint d)
    {
        double bx = X(b.Lon, a.Lon), by = b.Lat - a.Lat, cx = X(c.Lon, a.Lon), cy = c.Lat - a.Lat, dx = X(d.Lon, a.Lon) - cx, dy = d.Lat - c.Lat;
        double denominator = bx * dy - by * dx;
        if (Math.Abs(denominator) < 1e-14) return null;
        double t = (cx * dy - cy * dx) / denominator, u = (cx * by - cy * bx) / denominator;
        return t >= -1e-10 && t <= 1 + 1e-10 && u >= -1e-10 && u <= 1 + 1e-10 ? Math.Clamp(t, 0, 1) : null;
    }
    public static bool Matches(AirspaceArea zone, AirspaceArea fir, bool fullyInside)
    {
        var outer = fir.Rings[0]; var points = zone.Rings[0]; double origin = outer[0].Lon;
        if (points.Max(p => p.Lat) < outer.Min(p => p.Lat) || points.Min(p => p.Lat) > outer.Max(p => p.Lat) ||
            points.Max(p => X(p.Lon, origin)) < outer.Min(p => X(p.Lon, origin)) || points.Min(p => X(p.Lon, origin)) > outer.Max(p => X(p.Lon, origin))) return false;
        var boundary = Edges(fir).ToArray();
        if (!fullyInside)
            return zone.Rings.SelectMany(r => r).Any(p => Contains(fir, p)) || fir.Rings.SelectMany(r => r).Any(p => Contains(zone, p)) || Edges(zone).Any(e => boundary.Any(f => Crossing(e.A, e.B, f.A, f.B).HasValue));
        if (!zone.Rings.SelectMany(r => r).All(p => Contains(fir, p))) return false;
        foreach (var (a, b) in Edges(zone))
        {
            var cuts = boundary.Select(e => Crossing(a, b, e.A, e.B)).Where(t => t.HasValue).Select(t => t!.Value).Append(0).Append(1).Distinct().Order().ToArray();
            for (int i = 1; i < cuts.Length; i++)
            {
                double t = (cuts[i - 1] + cuts[i]) / 2;
                var middle = new GeoPoint(((a.Lon + X(b.Lon, a.Lon) * t + 540) % 360) - 180, a.Lat + (b.Lat - a.Lat) * t);
                if (!Contains(fir, middle)) return false;
            }
        }
        // A zone surrounding an FIR hole is not fully contained.
        return !fir.Rings.Skip(1).Any(r => Contains(zone, r[0]));
    }
    public static List<List<GeoPoint>> ClipSegment(AirspaceArea boundary, GeoPoint a, GeoPoint b)
    {
        var cuts = Edges(boundary).Select(e => Crossing(a,b,e.A,e.B)).Where(t => t.HasValue).Select(t => t!.Value).Append(0).Append(1).Distinct().Order().ToArray();
        GeoPoint At(double t) => new(((a.Lon+X(b.Lon,a.Lon)*t+540)%360)-180,a.Lat+(b.Lat-a.Lat)*t);
        var result = new List<List<GeoPoint>>();
        for(int i=1;i<cuts.Length;i++)
            if(cuts[i]-cuts[i-1]>1e-10 && Contains(boundary,At((cuts[i]+cuts[i-1])/2))) result.Add([At(cuts[i-1]),At(cuts[i])]);
        return result;
    }
    public static GeoPoint LabelPosition(AirspaceArea zone, AirspaceArea fir)
    {
        var outer = zone.Rings[0]; double origin = outer[0].Lon;
        double minY = outer.Min(p => p.Lat), maxY = outer.Max(p => p.Lat), best = -1; GeoPoint chosen = outer[0];
        for (int row = 1; row < 40; row++)
        {
            double y = minY + (maxY - minY) * row / 40;
            var cuts = Edges(zone).Concat(Edges(fir)).Where(e => (e.A.Lat > y) != (e.B.Lat > y)).Select(e => X(e.A.Lon, origin) + X(e.B.Lon, e.A.Lon) * (y - e.A.Lat) / (e.B.Lat - e.A.Lat)).Order().ToArray();
            for (int i = 1; i < cuts.Length; i++)
            {
                var point = new GeoPoint(((origin + (cuts[i - 1] + cuts[i]) / 2 + 540) % 360) - 180, y);
                double score = (cuts[i] - cuts[i - 1]) * Math.Min(row, 40 - row);
                if (score > best && Contains(zone, point) && Contains(fir, point)) { best = score; chosen = point; }
            }
        }
        return chosen;
    }
    public static string Drawing(IEnumerable<AirspaceArea> zones, AirspaceArea fir, bool fullyInside, double textHeight, string color, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(textHeight) || textHeight <= 0 || Formats.IsHex(color) || string.IsNullOrWhiteSpace(color)) throw new FormatException("Choose a named GEO colour and positive text height.");
        var output = new StringBuilder();
        foreach (var zone in zones.Where(z => Matches(z, fir, fullyInside)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var geometry = new StringBuilder("// " + zone.Name + "\n");
            foreach (var ring in zone.Rings) geometry.Append(Core.Geometry.Serialize(ring, false, color, true));
            var anchor = LabelPosition(zone, fir);
            string label = Figures.Text(zone.Name, anchor, textHeight, false, color, parameters: false);
            var vertices = Core.Geometry.Parse(label, "label.geo").SelectMany(s => s.Vertices).DistinctBy(v => v.Offset).ToArray();
            if (vertices.Length > 0)
            {
                double centerX = (vertices.Min(v => v.Point.Lon) + vertices.Max(v => v.Point.Lon)) / 2, centerY = (vertices.Min(v => v.Point.Lat) + vertices.Max(v => v.Point.Lat)) / 2;
                label = Core.Geometry.ReplaceVertices(label, vertices.Select(v => (v, new GeoPoint(v.Point.Lon + anchor.Lon - centerX, v.Point.Lat + anchor.Lat - centerY))));
            }
            geometry.Append(label); output.Append(Core.Geometry.WrapObject(geometry.ToString()));
        }
        return output.ToString();
    }
}
