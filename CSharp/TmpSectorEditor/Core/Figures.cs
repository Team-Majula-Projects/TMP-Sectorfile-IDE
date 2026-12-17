using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TmpSectorEditor.Core;

public static partial class Figures
{
    public const double DefaultHoldingRadius = 1852;
    public const double DefaultHoldingLeg = 7408;
    static void ValidateHolding(GeoPoint fix,double outboundTrack,double magneticVariation,double leg,double radius)
    {
        if (!fix.IsValid || Math.Abs(fix.Lat) > 85 || !double.IsFinite(outboundTrack + magneticVariation + leg + radius) || leg < 0 || radius <= 0)
            throw new FormatException("Invalid holding pattern dimensions or coordinates.");
    }
    static GeoPoint HoldingOffset(GeoPoint fix,double angle,double x,double y)
    {
        double east = x * Math.Cos(angle) + y * Math.Sin(angle), north = -x * Math.Sin(angle) + y * Math.Cos(angle);
        double bearing = Math.Atan2(east, north), distance = Math.Sqrt(east * east + north * north) / Coordinates.EarthRadius;
        double lat = fix.Lat * Math.PI / 180, lon = fix.Lon * Math.PI / 180;
        double a = Math.Asin(Math.Sin(lat) * Math.Cos(distance) + Math.Cos(lat) * Math.Sin(distance) * Math.Cos(bearing));
        double b = lon + Math.Atan2(Math.Sin(bearing) * Math.Sin(distance) * Math.Cos(lat), Math.Cos(distance) - Math.Sin(lat) * Math.Sin(a));
        var point = new GeoPoint(((b * 180 / Math.PI + 540) % 360) - 180, a * 180 / Math.PI);
        if (!point.IsValid || Math.Abs(point.Lat) > 85) throw new FormatException("Figure is outside map bounds.");
        return point;
    }
    public static GeoPoint HoldingCenter(GeoPoint fix,double outboundTrack,double magneticVariation,double leg,double radius,bool rightTurns)
    {
        ValidateHolding(fix,outboundTrack,magneticVariation,leg,radius);
        return HoldingOffset(fix,(outboundTrack + magneticVariation) * Math.PI / 180,(rightTurns ? -1 : 1) * radius,leg / 2);
    }
    // The fix is the end of the inbound leg. Track and variation use east-positive degrees.
    public static List<GeoPoint> HoldingPattern(GeoPoint fix, double outboundTrack, double magneticVariation, double leg, double radius, bool rightTurns)
    {
        ValidateHolding(fix,outboundTrack,magneticVariation,leg,radius);
        double angle = (outboundTrack + magneticVariation) * Math.PI / 180, side = rightTurns ? -1 : 1;
        GeoPoint At(double x, double y) => HoldingOffset(fix,angle,x,y);
        var points = new List<GeoPoint> { fix };
        for (int i = 1; i <= 36; i++) { double t = Math.PI * i / 36; points.Add(At(side * radius * (1 - Math.Cos(t)), -radius * Math.Sin(t))); }
        points.Add(At(2 * side * radius, leg));
        for (int i = 1; i <= 36; i++) { double t = Math.PI * i / 36; points.Add(At(side * radius * (1 + Math.Cos(t)), leg + radius * Math.Sin(t))); }
        points.Add(fix);
        return points;
    }
    public static string HoldingDrawing(GeoPoint fix, double outboundTrack, double magneticVariation, double leg, double radius, bool rightTurns, bool arrow, bool dashed, double dash, double gap, bool tfl, string color)
        => HoldingDrawing(fix,outboundTrack,magneticVariation,leg,radius,rightTurns,arrow ? 1 : 0,dashed,dash,gap,tfl,color);

    public static string HoldingDrawing(GeoPoint fix,double outboundTrack,double magneticVariation,double leg,double radius,bool rightTurns,int arrowCount,bool dashed,double dash,double gap,bool tfl,string color)
        => ObjectParameters.Attach("// Holding pattern\n" + string.Concat(HoldingStrokes(fix,outboundTrack,magneticVariation,leg,radius,rightTurns,arrowCount,dashed,dash,gap).Select(s => Geometry.Serialize(s,tfl,color))), new() { Kind = "Holding",Anchor = fix,Rotation = outboundTrack,Variation = magneticVariation,Leg = leg,Radius = radius,RightTurns = rightTurns,Arrow = arrowCount > 0,ArrowCount = arrowCount,Dashed = dashed,Dash = dash,Gap = gap,Tfl = tfl,Color = color });

