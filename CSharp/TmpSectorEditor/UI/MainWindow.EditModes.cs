using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    readonly Dictionary<MapTool,string> mapToolLabels = [];
    ComboBox? mapEditModeChoice;
    bool updatingMapEditMode;
    MapEditMode previousMapEditMode;
    readonly Dictionary<MapEditMode,string> modeDrawingColors = new() { [MapEditMode.Ground] = "APRON",[MapEditMode.Air] = "DEFA" };
    ComboBox BuildMapEditModes()
    {
        var choice = Theme.Combo([],195); choice.Name = "map-edit-mode"; choice.AccessibleName = L.T("Map editing mode"); choice.Margin = new Padding(4,5,4,0);
        mapEditModeChoice = choice;
        choice.SelectedIndexChanged += (_,_) => { if (!updatingMapEditMode && choice.SelectedIndex >= 0) Map.EditMode = (MapEditMode)choice.SelectedIndex; };
        Map.EditModeChanged += mode =>
        {
            if (previousMapEditMode != MapEditMode.View) modeDrawingColors[previousMapEditMode] = Map.DrawingColor;
            if (mode != MapEditMode.View)
            {
                Map.DrawingColor = modeDrawingColors[mode];
                if (colorChoice != null) SyncSelectedObjectColor();
            }
            previousMapEditMode = mode; RefreshMapEditMode();
        };
        L.Changed += RefreshMapEditMode;
        return choice;
    }
    void RefreshMapEditMode()
    {
        if (mapEditModeChoice == null) return;
        updatingMapEditMode = true;
        try
        {
            mapEditModeChoice.Items.Clear(); mapEditModeChoice.Items.AddRange(new[] { L.T("View"),L.T("Ground editing"),L.T("Air editing") });
            mapEditModeChoice.SelectedIndex = (int)Map.EditMode; mapEditModeChoice.AccessibleName = L.T("Map editing mode");
        }
        finally { updatingMapEditMode = false; }
        mapTools.SuspendLayout();
        foreach (var (tool,button) in toolButtons)
        {
            button.Visible = MapCanvas.ToolAvailable(Map.EditMode,tool);
            string key = Map.EditMode == MapEditMode.Air && tool == MapTool.Edit ? "Edit vertices and points" : Map.EditMode == MapEditMode.Air && tool == MapTool.Select ? "Select object / edit parameters" : mapToolLabels[tool];
            tooltips.SetToolTip(button,L.T(key)); button.AccessibleName = L.T(key);
        }
        foreach (Control control in mapTools.Controls) if (control.Tag is string tag && tag is "finish" or "undo" or "cancel") control.Visible = Map.EditMode == MapEditMode.Ground;
        mapTools.Visible = Map.Editing; mapTools.ResumeLayout();
    }
    void ActivateMapTool(MapTool tool)
    {
        if (!MapCanvas.ToolAvailable(Map.EditMode,tool)) return;
        if (Map.EditMode == MapEditMode.Air)
        {
            Map.SetTool(tool);
            var center = Map.ToGeo(new PointF(Map.Width / 2f,Map.Height / 2f));
            if (MapCanvas.ParameterFigureTool(tool)) OpenAirFigure(tool,center);
            else if (tool == MapTool.Holding) OpenHolding(center);
            else if (tool == MapTool.SmoothProcedure)
            {
                var initial = Dialogs.HoldingProcedureDefaults(Map,new ObjectParameters { Kind = "SmoothProcedure",Anchor = center,ProcedureName = "NEW_ROUTE",Color = Map.DrawingColor,SmoothRoute = new() { Input = Editor.SelectedText } });
                var append = CaptureAppendTarget(); Dialogs.ObjectParametersEditor(this,L,Map,initial,false,p => append(p.Drawing(),p.Extension),chooseFormat:true);
            }
            else if (tool == MapTool.AiracImport) OpenAiracImport();
            else if (tool == MapTool.ZonesImport) Dialogs.SpecialUseAirspace(this,L,Map,CaptureAppendTarget(true));
            return;
        }
        if (tool is MapTool.DashedLine or MapTool.LaunchPoint && !Dialogs.DrawingOptions(this,L,Map,tool == MapTool.LaunchPoint)) return;
        Map.SetTool(tool);
        if (tool is MapTool.Circle or MapTool.Rectangle or MapTool.DashedCircle or MapTool.DashedRectangle && (!Preferences.ManualFigures || Map.AutomaticFigureFormat == null))
            Dialogs.Figure(this,L,Map.ToGeo(new PointF(Map.Width / 2f,Map.Height / 2f)),tool is MapTool.Rectangle or MapTool.DashedRectangle,CaptureAppendTarget(),Map.DrawingColor,tool is MapTool.DashedCircle or MapTool.DashedRectangle);
    }
    void OpenAirFigure(MapTool tool,GeoPoint anchor)
    {
        if (Map.EditMode == MapEditMode.Air) Dialogs.AirFigure(this,L,Map,tool,anchor,CaptureAppendTarget());
    }
    void OpenHolding(GeoPoint near)
    {
        if (Map.EditMode == MapEditMode.Air) Dialogs.AirHolding(this,L,Map,near,CaptureAppendTarget());
        else if (Map.Editing) Dialogs.Holding(this,L,Map,near,CaptureAppendTarget());
    }
}
