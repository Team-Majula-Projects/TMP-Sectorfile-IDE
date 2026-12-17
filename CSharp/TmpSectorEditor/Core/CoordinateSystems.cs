using System.Text.Json;

namespace TmpSectorEditor.Core;

public sealed record CoordinateSystemDefinition
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public int Epsg { get; init; }
    public string Region { get; init; } = "";
    public double A { get; init; }
    public double InverseFlattening { get; init; }
    public string Mode { get; init; } = "";
    public double? AccuracyMeters { get; init; }
    public double[] Bounds { get; init; } = [];
    public int Operation { get; init; }
    public bool CoordinateFrame { get; init; }
    public bool Inverse { get; init; }
    public double[] Translation { get; init; } = [];
    public double[] RotationArcSeconds { get; init; } = [];
    public double ScalePpm { get; init; }

    public bool Contains(GeoPoint point) => point.IsValid && point.Lat >= Bounds[0] && point.Lat <= Bounds[1] &&
        (Bounds[2] <= Bounds[3] ? point.Lon >= Bounds[2] && point.Lon <= Bounds[3] : point.Lon >= Bounds[2] || point.Lon <= Bounds[3]);
}

public static class CoordinateSystems
{
    public const string OutsideArea = "Coordinates are outside the selected transformation's area of use.";
    static readonly Lazy<IReadOnlyList<CoordinateSystemDefinition>> definitions = new(Load);
    public static IReadOnlyList<CoordinateSystemDefinition> All => definitions.Value;
    static IReadOnlyList<CoordinateSystemDefinition> Load()
    {
        using var json = JsonDocument.Parse(AppResources.ReadText("coordinate-systems.json"));
        var values = json.RootElement.GetProperty("systems").Deserialize<CoordinateSystemDefinition[]>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        if (values.Length == 0 || values.Select(value => value.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length || values.Any(value =>
            value.Id.Length == 0 || value.Name.Length == 0 || !double.IsFinite(value.A) || value.A <= 0 || !double.IsFinite(value.InverseFlattening) || value.InverseFlattening <= 1 ||
            value.Bounds.Length != 4 || value.Bounds.Any(bound => !double.IsFinite(bound)) || value.Bounds[0] > value.Bounds[1] ||
            value.Mode is not ("identity" or "legacy-pz90.11" or "helmert") || value.Mode == "helmert" && (value.Translation.Length != 3 || value.RotationArcSeconds.Length != 3 ||
                value.Translation.Concat(value.RotationArcSeconds).Append(value.ScalePpm).Any(parameter => !double.IsFinite(parameter)))))
            throw new InvalidDataException("Invalid coordinate system catalogue.");
        return Array.AsReadOnly(values);
    }
    public static CoordinateSystemDefinition Get(string id) => All.FirstOrDefault(value => value.Id.Equals(id,StringComparison.OrdinalIgnoreCase)) ?? throw new FormatException("Unknown coordinate system.");
    public static GeoPoint ToWgs84(GeoPoint point,string source,double height = 0)
        => ToWgs84(point,Get(source),height);
    public static GeoPoint ToWgs84(GeoPoint point,CoordinateSystemDefinition source,double height = 0)
    {
        if (!double.IsFinite(height)) throw new FormatException("Height must be finite");
        if (!point.IsValid) throw new FormatException("Coordinate outside latitude/longitude bounds");
        if (!source.Contains(point)) throw new FormatException(OutsideArea);
        if (source.Mode == "identity") return point;
        if (source.Mode == "legacy-pz90.11") return Conversion.Pz90ToWgs84(point,height);
        var (x,y,z) = Conversion.ToCartesian(point,height,source.A,source.InverseFlattening);
        double radians = Math.PI / 648000 * (source.CoordinateFrame ? -1 : 1);
        double rx = source.RotationArcSeconds[0] * radians, ry = source.RotationArcSeconds[1] * radians, rz = source.RotationArcSeconds[2] * radians;
        double scale = 1 + source.ScalePpm * 1e-6;
        var shift = source.Translation;
        if (!source.Inverse)
            return Conversion.FromCartesian(shift[0] + scale * (x - rz * y + ry * z),shift[1] + scale * (rz * x + y - rx * z),shift[2] + scale * (-ry * x + rx * y + z),6378137,298.257223563);
        // Invert the actual scale/rotation matrix, rather than negating parameters.
        double[,] rows = { { scale,-scale * rz,scale * ry,x - shift[0] }, { scale * rz,scale,-scale * rx,y - shift[1] }, { -scale * ry,scale * rx,scale,z - shift[2] } };
        for (int i = 0; i < 3; i++)
        {
            double divisor = rows[i,i]; for (int j = 0; j < 4; j++) rows[i,j] /= divisor;
            for (int k = 0; k < 3; k++) if (k != i) { double factor = rows[k,i]; for (int j = 0; j < 4; j++) rows[k,j] -= factor * rows[i,j]; }
        }
        return Conversion.FromCartesian(rows[0,3],rows[1,3],rows[2,3],6378137,298.257223563);
    }
}
