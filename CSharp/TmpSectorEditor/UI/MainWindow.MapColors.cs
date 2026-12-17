using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    bool syncingMapColor;
    string MapColorToken()
    {
        string token = colorChoice.Text.Trim();
        if (System.Text.RegularExpressions.Regex.IsMatch(token,"^#?[0-9a-f]{6}$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)) token = "#" + token.TrimStart('#').ToUpperInvariant();
        return Formats.ColorValue(token) == null ? token.Trim('<','>').ToUpperInvariant() : token;
    }
    void SyncSelectedObjectColor()
    {
        string token = Map.SelectedObjectColor ?? Map.DrawingColor;
        syncingMapColor = true;
        try
        {
            colorChoice.Text = Formats.ColorValue(token) == null ? "<" + token.Trim('<','>') + ">" : token;
            colorSwatch.BackColor = Formats.ResolveColor(token,Project.Colors,"#808080");
        }
        finally { syncingMapColor = false; }
    }
    void CommitMapColor()
    {
        if (syncingMapColor) return;
        string token = MapColorToken();
        if (Formats.ColorValue(token) == null && !Project.Colors.ContainsKey(token.Trim('<','>').ToUpperInvariant())) { SetStatus(L.T("Unknown colour: " + token)); return; }
        if (Map.HasSelectedObject) { Map.RecolorSelected(token); SyncSelectedObjectColor(); } else UpdateDrawingColor();
    }
    bool SelectedColorShortcut(Keys key)
    {
        if (!colorChoice.ContainsFocus || !Map.HasSelectedObject || key is not ((Keys.Control | Keys.Z) or (Keys.Control | Keys.Y) or (Keys.Control | Keys.Shift | Keys.Z)) ||
            !MapColorToken().Trim('<','>').Equals(Map.SelectedObjectColor?.Trim('<','>'),StringComparison.OrdinalIgnoreCase)) return false;
        Undo(key != (Keys.Control | Keys.Z)); Map.RefreshObjectSelection(); Map.RefreshScene(); return true;
    }
    void ChooseMapColor()
    {
        var restore = Map.CaptureDialogSelection();
        using var dialog = new ColorDialog { Color = Formats.ResolveColor(MapColorToken(),Project.Colors,"#FFFFFF"), FullOpen = true, AnyColor = true };
        if (NativeDialogs.Show(dialog,this) != DialogResult.OK || !restore()) return;
        colorChoice.Text = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}"; CommitMapColor();
    }
}
