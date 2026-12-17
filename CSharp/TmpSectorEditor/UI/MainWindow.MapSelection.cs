using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    void SelectMapSource(Document document,int start,int length)
    {
        if (!SwitchDocument(document)) return;
        Editor.Select(start,length); Editor.ScrollToCaret();
        if (Map.Editing && (Map.Tool == MapTool.Edit || Map.Tool == MapTool.Select && Map.ShowVertices)) Map.Focus();
        else Editor.Focus();
    }
}
