using TmpSectorEditor.Core;

namespace TmpSectorEditor;

internal enum SectorField
{
    Identifier, Keyword, Text, Attribute, Frequency, Designator, Elevation, Heading,
    Coordinate, SecondCoordinate, Colour
}

internal static class SectorSyntaxColors
{
    // Field order follows the native rows. Variants with different field
    // positions are selected using the same rules as the geometry reader.
    static readonly SectorField[] Runway = [SectorField.Identifier, SectorField.Designator, SectorField.Designator,
        SectorField.Elevation, SectorField.Elevation, SectorField.Heading, SectorField.Heading,
        SectorField.Coordinate, SectorField.Coordinate, SectorField.SecondCoordinate, SectorField.SecondCoordinate];
    static readonly SectorField[] Airport = [SectorField.Identifier, SectorField.Elevation, SectorField.Elevation,
        SectorField.Coordinate, SectorField.Coordinate, SectorField.Text, SectorField.Attribute, SectorField.Attribute];
    static readonly SectorField[] Navaid = [SectorField.Identifier, SectorField.Frequency, SectorField.Coordinate,
        SectorField.Coordinate, SectorField.Attribute, SectorField.Attribute, SectorField.Attribute, SectorField.Text];
    static readonly SectorField[] Fix = [SectorField.Identifier, SectorField.Coordinate, SectorField.Coordinate,
        SectorField.Attribute, SectorField.Attribute, SectorField.Text];
    static readonly SectorField[] NamedPoint = [SectorField.Identifier, SectorField.Identifier, SectorField.Coordinate,
        SectorField.Coordinate, SectorField.Attribute, SectorField.Text];
    static readonly SectorField[] VfrAltitude = [SectorField.Identifier, SectorField.Elevation, SectorField.Coordinate,
        SectorField.Coordinate, SectorField.Attribute];
    static readonly SectorField[] ElevationPoint = [SectorField.Identifier, SectorField.Coordinate, SectorField.Coordinate,
        SectorField.Elevation, SectorField.Text];
    static readonly SectorField[] Geo = [SectorField.Coordinate, SectorField.Coordinate, SectorField.SecondCoordinate,
        SectorField.SecondCoordinate, SectorField.Colour];
    static readonly SectorField[] Polygon = [SectorField.Keyword, SectorField.Colour, SectorField.Attribute,
        SectorField.Colour, SectorField.Attribute, SectorField.Text];
    static readonly SectorField[] Procedure = [SectorField.Identifier, SectorField.Designator, SectorField.Identifier,
        SectorField.Coordinate, SectorField.Coordinate, SectorField.Attribute, SectorField.Text, SectorField.Attribute];
    static readonly SectorField[] Vertex = [SectorField.Coordinate, SectorField.Coordinate, SectorField.Text];
    static readonly SectorField[] Track = [SectorField.Keyword, SectorField.Identifier, SectorField.Coordinate, SectorField.Coordinate];
    static readonly SectorField[] BareTrack = [SectorField.Keyword, SectorField.Coordinate, SectorField.Coordinate];
    static readonly SectorField[] Label = [SectorField.Keyword, SectorField.Text, SectorField.Coordinate, SectorField.Coordinate, SectorField.Attribute];
    static readonly SectorField[] MvaLabel = [..Track, SectorField.Text, SectorField.Attribute];
    static readonly SectorField[] VfrRoute = [SectorField.Identifier, SectorField.Coordinate, SectorField.Coordinate,
        SectorField.Attribute, SectorField.Attribute];
    static readonly SectorField[] EnrouteVfr = [SectorField.Identifier, SectorField.Attribute, SectorField.Coordinate, SectorField.Coordinate];
    static readonly SectorField[] Holding = [SectorField.Identifier, SectorField.Coordinate, SectorField.Coordinate, SectorField.Text];
    static readonly SectorField[] Atc = [SectorField.Identifier, SectorField.Frequency, SectorField.Text, SectorField.Text,
        SectorField.Text, SectorField.Attribute, SectorField.Text, SectorField.Attribute];
    static readonly SectorField[] Loa = [SectorField.Identifier, SectorField.Identifier, SectorField.Identifier,
        SectorField.Text, SectorField.Elevation];
    static readonly SectorField[] Definition = [SectorField.Identifier, SectorField.Colour];
    internal static readonly SectorField[] Reference = [SectorField.Keyword, SectorField.Text];
    internal static readonly SectorField[] Info = [SectorField.Coordinate, SectorField.Coordinate, SectorField.Attribute,
        SectorField.Attribute, SectorField.Heading, SectorField.Text, SectorField.Heading];

    internal static string EffectiveFormat(string extension, string section)
    {
        if (extension != ".isc") return extension;
        return section switch
        {
            "ATC" => ".atc", "HOLDENR" => ".hold", "VFRENR" => ".vfi",
            _ => Formats.Sections.GetValueOrDefault(section, "")
        };
    }

    internal static SectorField[]? Fields(string extension, string section, string data, string[] fields,
        IReadOnlyDictionary<string,GeoPoint> references)
    {
        if (Formats.IsRunwayRecord(extension,fields)) return Runway;
        if (Formats.Polygon.Contains(extension))
            return fields.Length >= 4 && Geometry.Field(data,1,0,0,references) == null ? Polygon : Vertex;
        if (Formats.Tracks.Contains(extension))
        {
            if (fields[0].Equals("L",StringComparison.OrdinalIgnoreCase)) return extension == ".mva" ? MvaLabel : Label;
            if (!fields[0].Equals("T",StringComparison.OrdinalIgnoreCase)) return null;
            return fields.Length < 4 || fields[3].Length == 0 ? BareTrack : Track;
        }
        if (Formats.Lines.Contains(extension)) return fields.Length >= 2 ? Geo : null;
        return extension switch
        {
            ".apt" or ".ap" => Airport,
            ".vor" or ".ndb" => Navaid,
            ".fix" => Fix,
            ".gts" or ".txi" => NamedPoint,
            ".vfi" => fields.Length > 1 && fields[1].Length == 4 && fields[1].Any(char.IsAsciiLetter) ? NamedPoint : VfrAltitude,
            ".elev" => ElevationPoint,
            ".sid" or ".str" => Formats.IsProcedureHeader(fields) ? Procedure : Vertex,
            ".vrt" => Formats.VfrRouteCoordinateField(fields,section) == 2 ? EnrouteVfr : VfrRoute,
            ".hold" => Holding,
            ".atc" => Atc,
            ".loa" => Loa,
            ".def" => Definition,
            _ => null
        };
    }

    internal static Color ColorFor(SectorField field, string token, IReadOnlyDictionary<string,GeoPoint> references) => field switch
    {
        SectorField.Keyword => Theme.Keyword,
        SectorField.Text or SectorField.Colour => Theme.String,
        SectorField.Attribute => Theme.SyntaxAttribute,
        SectorField.Frequency => Theme.SyntaxFrequency,
        SectorField.Designator => Theme.RunwayDesignator,
        SectorField.Elevation => Theme.RunwayElevation,
        SectorField.Heading => Theme.RunwayHeading,
        SectorField.Coordinate or SectorField.SecondCoordinate => references.ContainsKey(token) && Coordinates.IsReferenceToken(token)
            ? Theme.String : field == SectorField.Coordinate ? Theme.Number : Theme.RunwaySecondThreshold,
        _ => Theme.Text
    };
}
