using System.Globalization;
using System.Text.RegularExpressions;

namespace TmpSectorEditor.Core;

public readonly record struct GeoPoint(double Lon, double Lat)
{
    public bool IsValid => double.IsFinite(Lon) && double.IsFinite(Lat) && Math.Abs(Lon) <= 180 && Math.Abs(Lat) <= 90;
    public string Pair => $"{Coordinates.Format(Lat, true)};{Coordinates.Format(Lon, false)}";
}
public sealed record Vertex(GeoPoint Point, int Line, int Column, int Length, int Offset, string Literal);
public readonly record struct Component(double Value, string? Axis);

public static class Coordinates
{
    public const double EarthRadius = 6371008.8;
    public const double Unit = EarthRadius * Math.PI / 180;
    public static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    public const string Number = @"[+-]?\d{1,3}(?:[.,]\d+)?";
    const string Dotted = @"\d{1,3}\.\d{2}\.\d{2}\.\d{1,3}";
    const string Symbol = "[+-]?\\d{1,3}\\s*[°º]\\s*\\d{1,2}(?:[.,]\\d+)?\\s*['′’](?:\\s*\\d{1,2}(?:[.,]\\d+)?\\s*[\"″”])?";
    const string Colon = @"[+-]?\d{1,3}:\d{1,2}(?::\d{1,2}(?:[.,]\d+)?)?";
    const string Spaced = @"[+-]?\d{1,3}\s+\d{1,2}(?:[.,]\d+)?(?:\s+\d{1,2}(?:[.,]\d+)?)?";
    const string Compact = @"\d{4,10}(?:[.,]\d+)?";
    const string Degrees = Number + @"\s*[°º]";
    const string RussianHemisphere = @"(?:С\s*\.?\s*Ш\s*\.?|Ю\s*\.?\s*Ш\s*\.?|В\s*\.?\s*Д\s*\.?|З\s*\.?\s*Д\s*\.?)";
    const string PrefixHemisphere = $"(?:{RussianHemisphere}|[NSEWСЮВЗЕН])";
    const string SuffixHemisphere = $"(?:{RussianHemisphere}|[NSEWСЮВЗЕНCB])";
    static readonly string Body = $"(?:{Dotted}|{Symbol}|{Degrees}|{Colon}|{Spaced}|{Compact}|{Number})";
    static readonly Regex Tokens = new($@"(?<![\w.])(?:[NSEW]\s*{Body}|{Body}\s*[NSEW]|{Dotted}|{Symbol}|{Degrees}|{Colon}|[+-]?\d{{1,3}}\s+\d{{1,2}}\s+\d{{1,2}}(?:[.,]\d+)?|{Number})(?![\w.])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex InputTokens = new($@"(?<![\w.])(?:{PrefixHemisphere}\s*{Body}|{Body}\s*{SuffixHemisphere}|{Dotted}|{Symbol}|{Degrees}|{Colon}|[+-]?\d{{1,3}}\s+\d{{1,2}}\s+\d{{1,2}}(?:[.,]\d+)?|{Number})(?![\w.])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex RussianPrefix = new("^" + RussianHemisphere,RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex RussianSuffix = new(RussianHemisphere + "$",RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static char? Hemisphere(char character,bool suffix = false) => char.ToUpperInvariant(character) switch
    {
        'N' or 'С' or 'Н' => 'N', 'S' or 'Ю' => 'S', 'E' or 'В' or 'Е' => 'E', 'W' or 'З' => 'W',
        'C' when suffix => 'N', 'B' when suffix => 'E', _ => null
    };
    static (char? Value,int Length) ReadPrefix(string value)
    {
        if (value.Length == 0) return (null,0);
        if ("СЮВЗ".Contains(char.ToUpperInvariant(value[0])) && RussianPrefix.Match(value) is { Success: true } match) return (Hemisphere(match.Value[0]),match.Length);
        var direction = Hemisphere(value[0]); return (direction,direction == null ? 0 : 1);
    }
    static (char? Value,int Length) ReadSuffix(string value)
    {
        if (value.Length == 0) return (null,0);
        if (char.ToUpperInvariant(value[^1]) is '.' or 'Ш' or 'Д' && RussianSuffix.Match(value) is { Success: true } match) return (Hemisphere(match.Value[0]),match.Length);
        var direction = Hemisphere(value[^1],true); return (direction,direction == null ? 0 : 1);
    }

    public static double Numeric(string value) => double.Parse(value.Trim().Replace(',', '.'), Invariant);
    public static Component ResolveComponent(string input, bool latitude, IReadOnlyDictionary<string,GeoPoint>? references)
    {
        string value = input.Trim();
        if (references != null && references.TryGetValue(value,out var point))
        {
            // Gate/point numbers in a sector catalogue must not turn an ordinary
            // numeric coordinate such as 55 into a reference to gate 55.
            // New AIP suffix aliases must not steal existing names such as 4B.
            bool extended = value.AsSpan().IndexOfAny("СЮВЗЕНсювзенCBcb") >= 0;
            if (!extended && value.Length > 0 && (char.IsDigit(value[0]) || value[0] is '+' or '-'))
                try { return Parse(value); } catch (FormatException) { }
            return new(latitude ? point.Lat : point.Lon,null);
        }
        return Parse(value);
    }
    public static bool IsReferenceToken(string value)
    {
        if (value.Length == 0 || !(char.IsLetter(value[0]) || value[0] == '_')) return false;
        var prefix = ReadPrefix(value); if (prefix.Value == null) return true;
        int i = prefix.Length; while (i < value.Length && char.IsWhiteSpace(value[i])) i++;
        if (i < value.Length && value[i] is '+' or '-') i++;
        return i >= value.Length || !char.IsDigit(value[i]);
    }
    // These few fixed patterns used to evict each other from Regex's shared cache
    // together with diagnostics and colour patterns, rebuilding regexes per vertex.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> FullPatterns = new();
    static bool Full(string value, string pattern) => FullPatterns.GetOrAdd(pattern,
        static p => new Regex($"^(?:{p})$", RegexOptions.IgnoreCase | RegexOptions.Compiled)).IsMatch(value);

    public static Component Parse(string input)
    {
        var value = input.Trim().ToUpperInvariant().Replace('−', '-');
        if (value.Length == 0) throw new FormatException("Unknown coordinate format");
        var start = ReadPrefix(value); var end = ReadSuffix(value);
        char? prefix = start.Value, suffix = end.Value;
        if (prefix != null && suffix != null && prefix != suffix) throw new FormatException("Conflicting hemisphere indicators");
        var hemisphere = prefix ?? suffix;
        if (start.Length + end.Length >= value.Length) throw new FormatException("Unknown coordinate format");
        var body = value[start.Length..(value.Length - end.Length)].Trim();
        if (hemisphere != null && body.StartsWith('-')) throw new FormatException("Use either a sign or a hemisphere indicator, not both");
        // Decimal degrees dominate sector files. Avoid trying every DMS form
        // and allocating a parts array for each of the millions of components.
        if (Full(body, Number))
        {
            double degrees = Numeric(body);
            if (!double.IsFinite(degrees) || Math.Abs(degrees) > (hemisphere is 'N' or 'S' ? 90 : 180)) throw new FormatException("Coordinate out of range");
            return new(hemisphere is 'S' or 'W' ? -Math.Abs(degrees) : degrees, hemisphere is 'N' or 'S' ? "lat" : hemisphere != null ? "lon" : null);
        }
        var sign = body.StartsWith('-') ? -1 : 1;
        var unsigned = body.TrimStart('+', '-');
        double[] parts;
        if (Full(unsigned, Dotted))
        {
            var p = unsigned.Split('.'); parts = [Numeric(p[0]), Numeric(p[1]), Numeric(p[2] + "." + p[3])];
        }
        else if (hemisphere != null && Full(unsigned, Compact))
        {
            var p = unsigned.Replace(',', '.').Split('.'); var whole = p[0]; var fraction = p.Length > 1 ? "." + p[1] : "";
            if (whole.Length == 10 && fraction.Length == 0) parts = [Numeric(whole[..3]), Numeric(whole[3..5]), Numeric(whole[5..7] + "." + whole[7..])];
            else
            {
                int d = hemisphere is 'N' or 'S' ? 2 : 3;
                if (whole.Length != d + 2 && whole.Length != d + 4) throw new FormatException("Invalid compact coordinate");
                parts = whole.Length == d + 4
                    ? [Numeric(whole[..d]), Numeric(whole[d..(d + 2)]), Numeric(whole[^2..] + fraction)]
                    : [Numeric(whole[..d]), Numeric(whole[^2..] + fraction)];
            }
        }
        else if (Full(body, $"{Symbol}|{Colon}|{Spaced}"))
        {
            parts = Regex.Matches(body, @"\d+(?:[.,]\d+)?").Select(m => Numeric(m.Value)).ToArray();
            if (parts.Length > 2 && parts[1] != Math.Truncate(parts[1])) throw new FormatException("Decimal minutes cannot be combined with seconds");
        }
        else if (Full(body, $"{Number}|{Degrees}")) parts = [Math.Abs(Numeric(body.TrimEnd('°', 'º', ' ')))];
        else throw new FormatException("Unknown coordinate format");
        if (parts.Length > 1 && (parts[1] >= 60 || parts.Length > 2 && parts[2] >= 60)) throw new FormatException("Minutes and seconds must be less than 60");
        double result = parts[0] + (parts.Length > 1 ? parts[1] / 60 : 0) + (parts.Length > 2 ? parts[2] / 3600 : 0);
        string? axis = hemisphere is 'N' or 'S' ? "lat" : hemisphere != null ? "lon" : null;
        if (!double.IsFinite(result) || result > (axis == "lat" ? 90 : 180)) throw new FormatException("Coordinate out of range");
        if (hemisphere != null) sign = hemisphere is 'S' or 'W' ? -1 : 1;
        return new(result * sign, axis);
    }

    public static string Format(double value, bool latitude)
    {
        long total = (long)Math.Round(Math.Abs(value) * 3600000, MidpointRounding.ToEven);
        long d = total / 3600000, m = total / 60000 % 60, s = total / 1000 % 60, ms = total % 1000;
        char h = latitude ? value >= 0 ? 'N' : 'S' : value >= 0 ? 'E' : 'W';
        return $"{h}{d:000}.{m:00}.{s:00}.{ms:000}";
    }

    // Syntax colouring must not pair a coordinate with numeric metadata that
    // happens to precede it (for example runway headings and dimensions).
    public static IEnumerable<(int Column,int Length)> ComponentSpans(string row)
    {
        int comment = row.IndexOf("//",StringComparison.Ordinal);
        string value = comment < 0 ? row : row[..comment];
        if (value.TrimStart().StartsWith(';') || value.TrimStart().StartsWith('#')) yield break;
        foreach (Match match in Tokens.Matches(value))
        {
            if ("NSEWnsew".IndexOf(match.Value[0]) < 0 && "NSEWnsew".IndexOf(match.Value[^1]) < 0) continue;
            Component component;
            try { component = Parse(match.Value); }
            catch (FormatException) { continue; }
            if (component.Axis != null) yield return (match.Index,match.Length);
        }
    }

    public static List<Vertex> Pairs(string row, int line = 1, int offset = 0,bool extendedHemispheres = false)
    {
        var result = new List<Vertex>();
        string value = row.Split("//", 2)[0].Replace('−', '-');
        if (value.TrimStart().StartsWith(';') || value.TrimStart().StartsWith('#')) return result;
        var matches = (extendedHemispheres ? InputTokens : Tokens).Matches(value);
        for (int i = 0; i + 1 < matches.Count;)
        {
            var a = matches[i]; var b = matches[i + 1];
            if (!Regex.IsMatch(value[(a.Index + a.Length)..b.Index], @"^[\s;,|/()\[\]]+(?:(?:lat(?:itude)?|lon(?:gitude)?|широта|долгота)\s*[:=]\s*)?$", RegexOptions.IgnoreCase)) { i++; continue; }
            try
            {
                var av = Parse(a.Value); var bv = Parse(b.Value);
                string? Axis(Match m, string? axis)
                {
                    var label = Regex.Match(value[..m.Index], @"\b(lat(?:itude)?|lon(?:gitude)?|широта|долгота)\s*[:=]\s*$", RegexOptions.IgnoreCase);
                    return axis ?? (label.Success ? Regex.IsMatch(label.Groups[1].Value, "^(lat|шир)", RegexOptions.IgnoreCase) ? "lat" : "lon" : null);
                }
                av = av with { Axis = Axis(a, av.Axis) }; bv = bv with { Axis = Axis(b, bv.Axis) };
                if (result.Count > 0 && Full(a.Value, @"[+-]?\d+") && Full(b.Value, @"[+-]?\d+")) break;
                GeoPoint point;
                if (av.Axis == "lon" && bv.Axis != "lon") point = new(av.Value, bv.Value);
                else if (av.Axis != "lon" && bv.Axis != "lat") point = new(bv.Value, av.Value);
                else { i += 2; continue; }
                if (point.IsValid)
                {
                    int length = b.Index + b.Length - a.Index;
                    result.Add(new(point, line, a.Index, length, offset + a.Index, row.Substring(a.Index, length))); i += 2;
                }
                else i++;
            }
            catch (FormatException) { i += 2; }
        }
        return result;
    }

    public static GeoPoint FromFields(string lat, string lon)
    {
        var a = Parse(lat); var b = Parse(lon); var p = new GeoPoint(b.Value, a.Value);
        if (!p.IsValid || a.Axis == "lon" || b.Axis == "lat") throw new FormatException("Latitude and longitude are reversed or out of range");
        return p;
    }

    public static (double X, double Y) World(GeoPoint point, double zoom, bool elliptical = false)
    {
        double size = 256 * Math.Pow(2, zoom), phi = Math.Clamp(point.Lat, -85.05112878, 85.05112878) * Math.PI / 180;
        double mercator = Math.Asinh(Math.Tan(phi));
        if (elliptical) mercator -= .0818191908426 * Math.Atanh(.0818191908426 * Math.Sin(phi));
        return ((point.Lon + 180) / 360 * size, (1 - mercator / Math.PI) / 2 * size);
    }
    public static GeoPoint Geographic(double x, double y, double zoom, bool elliptical = false)
    {
        double size = 256 * Math.Pow(2, zoom), mercator = Math.PI * (1 - 2 * y / size), phi = Math.Atan(Math.Sinh(mercator));
        if (elliptical) for (int i = 0; i < 10; i++) phi = Math.Atan(Math.Sinh(mercator + .0818191908426 * Math.Atanh(.0818191908426 * Math.Sin(phi))));
        return new(x / size * 360 - 180, phi * 180 / Math.PI);
    }
    public static double Factor(double latitude) => Math.Max(.001, Math.Cos(latitude * Math.PI / 180));
    public static GeoPoint Rotate(GeoPoint point, GeoPoint anchor, double degrees, double scale = 1)
    {
        double f = Factor(anchor.Lat), a = degrees * Math.PI / 180, x = (point.Lon - anchor.Lon) * f, y = point.Lat - anchor.Lat;
        return new(anchor.Lon + scale * (x * Math.Cos(a) + y * Math.Sin(a)) / f, anchor.Lat + scale * (-x * Math.Sin(a) + y * Math.Cos(a)));
    }
    public static (double Bearing, double Distance) BearingDistance(GeoPoint a, GeoPoint b)
    {
        double lat = a.Lat * Math.PI / 180, y = b.Lat * Math.PI / 180, d = (b.Lon - a.Lon) * Math.PI / 180;
        double h = Math.Pow(Math.Sin((y - lat) / 2), 2) + Math.Cos(lat) * Math.Cos(y) * Math.Pow(Math.Sin(d / 2), 2);
        double bearing = Math.Atan2(Math.Sin(d) * Math.Cos(y), Math.Cos(lat) * Math.Sin(y) - Math.Sin(lat) * Math.Cos(y) * Math.Cos(d)) * 180 / Math.PI;
        return ((bearing + 360) % 360, EarthRadius * 2 * Math.Asin(Math.Sqrt(Math.Min(1, h))));
    }
}
