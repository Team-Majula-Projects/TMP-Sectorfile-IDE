using System.Globalization;

namespace TmpSectorEditor.Core;

public static class FigureCenters
{
    const string Marker = "// @figure-center ";
    public static string Annotate(string drawing, string extension, string kind, GeoPoint center)
    {
        var vertices = Geometry.Parse(drawing,"figure" + extension).SelectMany(shape => shape.Vertices).DistinctBy(vertex => vertex.Offset).ToArray();
        if (vertices.Length < 3) return drawing;
        var a = vertices[0].Point; double factor = Coordinates.Factor(center.Lat);
        double Distance(GeoPoint point) => Math.Pow((point.Lon - a.Lon) * factor,2) + Math.Pow(point.Lat - a.Lat,2);
        int bIndex = Enumerable.Range(1,vertices.Length - 1).MaxBy(index => Distance(vertices[index].Point)); var b = vertices[bIndex].Point;
        double Cross(GeoPoint point) => (b.Lon - a.Lon) * (point.Lat - a.Lat) - (b.Lat - a.Lat) * (point.Lon - a.Lon);
        int cIndex = Enumerable.Range(0,vertices.Length).MaxBy(index => Math.Abs(Cross(vertices[index].Point))); var c = vertices[cIndex].Point;
        double area = Cross(c); if (Math.Abs(area) < 1e-18) return drawing;
        double wb = ((center.Lon - a.Lon) * (c.Lat - a.Lat) - (center.Lat - a.Lat) * (c.Lon - a.Lon)) / area;
        double wc = Cross(center) / area;
        // Barycentric weights follow move/rotate/scale of the actual coordinates.
        // A changed vertex count invalidates the annotation after insertion/deletion.
        return string.Create(CultureInfo.InvariantCulture,$"{Marker}{kind} {vertices.Length} {bIndex} {cIndex} {wb:R} {wc:R}\n") + drawing;
    }
    public static List<GeoPoint> Find(string text, IReadOnlyList<Shape> shapes)
    {
        var result = new List<GeoPoint>(); var covered = new HashSet<int>();
        var rows = Geometry.Rows(text).ToArray();
        Vertex[]? allVertices = null;
        int LowerBound(Vertex[] vertices,int offset)
        { int low = 0, high = vertices.Length; while (low < high) { int middle = low + (high - low) / 2; if (vertices[middle].Offset < offset) low = middle + 1; else high = middle; } return low; }
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i]; if (!row.Text.StartsWith(Marker,StringComparison.Ordinal)) continue;
            var fields = row.Text[Marker.Length..].Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 6 || fields[0] is not ("circle" or "rectangle") || !int.TryParse(fields[1],out int count) || !int.TryParse(fields[2],out int bi) || !int.TryParse(fields[3],out int ci) ||
                !double.TryParse(fields[4],NumberStyles.Float,CultureInfo.InvariantCulture,out double wb) || !double.TryParse(fields[5],NumberStyles.Float,CultureInfo.InvariantCulture,out double wc) || !double.IsFinite(wb + wc)) continue;
            int end = text.Length;
            for (int j = i + 1; j < rows.Length; j++)
                if (rows[j].Text.StartsWith(Marker,StringComparison.Ordinal) || rows[j].Text.StartsWith("// @object ",StringComparison.Ordinal)) { end = rows[j].Offset; break; }
            allVertices ??= shapes.SelectMany(shape => shape.Vertices).DistinctBy(vertex => vertex.Offset).OrderBy(vertex => vertex.Offset).ToArray();
            int firstVertex = LowerBound(allVertices,row.Offset + 1), lastVertex = LowerBound(allVertices,end);
            if (lastVertex - firstVertex != count || bi < 0 || ci < 0 || bi >= count || ci >= count || count < 3) continue;
            var a = allVertices[firstVertex].Point; var b = allVertices[firstVertex + bi].Point; var c = allVertices[firstVertex + ci].Point;
            var center = new GeoPoint(a.Lon + wb * (b.Lon - a.Lon) + wc * (c.Lon - a.Lon),a.Lat + wb * (b.Lat - a.Lat) + wc * (c.Lat - a.Lat));
            if (!center.IsValid || Math.Abs(center.Lat) > 85) continue;
            result.Add(center); for (int j = firstVertex; j < lastVertex; j++) covered.Add(allVertices[j].Offset);
        }
        bool Covered(Shape shape) => covered.Contains(shape.Vertices[0].Offset);
        var chain = new List<GeoPoint>(); Shape? previous = null;
        foreach (var shape in shapes)
        {
            if (shape.Vertices.Count == 0 || Covered(shape)) { chain.Clear(); previous = null; continue; }
            var points = shape.Vertices.Select(vertex => vertex.Point).ToList();
            if (shape.Polygon || points.Count > 3 && points[0] == points[^1])
            { if (Recognize(points) is {} center) result.Add(center); chain.Clear(); previous = null; continue; }
            if (points.Count != 2 || !Formats.Lines.Contains(shape.Role)) { chain.Clear(); previous = null; continue; }
            if (previous == null || previous.Outline != shape.Outline || previous.Role != shape.Role || previous.Width != shape.Width ||
                shape.Vertices[0].Line != previous.Vertices[^1].Line + 1 || chain[^1] != points[0]) chain = [points[0]];
            chain.Add(points[1]); previous = shape;
            if (chain.Count > 3 && chain[0] == chain[^1])
            { if (Recognize(chain) is {} center) result.Add(center); chain.Clear(); previous = null; }
        }
        return result;
    }
    public static GeoPoint? Recognize(IReadOnlyList<GeoPoint> input)
    {
        var points = input.Distinct().ToArray(); if (points.Length < 4) return null;
        if (points.Length == 4)
        {
            var center = new GeoPoint(points.Average(point => point.Lon),points.Average(point => point.Lat)); double factor = Coordinates.Factor(center.Lat);
            var a = points[0]; var b = points[1]; var c = points[2]; var d = points[3];
            double ax = (b.Lon - a.Lon) * factor, ay = b.Lat - a.Lat, bx = (c.Lon - b.Lon) * factor, by = c.Lat - b.Lat;
            double length = Math.Sqrt((ax * ax + ay * ay) * (bx * bx + by * by));
            if (length > 1e-18 && Math.Abs(ax * bx + ay * by) < Math.Max(1e-12,length * .005) &&
                Coordinates.BearingDistance(new((a.Lon + c.Lon) / 2,(a.Lat + c.Lat) / 2),new((b.Lon + d.Lon) / 2,(b.Lat + d.Lat) / 2)).Distance < .15) return center;
            return null;
        }
        if (points.Length < 8) return null;
        (double X,double Y,double Z) Unit(GeoPoint point)
        { double lat = point.Lat * Math.PI / 180, lon = point.Lon * Math.PI / 180; return (Math.Cos(lat) * Math.Cos(lon),Math.Cos(lat) * Math.Sin(lon),Math.Sin(lat)); }
        var origin = Unit(points[0]);
        (double X,double Y,double Z) Delta(GeoPoint point) { var p = Unit(point); return (p.X - origin.X,p.Y - origin.Y,p.Z - origin.Z); }
        static (double X,double Y,double Z) Cross((double X,double Y,double Z) a,(double X,double Y,double Z) b) => (a.Y * b.Z - a.Z * b.Y,a.Z * b.X - a.X * b.Z,a.X * b.Y - a.Y * b.X);
        static double Norm((double X,double Y,double Z) p) => p.X * p.X + p.Y * p.Y + p.Z * p.Z;
        var opposite = Delta(points.MaxBy(point => Norm(Delta(point))));
        var normal = points.Select(point => Cross(opposite,Delta(point))).MaxBy(Norm); double norm = Math.Sqrt(Norm(normal)); if (norm < 1e-20) return null;
        double sign = normal.X * origin.X + normal.Y * origin.Y + normal.Z * origin.Z < 0 ? -1 : 1;
        var circleCenter = new GeoPoint(Math.Atan2(normal.Y * sign,normal.X * sign) * 180 / Math.PI,Math.Asin(Math.Clamp(normal.Z / norm * sign,-1,1)) * 180 / Math.PI);
        var radii = points.Select(point => Coordinates.BearingDistance(circleCenter,point).Distance).ToArray(); double radius = radii.Average();
        return radius > .1 && radii.All(value => Math.Abs(value - radius) < Math.Max(.15,radius * .001)) ? circleCenter : null;
    }
}
