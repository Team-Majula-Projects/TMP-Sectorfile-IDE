using System.Text;
using System.Text.RegularExpressions;

namespace TmpSectorEditor.Core;

public enum RunwayMarkingKind { Numbers, DisplacedThreshold, Chevrons, ClosedRunway, ClosedTaxiway, Threshold, Touchdown, SideBars, Centerline }

public sealed record RunwayMarkingOptions(RunwayMarkingKind Kind, double Length, double Width, double Stroke, int Count, double Gap, string Number = "36")
{
    public static RunwayMarkingOptions Defaults(RunwayMarkingKind kind) => kind switch
    {
        RunwayMarkingKind.Numbers => new(kind, 9, 12, .7, 1, 0),
        RunwayMarkingKind.DisplacedThreshold => new(kind, 30, 5, .5, 3, 15),
        RunwayMarkingKind.Chevrons => new(kind, 15, 30, 1, 3, 10),
        RunwayMarkingKind.ClosedRunway => new(kind, 30, 18, 1.8, 1, 50),
        RunwayMarkingKind.ClosedTaxiway => new(kind, 9, 6, 1, 1, 20),
        RunwayMarkingKind.Threshold => new(kind, 30, 45, 1.8, 12, .9),
        RunwayMarkingKind.Touchdown => new(kind, 45, 30, 6, 1, 0),
        RunwayMarkingKind.SideBars => new(kind, 22.5, 36, 1.8, 3, 1.5),
        _ => new(kind, 30, .9, .9, 10, 20)
    };
}

public static class RunwayMarkings
{
    public static readonly string[] Names = ["Runway numbers", "Displaced threshold arrows", "Runway chevrons", "Closed runway", "Closed taxiway", "Threshold stripes", "Touchdown zone markers", "Additional runway bars", "Runway centerline"];

