using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public static partial class Dialogs
{
    public static List<GeoPoint> ParseFigurePath(string text,IReadOnlyDictionary<string,GeoPoint> references)
    {
        var result = new List<GeoPoint>();
        foreach (var row in Geometry.Rows(text))
        {
            if (string.IsNullOrWhiteSpace(row.Text)) continue;
            var vertex = Geometry.Field(row.Text,row.Number,row.Offset,0,references);
            if (vertex == null) throw new FormatException("Enter one coordinate pair.");
            result.Add(vertex.Point);
        }
        return result;
    }
    public static void AirFigure(IWin32Window owner,Localization l,MapCanvas source,MapTool tool,GeoPoint anchor,Action<string,string> create)
    {
        double height = 1852;
        if (tool == MapTool.Text)
        {
            var start = source.Screen(anchor);
            var end = source.ToGeo(new(start.X,start.Y + 20 * source.DeviceDpi / 96f));
            height = Math.Max(.01,Math.Round(Coordinates.BearingDistance(anchor,end).Distance,2));
        }
        var initial = new ObjectParameters { Kind = tool switch { MapTool.Line => "Line",MapTool.DashedLine => "DashedLine",MapTool.Polygon => "Polygon",MapTool.Rectangle or MapTool.DashedRectangle => "Rectangle",MapTool.Text => "Text",_ => "Circle" },
            Anchor = anchor,Radius = 1852,Width = 1852,Height = height,Tfl = source.AutomaticFigureFormat == ".tfl",Color = source.DrawingColor,Dashed = tool is MapTool.DashedCircle or MapTool.DashedRectangle,Count = l.Preferences.FigureDashCount };
        ObjectParametersEditor(owner,l,source,initial,false,p => create(p.Drawing(),p.Extension),chooseFormat:true);
    }
    public static void AirHolding(IWin32Window owner,Localization l,MapCanvas source,GeoPoint near,Action<string,string> create)
    {
        source.Project.RefreshSymbols();
        if (source.Project.References.Count == 0) { Info(owner,l,"Draw holding pattern","No sector points are available. Open a sector or create a point first."); return; }
        var fix = source.Project.References.MinBy(entry => Coordinates.BearingDistance(near,entry.Value).Distance);
        var initial = HoldingProcedureDefaults(source,new ObjectParameters { Kind = "Holding",Anchor = fix.Value,ReferencePoint = fix.Key,Variation = source.Project.MagneticVariation,Radius = Figures.DefaultHoldingRadius,Leg = Figures.DefaultHoldingLeg,Dash = 370.4,Gap = 185.2,Color = source.DrawingColor });
        ObjectParametersEditor(owner,l,source,initial,false,p => create(p.Drawing(),p.Extension),chooseFormat:true);
    }
    public static ObjectParameters HoldingProcedureDefaults(MapCanvas source,ObjectParameters initial)
    {
        var route = source.Current == null ? null : source.Routes(source.Current).FirstOrDefault(route => route.Airport.Length > 0);
        string file = Path.GetFileNameWithoutExtension(source.Current?.Path) ?? "";
        string airport = initial.Airport.Length > 0 ? initial.Airport : route?.Airport ?? (file.Length == 4 && file.All(char.IsAsciiLetterOrDigit) ? file.ToUpperInvariant() : "");
        return initial with { ProcedureFormat = Formats.Ext(source.Current?.Path) == ".sid" ? ".sid" : ".str",ProcedureName = initial.ProcedureName.Length > 0 ? initial.ProcedureName : "HOLD_" + initial.ReferencePoint,
            Airport = airport,Runways = initial.Runways.Length > 0 ? initial.Runways : route?.Runways ?? "",Tfl = false };
    }
}
