using System.Text;

namespace TmpSectorEditor.Core;

public static class ProcedureTrack
{
    public static void Append(StringBuilder text,GeoPoint point,string information = "",bool newPath = false)
    {
        // Aurora recognizes <br> only as a separate information value.
        // A labelled isolated point needs a break row followed by the same
        // coordinate with its label; the only resulting segment has zero length.
        if (newPath)
        {
            text.Append(point.Pair).Append(";<br>;\n");
            if (information.Length == 0) return;
        }
        text.Append(point.Pair).Append(';').Append(information).Append(";\n");
    }
    public static string RepairLegacyLabels(string text,out int repairs)
    {
        var changes = new List<(int Offset,int Length,string Value)>();
        foreach (var row in Geometry.Rows(text))
        {
            if (row.Text.TrimStart().StartsWith("//") || Geometry.Field(row.Text,row.Number,row.Offset,0,null) == null) continue;
            int a = row.Text.IndexOf(';'); if (a < 0) continue;
            int b = row.Text.IndexOf(';',a + 1); if (b < 0) continue;
            int c = row.Text.IndexOf(';',b + 1); if (c < 0) continue;
            int comment = row.Text.IndexOf("//",StringComparison.Ordinal); if (comment >= 0 && c > comment) continue;
            string info = row.Text[(b + 1)..c].Trim();
            if (info.Equals("<br>",StringComparison.OrdinalIgnoreCase) || !info.EndsWith("<br>",StringComparison.OrdinalIgnoreCase)) continue;
            string name = info[..^4]; if (name.Contains('<') || name.Contains('>')) continue;
            int end = text.IndexOf('\n',row.Offset);
            string newline = end >= 1 ? text[end - 1] == '\r' ? "\r\n" : "\n" : text.Contains("\r\n",StringComparison.Ordinal) ? "\r\n" : "\n";
            string prefix = row.Text[..(b + 1)];
            changes.Add((row.Offset,row.Text.Length,prefix + "<br>;" + newline + prefix + name + row.Text[c..]));
        }
        repairs = changes.Count;
        foreach (var change in changes.OrderByDescending(change => change.Offset)) text = text.Remove(change.Offset,change.Length).Insert(change.Offset,change.Value);
        return text;
    }
}
