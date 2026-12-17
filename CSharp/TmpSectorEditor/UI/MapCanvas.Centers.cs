using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MapCanvas
{
    int centersRevision = -1;
    bool snappedToCenter;
    readonly List<GeoPoint> centers = [];
    List<GeoPoint> SnapCenters()
    {
        if (centersRevision == sceneRevision) return centers;
        centers.Clear();
        foreach (var group in scene.GroupBy(item => item.Doc))
        {
            var shapes = group.Select(item => item.Shape).ToList();
            if (group.Key.Mode != "auto")
            {
                var visible = shapes.SelectMany(shape => shape.Vertices).Select(vertex => vertex.Offset).ToHashSet();
                shapes = Geometry.Parse(group.Key.Text,group.Key.Path ?? "",Project.References).Where(shape => shape.Vertices.Any(vertex => visible.Contains(vertex.Offset))).ToList();
            }
            centers.AddRange(FigureCenters.Find(group.Key.Text,shapes));
        }
        centersRevision = sceneRevision;
        return centers;
    }
}
