using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MapCanvas
{
    internal Func<bool> CaptureDialogSelection()
    {
        var obj = selectedObject; var vertex = selectedVertex; var chain = selectedChain;
        var document = obj?.Doc ?? vertex?.Doc ?? chain?.Doc; string? original = document?.Text;
        return () =>
        {
            if (document != null && (!Editing || document.Text != original || !Project.Documents.Values.Contains(document))) { Status?.Invoke(L.T("The target changed while the dialog was open. Select it again.")); return false; }
            selectedObject = obj; selectedVertex = vertex; selectedChain = chain; preview.Clear(); ObjectSelectionChanged?.Invoke(); RefreshScene(); return true;
        };
    }
    public void ExportSelectedHoldingProcedure()
    {
        var parameters = SelectedParameters(out bool changedVertices);
        if (parameters is not { Kind: "Holding" }) return;
        var append = CaptureDrawnTarget(); Dialogs.ObjectParametersEditor(FindForm()!,L,this,Dialogs.HoldingProcedureDefaults(this,parameters),changedVertices,changed => append(changed.Drawing(),changed.Extension),chooseFormat:true);
    }
    public ObjectParameters? SelectedParameters(out bool changedVertices)
    {
        changedVertices = false;
        if (!Editing || selectedObject is not {} obj) return null;
        var range = Geometry.Objects(obj.Doc.Text).FirstOrDefault(range => range.Id == obj.Range.Id);
        if (range == null) return null;
        string body = obj.Doc.Text[range.Start..range.End];
        var parameters = ObjectParameters.Read(body,Formats.Ext(obj.Doc.Path),out changedVertices);
        return parameters == null ? null : parameters with { Color = ObjectColors.First(obj.Doc.Text,obj.Doc.Path,range,Project.References)?.Trim('<','>') ?? parameters.Color };
    }
    public void EditSelectedParameters()
    {
        if (!Editing || selectedObject is not {} obj) return;
        if (obj.Vertices.Count == 1 && NativePointAt(obj.Doc,obj.Vertices[0]) != null) { EditSelectedPoint(); return; }
        var parameters = SelectedParameters(out bool changedVertices);
        if (parameters == null) { Status?.Invoke(L.T("The original parameters are unavailable for this object.")); return; }
        string id = obj.Range.Id;
        var originalRange = Geometry.Objects(obj.Doc.Text).FirstOrDefault(range => range.Id == id); if (originalRange == null) return;
        string originalBody = obj.Doc.Text[originalRange.Start..originalRange.End];
        Dialogs.ObjectParametersEditor(FindForm()!,L,this,parameters,changedVertices,changed =>
        {
            var currentRange = Geometry.Objects(obj.Doc.Text).FirstOrDefault(range => range.Id == id);
            if (!Project.Documents.Values.Contains(obj.Doc) || currentRange == null) throw new InvalidOperationException("The target file is no longer open.");
            if (!Editing || obj.Doc.Text[currentRange.Start..currentRange.End] != originalBody) throw new InvalidOperationException("The target changed while the dialog was open. Select it again.");
            if (!SelectObject(obj.Doc,currentRange.Start + 1)) throw new InvalidOperationException("The target file is no longer open.");
            ReplaceSelectedParameters(id,changed);
        });
    }
    public bool ApplySelectedParameters(ObjectParameters parameters)
    {
        if (!Editing || selectedObject is not {} obj) return false;
        return ReplaceSelectedParameters(obj.Range.Id,parameters);
    }
    bool ReplaceSelectedParameters(string id,ObjectParameters parameters)
    {
        if (selectedObject is not {} obj || !Editing) return false;
        var range = Geometry.Objects(obj.Doc.Text).FirstOrDefault(range => range.Id == id); if (range == null) return false;
        var previous = SelectedParameters(out _);
        if (previous == null || previous.Extension != parameters.Extension) throw new FormatException("The figure format must match the current file.");
        string value = parameters.Drawing();
        string newline = obj.Doc.Text.Contains("\r\n",StringComparison.Ordinal) ? "\r\n" : "\n";
        int bodyStart = obj.Doc.Text.IndexOf('\n',range.Start) + 1;
        int bodyEnd = Geometry.Rows(obj.Doc.Text).First(row => row.Offset >= bodyStart && row.Offset < range.End && row.Text.TrimEnd() == "// @object end " + id).Offset;
        string replacement = value.Replace("\r\n","\n").TrimEnd().Replace("\n",newline) + newline;
        string text = obj.Doc.Text.Remove(bodyStart,bodyEnd - bodyStart).Insert(bodyStart,replacement);
        if (text == obj.Doc.Text) return false;
        Edited?.Invoke(obj.Doc,text); SelectObject(obj.Doc,range.Start + 1); RefreshScene(); return true;
    }
}
