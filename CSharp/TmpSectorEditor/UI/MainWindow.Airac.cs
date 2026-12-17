using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    void OpenAiracImport()
    {
        if(Map.EditMode != MapEditMode.Air) return;
        Dialogs.ImportAirac(this,L,Map,ReplaceAiracFile);
    }

    bool ReplaceAiracFile(AiracImportPlan plan,string target)
    {
        if(Project.Documents.Values.Concat(documentTabs.Keys).Append(Current).Any(document =>
            document.Dirty && string.Equals(document.Path,target,StringComparison.OrdinalIgnoreCase)))
        {
            Dialogs.Info(this,L,"Import AIRAC within FIR","Save changes in the selected file before importing AIRAC.");
            return false;
        }
        AiracImportWriter.ReplaceFile(plan,target);
        var document=Project.Open(target,true); document.Visible=document.InLayerList=true;
        if(string.Equals(Current.Path,target,StringComparison.OrdinalIgnoreCase)) SetDocument(document);
        Project.RefreshSymbols(); BuildTree(); RefreshLayers(); RefreshDocument(); Map.Fit();
        SetStatus(L.T("File updated from AIRAC")+" · "+Path.GetFileName(target)); return true;
    }
}
