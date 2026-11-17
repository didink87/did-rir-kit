using System;
using System.Collections.Generic;
using System.Globalization;

namespace DID.RirKit.Core;

public static class SlopeMath
{
    private const double HorizontalEpsilon = 1e-9;

    public static double RiseOverRunFromAngle(double radians) => Math.Tan(radians);

    public static double RiseOverRunFromArrow(Segment3 arrow)
    {
        var d = arrow.B - arrow.A;
        var run = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        return run < HorizontalEpsilon ? double.NaN : d.Z / run;
    }

    public static double SpanDirectionAngle(Segment3 arrow)
    {
        var d = arrow.B - arrow.A;
        return Math.Atan2(d.Y, d.X);
    }

    public static double Degrees(double riseOverRun) => Math.Atan(riseOverRun) * 180.0 / Math.PI;

    public static double Percent(double riseOverRun) => riseOverRun * 100.0;

    public static string Format(double riseOverRun)
    {
        if (double.IsNaN(riseOverRun)) return "flat";
        return string.Format(CultureInfo.InvariantCulture, "{0:F2}° · {1:F1}%", Degrees(riseOverRun), Percent(riseOverRun));
    }

    public static Segment3 ArrowAcross(IReadOnlyList<Vec3> vertices, Vec3 planeNormal, double angleTolerance)
    {
        var n = planeNormal.Unit();
        var hLen = Math.Sqrt(n.X * n.X + n.Y * n.Y);

        if (hLen <= Math.Sin(angleTolerance) || hLen < HorizontalEpsilon)
        {
            // Flat plane: first edge rotated +90 degrees in XY.
            var e = vertices[1] - vertices[0];
            var dir = new Vec3(-e.Y, e.X, 0).Unit();
            if (dir == Vec3.Zero) dir = new Vec3(0, 1, 0);

            // Point into the loop whatever its orientation: the region lies on the side farther from the first edge.
            double ahead = 0.0, behind = 0.0;
            foreach (var v in vertices)
            {
                var t = (v - vertices[0]).Dot(dir);
                if (t > ahead) ahead = t;
                if (t < behind) behind = t;
            }
            if (-behind > ahead) dir = dir * -1.0;

            var span = Math.Max(Span(vertices, dir), 1.0);
            return new Segment3(vertices[0], vertices[0] + dir * span);
        }

        // Sloped plane: steepest ascent = Z minus its component along the normal.
        var up = Vec3.UnitZ - n * n.Z;
        var h = new Vec3(up.X, up.Y, 0).Unit();
        var run = Span(vertices, h);
        var rise = run * up.Z / Math.Sqrt(up.X * up.X + up.Y * up.Y);

        var lowest = vertices[0];
        foreach (var v in vertices)
            if (v.Z < lowest.Z) lowest = v;

        return new Segment3(lowest, lowest + h * run + new Vec3(0, 0, rise));
    }

    public static bool IsVertical(Vec3 planeNormal, double angleTolerance) =>
        Math.Abs(planeNormal.Unit().Z) <= Math.Sin(angleTolerance);

    private static double Span(IReadOnlyList<Vec3> vertices, Vec3 dir)
    {
        double min = double.MaxValue, max = double.MinValue;
        foreach (var v in vertices)
        {
            var t = v.Dot(dir);
            if (t < min) min = t;
            if (t > max) max = t;
        }
        return max - min;
    }
}
