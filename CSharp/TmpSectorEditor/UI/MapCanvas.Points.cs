using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MapCanvas
{
    (Document Doc,Vertex Vertex,NativePoint Point,int Offset)? SelectedNativePoint()
    {
        if (selectedVertex is not {} selected) return null;
        return NativePointAt(selected.Doc,selected.Vertex);
    }
    (Document Doc,Vertex Vertex,NativePoint Point,int Offset)? NativePointAt(Document doc,Vertex vertex)
    {
        var shape = Project.Shapes(doc).FirstOrDefault(shape => AirPointShape(shape) && shape.Vertices[0].Offset == vertex.Offset);
        if (shape == null) return null;
        var row = Geometry.Rows(doc.Text).FirstOrDefault(row => row.Number == vertex.Line);
        var point = NativePoint.Read(shape.Role,row.Text ?? "",Project.References);
        return point == null ? null : (doc,vertex,point,row.Offset);
    }
    public void EditSelectedPoint()
    {
        if (!Editing) return;
        var native = SelectedNativePoint();
        if (native == null && selectedObject is {} obj && obj.Vertices.Count == 1) native = NativePointAt(obj.Doc,obj.Vertices[0]);
        if (native is not {} selected) return;
        string original = selected.Doc.Text;
        Dialogs.PointEditor(FindForm()!,L,this,selected.Point.Position,selected.Point,(row,format) =>
        {
            if (selected.Doc.Text != original) throw new InvalidOperationException("The coordinate changed; the map was refreshed. Select the point again.");
            string changed = original.Remove(selected.Offset,selected.Point.Row.Length).Insert(selected.Offset,row);
            // Older editor-created points have a recipe as well as a native row.
            // Keep its name/position in sync without replacing optional fields.
            var range = Geometry.Objects(original).FirstOrDefault(range => selected.Offset >= range.Start && selected.Offset < range.End);
            if (range != null && ObjectParameters.Read(original[range.Start..range.End],selected.Point.Format,out _) is { Kind: "Point" } recipe)
            {
                var updated = NativePoint.Read(selected.Point.Format,row,Project.References)!;
                var metadata = Geometry.Rows(original).FirstOrDefault(line => line.Offset >= range.Start && line.Offset < selected.Offset && line.Text.StartsWith("// @parameters-v1 ",StringComparison.Ordinal));
                if (metadata.Text != null)
                {
                    string value = (recipe with { Anchor = updated.Position,Text = updated.Name,Airport = updated.Format is ".gts" or ".txi" ? updated.Fields[1].Trim() : recipe.Airport }).Drawing().Split('\n',2)[0];
                    changed = changed.Remove(metadata.Offset,metadata.Text.Length).Insert(metadata.Offset,value);
                }
            }
            if (changed != original) Edited?.Invoke(selected.Doc,changed);
            var vertex = Project.Shapes(selected.Doc).SelectMany(shape => shape.Vertices).FirstOrDefault(vertex => vertex.Line == selected.Vertex.Line);
            selectedObject = null; selectedVertex = vertex == null ? null : (selected.Doc,vertex); ObjectSelectionChanged?.Invoke(); RefreshScene();
        });
    }
}
