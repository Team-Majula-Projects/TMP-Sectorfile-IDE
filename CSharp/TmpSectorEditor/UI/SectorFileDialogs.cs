using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static class SectorFileDialogs
{
    static readonly Dictionary<string,string> labels = new(StringComparer.OrdinalIgnoreCase)
    {
        [".geo"] = "GEO lines",[".tfl"] = "Filled polygons",[".fix"] = "FIX points",[".vor"] = "VOR navigation aids",[".ndb"] = "NDB navigation aids",
        [".sid"] = "SID departure procedures",[".str"] = "STAR and approach procedures",[".vrt"] = "VFR routes",[".hold"] = "Holding patterns",
        [".fir"] = "FIR boundaries",[".artcc"] = "Airspace boundaries",[".airspace"] = "Airspace boundaries",
        [".hartcc"] = "Upper airspace boundaries",[".hairspace"] = "Upper airspace boundaries",[".lartcc"] = "Lower airspace boundaries",[".lairspace"] = "Lower airspace boundaries",
        [".awy"] = "Airways",[".awh"] = "Upper airways",[".hairway"] = "Upper airways",[".awl"] = "Lower airways",[".lairway"] = "Lower airways",
        [".mva"] = "Minimum vectoring altitudes",[".apt"] = "Airports",[".ap"] = "Airports",[".rw"] = "Runway data",[".rwy"] = "Runway data and outlines",
        [".gts"] = "Gates and parking stands",[".txi"] = "Taxiway labels",[".vfi"] = "VFR points",[".elev"] = "Elevation labels",
        [".def"] = "Colour definitions",[".clr"] = "Colour scheme",[".atc"] = "ATC positions",[".atis"] = "ATIS definitions",[".sym"] = "Custom symbols",
        [".loa"] = "Letters of agreement",[".cpr"] = "ATC profile",[".isc"] = "ISC sector",[".sct"] = "SCT sector",
        [".danger"] = "Danger areas",[".restrict"] = "Restricted areas",[".restricted"] = "Restricted areas",[".prohibit"] = "Prohibited areas",[".prohibited"] = "Prohibited areas",
        [".bld"] = "Buildings",[".apr"] = "Aprons",[".pier"] = "Piers",[".txo"] = "Taxiway outlines",[".txc"] = "Taxiway centrelines",[".stp"] = "Stop bars",
        [".fcl"] = "FCL polygons with ATC activation"
    };
    // Reading legacy files remains supported, but creation offers current types.
    public static IReadOnlyList<string> Extensions { get; } = Array.AsReadOnly(labels.Keys.Concat(Formats.Extensions.Order(StringComparer.OrdinalIgnoreCase)).Where(ext => Formats.Extensions.Contains(ext) && !Formats.Discouraged("file" + ext)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    public static string Caption(Localization l,string extension) => l.T(labels.GetValueOrDefault(extension,"Sector file")) + " (*" + extension + ")";
    public static bool Within(string root,string path)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)); path = Path.GetFullPath(path);
        return root.Equals(Path.TrimEndingDirectorySeparator(path),StringComparison.OrdinalIgnoreCase) || path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    }
    public static string TargetPath(string root,string folder,string name,string extension)
    {
        if (!Extensions.Contains(extension,StringComparer.OrdinalIgnoreCase)) throw new FormatException("Choose a supported sector file type.");
        name = name.Trim();
        if (name.Length == 0) throw new FormatException("Enter a file name.");
        if (name is "." or ".." || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || System.Text.RegularExpressions.Regex.IsMatch(name.Split('.')[0],@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$",System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)) throw new FormatException("Choose a valid file name.");
        string entered = Formats.Ext(name);
        if (entered.Length > 0 && !Extensions.Contains(entered,StringComparer.OrdinalIgnoreCase)) throw new FormatException("Choose a supported sector file type.");
        string directory = Path.GetFullPath(string.IsNullOrWhiteSpace(folder) ? root : Path.IsPathRooted(folder) ? folder : Path.Combine(root,folder));
        if (!Within(root,directory)) throw new FormatException("Choose a folder inside the current sector.");
        if (!Directory.Exists(directory)) throw new FormatException("The selected folder does not exist.");
        string filename = entered.Length == 0 ? name + extension : entered.Equals(extension,StringComparison.OrdinalIgnoreCase) ? name : Path.ChangeExtension(name,extension);
        return Path.Combine(directory,filename);
    }
}
