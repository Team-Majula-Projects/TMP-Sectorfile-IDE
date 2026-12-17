using System.Text;

namespace TmpSectorEditor.Core;

public sealed record ProcedureWaypoint(string Name,GeoPoint Point,bool Reference = false,bool FlyOver = false,bool RejoinTrack = true);
public sealed record SmoothProcedureOptions
{
    public string Input { get; init; } = "";
    public List<ProcedureWaypoint> Waypoints { get; init; } = [];
    public bool RadiusFromSpeed { get; init; } = true;
    public double SpeedKnots { get; init; } = 180;
    public double BankDegrees { get; init; } = 25;
    public double Radius { get; init; } = 1852;
    public bool FitRadius { get; init; } = true;
    public double Tolerance { get; init; } = 5;
    public int? LabelLeg { get; init; }
    public double LabelPercent { get; init; } = 50;
}
public sealed record ProcedureTurn(int Index,GeoPoint Center,GeoPoint Entry,GeoPoint Exit,double Radius,double Angle,double Setback,bool Adjusted)
{
    public bool FlyOver { get; init; }
    public bool RejoinTrack { get; init; } = true;
    public GeoPoint? RecoveryCenter { get; init; }
    public GeoPoint? Join { get; init; }
}
public sealed record SmoothProcedureResult(List<GeoPoint> Track,List<ProcedureTurn> Turns,double RequestedRadius);

