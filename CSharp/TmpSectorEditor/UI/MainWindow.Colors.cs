using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    void ApplyColorScheme(string path)
    {
        Project.ApplyScheme(path); Preferences.ColorSchemePath=Path.GetFullPath(path); Preferences.Save(); RefreshColors(); Map.RefreshScene();
    }
    void RestoreColorScheme()
    {
        Project.Scheme.Clear(); foreach(var item in SectorProject.DefaultColors) Project.Scheme[item.Key]=item.Value;
        Preferences.ColorSchemePath=null; Preferences.Save(); Project.RefreshSymbols(); RefreshColors(); Map.RefreshScene();
    }
    void ChooseColorScheme()
    {
        using var picker=new OpenFileDialog { Filter="Aurora colour scheme|*.clr",FileName=Preferences.ColorSchemePath??"" };
        if(NativeDialogs.Show(picker,this)!=DialogResult.OK) return;
        try { ApplyColorScheme(picker.FileName); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException) { Dialogs.Error(this,L,ex.Message); }
    }
}
