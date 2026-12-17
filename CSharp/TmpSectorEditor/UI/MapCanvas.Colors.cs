using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MapCanvas
{
    public event Action? ObjectSelectionChanged;
    public bool HasSelectedObject => Editing && Tool == MapTool.Select && selectedObject != null;
    public string? SelectedObjectColor
    {
        get
        {
            if (!HasSelectedObject || selectedObject is not {} obj) return null;
            var range = Geometry.Objects(obj.Doc.Text).FirstOrDefault(range => range.Id == obj.Range.Id);
            return range == null ? null : ObjectColors.First(obj.Doc.Text,obj.Doc.Path,range,Project.References);
        }
    }
    public bool RecolorSelected(string color)
    {
        if (!HasSelectedObject || selectedObject is not {} obj) return false;
        string token = color.Trim().Trim('<','>');
        if (Formats.ColorValue(token) == null && !Project.Colors.ContainsKey(token.ToUpperInvariant())) { Status?.Invoke(L.T("Unknown colour: " + token)); return false; }
        var range = Geometry.Objects(obj.Doc.Text).FirstOrDefault(range => range.Id == obj.Range.Id); if (range == null) { Cancel(); return false; }
        string value = ObjectColors.Replace(obj.Doc.Text,obj.Doc.Path,range,token,Project.References);
        if (value == obj.Doc.Text) return false;
        Edited?.Invoke(obj.Doc,value);
        if (obj.Doc.Text != value) return false;
        SelectObject(obj.Doc,range.Start + 1); RefreshScene(); return true;
    }
    public void RefreshObjectSelection()
    {
        if (selectedObject is not {} obj) return;
        var range = Geometry.Objects(obj.Doc.Text).FirstOrDefault(range => range.Id == obj.Range.Id);
        if (range == null) Cancel(); else SelectObject(obj.Doc,range.Start + 1);
    }
}
