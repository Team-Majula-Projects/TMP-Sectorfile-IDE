using System.Text.Json;
using System.Text.Json.Serialization;

namespace TmpSectorEditor.Core;

// Sector readers ignore these comments. Keep the recipe in the sector itself so
// editing also works after save/reopen, without a companion project database.
public sealed record ObjectParameters
{
    public string Kind { get; init; } = "Circle";
    public GeoPoint Anchor { get; init; }
    public bool Tfl { get; init; }
    public string Color { get; init; } = "APRON";
    public double Radius { get; init; } = 100;
    public double Width { get; init; } = 100;
    public double Height { get; init; } = 100;
    public double Rotation { get; init; }
    public double Start { get; init; }
    public double End { get; init; } = 360;
    public bool Dashed { get; init; }
    public int Count { get; init; } = 24;
    public double Dash { get; init; } = 10;
    public double Gap { get; init; } = 5;
    public List<GeoPoint> Points { get; init; } = [];
    public string Text { get; init; } = "";
    public string PointFormat { get; init; } = ".fix";
    public string Airport { get; init; } = "";
    public string ReferencePoint { get; init; } = "";
    public string ProcedureFormat { get; init; } = "";
    public string ProcedureName { get; init; } = "";
    public string Runways { get; init; } = "";
    public SmoothProcedureOptions? SmoothRoute { get; init; }
    public double Variation { get; init; }
    public double Leg { get; init; } = Figures.DefaultHoldingLeg;
    public bool RightTurns { get; init; } = true;
    public bool Arrow { get; init; } = true;
    public int? ArrowCount { get; init; }
    [JsonIgnore] public int EffectiveArrowCount => ArrowCount ?? (Arrow ? 1 : 0);
    public RunwayMarkingOptions? Marking { get; init; }
    const string Marker = "// @parameters-v1 ";
    static readonly JsonSerializerOptions Json = new() { IgnoreReadOnlyProperties = true };
    [JsonIgnore] public bool IsProcedureHolding => Kind == "Holding" && ProcedureFormat is ".sid" or ".str";
    [JsonIgnore] public string Extension => IsProcedureHolding || Kind == "SmoothProcedure" ? ProcedureFormat : Kind == "Point" ? PointFormat : Tfl ? ".tfl" : ".geo";

    public static string Attach(string drawing,ObjectParameters parameters)
        => Marker + JsonSerializer.Serialize(parameters,Json) + "\n" + string.Join("\n",drawing.Replace("\r\n","\n").Split('\n').Where(line => !line.TrimStart().StartsWith(Marker,StringComparison.Ordinal)));

