namespace TmpSectorEditor.Core;

public static partial class Figures
{
    public const int MaximumDashCount = 1000;
    public static List<List<GeoPoint>> CountedDashes(IReadOnlyList<GeoPoint> outline, int count, bool closed = true)
    {
        if (count < 1 || count > MaximumDashCount) throw new FormatException("Dash count must be between 1 and 1000.");
        if (outline.Count < 2 || outline.Any(point => !point.IsValid || Math.Abs(point.Lat) > 85)) throw new FormatException("Figure is outside map bounds.");
        var points = outline.ToList(); if (closed && points[^1] != points[0]) points.Add(points[0]);
        var edges = new List<(GeoPoint A,GeoPoint B,double Bearing,double Start,double Length)>(); double length = 0;
        for (int i = 1; i < points.Count; i++)
        {
            var segment = Coordinates.BearingDistance(points[i - 1],points[i]);
            if (segment.Distance <= 1e-8) continue;
            edges.Add((points[i - 1],points[i],segment.Bearing,length,segment.Distance)); length += segment.Distance;
        }
        if (length < .001) throw new FormatException("Dimensions must be positive.");
        GeoPoint Along((GeoPoint A,GeoPoint B,double Bearing,double Start,double Length) edge,double distance)
        {
            if (distance <= 1e-8) return edge.A; if (distance >= edge.Length - 1e-8) return edge.B;
            double lat = edge.A.Lat * Math.PI / 180, lon = edge.A.Lon * Math.PI / 180, bearing = edge.Bearing * Math.PI / 180, arc = distance / Coordinates.EarthRadius;
            double y = Math.Asin(Math.Sin(lat) * Math.Cos(arc) + Math.Cos(lat) * Math.Sin(arc) * Math.Cos(bearing));
            double x = lon + Math.Atan2(Math.Sin(bearing) * Math.Sin(arc) * Math.Cos(lat),Math.Cos(arc) - Math.Sin(lat) * Math.Sin(y));
            return new(((x * 180 / Math.PI + 540) % 360) - 180,y * 180 / Math.PI);
        }
        var result = new List<List<GeoPoint>>(count); int firstEdge = 0;
        for (int dash = 0; dash < count; dash++)
        {
            double start = dash * length / count, end = (dash + .5) * length / count;
            while (firstEdge < edges.Count - 1 && edges[firstEdge].Start + edges[firstEdge].Length <= start + 1e-8) firstEdge++;
            var stroke = new List<GeoPoint>();
            for (int i = firstEdge; i < edges.Count && edges[i].Start < end - 1e-8; i++)
            {
                var edge = edges[i]; var a = Along(edge,Math.Max(0,start - edge.Start)); var b = Along(edge,Math.Min(edge.Length,end - edge.Start));
                if (stroke.Count == 0) stroke.Add(a); if (stroke[^1] != b) stroke.Add(b);
            }
            if (stroke.Count >= 2) result.Add(stroke);
        }
        return result;
    }
    public static string DashedOutline(IReadOnlyList<GeoPoint> outline, int count, bool tfl, string color, bool closed = true)
    {
        var output = new System.Text.StringBuilder("// Dashed figure\n"); int number = 0;
        const string tooSmall = "Too many dashes for this figure size. Reduce the count or enlarge the figure.";
        var strokes = new List<List<GeoPoint>>();
        foreach (var stroke in CountedDashes(outline,count,closed))
        {
            var rounded = new List<GeoPoint>();
            foreach (var point in stroke) if (rounded.Count == 0 || rounded[^1].Pair != point.Pair) rounded.Add(point);
            if (rounded.Count < 2) throw new FormatException(tooSmall);
            strokes.Add(rounded);
        }
        for (int i = 0; i < strokes.Count - (closed ? 0 : 1); i++) if (strokes[i][^1].Pair == strokes[(i + 1) % strokes.Count][0].Pair) throw new FormatException(tooSmall);
        foreach (var stroke in strokes)
        {
            output.Append("// Dash ").Append(++number).Append('\n');
            // Two-point TFL strokes retain the gap and do not fill corner wedges.
            if (tfl) foreach (var (a,b) in stroke.Zip(stroke.Skip(1))) output.Append(Geometry.Serialize([a,b],true,color));
            else output.Append(Geometry.Serialize(stroke,false,color));
        }
        return output.ToString();
    }
}