public static partial class SmoothProcedure
{
    const double G = 9.80665,Knots = 1852d / 3600,R = Coordinates.EarthRadius;
    readonly record struct V(double X,double Y,double Z)
    {
        public static V operator +(V a,V b) => new(a.X + b.X,a.Y + b.Y,a.Z + b.Z);
        public static V operator -(V a,V b) => new(a.X - b.X,a.Y - b.Y,a.Z - b.Z);
        public static V operator *(V a,double k) => new(a.X * k,a.Y * k,a.Z * k);
        public double Dot(V b) => X * b.X + Y * b.Y + Z * b.Z;
        public V Cross(V b) => new(Y * b.Z - Z * b.Y,Z * b.X - X * b.Z,X * b.Y - Y * b.X);
        public V Unit() { double n = Math.Sqrt(Dot(this)); if (n < 1e-14) throw new FormatException("Consecutive waypoints must be distinct and non-antipodal."); return this * (1 / n); }
    }
    static V Vector(GeoPoint p) { double lat = p.Lat * Math.PI / 180,lon = p.Lon * Math.PI / 180; return new(Math.Cos(lat) * Math.Cos(lon),Math.Cos(lat) * Math.Sin(lon),Math.Sin(lat)); }
    static GeoPoint Point(V v) { v = v.Unit(); var p = new GeoPoint(Math.Atan2(v.Y,v.X) * 180 / Math.PI,Math.Asin(Math.Clamp(v.Z,-1,1)) * 180 / Math.PI); if (!p.IsValid || Math.Abs(p.Lat) > 85) throw new FormatException("Figure is outside map bounds."); return p; }
    public static double TurnRadius(double speedKnots,double bankDegrees)
    {
        if (!double.IsFinite(speedKnots) || !double.IsFinite(bankDegrees) || speedKnots <= 0 || speedKnots > 2000 || bankDegrees < 1 || bankDegrees > 60) throw new FormatException("Enter a positive TAS and a bank angle from 1 to 60 degrees.");
        return Math.Pow(speedKnots * Knots,2) / (G * Math.Tan(bankDegrees * Math.PI / 180));
    }
    public static double SpeedForRadius(double radius,double bankDegrees) => Math.Sqrt(radius * G * Math.Tan(bankDegrees * Math.PI / 180)) / Knots;
    public static (GeoPoint Start,GeoPoint End) LabelLeg(SmoothProcedureOptions options,SmoothProcedureResult result,int index)
    {
        if (index < 0 || index >= options.Waypoints.Count - 1) throw new FormatException("Select a valid section for the procedure name.");
        return (result.Turns.FirstOrDefault(turn => turn.Index == index)?.Exit ?? options.Waypoints[index].Point,
            result.Turns.FirstOrDefault(turn => turn.Index == index + 1)?.Entry ?? options.Waypoints[index + 1].Point);
    }
    public static int LongestLabelLeg(SmoothProcedureOptions options,SmoothProcedureResult result)
        => Enumerable.Range(0,options.Waypoints.Count - 1).MaxBy(index => { var leg = LabelLeg(options,result,index); return Coordinates.BearingDistance(leg.Start,leg.End).Distance; });
    public static GeoPoint LabelPosition(SmoothProcedureOptions options,SmoothProcedureResult result)
    {
        if (!double.IsFinite(options.LabelPercent) || options.LabelPercent < 0 || options.LabelPercent > 100) throw new FormatException("Name position must be between 0 and 100 percent.");
        var leg = LabelLeg(options,result,options.LabelLeg ?? LongestLabelLeg(options,result));
        if (options.LabelPercent == 0) return leg.Start;
        if (options.LabelPercent == 100) return leg.End;
        var a = Vector(leg.Start); var b = Vector(leg.End); double t = options.LabelPercent / 100,omega = Math.Atan2(Math.Sqrt(a.Cross(b).Dot(a.Cross(b))),Math.Clamp(a.Dot(b),-1,1));
        if (omega < 1e-12) return leg.Start;
        return Point(a * (Math.Sin((1 - t) * omega) / Math.Sin(omega)) + b * (Math.Sin(t * omega) / Math.Sin(omega)));
    }
    public static List<ProcedureWaypoint> Parse(string input,IReadOnlyDictionary<string,GeoPoint> references)
    {
        var result = new List<ProcedureWaypoint>(); int headers = 0;
        foreach (var row in Geometry.Rows(input))
        {
            string line = row.Text.Split("//",2)[0].Trim(); if (line.Length == 0) continue;
            if (line.Contains("<br>",StringComparison.OrdinalIgnoreCase)) throw new FormatException("Enter one continuous path without branch separators.");
            var f = line.Split(';',StringSplitOptions.TrimEntries).ToList(); while (f.Count > 1 && f[^1].Length == 0) f.RemoveAt(f.Count - 1);
            if (Formats.IsProcedureHeader(f)) { if (++headers > 1 || result.Count > 0) throw new FormatException("Enter one continuous path without branch separators."); continue; }
            string name = ""; GeoPoint point; bool reference = false;
            if (f.Count == 1)
            {
                name = f[0]; if (!references.TryGetValue(name,out point)) throw new FormatException("Reference point not found: " + name); reference = true;
            }
            else
            {
                if (f.Count is < 2 or > 3) throw new FormatException("Use a point name, latitude;longitude, or name;latitude;longitude.");
                var vertex = Geometry.Field(line,1,0,0,references);
                if (vertex != null) { point = vertex.Point; name = f.Count == 3 ? f[2] : f[0].Equals(f[1],StringComparison.OrdinalIgnoreCase) && references.TryGetValue(f[0],out var namedPoint) && namedPoint == point ? f[0] : ""; reference = f.Count == 2 && name.Length > 0; }
                else if (f.Count == 3 && Geometry.Field(string.Join(';',f.Skip(1)),1,0,0,references) is {} named) { name = f[0]; point = named.Point; }
                else throw new FormatException("Enter a valid waypoint coordinate pair.");
            }
            if (!point.IsValid || Math.Abs(point.Lat) > 85) throw new FormatException("Figure is outside map bounds.");
            if (name.Any(c => c is ';' or '<' or '>' or '\r' or '\n')) throw new FormatException("Enter a valid waypoint name.");
            result.Add(new(name,point,reference)); if (result.Count > 500) throw new FormatException("Use at most 500 waypoints per procedure.");
        }
        if (result.Count < 2) throw new FormatException("Add at least two waypoints.");
        return result;
    }
    public static SmoothProcedureResult Build(SmoothProcedureOptions options)
    {
        var points = options.Waypoints;
        if (points.Count < 2 || points.Count > 500 || points.Any(p => !p.Point.IsValid || Math.Abs(p.Point.Lat) > 85)) throw new FormatException("Add between 2 and 500 valid waypoints.");
        double requested = options.RadiusFromSpeed ? TurnRadius(options.SpeedKnots,options.BankDegrees) : options.Radius;
        if (!double.IsFinite(requested) || requested <= 0 || requested >= R * Math.PI / 2) throw new FormatException("Invalid turn radius.");
        if (!double.IsFinite(options.Tolerance) || options.Tolerance < .1 || options.Tolerance > 100) throw new FormatException("Curve tolerance must be between 0.1 and 100 metres.");
        var vectors = points.Select(p => Vector(p.Point)).ToArray(); var normals = new V[points.Count - 1]; var lengths = new double[normals.Length];
        for (int i = 0; i < normals.Length; i++)
        {
            lengths[i] = Coordinates.BearingDistance(points[i].Point,points[i + 1].Point).Distance;
            if (lengths[i] < 1 || lengths[i] > R * (Math.PI - .000001)) throw new FormatException("Consecutive waypoints must be distinct and non-antipodal.");
            normals[i] = vectors[i].Cross(vectors[i + 1]).Unit();
        }
        var turns = new List<ProcedureTurn>(); var curves = new Dictionary<int,List<GeoPoint>>(); int curvePoints = 0;
        for (int i = 1; i < points.Count - 1; i++)
        {
            var b = vectors[i]; var n1 = normals[i - 1]; var n2 = normals[i];
            var incoming = n1.Cross(b); var outgoing = n2.Cross(b);
            double angle = Math.Atan2(incoming.Cross(outgoing).Dot(b),Math.Clamp(incoming.Dot(outgoing),-1,1));
            if (Math.Abs(angle) < 1e-7) continue;
            if (Math.Abs(angle) >= 175 * Math.PI / 180) throw new FormatException("A near reversal needs an intermediate waypoint.");
            if (points[i].FlyOver)
            {
                if (!points[i].RejoinTrack)
                {
                    var (directCurve,directTurn) = DirectFlyOverCurve(i,points[i].Point,b,n1,vectors[i + 1],angle,requested,.45 * lengths[i],options.Tolerance,options.FitRadius,points[i].Name);
                    curvePoints += directCurve.Count;
                    if (curvePoints > 20000) throw new FormatException("Too many generated points. Increase curve tolerance or split the route.");
                    curves[i] = directCurve; turns.Add(directTurn);
                    // Subsequent turns must use the actual arriving course,
                    // including a fly-by entry before the next waypoint.
                    var exitVector = Vector(directTurn.Exit);
                    normals[i] = exitVector.Cross(vectors[i + 1]).Unit();
                    lengths[i] = Coordinates.BearingDistance(directTurn.Exit,points[i + 1].Point).Distance;
                    continue;
                }
                double maximumOver = FlyOverMaximum(angle,.45 * lengths[i]);
                bool adjustedOver = requested > maximumOver + .000001;
                if (adjustedOver && !options.FitRadius) throw new FormatException("Turn radius does not fit at point: " + (points[i].Name.Length > 0 ? points[i].Name : (i + 1).ToString()));
                var (curveOver,turnOver) = FlyOverCurve(i,points[i].Point,b,n1,n2,outgoing,angle,Math.Min(requested,maximumOver),options.Tolerance,adjustedOver);
                curvePoints += curveOver.Count;
                if (curvePoints > 20000) throw new FormatException("Too many generated points. Increase curve tolerance or split the route.");
                curves[i] = curveOver; turns.Add(turnOver); continue;
            }
            double tanHalf = Math.Tan(Math.Abs(angle) / 2),limit = .45 * Math.Min(lengths[i - 1],lengths[i]);
            double maximum = Math.Atan(Math.Sin(limit / R) / tanHalf) * R;
            bool adjusted = requested > maximum + .000001;
            if (adjusted && !options.FitRadius) throw new FormatException("Turn radius does not fit at point: " + (points[i].Name.Length > 0 ? points[i].Name : (i + 1).ToString()));
            double radius = Math.Min(requested,maximum),rho = radius / R;
            double k = Math.Sign(angle) * Math.Sin(rho) / (1 + n1.Dot(n2));
            var offset = (n1 + n2) * k; var center = (b * Math.Sqrt(Math.Max(0,1 - offset.Dot(offset))) + offset).Unit();
            var entry = (center - n1 * center.Dot(n1)).Unit(); var exit = (center - n2 * center.Dot(n2)).Unit();
            var u = (entry - center * Math.Cos(rho)).Unit(); var v = center.Cross(u).Unit();
            double sweep = Math.Atan2(exit.Dot(v),exit.Dot(u));
            if (Math.Sign(sweep) != Math.Sign(angle)) sweep += Math.Sign(angle) * Math.PI * 2;
            if (Math.Abs(sweep) > Math.PI + .00001) throw new FormatException("A near reversal needs an intermediate waypoint.");
            double step = Math.Min(5 * Math.PI / 180,2 * Math.Acos(Math.Clamp(1 - options.Tolerance / (R * Math.Sin(rho)),-1,1)));
            int count = Math.Max(2,(int)Math.Ceiling(Math.Abs(sweep) / Math.Max(step,.000001)));
            curvePoints += count + 1; if (curvePoints > 20000) throw new FormatException("Too many generated points. Increase curve tolerance or split the route.");
            var curve = new List<GeoPoint> { Point(entry) };
            for (int j = 1; j < count; j++) { double a = sweep * j / count; curve.Add(Point(center * Math.Cos(rho) + (u * Math.Cos(a) + v * Math.Sin(a)) * Math.Sin(rho))); }
            curve.Add(Point(exit)); curves[i] = curve;
            turns.Add(new(i,Point(center),curve[0],curve[^1],radius,angle * 180 / Math.PI,Coordinates.BearingDistance(points[i].Point,curve[0]).Distance,adjusted));
        }
        var track = new List<GeoPoint> { points[0].Point };
        void Add(GeoPoint point) { if (Coordinates.BearingDistance(track[^1],point).Distance > .001) track.Add(point); if (track.Count > 20000) throw new FormatException("Too many generated points. Increase curve tolerance or split the route."); }
        void LineTo(GeoPoint point)
        {
            var start = track[^1]; var a = Vector(start); var end = Vector(point); double distance = Coordinates.BearingDistance(start,point).Distance,omega = distance / R;
            int count = Math.Max(1,(int)Math.Ceiling(distance / 2000));
            if (count > 20000) throw new FormatException("Too many generated points. Increase curve tolerance or split the route.");
            for (int j = 1; j < count; j++) { double t = (double)j / count; Add(Point(a * (Math.Sin((1 - t) * omega) / Math.Sin(omega)) + end * (Math.Sin(t * omega) / Math.Sin(omega)))); }
            Add(point);
        }
        for (int i = 1; i < points.Count - 1; i++)
        {
            if (curves.TryGetValue(i,out var curve)) { LineTo(curve[0]); foreach (var point in curve.Skip(1)) Add(point); }
            else LineTo(points[i].Point);
        }
        LineTo(points[^1].Point);
        return new(track,turns,requested);
    }
    public static string Drawing(ObjectParameters p)
    {
        var options = p.SmoothRoute ?? throw new FormatException("Add at least two waypoints."); var result = Build(options);
        var text = new StringBuilder(options.Waypoints.Any(point => point.FlyOver) ? "// Smooth procedure (fly-by / fly-over)\n" : "// Smooth procedure (fly-by)\n"); text.Append(HoldingProcedure.Header(p with { Anchor = LabelPosition(options,result) },0));
        foreach (var point in result.Track) ProcedureTrack.Append(text,point);
        // Isolated labelled waypoints retain their true coordinates. They never
        // add a segment from the rounded track to the bypassed corner.
        for (int i = 0; i < options.Waypoints.Count; i++)
        {
            var waypoint = options.Waypoints[i]; string name = waypoint.Name.Length > 0 ? waypoint.Name : "P" + (i + 1);
            if (name.Any(c => c is ';' or '<' or '>' or '\r' or '\n') || name.Contains("//",StringComparison.Ordinal)) throw new FormatException("Enter a valid waypoint name.");
            ProcedureTrack.Append(text,waypoint.Point,name,newPath:true);
        }
        return text.ToString();
    }
}