    public string Drawing()
    {
        if (!Anchor.IsValid || Math.Abs(Anchor.Lat) > 85 || !double.IsFinite(Rotation)) throw new FormatException("Figure is outside map bounds.");
        if (string.IsNullOrWhiteSpace(Color) || Color.Any(character => character is ';' or '\r' or '\n') || Color.Contains("//",StringComparison.Ordinal)) throw new FormatException("Unknown colour: " + Color);
        string value;
        if (Kind is "Circle" or "Rectangle")
        {
            var points = Kind == "Circle" ? Figures.Circle(Anchor,Radius,Start,End).Select(point => Coordinates.Rotate(point,Anchor,Rotation)).ToList() : Figures.Rectangle(Anchor,Width,Height,Rotation);
            bool closed = Kind == "Rectangle" || Math.Abs((End - Start) % 360) < 1e-9;
            value = Dashed ? Figures.DashedOutline(points,Count,Tfl,Color,closed) : Geometry.Serialize(points,Tfl,Color,closed);
            var center = Kind == "Circle" ? Anchor : new GeoPoint(points.Average(point => point.Lon),points.Average(point => point.Lat));
            value = FigureCenters.Annotate(value,Extension,Kind.ToLowerInvariant(),center);
        }
        else if (Kind is "DashedLine" or "Line" or "Polygon")
        {
            if (Points.Count < (Kind == "Polygon" ? 3 : 2) || Points.Count > 20000 || Points.Any(point => !point.IsValid || Math.Abs(point.Lat) > 85)) throw new FormatException(Kind == "Polygon" ? "Add at least three vertices." : "Add at least two vertices.");
            value = Kind == "DashedLine" ? Figures.DashedLine(Points,Dash,Gap,Tfl,Color) : Geometry.Serialize(Points,Tfl,Color,Kind == "Polygon");
        }
        else if (Kind == "Holding") value = IsProcedureHolding ? HoldingProcedure.Drawing(this) : ProcedureFormat.Length > 0 ? throw new FormatException("The figure format must match the current file.") : Figures.HoldingDrawing(Anchor,Rotation,Variation,Leg,Radius,RightTurns,EffectiveArrowCount,Dashed,Dash,Gap,Tfl,Color);
        else if (Kind == "SmoothProcedure") value = SmoothProcedure.Drawing(this);
        else if (Kind == "Marking") value = RunwayMarkings.Drawing(Anchor,Rotation,Marking ?? throw new FormatException("Invalid runway marking dimensions."),Tfl,Color);
        else if (Kind == "Text") value = Figures.Text(Text,Anchor,Height,Tfl,Color,Rotation);
        else if (Kind == "Point")
        {
            if (PointFormat is not (".fix" or ".gts" or ".txi") || string.IsNullOrWhiteSpace(Text) || Text.Any(character => character is ';' or '\r' or '\n') || Text.Contains("//",StringComparison.Ordinal)) throw new FormatException("Use Latin letters, digits, _ or -.");
            if (PointFormat != ".fix" && (Airport.Length != 4 || !Airport.All(char.IsAsciiLetterOrDigit))) throw new FormatException("ICAO must contain four Latin letters or digits.");
            value = PointFormat == ".fix" ? $"{Text};{Anchor.Pair};0;0;\n" : $"{Text};{Airport.ToUpperInvariant()};{Anchor.Pair};\n";
        }
        else if (Kind == "LaunchLabel")
        {
            value = Figures.LaunchPoint(Anchor,Text,Radius,Color,Rotation).TextGeo;
        }
        else throw new FormatException("Unknown figure type.");
        return Attach(value,this);
    }

    static List<Vertex> Vertices(string text,string extension) => Geometry.Parse(text,"figure" + extension).SelectMany(shape => shape.Vertices).DistinctBy(vertex => vertex.Offset).OrderBy(vertex => vertex.Offset).ToList();