    // Local x runs across the runway; y follows its true direction. The anchor is at y=0.
    public static List<List<GeoPoint>> Polygons(GeoPoint anchor, double direction, RunwayMarkingOptions options)
    {
        var o = options;
        if (!Enum.IsDefined(o.Kind) || !anchor.IsValid || Math.Abs(anchor.Lat) > 85 || !double.IsFinite(direction + o.Length + o.Width + o.Stroke + o.Gap) ||
            o.Length <= 0 || o.Width <= 0 || o.Stroke <= 0 || o.Gap < 0 || o.Count < 1 || o.Count > 200 || o.Length > 10000 || o.Width > 1000)
            throw new FormatException("Invalid runway marking dimensions.");
        var shapes = new List<List<(double X, double Y)>>();
        void Rect(double x, double y, double width, double length) => shapes.Add([(x, y), (x + width, y), (x + width, y + length), (x, y + length)]);
        void Stroke(double ax, double ay, double bx, double by, double thickness)
        {
            double length = Math.Sqrt(Math.Pow(bx - ax, 2) + Math.Pow(by - ay, 2));
            if (length < 1e-9) return;
            double dx = -(by - ay) / length * thickness / 2, dy = (bx - ax) / length * thickness / 2;
            shapes.Add([(ax + dx, ay + dy), (ax - dx, ay - dy), (bx - dx, by - dy), (bx + dx, by + dy)]);
        }
        switch (o.Kind)
        {
            case RunwayMarkingKind.Numbers:
            {
                string number = o.Number.Trim().ToUpperInvariant();
                if (!Regex.IsMatch(number, @"^(0[1-9]|[12][0-9]|3[0-6])[LCR]?$") || o.Stroke >= Math.Min(o.Length, o.Width / number.Length) / 3)
                    throw new FormatException("Use a runway number 01–36, optionally followed by L, C or R; reduce stroke width if needed.");
                // Block numerals are vector strokes, independent of installed fonts.
                string[] glyphs = ["0,0 0,7 4,7 4,0 0,0", "2,0 2,7 0,5.5|0,0 4,0", "0,7 4,7 4,3.5 0,3.5 0,0 4,0", "0,7 4,7 4,0 0,0|0,3.5 4,3.5", "0,7 0,3.5 4,3.5|4,7 4,0", "4,7 0,7 0,3.5 4,3.5 4,0 0,0", "4,7 0,7 0,0 4,0 4,3.5 0,3.5", "0,7 4,7 1,0", "0,0 0,7 4,7 4,0 0,0|0,3.5 4,3.5", "4,3.5 0,3.5 0,7 4,7 4,0 0,0"];
                double cell = o.Width / number.Length, sx = (cell - o.Stroke * 2) / 4, sy = (o.Length - o.Stroke) / 7;
                for (int i = 0; i < number.Length; i++)
                {
                    string glyph = char.IsDigit(number[i]) ? glyphs[number[i] - '0'] : number[i] switch { 'L' => "0,7 0,0 4,0", 'C' => "4,7 0,7 0,0 4,0", _ => "0,0 0,7 4,7 4,3.5 0,3.5|2,3.5 4,0" };
                    foreach (string path in glyph.Split('|'))
                    {
                        var points = path.Split(' ').Select(p => p.Split(',').Select(v => double.Parse(v, Coordinates.Invariant)).ToArray()).ToArray();
                        for (int j = 1; j < points.Length; j++) Stroke(-o.Width / 2 + i * cell + o.Stroke + points[j - 1][0] * sx, o.Stroke / 2 + points[j - 1][1] * sy, -o.Width / 2 + i * cell + o.Stroke + points[j][0] * sx, o.Stroke / 2 + points[j][1] * sy, o.Stroke);
                    }
                }
                break;
            }
            case RunwayMarkingKind.Threshold:
            {
                if (o.Count % 2 != 0 || o.Count < 2 || o.Count * o.Stroke + o.Gap * o.Count > o.Width) throw new FormatException("Threshold needs an even stripe count and enough width for stripes and gaps.");
                double group = o.Count / 2 * o.Stroke + (o.Count / 2 - 1) * o.Gap;
                for (int i = 0; i < o.Count / 2; i++)
                {
                    Rect(-o.Width / 2 + i * (o.Stroke + o.Gap), 0, o.Stroke, o.Length);
                    Rect(o.Width / 2 - group + i * (o.Stroke + o.Gap), 0, o.Stroke, o.Length);
                }
                break;
            }
            case RunwayMarkingKind.Touchdown:
            case RunwayMarkingKind.SideBars:
            {
                double group = o.Count * o.Stroke + (o.Count - 1) * o.Gap;
                if (group * 2 >= o.Width) throw new FormatException("Marking groups must leave a gap along the runway axis.");
                for (int i = 0; i < o.Count; i++)
                {
                    Rect(-o.Width / 2 + i * (o.Stroke + o.Gap), 0, o.Stroke, o.Length);
                    Rect(o.Width / 2 - group + i * (o.Stroke + o.Gap), 0, o.Stroke, o.Length);
                }
                break;
            }
            default:
                if (o.Stroke >= Math.Min(o.Width, o.Length) && o.Kind != RunwayMarkingKind.Centerline) throw new FormatException("Stroke width must be smaller than the marking dimensions.");
                for (int i = 0; i < o.Count; i++)
                {
                    double y = i * (o.Length + o.Gap);
                    switch (o.Kind)
                    {
                        case RunwayMarkingKind.Centerline: Rect(-o.Width / 2, y, o.Width, o.Length); break;
                        case RunwayMarkingKind.ClosedRunway:
                        case RunwayMarkingKind.ClosedTaxiway:
                            Stroke(-o.Width / 2, y, o.Width / 2, y + o.Length, o.Stroke);
                            Stroke(o.Width / 2, y, -o.Width / 2, y + o.Length, o.Stroke); break;
                        case RunwayMarkingKind.Chevrons:
                            Stroke(-o.Width / 2, y, 0, y + o.Length, o.Stroke);
                            Stroke(0, y + o.Length, o.Width / 2, y, o.Stroke); break;
                        case RunwayMarkingKind.DisplacedThreshold:
                            Stroke(0, y, 0, y + o.Length - o.Stroke / 2, o.Stroke);
                            Stroke(-o.Width / 2, y + o.Length * .7, 0, y + o.Length, o.Stroke);
                            Stroke(0, y + o.Length, o.Width / 2, y + o.Length * .7, o.Stroke); break;
                    }
                }
                break;
        }
        double angle = (direction % 360) * Math.PI / 180;
        return shapes.Select(shape => shape.Select(p =>
        {
            double east = p.X * Math.Cos(angle) + p.Y * Math.Sin(angle), north = -p.X * Math.Sin(angle) + p.Y * Math.Cos(angle);
            var point = new GeoPoint(anchor.Lon + east / (Coordinates.Unit * Coordinates.Factor(anchor.Lat)), anchor.Lat + north / Coordinates.Unit);
            if (!point.IsValid || Math.Abs(point.Lat) > 85) throw new FormatException("Figure is outside map bounds.");
            return point;
        }).ToList()).ToList();
    }

    public static string Drawing(GeoPoint anchor, double direction, RunwayMarkingOptions options, bool tfl, string color)
    {
        if (string.IsNullOrWhiteSpace(color)) throw new FormatException("Choose a marking colour.");
        var polygons = Polygons(anchor, direction, options);
        var result = new StringBuilder("// " + Names[(int)options.Kind] + "\n");
        foreach (var polygon in polygons) result.Append(Geometry.Serialize(polygon, tfl, color, true));
        return ObjectParameters.Attach(result.ToString(),new() { Kind = "Marking", Anchor = anchor, Rotation = direction, Marking = options, Tfl = tfl, Color = color });
    }
}
