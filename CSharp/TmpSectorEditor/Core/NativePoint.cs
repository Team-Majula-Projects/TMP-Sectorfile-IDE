namespace TmpSectorEditor.Core;

// Edit native records without discarding optional fields or an inline comment.
public sealed record NativePoint(string Format,string Row,GeoPoint Position)
{
    public int CoordinateField => Formats.PointFields[Format];
    public string[] Fields { get { string data = Row.Split("//",2)[0].TrimEnd(); return (data.EndsWith(';') ? data[..^1] : data).Split(';'); } }
    public string Name => Fields[0].Trim();
    public static NativePoint? Read(string format,string row,IReadOnlyDictionary<string,GeoPoint>? references = null)
        => Formats.PointFields.TryGetValue(format,out int field) && Geometry.Field(row,1,0,field,references) is {} vertex ? new(format,row,vertex.Point) : null;
    public static NativePoint Create(string format,GeoPoint position)
    {
        var hint = FormatHelp.Get("point" + format,"",1,0) ?? throw new FormatException("The figure format must match the current file.");
        int field = Formats.PointFields[format]; var fields = Enumerable.Repeat("",Math.Max(hint.Fields.Count,field + 2)).ToArray();
        var pair = position.Pair.Split(';'); fields[field] = pair[0]; fields[field + 1] = pair[1];
        if (format == ".fix") { fields[3] = "0"; fields[4] = "0"; }
        if (format is ".vor" or ".ndb" or ".vfi") fields[4] = "0";
        if (format == ".vor") fields[5] = "0";
        if (format is ".apt" or ".ap") { fields[1] = "0"; fields[2] = "0"; fields[6] = "2"; fields[7] = "0"; }
        if (format == ".elev") fields[3] = "0";
        return new(format,string.Join(';',fields) + ";",position);
    }
    public string Update(string name,GeoPoint position,IReadOnlyDictionary<int,string> values)
    {
        if (string.IsNullOrWhiteSpace(name) || !position.IsValid || Math.Abs(position.Lat) > 85) throw new FormatException("Enter a point name and valid coordinates.");
        if (values.Values.Append(name).Any(value => value.IndexOfAny([';','\r','\n']) >= 0 || value.Contains("//",StringComparison.Ordinal))) throw new FormatException("Use Latin letters, digits, _ or -.");
        int comment = Row.IndexOf("//",StringComparison.Ordinal); string data = comment < 0 ? Row : Row[..comment];
        string ending = data[(data.TrimEnd().Length)..] + (comment < 0 ? "" : Row[comment..]);
        bool terminated = data.TrimEnd().EndsWith(';');
        var fields = data.TrimEnd().Split(';').ToList(); if (terminated) fields.RemoveAt(fields.Count - 1);
        int originalCount = fields.Count;
        void Set(int index,string value)
        {
            while (fields.Count <= index) fields.Add("");
            string old = fields[index];
            if (old.Trim() != value.Trim()) fields[index] = old[..(old.Length - old.TrimStart().Length)] + value.Trim() + old[old.TrimEnd().Length..];
        }
        foreach (var value in values) if (value.Key != 0 && value.Key != CoordinateField && value.Key != CoordinateField + 1) Set(value.Key,value.Value);
        Set(0,name);
        if (position != Position) { var pair = position.Pair.Split(';'); Set(CoordinateField,pair[0]); Set(CoordinateField + 1,pair[1]); }
        while (fields.Count > originalCount && fields[^1].Length == 0) fields.RemoveAt(fields.Count - 1);
        return string.Join(';',fields) + (terminated ? ";" : "") + ending;
    }
}
