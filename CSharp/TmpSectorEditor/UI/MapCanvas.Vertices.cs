using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MapCanvas
{
    const string VertexSelectionHint = "Click a vertex to show it in the editor. Ctrl+click selects the chain between // comments.";
    bool TrySelectVertex(PointF point,bool chain)
    {
        selectedVertex = HitVertex(point); selectedChain = null; preview.Clear();
        if (selectedVertex is not {} selected) return false;
        selectedObject = null;
        if (chain)
        {
            var rows = Geometry.Rows(selected.Doc.Text).ToArray(); int first = selected.Vertex.Line - 1,last = first + 1;
            bool Boundary(int index) => rows[index].Text.TrimStart().StartsWith("//",StringComparison.Ordinal) || rows[index].Text.TrimStart().StartsWith('[');
            while (first > 0 && !Boundary(first - 1)) first--;
            while (last < rows.Length && !Boundary(last)) last++;
            selectedChain = (selected.Doc,rows[first].Offset,last < rows.Length ? rows[last].Offset : selected.Doc.Text.Length,selected.Doc.Text);
        }
        ObjectSelectionChanged?.Invoke(); Invalidate(); return true;
    }
    void PublishVertexSelection()
    {
        if (selectedChain is {} chain) SourceRangeSelected?.Invoke(chain.Doc,chain.Start,chain.End - chain.Start);
        else if (selectedVertex is {} point) SourceSelected?.Invoke(point.Doc,point.Vertex);
    }
    IEnumerable<Vertex> EditableVertexPeers(Document document,Vertex vertex)
    {
        var shapes = Project.Shapes(document); IEnumerable<Shape> peers = shapes; int begin = 0,end = int.MaxValue;
        if (EditMode == MapEditMode.Air)
        {
            var selected = shapes.FirstOrDefault(shape => shape.Vertices.Any(point => point.Offset == vertex.Offset));
            if (selected?.Route is {} route) peers = shapes.Where(shape => shape.Route?.Key == route.Key);
            else if (selected != null && AirPointShape(selected)) peers = shapes.Where(AirPointShape);
            else if (Geometry.Objects(document.Text).FirstOrDefault(range => vertex.Offset >= range.Start && vertex.Offset < range.End) is {} range)
                { begin = range.Start; end = range.End; }
        }
        return peers.SelectMany(shape => shape.Vertices).Where(point => point.Offset >= begin && point.Offset < end && point.Point == vertex.Point).DistinctBy(point => point.Offset);
    }
}
