using System.ComponentModel;
using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public enum MapEditMode { View, Ground, Air }

public sealed partial class MapCanvas
{
    MapEditMode editMode;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public MapEditMode EditMode
    {
        get => editMode;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (editMode == value) return;
            editMode = value; SetTool(MapTool.Pan); EditModeChanged?.Invoke(value); RefreshScene();
        }
    }
    public event Action<MapEditMode>? EditModeChanged;
    public event Action<MapTool,GeoPoint>? ParameterFigureRequested;
    public static bool ParameterFigureTool(MapTool tool) => tool is MapTool.Line or MapTool.DashedLine or MapTool.Polygon or MapTool.Circle or MapTool.DashedCircle or MapTool.Rectangle or MapTool.DashedRectangle;
    public static bool ToolAvailable(MapEditMode mode,MapTool tool) => mode switch
    {
        MapEditMode.View => tool == MapTool.Pan,
        MapEditMode.Ground => tool is not (MapTool.AiracImport or MapTool.ZonesImport or MapTool.Holding or MapTool.SmoothProcedure),
        MapEditMode.Air => tool is MapTool.Pan or MapTool.Select or MapTool.Edit or MapTool.Point or MapTool.Text or MapTool.Holding or MapTool.SmoothProcedure or MapTool.AiracImport or MapTool.ZonesImport || ParameterFigureTool(tool),
        _ => false
    };
    bool AirPointShape(Shape shape) => Formats.PointFields.ContainsKey(shape.Role) && shape.Vertices.Count == 1;
}
