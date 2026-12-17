using System.Text;
using System.Text.RegularExpressions;

namespace TmpSectorEditor.Core;

public static class HoldingProcedure
{
    public static string Drawing(ObjectParameters p)
    {
        if (!p.IsProcedureHolding) throw new FormatException("The figure format must match the current file.");
        var center = Figures.HoldingCenter(p.Anchor,p.Rotation,p.Variation,p.Leg,p.Radius,p.RightTurns);
        string header = Header(p with { Anchor = center },p.ProcedureFormat == ".str" ? 2 : 0);
        var chains = new List<List<GeoPoint>>();
        foreach (var stroke in Figures.HoldingStrokes(p.Anchor,p.Rotation,p.Variation,p.Leg,p.Radius,p.RightTurns,p.EffectiveArrowCount,p.Dashed,p.Dash,p.Gap))
        {
            if (chains.Count > 0 && chains[^1][^1] == stroke[0]) chains[^1].AddRange(stroke.Skip(1));
            else chains.Add([..stroke]);
        }
        var text = new StringBuilder("// Holding pattern\n"); text.Append(header);
        for (int i = 0; i < chains.Count; i++) for (int j = 0; j < chains[i].Count; j++)
        {
            var point = chains[i][j];
            string info = point == p.Anchor && !p.ReferencePoint.Any(c => c is ';' or ':' or '\r' or '\n' or '<' or '>') && !p.ReferencePoint.Contains("//",StringComparison.Ordinal) ? p.ReferencePoint : "";
            // Aurora starts another path on the first point carrying <br>.
            // All paths retain the same procedure header/visibility checkbox.
            ProcedureTrack.Append(text,point,info,newPath:i > 0 && j == 0);
        }
        return text.ToString();
    }
    public static string Header(ObjectParameters p,int type)
    {
        if (p.ProcedureFormat is not (".sid" or ".str")) throw new FormatException("The figure format must match the current file.");
        if (p.Airport.Length != 4 || !p.Airport.All(char.IsAsciiLetterOrDigit)) throw new FormatException("ICAO must contain four Latin letters or digits.");
        if (string.IsNullOrWhiteSpace(p.ProcedureName) || p.ProcedureName.Any(c => c is ';' or '\r' or '\n') || p.ProcedureName.Contains("//",StringComparison.Ordinal)) throw new FormatException("Enter a valid procedure name.");
        string runways = string.Join(':',p.Runways.Split(':').Select(r => r.Trim().ToUpperInvariant()));
        if (!Regex.IsMatch(runways,@"^(?:0?[1-9]|[12]\d|3[0-6])[LRC]?(?::(?:0?[1-9]|[12]\d|3[0-6])[LRC]?)*$",RegexOptions.CultureInvariant)) throw new FormatException("Enter runway numbers (01–36, separated by :).");
        return $"{p.Airport.ToUpperInvariant()};{runways};{p.ProcedureName.Trim()};{p.Anchor.Pair};{type};;0;\n";
    }
}