    public static List<List<GeoPoint>> HoldingStrokes(GeoPoint fix,double outboundTrack,double magneticVariation,double leg,double radius,bool rightTurns,bool arrow,bool dashed,double dash,double gap)
        => HoldingStrokes(fix,outboundTrack,magneticVariation,leg,radius,rightTurns,arrow ? 1 : 0,dashed,dash,gap);

    public static List<List<GeoPoint>> HoldingStrokes(GeoPoint fix,double outboundTrack,double magneticVariation,double leg,double radius,bool rightTurns,int arrowCount,bool dashed,double dash,double gap)
    {
        if (arrowCount is < 0 or > 2) throw new FormatException("Arrow count must be between 0 and 2.");
        var path = HoldingPattern(fix, outboundTrack, magneticVariation, leg, radius, rightTurns);
        var strokes = dashed ? DashSegments(path, dash, gap) : path.Zip(path.Skip(1), (a, b) => new List<GeoPoint> { a, b }).ToList();
        void Arrow(GeoPoint tip,double size,double angle)
        {
            foreach (double wing in new[] { -1d,1d })
            {
                double east = size * Math.Sin(angle) + wing * size * .5 * Math.Cos(angle),north = size * Math.Cos(angle) - wing * size * .5 * Math.Sin(angle);
                var end = new GeoPoint(tip.Lon + east / (Coordinates.Unit * Coordinates.Factor(tip.Lat)),tip.Lat + north / Coordinates.Unit);
                if (!end.IsValid || Math.Abs(end.Lat) > 85) throw new FormatException("Figure is outside map bounds.");
                strokes.Add([tip,end]);
            }
        }
        if (arrowCount > 0)
        {
            // Arrow on the inbound leg points towards the fix.
            var tail = path[^2];
            var tip = new GeoPoint((tail.Lon + fix.Lon) / 2, (tail.Lat + fix.Lat) / 2);
            double size = Math.Min(radius * .4, leg * .15), angle = (outboundTrack + magneticVariation) * Math.PI / 180;
            if (leg == 0)
            {
                tip = path[54]; size = radius * .3;
                angle = (Coordinates.BearingDistance(path[53],tip).Bearing + 180) * Math.PI / 180;
            }
            Arrow(tip,size,angle);
            if (arrowCount == 2)
            {
                if (leg == 0)
                {
                    tip = path[17]; angle = (Coordinates.BearingDistance(path[16],tip).Bearing + 180) * Math.PI / 180;
                }
                else
                {
                    // Opposite straight leg, pointing away from the holding fix.
                    tip = new((path[36].Lon + path[37].Lon) / 2,(path[36].Lat + path[37].Lat) / 2);
                    angle = (outboundTrack + magneticVariation + 180) * Math.PI / 180;
                }
                Arrow(tip,size,angle);
            }
        }
        return strokes;
    }
    public static List<List<GeoPoint>> DashSegments(IReadOnlyList<GeoPoint> path, double stroke, double gap)
    {
        if (!double.IsFinite(stroke + gap) || stroke <= 0 || gap <= 0) throw new FormatException("Dash and gap must be positive.");
        var result = new List<List<GeoPoint>>(); double phase = 0, cycle = stroke + gap;
        for (int i = 1; i < path.Count; i++)
        {
            var a = path[i - 1]; var b = path[i]; var (bearing, length) = Coordinates.BearingDistance(a, b);
            if (length / cycle > 20000) throw new FormatException("Too many dashes. Increase dash or gap length.");
            GeoPoint Along(double meters)
            {
                if (meters <= 0) return a; if (meters >= length) return b;
                double lat = a.Lat * Math.PI / 180, lon = a.Lon * Math.PI / 180, angle = bearing * Math.PI / 180, distance = meters / Coordinates.EarthRadius;
                double y = Math.Asin(Math.Sin(lat) * Math.Cos(distance) + Math.Cos(lat) * Math.Sin(distance) * Math.Cos(angle));
                double x = lon + Math.Atan2(Math.Sin(angle) * Math.Sin(distance) * Math.Cos(lat), Math.Cos(distance) - Math.Sin(lat) * Math.Sin(y));
                return new(((x * 180 / Math.PI + 540) % 360) - 180, y * 180 / Math.PI);
            }
            for (double position = 0; position < length - 1e-7;)
            {
                bool ink = phase < stroke; double step = Math.Min(length - position, (ink ? stroke : cycle) - phase);
                if (step < 1e-7) { phase = ink ? stroke : 0; continue; }
                if (ink) { result.Add([Along(position), Along(position + step)]); if (result.Count > 20000) throw new FormatException("Too many dashes. Increase dash or gap length."); }
                position += step; phase += step; if (phase >= cycle - 1e-7) phase = 0;
            }
        }
        return result;
    }
    public static string DashedLine(IReadOnlyList<GeoPoint> path, double stroke, double gap, bool tfl, string color)
        => ObjectParameters.Attach("// Dashed line\n" + string.Concat(DashSegments(path, stroke, gap).Select(segment => Geometry.Serialize(segment, tfl, color))), new() { Kind = "DashedLine", Anchor = path[0], Points = path.ToList(), Dash = stroke, Gap = gap, Tfl = tfl, Color = color });
    public static (string CircleTfl, string TextGeo) LaunchPoint(GeoPoint center, string name, double radius, string textColor, double magneticVariation)
    {
        if (string.IsNullOrWhiteSpace(name) || !double.IsFinite(radius) || radius <= 0) throw new FormatException("Invalid text or height");
        string text = Text(name, center, radius, false, textColor, parameters: false);
        var vertices = Geometry.Parse(text, "text.geo").SelectMany(s => s.Vertices).DistinctBy(v => v.Offset).ToArray();
        if (vertices.Length == 0) throw new FormatException("Invalid text or height");
        double cx = (vertices.Min(v => v.Point.Lon) + vertices.Max(v => v.Point.Lon)) / 2, cy = (vertices.Min(v => v.Point.Lat) + vertices.Max(v => v.Point.Lat)) / 2;
        double longitudeScale = Coordinates.Unit * Coordinates.Factor(center.Lat);
        double extent = vertices.Max(v => Math.Sqrt(Math.Pow((v.Point.Lon - cx) * longitudeScale, 2) + Math.Pow((v.Point.Lat - cy) * Coordinates.Unit, 2)));
        double scale = radius * .75 / Math.Max(.001, extent);
        text = Geometry.ReplaceVertices(text, vertices.Select(v => (v, Coordinates.Rotate(new GeoPoint(center.Lon + (v.Point.Lon - cx) * scale, center.Lat + (v.Point.Lat - cy) * scale), center, magneticVariation))));
        var circle = Circle(center, radius);
        return ("// Launch point circle\n" + new ObjectParameters { Kind = "Circle", Anchor = center, Radius = radius, Tfl = true, Color = "#5784BA" }.Drawing(), ObjectParameters.Attach("// Launch point label\n" + text,new() { Kind = "LaunchLabel", Anchor = center, Radius = radius, Text = name, Rotation = magneticVariation, Color = textColor }));
    }
    public static List<List<PointF>> TraceMask(Bitmap bitmap)
    {
        int width=bitmap.Width,height=bitmap.Height;var filled=new bool[width*height];
        var data=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        unsafe{for(int y=0;y<height;y++)for(int x=0;x<width;x++)filled[y*width+x]=*((byte*)data.Scan0+y*data.Stride+x*4)>127;}
        bitmap.UnlockBits(data);
        bool Ink(int x,int y)=>x>=0&&y>=0&&x<width&&y<height&&filled[y*width+x];
        var edges=new Dictionary<Point,List<Point>>();
        void Edge(Point a,Point b){if(!edges.TryGetValue(a,out var next))edges[a]=next=[];next.Add(b);}
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)if(Ink(x,y))
        {
            if(!Ink(x,y-1))Edge(new(x,y),new(x+1,y));if(!Ink(x+1,y))Edge(new(x+1,y),new(x+1,y+1));
            if(!Ink(x,y+1))Edge(new(x+1,y+1),new(x,y+1));if(!Ink(x-1,y))Edge(new(x,y+1),new(x,y));
        }
        var result=new List<List<PointF>>();
        while(edges.Count>0)
        {
            var start=edges.Keys.First();Point current=start,previous=start;var contour=new List<PointF>{start};
            while(edges.TryGetValue(current,out var choices))
            {
                Point next=choices.Count==1?choices[0]:choices.MaxBy(p=>(current.X-previous.X)*(p.Y-current.Y)-(current.Y-previous.Y)*(p.X-current.X));
                choices.Remove(next);if(choices.Count==0)edges.Remove(current);previous=current;current=next;if(current==start)break;contour.Add(current);
            }
            if(contour.Count<3)continue;int split=Enumerable.Range(1,contour.Count-1).MaxBy(i=>Math.Pow(contour[i].X-contour[0].X,2)+Math.Pow(contour[i].Y-contour[0].Y,2));
            var reduced=Simplify(contour.Take(split+1).ToList(),.65).SkipLast(1).Concat(Simplify(contour.Skip(split).Append(contour[0]).ToList(),.65).SkipLast(1)).ToList();
            if(reduced.Count>=3)result.Add(reduced);
        }
        return result;
    }
    public static string CompactText(IEnumerable<Shape> source)
    {
        var shapes=source.Where(s=>s.Polygon&&s.Vertices.Count>=3).ToArray();if(shapes.Length==0)throw new FormatException("Select a text object first.");
        double left=shapes.SelectMany(s=>s.Vertices).Min(v=>v.Point.Lon),right=shapes.SelectMany(s=>s.Vertices).Max(v=>v.Point.Lon),bottom=shapes.SelectMany(s=>s.Vertices).Min(v=>v.Point.Lat),top=shapes.SelectMany(s=>s.Vertices).Max(v=>v.Point.Lat);
        double factor=Coordinates.Factor((top+bottom)/2),scale=192/Math.Max(1e-12,top-bottom);int width=(int)Math.Ceiling((right-left)*factor*scale)+2;if(width>16384)throw new FormatException("Text object is too wide to optimize.");
        using var mask=new Bitmap(Math.Max(2,width),195,PixelFormat.Format32bppArgb);
        using(var g=Graphics.FromImage(mask)){g.Clear(Color.Black);foreach(var shape in shapes)g.FillPolygon(Brushes.White,shape.Vertices.Select(v=>new PointF((float)((v.Point.Lon-left)*factor*scale),(float)((top-v.Point.Lat)*scale))).ToArray(),FillMode.Alternate);}
        double Area(List<PointF> c)=>c.Zip(c.Skip(1).Append(c[0]),(a,b)=>a.X*b.Y-b.X*a.Y).Sum();
        var contours=TraceMask(mask);var groups=contours.Where(c=>Area(c)>0).Select(c=>new List<List<PointF>>{c}).ToList();
        foreach(var hole in contours.Where(c=>Area(c)<0))
        {
            var group=groups.Where(c=>{using var p=new GraphicsPath();p.AddPolygon(c[0].ToArray());return p.IsVisible(hole[0]);}).MinBy(c=>Math.Abs(Area(c[0])));
            group?.Add(hole);
        }
        var output=new System.Text.StringBuilder("// Text geometry\n");
        foreach(var group in groups)output.Append(Geometry.Serialize(JoinContours(group).Select(p=>new GeoPoint(left+p.X/(factor*scale),top-p.Y/scale)),true,shapes[0].Fill));
        return output.ToString();
    }
    public static readonly Dictionary<string, double> Units = new() { ["m"] = 1, ["ft"] = .3048, ["NM"] = 1852 };
    public static List<GeoPoint> Circle(GeoPoint anchor, double radius, double start = 0, double end = 360)
    {
        if (!double.IsFinite(radius) || radius <= 0 || !double.IsFinite(start + end)) throw new FormatException("Dimensions must be positive.");
        double span = ((end - start) % 360 + 360) % 360; if (span < 1e-9) span = 360;
        int steps = Math.Max(2, (int)Math.Ceiling(span / 5)); var points = new List<GeoPoint>();
        double lat = anchor.Lat * Math.PI / 180, lon = anchor.Lon * Math.PI / 180, distance = radius / Coordinates.EarthRadius;
        for (int i = 0; i <= steps; i++)
        {
            double angle = (start + span * i / steps) * Math.PI / 180;
            double y = Math.Asin(Math.Sin(lat) * Math.Cos(distance) + Math.Cos(lat) * Math.Sin(distance) * Math.Cos(angle));
            double x = lon + Math.Atan2(Math.Sin(angle) * Math.Sin(distance) * Math.Cos(lat), Math.Cos(distance) - Math.Sin(lat) * Math.Sin(y));
            points.Add(new(((x * 180 / Math.PI + 540) % 360) - 180, y * 180 / Math.PI));
        }
        if (span == 360) points.RemoveAt(points.Count - 1); return points;
    }
    public static List<GeoPoint> Rectangle(GeoPoint anchor, double width, double height, double rotation = 0)
    {
        if (!double.IsFinite(width + height) || width <= 0 || height <= 0) throw new FormatException("Dimensions must be positive.");
        double dx = width / (Coordinates.Unit * Coordinates.Factor(anchor.Lat)), dy = height / Coordinates.Unit;
        return new[] { anchor, new GeoPoint(anchor.Lon + dx, anchor.Lat), new GeoPoint(anchor.Lon + dx, anchor.Lat + dy), new GeoPoint(anchor.Lon, anchor.Lat + dy) }.Select(p => Coordinates.Rotate(p, anchor, rotation)).ToList();
    }
    public static List<List<PointF>> SimplifyContours(GraphicsPath path)
    {
        path.Flatten(null, .45f); var result = new List<List<PointF>>(); List<PointF>? current = null;
        for (int i = 0; i < path.PointCount; i++)
        {
            if ((path.PathTypes[i] & 7) == 0 || current == null) { current = []; result.Add(current); }
            current.Add(path.PathPoints[i]);
            if ((path.PathTypes[i] & 128) != 0) current = null;
        }
        return result.Where(c => c.Count >= 3).ToList();
    }
    static List<PointF> JoinContours(List<List<PointF>> contours)
    {
        double Area(List<PointF> c) => Math.Abs(c.Zip(c.Skip(1).Append(c[0]), (a, b) => a.X * b.Y - b.X * a.Y).Sum());
        var ordered = contours.OrderByDescending(Area).ToList(); if (ordered.Count == 0) return [];
        var joined = ordered[0].ToList();
        foreach (var contour in ordered.Skip(1))
        {
            double distance = double.MaxValue; int aIndex = 0, bIndex = 0;
            for (int a = 0; a < joined.Count; a++) for (int b = 0; b < contour.Count; b++)
            { double d = Math.Pow(joined[a].X - contour[b].X, 2) + Math.Pow(joined[a].Y - contour[b].Y, 2); if (d < distance) { distance = d; aIndex = a; bIndex = b; } }
            var ring = contour.Skip(bIndex).Concat(contour.Take(bIndex)).ToList();
            joined.InsertRange(aIndex + 1, ring.Concat(new[] { ring[0], joined[aIndex] }));
        }
        return joined;
    }
    public static List<List<PointF>> Skeleton(Bitmap bitmap)
    {
        int width = bitmap.Width, height = bitmap.Height; var ink = new bool[width * height];
        var rect = new Rectangle(0, 0, width, height); var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        unsafe { for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) { byte* pixel = (byte*)data.Scan0 + y * data.Stride + x * 4; ink[y * width + x] = pixel[0] > 127; } }
        bitmap.UnlockBits(data);
        bool Pixel(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && ink[y * width + x];
        (int X, int Y)[] offsets = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];
        bool changed;
        var n = new bool[8];
        do
        {
            changed = false;
            for (int phase = 0; phase < 2; phase++)
            {
                var remove = new List<int>();
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                {
                    if (!Pixel(x, y)) continue; int count = 0;
                    for (int i = 0; i < 8; i++) { n[i] = Pixel(x + offsets[i].X, y + offsets[i].Y); if (n[i]) count++; }
                    if (count < 2 || count > 6) continue;
                    int transitions = 0; for (int i = 0; i < 8; i++) if (!n[i] && n[(i + 1) % 8]) transitions++;
                    if (transitions != 1) continue;
                    bool allowed = phase == 0 ? !(n[0] && n[2] && n[4]) && !(n[2] && n[4] && n[6]) : !(n[0] && n[2] && n[6]) && !(n[0] && n[4] && n[6]);
                    if (allowed) remove.Add(y * width + x);
                }
                foreach (int index in remove) ink[index] = false; if (remove.Count > 0) changed = true;
            }
        } while (changed);
        var adjacency = new Dictionary<int, List<int>>();
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) if (Pixel(x, y))
        {
            var neighbours = new List<int>();
            foreach (var (dx, dy) in offsets) if (Pixel(x + dx, y + dy) && !(dx != 0 && dy != 0 && (Pixel(x + dx, y) || Pixel(x, y + dy)))) neighbours.Add((y + dy) * width + x + dx);
            adjacency[y * width + x] = neighbours;
        }
        static (int, int) Edge(int a, int b) => a < b ? (a, b) : (b, a);
        var unused = adjacency.SelectMany(p => p.Value.Select(b => Edge(p.Key, b))).ToHashSet(); var strokes = new List<List<PointF>>();
        PointF Point(int p) => new(p % width, p / width);
        foreach (int start in adjacency.Keys.OrderBy(p => adjacency[p].Count == 2).ThenBy(p => p))
            foreach (int neighbour in adjacency[start])
            {
                if (!unused.Remove(Edge(start, neighbour))) continue;
                var stroke = new List<PointF> { Point(start), Point(neighbour) }; int previous = start, current = neighbour;
                while (adjacency[current].Count == 2)
                {
                    int next = adjacency[current].First(p => p != previous); if (!unused.Remove(Edge(current, next))) break;
                    stroke.Add(Point(next)); previous = current; current = next; if (current == start) break;
                }
                strokes.Add(Simplify(stroke, .8));
            }
        foreach (int p in adjacency.Where(p => p.Value.Count == 0).Select(p => p.Key)) strokes.Add([new(p % width - .5f, p / width), new(p % width + .5f, p / width)]);
        return strokes;
    }
    public static List<PointF> Simplify(List<PointF> points, double tolerance)
    {
        if (points.Count <= 2) return points;
        var a = points[0]; var b = points[^1]; double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy, best = 0; int index = 0;
        for (int i = 1; i < points.Count - 1; i++) { var p = points[i]; double t = length > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1) : 0; double d = Math.Sqrt(Math.Pow(p.X - a.X - t * dx, 2) + Math.Pow(p.Y - a.Y - t * dy, 2)); if (d > best) { best = d; index = i; } }
        if (best <= tolerance) return [a, b]; return Simplify(points.Take(index + 1).ToList(), tolerance).SkipLast(1).Concat(Simplify(points.Skip(index).ToList(), tolerance)).ToList();
    }
    public static string Text(string text, GeoPoint anchor, double height, bool polygon, string color, double rotation = 0, bool parameters = true)
    {
        if (string.IsNullOrWhiteSpace(text) || height <= 0 || !double.IsFinite(height + rotation)) throw new FormatException("Invalid text or height");
        using var family = new FontFamily("Arial"); using var measureBitmap = new Bitmap(1, 1); using var measure = Graphics.FromImage(measureBitmap);
        using var font = new Font(family, 96, FontStyle.Regular, GraphicsUnit.Pixel); using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        var output = new System.Text.StringBuilder("// Text geometry\n"); int lineIndex = 0;
        foreach (string line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line)) { lineIndex++; continue; }
            using var whole = new GraphicsPath(); whole.AddString(line, family, (int)FontStyle.Regular, 96, PointF.Empty, format); var bounds = whole.GetBounds(); double scale = height / Math.Max(1, bounds.Height); float advance = 0;
            foreach (char ch in line)
            {
                using var glyph = new GraphicsPath(); glyph.AddString(ch.ToString(), family, (int)FontStyle.Regular, 96, PointF.Empty, format);
                if (glyph.PointCount > 0)
                {
                    List<List<PointF>> contours;
                    if (polygon) contours = [JoinContours(SimplifyContours(glyph))];
                    else
                    {
                        using var mask = new Bitmap(150, 150, PixelFormat.Format32bppArgb); using (var g = Graphics.FromImage(mask)) { g.Clear(Color.Black); g.SmoothingMode = SmoothingMode.AntiAlias; g.FillPath(Brushes.White, glyph); }
                        contours = Skeleton(mask);
                    }
                    foreach (var contour in contours)
                    {
                        if (contour.Count < (polygon ? 3 : 2)) continue;
                        var points = contour.Select(p => new GeoPoint(anchor.Lon + (advance + p.X - bounds.Left) * scale / (Coordinates.Unit * Coordinates.Factor(anchor.Lat)), anchor.Lat + ((bounds.Bottom - p.Y) * scale - lineIndex * height * 1.4) / Coordinates.Unit)).Select(p => Coordinates.Rotate(p, anchor, rotation)).ToList();
                        output.Append(Geometry.Serialize(points, polygon, color));
                    }
                }
                advance += measure.MeasureString(ch.ToString(), font, int.MaxValue, format).Width;
            }
            lineIndex++;
        }
        return parameters ? ObjectParameters.Attach(output.ToString(),new() { Kind = "Text", Text = text, Anchor = anchor, Height = height, Tfl = polygon, Color = color, Rotation = rotation }) : output.ToString();
    }
}
