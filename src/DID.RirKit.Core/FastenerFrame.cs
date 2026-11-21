using System;

namespace DID.RirKit.Core;

/// <summary>Orthonormal frame of a fastener: origin, X, Y and the fastener axis (Axis = X x Y).</summary>
public readonly record struct FastenerFrame(Vec3 Origin, Vec3 XAxis, Vec3 YAxis, Vec3 Axis)
{
    /// <summary>Deterministic frame at <paramref name="point"/> with the given axis (normalised). X is the world X projected onto the plane normal to the axis; world Y when the axis is parallel to world X.</summary>
    public static FastenerFrame At(Vec3 point, Vec3 axis)
    {
        var a = axis.Unit();
        var worldX = new Vec3(1, 0, 0);
        var seed = Math.Abs(a.Dot(worldX)) > 1 - 1e-9 ? new Vec3(0, 1, 0) : worldX;
        var x = (seed - a * a.Dot(seed)).Unit();
        var y = a.Cross(x);
        return new FastenerFrame(point, x, y, a);
    }

    public static Vec3 ProjectToPlane(Vec3 point, Vec3 planeOrigin, Vec3 planeNormal)
    {
        var n = planeNormal.Unit();
        return point - n * (point - planeOrigin).Dot(n);
    }

    /// <summary>True when the point (in the outline's plane) is inside the polygon or within <paramref name="tolerance"/> of its edge.</summary>
    public static bool IsInside(PlateOutline outline, Vec3 point, double tolerance)
    {
        var f = At(outline.Points[0], outline.Normal);
        (double u, double v) To2D(Vec3 p) => ((p - f.Origin).Dot(f.XAxis), (p - f.Origin).Dot(f.YAxis));

        var (px, py) = To2D(point);
        var pts = outline.Points;
        var inside = false;
        for (var i = 0; i < pts.Count; i++)
        {
            var (ax, ay) = To2D(pts[i]);
            var (bx, by) = To2D(pts[(i + 1) % pts.Count]);

            // distance to the edge segment
            double dx = bx - ax, dy = by - ay;
            var len2 = dx * dx + dy * dy;
            var t = len2 == 0 ? 0 : Math.Clamp(((px - ax) * dx + (py - ay) * dy) / len2, 0, 1);
            var cx = ax + t * dx - px;
            var cy = ay + t * dy - py;
            if (Math.Sqrt(cx * cx + cy * cy) <= tolerance) return true;

            // even-odd ray cast towards +u
            if ((ay > py) != (by > py) && px < (bx - ax) * (py - ay) / (by - ay) + ax) inside = !inside;
        }
        return inside;
    }
}
