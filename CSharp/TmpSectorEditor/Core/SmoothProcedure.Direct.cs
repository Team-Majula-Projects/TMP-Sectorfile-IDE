namespace TmpSectorEditor.Core;

public static partial class SmoothProcedure
{
    static (List<GeoPoint> Curve,ProcedureTurn Turn) DirectFlyOverCurve(int index,GeoPoint fix,V b,V incomingNormal,V target,double angle,double requested,double available,double tolerance,bool fitRadius,string name)
    {
        int direction = Math.Sign(angle);
        bool Geometry(double radius,out V center,out V end)
        {
            double rho = radius / R,c = Math.Cos(rho),s = Math.Sin(rho);
            center = (b * c + incomingNormal * (direction * s)).Unit(); end = default;
            double cosDistance = Math.Clamp(center.Dot(target),-1,1);
            var projection = target - center * cosDistance;
            double sinDistance = Math.Sqrt(projection.Dot(projection));
            if (sinDistance < 1e-14) return false;
            double cosTangent = cosDistance * Math.Tan(rho) / sinDistance;
            if (Math.Abs(cosTangent) >= 1) return false; // No forward tangent from inside the circle.
            var radial = projection * (1 / sinDistance); var side = center.Cross(radial).Unit();
            end = (center * c + (radial * cosTangent - side * (direction * Math.Sqrt(1 - cosTangent * cosTangent))) * s).Unit();
            var cross = b.Cross(end);
            double footprint = R * Math.Atan2(Math.Sqrt(cross.Dot(cross)),Math.Clamp(b.Dot(end),-1,1));
            return footprint <= available && Math.Abs(TurnSweep(center,b,end,direction)) <= Math.PI * 1.5;
        }
        double radius = requested;
        bool adjusted = !Geometry(radius,out var center,out var end);
        if (adjusted)
        {
            if (!fitRadius) throw new FormatException("Turn radius does not fit at point: " + (name.Length > 0 ? name : (index + 1).ToString()));
            // Bound the consumed part of the leg, leaving room for the next
            // turn. Common cases need no search; only oversized radii do.
            double low = 0,high = requested;
            for (int j = 0; j < 56; j++)
            {
                double middle = (low + high) / 2;
                if (Geometry(middle,out _,out _)) low = middle; else high = middle;
            }
            radius = low;
            if (radius <= 0 || !Geometry(radius,out center,out end)) throw new FormatException("Invalid turn radius.");
        }
        var curve = new List<GeoPoint> { fix };
        AppendTurnArc(curve,center,b,end,radius / R,tolerance,direction,Math.PI * 1.5);
        return (curve,new(index,Point(center),fix,curve[^1],radius,angle * 180 / Math.PI,0,adjusted) { FlyOver = true,RejoinTrack = false });
    }
}
