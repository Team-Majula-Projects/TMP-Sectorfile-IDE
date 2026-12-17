namespace TmpSectorEditor.Core;

public sealed record IscSection(string Name,string Description)
{
    public string Header => "[" + Name + "]";
    public string? FileFormats => Name switch
    {
        "INFO" => null,
        "AIRPORT" or "AIRPORTS" => ".apt, .ap",
        "AIRSPACE" or "ARTCC" => ".airspace, .artcc, .fir",
        "AIRSPACE HIGH" or "ARTCC HIGH" => ".hairspace, .hartcc, .airspace, .artcc",
        "AIRSPACE LOW" or "ARTCC LOW" => ".lairspace, .lartcc, .airspace, .artcc",
        "FILLCOLOR" => ".tfl, .fcl",
        "RUNWAY" => ".rw, .rwy",
        "COLORSCHEME" => ".clr",
        "PROFILE" => ".cpr",
        "SYMBOLS" => ".sym",
        "VFRENR" => ".vfi",
        "HOLDENR" => ".hold",
        "ATC" => ".atc",
        "ATIS" => ".atis",
        _ => Formats.Sections.GetValueOrDefault(Name)
    };
}
public sealed record IscSectionHeader(string Name,int Line,int Column,int Length,int Offset);
public static class IscSections
{
    // IVAO Aurora specification, including its documented AIRPORTS alias.
    // Do not suggest editor-only aliases or the AIRPSACE typo in an example.
    public const string Documentation = "https://wiki.ivao.aero/en/home/devops/manuals/SectorFile_Definition";
    public static IReadOnlyList<IscSection> All { get; } = Array.AsReadOnly(new IscSection[]
    {
        new("INFO","Sector centre, scale, variation and folders."),
        new("COLORSCHEME","Colour scheme file (.clr)."),
        new("PROFILE","Profile settings loaded with the sector."),
        new("DEFINE","Named colour definitions (.def)."),
        new("AIRPORT","Airports and their coordinates (.apt)."),
        new("AIRPORTS","Airport definitions; alias of AIRPORT."),
        new("ELEVATION","Elevation labels (.elev)."),
        new("SYMBOLS","Custom symbol files (.sym)."),
        new("RUNWAY","Runway ends and runway data (.rw, .rwy)."),
        new("FIXES","IFR fixes and coordinates (.fix)."),
        new("VOR","VOR navigation aids (.vor)."),
        new("NDB","NDB navigation aids (.ndb)."),
        new("HIGH AIRWAY","Upper airways (.awh)."),
        new("LOW AIRWAY","Lower airways (.awl)."),
        new("SID","Departure procedures (.sid)."),
        new("STAR","Arrival and approach procedures (.str)."),
        new("VFRFIX","Airport VFR reporting points (.vfi)."),
        new("VFRROUTE","Airport VFR routes (.vrt)."),
        new("VFRENR","En-route VFR reporting points (.vfi)."),
        new("VFRRTEENR","En-route VFR routes (.vrt)."),
        new("HOLDENR","En-route holding patterns (.hold)."),
        new("ARTCC","Airspace boundaries and labels (.artcc)."),
        new("ARTCC HIGH","Upper airspace boundaries (.hartcc)."),
        new("ARTCC LOW","Lower airspace boundaries (.lartcc)."),
        new("AIRSPACE","Airspace boundaries (.airspace)."),
        new("AIRSPACE HIGH","Upper airspace boundaries (.hairspace)."),
        new("AIRSPACE LOW","Lower airspace boundaries (.lairspace)."),
        new("MVA","Minimum vectoring altitude areas (.mva)."),
        new("GEO","Geographical and ground lines (.geo)."),
        new("FILLCOLOR","Static (.tfl) and ATC-activated (.fcl) filled polygons."),
        new("TAXIWAY","Taxiway labels (.txi)."),
        new("GATES","Gate and parking stand labels (.gts)."),
        new("ATC","ATC positions and frequencies (.atc)."),
        new("ATIS","ATIS definitions (.atis).")
    });
    public static string[] Values(string prefix) => All.Where(section => section.Name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)).Select(section => section.Header).ToArray();
    public static IscSection? Find(string header) => All.FirstOrDefault(section => section.Header.Equals(header,StringComparison.OrdinalIgnoreCase));
    public static IscSection? HeaderAt(string text,int offset)
    {
        if (offset < 0 || offset >= text.Length) return null;
        int start = offset == 0 ? 0 : text.LastIndexOf('\n',offset - 1) + 1;
        int end = text.IndexOf('\n',offset);
        if (end < 0) end = text.Length;
        var row = text.AsSpan(start,end - start);
        if (!row.TrimStart().StartsWith("[") || !TryHeader(row,out string name,out int column,out int length)) return null;
        int position = offset - start;
        return position >= column && position < column + length ? All.FirstOrDefault(section => section.Name == name) : null;
    }
    public static bool TryHeader(ReadOnlySpan<char> row,out string name,out int column,out int length)
    {
        name = ""; column = length = 0;
        int comment = row.IndexOf("//"); if (comment >= 0) row = row[..comment];
        var trimmed = row.Trim();
        if (trimmed.Length < 3 || trimmed[0] != '[' || trimmed[^1] != ']') return false;
        var inner = trimmed[1..^1].Trim();
        if (inner.Length == 0 || inner.ContainsAny('[',']')) return false;
        column = row.Length - row.TrimStart().Length; length = trimmed.Length;
        name = inner.ToString().ToUpperInvariant(); return true;
    }
    public static List<IscSectionHeader> Headers(string text,CancellationToken token = default)
    {
        // Scan spans rather than allocating a string for every coordinate row.
        var result = new List<IscSectionHeader>(); int offset = 0,line = 1;
        while (offset <= text.Length)
        {
            token.ThrowIfCancellationRequested();
            int end = text.IndexOf('\n',offset); if (end < 0) end = text.Length;
            var row = text.AsSpan(offset,end - offset);
            if (row.TrimStart().StartsWith("[") && TryHeader(row,out string name,out int column,out int length)) result.Add(new(name,line,column,length,offset + column));
            if (end == text.Length) break; offset = end + 1; line++;
        }
        return result;
    }
}
