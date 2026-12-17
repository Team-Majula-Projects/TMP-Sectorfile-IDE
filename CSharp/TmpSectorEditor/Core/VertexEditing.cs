namespace TmpSectorEditor.Core;

public static class VertexEditing
{
    public static string Delete(string text, IReadOnlyList<Shape> shapes, Vertex vertex)
    {
        const string stale = "The coordinate changed; the map was refreshed. Select the point again.";
        var shape = shapes.FirstOrDefault(shape => shape.Vertices.Contains(vertex));
        if (shape == null || vertex.Offset < 0 || vertex.Offset + vertex.Length > text.Length ||
            !text.AsSpan(vertex.Offset,vertex.Length).SequenceEqual(vertex.Literal)) throw new InvalidOperationException(stale);
        (int Start,int Length,string Value) RemoveRow(int line)
        {
            var item = Geometry.Rows(text).First(row => row.Number == line); int end = text.IndexOf('\n',item.Offset); end = end < 0 ? text.Length : end + 1;
            int comment = item.Text.IndexOf("//",StringComparison.Ordinal);
            string value = comment < 0 ? "" : item.Text[..(item.Text.Length - item.Text.TrimStart().Length)] + item.Text[comment..] + text[(item.Offset + item.Text.Length)..end];
            return (item.Offset,end - item.Offset,value);
        }
        string Apply(params (int Start,int Length,string Value)[] changes)
        {
            foreach (var change in changes.OrderByDescending(change => change.Start)) text = text.Remove(change.Start,change.Length).Insert(change.Start,change.Value);
            return text;
        }
        if (shape.Role is ".sid" or ".str")
        {
            var markers = shapes.Where(other => other != shape && other.Route?.Key == shape.Route?.Key && other.Vertices.All(point => point.Point == vertex.Point))
                .SelectMany(other => other.Vertices).Select(point => point.Line).Distinct().Select(RemoveRow).ToArray();
            // Generated waypoint labels are isolated paths with two identical
            // coordinates. Delete the point, not just one of its duplicate rows.
            if (shape.Vertices.Count > 1 && shape.Vertices.All(point => point.Point == vertex.Point))
                return Apply(shape.Vertices.Select(point => point.Line).Distinct().Select(RemoveRow).Concat(markers).ToArray());
            var row = Geometry.Rows(text).First(item => item.Number == vertex.Line);
            var fields = row.Text.Split("//",2)[0].Split(';',StringSplitOptions.TrimEntries);
            // Keep a standalone <br> at the next point, including when that
            // surviving point has its own information/label on the next row.
            bool startsBranch = fields.Length > 2 && fields[2].Equals("<br>",StringComparison.OrdinalIgnoreCase) && shape.Vertices.Count > 1 && shape.Vertices[0].Offset == vertex.Offset;
            if (shape.Vertices.Count > 2 && shape.Vertices[0].Point == shape.Vertices[^1].Point && vertex.Point == shape.Vertices[0].Point)
            {
                var first = RemoveRow(shape.Vertices[0].Line); var last = RemoveRow(shape.Vertices[^1].Line);
                string newline = text.Contains("\r\n",StringComparison.Ordinal) ? "\r\n" : "\n";
                var start = startsBranch ? (shape.Vertices[0].Offset,shape.Vertices[0].Length,shape.Vertices[1].Literal) : first;
                return Apply(markers.Append(start).Append((last.Start,last.Length,shape.Vertices[1].Literal + ";;" + newline + last.Value)).ToArray());
            }
            if (startsBranch) return Apply(markers.Append((vertex.Offset,vertex.Length,shape.Vertices[1].Literal)).ToArray());
            return Apply(markers.Append(RemoveRow(vertex.Line)).ToArray());
        }
        // GEO contours store every edge on a separate row. Join the two incident
        // edges, retaining the neighbouring row's colour, spelling and comment.
        bool Segment(Shape item) => Formats.Lines.Contains(item.Role) && !item.Polygon && item.Vertices.Count == 2 && item.Vertices[0].Line == item.Vertices[1].Line;
        if (Segment(shape))
        {
            var segments = shapes.Where(item => Segment(item) && item.Role == shape.Role && item.Outline == shape.Outline && item.Width == shape.Width).ToDictionary(item => item.Vertices[0].Line);
            int first = vertex.Line, last = vertex.Line;
            bool Touch(Shape a, Shape b) => a.Vertices.Any(point => b.Vertices.Any(other => point.Point == other.Point));
            while (segments.TryGetValue(first - 1,out var previous) && Touch(previous,segments[first])) first--;
            while (segments.TryGetValue(last + 1,out var next) && Touch(segments[last],next)) last++;
            var adjacent = segments.Where(item => item.Key != vertex.Line &&
                (Math.Abs(item.Key - vertex.Line) == 1 || vertex.Line == first && item.Key == last || vertex.Line == last && item.Key == first) &&
                item.Value.Vertices.Count(point => point.Point == vertex.Point) == 1).Select(item => item.Value).ToArray();
            if (adjacent.Length == 1)
            {
                var neighbour = adjacent[0].Vertices.Single(point => point.Point == vertex.Point);
                var other = shape.Vertices.SingleOrDefault(point => point.Point != vertex.Point);
                if (other != null) return Apply(RemoveRow(vertex.Line),(neighbour.Offset,neighbour.Length,other.Literal));
            }
            return Apply(RemoveRow(vertex.Line));
        }
        if (shape.Polygon)
        {
            var remove = shape.Vertices[0].Point == shape.Vertices[^1].Point && vertex.Point == shape.Vertices[0].Point
                ? new[] { shape.Vertices[0],shape.Vertices[^1] }.DistinctBy(point => point.Offset).ToArray() : [vertex];
            if (shape.Vertices.Except(remove).Select(point => point.Point).Distinct().Count() < 2) throw new FormatException("A polygon must retain at least two vertices.");
            return Apply(remove.Select(point =>
            {
                int length = point.Length;
                if (point.Offset + length < text.Length && text[point.Offset + length] == ';') length++;
                return (point.Offset,length,"");
            }).ToArray());
        }
        if (shape.Vertices.Count(point => point.Line == vertex.Line) == 1) return Apply(RemoveRow(vertex.Line));
        throw new FormatException("This vertex cannot be deleted in this format.");
    }
}
