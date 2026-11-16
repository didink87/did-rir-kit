using System;
using System.Collections.Generic;

namespace DID.RirKit.Core;

public static class StripMath
{
    public const double MiterLimit = 4.0; // × halfWidth
    private const double PlanEpsilon = 1e-9;

    /// <summary>
    /// Left/right edge points of a strip around a centre polyline. Left is the plan direction rotated +90°.
    /// Edge points keep the Z of their centre point. Closed input must not repeat the first point.
    /// </summary>
    public static (Vec3[] Left, Vec3[] Right) Edges(IReadOnlyList<Vec3> center, double halfWidth, bool closed)
    {
        if (!(halfWidth > 0))
            throw new ArgumentException("Strip half width must be greater than zero.");
        var n = center.Count;
        if (closed ? n < 3 : n < 2)
            throw new ArgumentException(closed ? "A closed strip needs at least 3 points." : "A strip needs at least 2 points.");

        var segCount = closed ? n : n - 1;
        var normals = new (double X, double Y)[segCount];
        for (var i = 0; i < segCount; i++)
        {
            var d = center[(i + 1) % n] - center[i];
            var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (len <= PlanEpsilon) throw new ArgumentException($"Segment {i} has no length in plan.");
            normals[i] = (-d.Y / len, d.X / len);
        }

        var left = new Vec3[n];
        var right = new Vec3[n];
        for (var i = 0; i < n; i++)
        {
            (double X, double Y) dir;
            double length;
            if (!closed && (i == 0 || i == n - 1))
            {
                dir = i == 0 ? normals[0] : normals[segCount - 1];
                length = halfWidth;
            }
            else
            {
                var a = normals[(i - 1 + segCount) % segCount];
                var b = normals[i % segCount];
                var sx = a.X + b.X;
                var sy = a.Y + b.Y;
                var sl = Math.Sqrt(sx * sx + sy * sy);
                if (sl <= PlanEpsilon)
                {
                    dir = a; // full reversal: cos(θ/2) = 0, clamped below
                    length = MiterLimit * halfWidth;
                }
                else
                {
                    dir = (sx / sl, sy / sl);
                    var cosHalf = dir.X * a.X + dir.Y * a.Y;
                    length = cosHalf <= PlanEpsilon ? MiterLimit * halfWidth : Math.Min(halfWidth / cosHalf, MiterLimit * halfWidth);
                }
            }
            var off = new Vec3(dir.X * length, dir.Y * length, 0);
            left[i] = center[i] + off;
            right[i] = center[i] - off;
        }
        return (left, right);
    }
}
