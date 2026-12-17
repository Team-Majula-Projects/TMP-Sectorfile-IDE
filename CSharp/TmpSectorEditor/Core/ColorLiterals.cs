using System.Globalization;

namespace TmpSectorEditor.Core;

public sealed record ColorLiteral(int Offset, int Length, string Text, Color Color)
{
    public string WithColor(Color chosen)
    {
        if (chosen.R == Color.R && chosen.G == Color.G && chosen.B == Color.B) return Text;
        string core = Text.Trim('<', '>'); string rgb = $"{chosen.R:X2}{chosen.G:X2}{chosen.B:X2}";
        bool lower = core.Any(c => c is >= 'a' and <= 'f') && !core.Any(c => c is >= 'A' and <= 'F');
        if (lower) rgb = rgb.ToLowerInvariant();
        string value;
        if (core.StartsWith('#'))
        {
            // Aurora's optional AA byte is opacity, not another RGB component.
            // The RGB picker keeps it exactly as written in the source.
            if (core.Length == 9) value = core[..3] + rgb;
            else if (core.Length == 4 && rgb[0] == rgb[1] && rgb[2] == rgb[3] && rgb[4] == rgb[5]) value = $"#{rgb[0]}{rgb[2]}{rgb[4]}";
            else value = "#" + rgb;
        }
        else if (core.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) value = core[..2] + rgb;
        else if (core.StartsWith('$'))
        {
            // Retain the legacy Delphi BGR convention already supported by the editor.
            bool argb = core.Length == 9 && core.StartsWith("$FF", StringComparison.OrdinalIgnoreCase);
            string bgr = rgb[4..6] + rgb[2..4] + rgb[..2];
            value = (core.Length == 9 ? core[..3] : "$") + (argb ? rgb : bgr);
        }
        else
        {
            char separator = core.StartsWith('%') ? ':' : ',';
            string[] parts = core.Split(separator); int[] channels = [chosen.R, chosen.G, chosen.B];
            for (int i = 0; i < 3; i++)
            {
                string part = parts[i]; int start = 0;
                while (start < part.Length && !char.IsAsciiDigit(part[start])) start++;
                int end = start; while (end < part.Length && char.IsAsciiDigit(part[end])) end++;
                parts[i] = part[..start] + channels[i].ToString(CultureInfo.InvariantCulture) + part[end..];
            }
            value = string.Join(separator, parts);
        }
        return (Text.StartsWith('<') ? "<" : "") + value + (Text.EndsWith('>') ? ">" : "");
    }
}

public static class ColorLiterals
{
    // Scan just one row, without regexes or allocations for non-colour fields.
    // Offsets refer to the original document, including surrounding whitespace.
    public static IReadOnlyList<ColorLiteral> InRow(ReadOnlySpan<char> row, int offset = 0, string? path = null)
    {
        int comment = row.IndexOf("//"); if (comment >= 0) row = row[..comment];
        var trimmed = row.TrimStart();
        if (trimmed.IsEmpty || trimmed[0] is ';' or '[') return Array.Empty<ColorLiteral>();
        if (Formats.IsFileReference(path,row)) return Array.Empty<ColorLiteral>();
        List<ColorLiteral>? result = null;
        int position = 0;
        while (position < row.Length)
        {
            int end = row[position..].IndexOf(';'); end = end < 0 ? row.Length : position + end;
            var field = row[position..end]; var token = field.Trim(); var bare = token.Trim("<>");
            if (!bare.IsEmpty && (bare[0] is '#' or '$' or '%' || bare.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || bare.Count(',') == 2))
            {
                string literal = token.ToString();
                if (Formats.ColorValue(literal) is {} value)
                {
                    var color = ColorTranslator.FromHtml(value);
                    if (bare.Length == 9 && bare[0] == '#') color = Color.FromArgb(byte.Parse(bare.Slice(1,2), NumberStyles.HexNumber, CultureInfo.InvariantCulture), color);
                    int start = position + field.Length - field.TrimStart().Length;
                    (result ??= []).Add(new(offset + start, token.Length, literal, color));
                }
            }
            position = end + 1;
        }
        return result ?? (IReadOnlyList<ColorLiteral>)Array.Empty<ColorLiteral>();
    }
}