    public static ObjectParameters? Read(string body,string extension,out bool changedVertices)
    {
        changedVertices = false;
        string? line = body.Replace("\r\n","\n").Split('\n').FirstOrDefault(row => row.TrimStart().StartsWith(Marker,StringComparison.Ordinal));
        if (line == null) return Infer(body,extension);
        try
        {
            var p = JsonSerializer.Deserialize<ObjectParameters>(line.TrimStart()[Marker.Length..],Json);
            if (p == null || p.Kind is not ("Circle" or "Rectangle" or "DashedLine" or "Line" or "Polygon" or "Holding" or "SmoothProcedure" or "Marking" or "Text" or "LaunchLabel" or "Point")) return null;
            if (p.IsProcedureHolding)
            {
                // Native header names/runways can be edited in the text editor.
                // Keep those edits when regenerating the holding or its label.
                var header = Geometry.Rows(body).Select(row => row.Text.Split("//",2)[0].Split(';',StringSplitOptions.TrimEntries)).FirstOrDefault(Formats.IsProcedureHeader);
                if (header != null) p = p with { Airport = header[0],Runways = header[1],ProcedureName = header[2] };
            }
            string comparable = p.Kind is "SmoothProcedure" or "Holding" && p.Extension is ".sid" or ".str" ? ProcedureTrack.RepairLegacyLabels(body,out _) : body;
            var before = Vertices(p.Drawing(),p.Extension); var after = Vertices(comparable,p.Extension);
            if (before.Count != after.Count || before.Count == 0) { changedVertices = true; return p; }
            if (before.Select(v => v.Point).SequenceEqual(after.Select(v => v.Point))) return p;
            if (p.Kind == "SmoothProcedure") { changedVertices = true; return p; }
            if (p.Kind == "Point" && after.Count == 1) return p with { Anchor = after[0].Point };
            if (before.Count < 2) { changedVertices = true; return p; }
            // Recover the affine change from the actual geometry, including map
            // move/rotate/scale. Check every vertex before trusting the recipe.
            var a = before[0].Point; var targetA = after[0].Point;
            double f = Coordinates.Factor(a.Lat);
            double Length(GeoPoint point) => Math.Pow((point.Lon - a.Lon) * f,2) + Math.Pow(point.Lat - a.Lat,2);
            int bi = Enumerable.Range(1,before.Count - 1).MaxBy(i => Length(before[i].Point));
            var b = before[bi].Point; var targetB = after[bi].Point;
            double bx = b.Lon - a.Lon, by = b.Lat - a.Lat;
            double Cross(GeoPoint point) => bx * (point.Lat - a.Lat) - by * (point.Lon - a.Lon);
            int ci = Enumerable.Range(0,before.Count).MaxBy(i => Math.Abs(Cross(before[i].Point)));
            var c = before[ci].Point; var targetC = after[ci].Point; double area = Cross(c);
            GeoPoint Map(GeoPoint point)
            {
                double x = point.Lon - a.Lon, y = point.Lat - a.Lat;
                if (Math.Abs(area) > 1e-16)
                {
                    double u = (x * (c.Lat - a.Lat) - y * (c.Lon - a.Lon)) / area, v = (bx * y - by * x) / area;
                    return new(targetA.Lon + u * (targetB.Lon - targetA.Lon) + v * (targetC.Lon - targetA.Lon),targetA.Lat + u * (targetB.Lat - targetA.Lat) + v * (targetC.Lat - targetA.Lat));
                }
                double tx = (targetB.Lon - targetA.Lon) * f, ty = targetB.Lat - targetA.Lat;
                double denominator = bx * bx * f * f + by * by;
                if (denominator < 1e-22) return point;
                double cos = (bx * f * tx + by * ty) / denominator, sin = (by * tx - bx * f * ty) / denominator;
                return new(targetA.Lon + (x * f * cos + y * sin) / f,targetA.Lat + y * cos - x * f * sin);
            }
            if (before.Where((vertex,i) => Coordinates.BearingDistance(Map(vertex.Point),after[i].Point).Distance > .15).Any()) { changedVertices = true; return p; }
            var anchor = Map(p.Anchor); var north = Map(new(p.Anchor.Lon,p.Anchor.Lat + 1 / Coordinates.Unit));
            var east = Map(new(p.Anchor.Lon + 1 / (Coordinates.Unit * Coordinates.Factor(p.Anchor.Lat)),p.Anchor.Lat));
            double scale = (Coordinates.BearingDistance(anchor,north).Distance + Coordinates.BearingDistance(anchor,east).Distance) / 2;
            double angle = Math.Atan2((north.Lon - anchor.Lon) * Coordinates.Factor(anchor.Lat),north.Lat - anchor.Lat) * 180 / Math.PI;
            if (!double.IsFinite(scale) || scale < .000001) { changedVertices = true; return p; }
            return p with { Anchor = anchor,Rotation = p.Rotation + angle,Radius = p.Radius * scale,Width = p.Width * scale,Height = p.Height * scale,Leg = p.Leg * scale,Dash = p.Dash * scale,Gap = p.Gap * scale,Points = p.Points.Select(Map).ToList(),Marking = p.Marking is {} m ? m with { Length = m.Length * scale,Width = m.Width * scale,Stroke = m.Stroke * scale,Gap = m.Gap * scale } : null };
        }
        catch (Exception error) when (error is JsonException or FormatException or ArgumentException or InvalidOperationException or OverflowException or NullReferenceException) { return null; }
    }

