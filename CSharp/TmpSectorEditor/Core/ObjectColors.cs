namespace TmpSectorEditor.Core;

public static class ObjectColors
{
    sealed record Field(int Offset,int Length,string Token,bool Wrapped,string Prefix = "",string Suffix = "");
    static List<Field> Fields(string text,string? path,ObjectRange range,IReadOnlyDictionary<string,GeoPoint>? references)
    {
        var result = new List<Field>(); string extension = Formats.Ext(path), effective = extension; bool polygonSection = false;
        foreach (var row in Geometry.Rows(text))
        {
            if (row.Offset >= range.End) break;
            string trimmed = row.Text.TrimStart();
            if (trimmed.StartsWith('['))
            {
                string section = trimmed.Trim('[',']',' ').ToUpperInvariant();
                if (extension == ".isc") effective = Formats.Sections.GetValueOrDefault(section,"");
                polygonSection = section is "FILLCOLOR" or "POLYGONS" or "POLYGON" or "REGIONS"; continue;
            }
            if (row.Offset < range.Start || trimmed.Length == 0 || trimmed.StartsWith("//") || trimmed.StartsWith(';') || Formats.IsFileReference(path,row.Text)) continue;
            int limit = row.Text.IndexOf("//",StringComparison.Ordinal); if (limit < 0) limit = row.Text.Length;
            var fields = new List<(int Start,int End)>(); int start = 0;
            for (int i = 0; i <= limit; i++) if (i == limit || row.Text[i] == ';') { fields.Add((start,i)); start = i + 1; }
            void Add(int index)
            {
                if (index >= fields.Count) return;
                var span = fields[index]; var value = row.Text.AsSpan(span.Start,span.End - span.Start); var token = value.Trim();
                int offset = span.Start + value.Length - value.TrimStart().Length;
                result.Add(new(row.Offset + offset,token.Length,token.ToString(),token.StartsWith("<") && token.EndsWith(">")));
            }
            bool header = fields.Count >= 4 && (Formats.Polygon.Contains(effective) || polygonSection || row.Text.AsSpan(0,fields[0].End).Trim().Equals("STATIC",StringComparison.OrdinalIgnoreCase)) && Geometry.Field(row.Text,row.Number,row.Offset,0,references) == null;
            if (header) { Add(1); Add(3); continue; }
            if (!Formats.Lines.Contains(effective) || Geometry.Field(row.Text,row.Number,row.Offset,0,references) == null || Geometry.Field(row.Text,row.Number,row.Offset,2,references) == null) continue;
            if (fields.Count > 4 && !row.Text.AsSpan(fields[4].Start,fields[4].End - fields[4].Start).Trim().IsEmpty) Add(4);
            else if (fields.Count > 4)
            {
                var field = fields[4]; string suffix = field.End < limit && row.Text[field.End] == ';' ? "" : ";";
                result.Add(new(row.Offset + field.Start,0,"",false,"",suffix));
            }
            else
            {
                int position = limit; while (position > 0 && char.IsWhiteSpace(row.Text[position - 1])) position--;
                string prefix = position > 0 && row.Text[position - 1] == ';' ? "" : ";";
                result.Add(new(row.Offset + position,0,"",false,prefix,";"));
            }
        }
        return result;
    }
    public static string? First(string text,string? path,ObjectRange range,IReadOnlyDictionary<string,GeoPoint>? references = null)
        => Fields(text,path,range,references).FirstOrDefault(field => field.Token.Length > 0)?.Token;
    public static string Replace(string text,string? path,ObjectRange range,string color,IReadOnlyDictionary<string,GeoPoint>? references = null)
    {
        string token = color.Trim().Trim('<','>');
        if (token.Length == 0 || token.Any(character => character is ';' or '\r' or '\n' or '<' or '>') || token.Contains("//",StringComparison.Ordinal)) throw new FormatException("Unknown colour: " + color);
        var fields = Fields(text,path,range,references);
        foreach (var field in fields.OrderByDescending(field => field.Offset))
        {
            string value = field.Prefix + (field.Wrapped ? "<" + token + ">" : token) + field.Suffix;
            if (text.AsSpan(field.Offset,field.Length).SequenceEqual(value)) continue;
            text = text.Remove(field.Offset,field.Length).Insert(field.Offset,value);
        }
        return text;
    }
}
