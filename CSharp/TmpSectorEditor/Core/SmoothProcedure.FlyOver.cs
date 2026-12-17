namespace TmpSectorEditor.Core;

public static partial class SmoothProcedure
{
    // Two tangent spherical circles: start at the fix on the incoming course,
    // then counterturn onto the original outgoing great circle. This preserves
    // both the fix and the outbound track, without an angular join or a loop.
    static double FlyOverMaximum(double angle,double available)
    {
        double u = Math.Tan(available / R / 2),s = Math.Abs(Math.Sin(angle)),m = 2 * Math.Pow(Math.Sin(angle / 2),2);
        return R * Math.Atan(2 * u / (s + Math.Sqrt(s * s + 2 * m * (1 + u * u))));
    }

    static (List<GeoPoint> Curve,ProcedureTurn Turn) FlyOverCurve(int index,GeoPoint fix,V b,V n1,V n2,V outgoing,double angle,double radius,double tolerance,bool adjusted)
    {
        double rho = radius / R,c = Math.Cos(rho),s = Math.Sin(rho),direction = Math.Sign(angle),k = Math.Tan(rho);
        double sinAngle = Math.Abs(Math.Sin(angle)),m = 2 * Math.Pow(Math.Sin(angle / 2),2),denominator = 2 - k * k * m;
        double u = k * (sinAngle + Math.Sqrt(sinAngle * sinAngle + denominator * m)) / denominator;
        double distance = 2 * Math.Atan(u);
        var end = (b * Math.Cos(distance) + outgoing * Math.Sin(distance)).Unit();
        var firstCenter = (b * c + n1 * (direction * s)).Unit();
        var secondCenter = (end * c - n2 * (direction * s)).Unit();
        var join = (firstCenter + secondCenter).Unit();
        var curve = new List<GeoPoint> { fix };
        AppendTurnArc(curve,firstCenter,b,join,rho,tolerance,(int)direction,Math.PI * 1.5);
        AppendTurnArc(curve,secondCenter,join,end,rho,tolerance,-(int)direction,Math.PI);
        return (curve,new(index,Point(firstCenter),fix,curve[^1],radius,angle * 180 / Math.PI,0,adjusted)
        { FlyOver = true,RecoveryCenter = Point(secondCenter),Join = Point(join) });
    }

    static double TurnSweep(V center,V start,V finish,int sign)
    {
        var x = (start - center * center.Dot(start)).Unit(); var y = center.Cross(x).Unit();
        double sweep = Math.Atan2(finish.Dot(y),finish.Dot(x));
        return Math.Sign(sweep) == sign ? sweep : sweep + sign * Math.PI * 2;
    }

    static void AppendTurnArc(List<GeoPoint> curve,V center,V start,V finish,double rho,double tolerance,int sign,double maximumSweep)
    {
        var x = (start - center * center.Dot(start)).Unit(); var y = center.Cross(x).Unit();
        double sweep = TurnSweep(center,start,finish,sign);
        if (Math.Abs(sweep) > maximumSweep + .00001) throw new FormatException("A near reversal needs an intermediate waypoint.");
        double c = Math.Cos(rho),s = Math.Sin(rho);
        double step = Math.Min(5 * Math.PI / 180,2 * Math.Acos(Math.Clamp(1 - tolerance / (R * s),-1,1)));
        int count = Math.Max(2,(int)Math.Ceiling(Math.Abs(sweep) / Math.Max(step,.000001)));
        if (curve.Count + count > 20000) throw new FormatException("Too many generated points. Increase curve tolerance or split the route.");
        for (int j = 1; j < count; j++)
        {
            double a = sweep * j / count;
            curve.Add(Point(center * c + (x * Math.Cos(a) + y * Math.Sin(a)) * s));
        }
        curve.Add(Point(finish));
    }
}