    static ObjectParameters? Infer(string body,string extension)
    {
        var shapes = Geometry.Parse(body,"figure" + extension); var points = shapes.SelectMany(shape => shape.Vertices).DistinctBy(vertex => vertex.Point).Select(vertex => vertex.Point).ToList();
        if (points.Count < 2) return null;
        bool tfl = shapes[0].Polygon;
        string color = tfl ? shapes[0].Fill.Trim('<','>') : shapes[0].Outline;
        var centers = FigureCenters.Find(body,shapes); bool dashed = body.Contains("// Dashed figure",StringComparison.Ordinal);
        if (centers.Count == 1)
        {
            var center = centers[0]; var radii = points.Select(point => Coordinates.BearingDistance(center,point).Distance).ToArray();
            if (points.Count >= 8 && radii.Max() - radii.Min() < Math.Max(.15,radii.Average() * .003))
            {
                double first = Coordinates.BearingDistance(center,points[0]).Bearing,last = Coordinates.BearingDistance(center,points[^1]).Bearing;
                double sweep = ((last - first) % 360 + 360) % 360;
                bool full = dashed || sweep >= 350 || shapes[^1].Vertices[^1].Point == shapes[0].Vertices[0].Point;
                return new() { Kind = "Circle",Anchor = center,Radius = radii.Average(),Start = full ? 0 : first,End = full ? 360 : first + sweep,Tfl = tfl,Color = color,Dashed = dashed,Count = Math.Max(1,body.Split("// Dash ").Length - 1) };
            }
            if (dashed && body.Contains("@figure-center rectangle",StringComparison.Ordinal))
            {
                double f = Coordinates.Factor(center.Lat), dx = (points[1].Lon - points[0].Lon) * f, dy = points[1].Lat - points[0].Lat, length = Math.Sqrt(dx * dx + dy * dy);
                if (length > 1e-10)
                {
                    double x = dx / length,y = dy / length;
                    var local = points.Select(point => (X: ((point.Lon - center.Lon) * f * x + (point.Lat - center.Lat) * y) * Coordinates.Unit,Y: (-(point.Lon - center.Lon) * f * y + (point.Lat - center.Lat) * x) * Coordinates.Unit)).ToArray();
                    double w = local.Max(point => Math.Abs(point.X)),h = local.Max(point => Math.Abs(point.Y));
                    if (w > .01 && h > .01 && local.All(point => Math.Min(Math.Abs(Math.Abs(point.X) - w),Math.Abs(Math.Abs(point.Y) - h)) < .15))
                        return new() { Kind = "Rectangle",Anchor = new(center.Lon + (-w * x + h * y) / (Coordinates.Unit * f),center.Lat + (-w * y - h * x) / Coordinates.Unit),Width = w * 2,Height = h * 2,Rotation = -Math.Atan2(y,x) * 180 / Math.PI,Tfl = tfl,Color = color,Dashed = true,Count = Math.Max(1,body.Split("// Dash ").Length - 1) };
                }
            }
            if (points.Count == 4 && !dashed)
            {
                var anchor = points[0]; double dx = (points[1].Lon - anchor.Lon) * Coordinates.Factor(anchor.Lat), dy = points[1].Lat - anchor.Lat;
                // Reverse clockwise legacy corner order to keep positive sizes.
                if (dx * (points[2].Lat - anchor.Lat) - dy * (points[2].Lon - anchor.Lon) * Coordinates.Factor(anchor.Lat) < 0) points = [points[0],points[3],points[2],points[1]];
                dx = (points[1].Lon - anchor.Lon) * Coordinates.Factor(anchor.Lat); dy = points[1].Lat - anchor.Lat;
                return new() { Kind = "Rectangle",Anchor = anchor,Width = Math.Sqrt(dx * dx + dy * dy) * Coordinates.Unit,Height = Coordinates.BearingDistance(points[1],points[2]).Distance,Rotation = -Math.Atan2(dy,dx) * 180 / Math.PI,Tfl = tfl,Color = color };
            }
        }
        if (body.Contains("// Dashed line",StringComparison.Ordinal) && shapes.All(shape => shape.Vertices.Count == 2) && shapes.Count > 1)
        {
            var a = shapes[0].Vertices[0].Point; var b = shapes[^1].Vertices[^1].Point;
            double bearing = Coordinates.BearingDistance(a,b).Bearing;
            if (points.Skip(1).All(point => Math.Abs(Math.IEEERemainder(Coordinates.BearingDistance(a,point).Bearing - bearing,360)) < .2))
                return new() { Kind = "DashedLine",Points = [a,b],Anchor = a,Dash = Coordinates.BearingDistance(shapes[0].Vertices[0].Point,shapes[0].Vertices[1].Point).Distance,Gap = Coordinates.BearingDistance(shapes[0].Vertices[1].Point,shapes[1].Vertices[0].Point).Distance,Tfl = tfl,Color = color };
        }
        return null;
    }
}
