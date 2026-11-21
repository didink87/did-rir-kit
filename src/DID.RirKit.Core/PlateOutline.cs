using System;
using System.Collections.Generic;
using System.Linq;

namespace DID.RirKit.Core;

/// <summary>A closed planar polygon of straight edges plus the plate normal derived from it.</summary>
public sealed record PlateOutline(IReadOnlyList<Vec3> Points, Vec3 Normal)
{
    /// <summary>
    /// Validates a closed polyline and derives the plate normal. The normal is right-handed around the point order
    /// and is flipped to point up (Z &gt;= 0) unless the plate is vertical; <paramref name="flip"/> reverses the result.
    /// Points are reversed together with the normal so they stay right-handed around it.
    /// </summary>
    public static PlateOutline From(IReadOnlyList<Vec3> vertices, bool flip, double tolerance)
    {
        var pts = vertices.ToList();
        if (pts.Count > 1 && pts[0].DistanceTo(pts[^1]) <= tolerance) pts.RemoveAt(pts.Count - 1);
        if (pts.Count < 3) throw new ArgumentException("The boundary needs at least 3 distinct corner points.");

        for (var i = 0; i < pts.Count; i++)
        {
            if (pts[i].DistanceTo(pts[(i + 1) % pts.Count]) < tolerance)
                throw new ArgumentException($"Edge {i} is shorter than the tolerance ({tolerance}); remove the duplicate corner or lower Tolerance.");
        }

        pts = RemoveCollinear(pts, tolerance);
        if (pts.Count < 3) throw new ArgumentException("The boundary is collinear: all points lie on one line.");

        var normal = Newell(pts).Unit();
        if (normal == Vec3.Zero) throw new ArgumentException("The boundary is collinear: all points lie on one line.");

        if (PlanarityDeviation(pts, normal) > tolerance)
            throw new ArgumentException($"The boundary is not planar (deviation {PlanarityDeviation(pts, normal):0.#####} > tolerance {tolerance}).");

        if (normal.Z < -1e-9)
        {
            normal = normal * -1;
            pts.Reverse();
        }

        if (flip)
        {
            normal = normal * -1;
            pts.Reverse();
        }

        return new PlateOutline(pts, normal);
    }

    /// <summary>Largest distance of any point to the plane through the first point with the given unit normal.</summary>
    public static double PlanarityDeviation(IReadOnlyList<Vec3> points, Vec3 normal)
    {
        var origin = points[0];
        return points.Max(p => Math.Abs((p - origin).Dot(normal)));
    }

    private static Vec3 Newell(IReadOnlyList<Vec3> p)
    {
        double x = 0, y = 0, z = 0;
        for (var i = 0; i < p.Count; i++)
        {
            var a = p[i];
            var b = p[(i + 1) % p.Count];
            x += (a.Y - b.Y) * (a.Z + b.Z);
            y += (a.Z - b.Z) * (a.X + b.X);
            z += (a.X - b.X) * (a.Y + b.Y);
        }
        return new Vec3(x, y, z);
    }

    // Drops corners that lie on the line through their neighbours; repeats until stable.
    private static List<Vec3> RemoveCollinear(List<Vec3> pts, double tol)
    {
        var list = new List<Vec3>(pts);
        var changed = true;
        while (changed && list.Count >= 3)
        {
            changed = false;
            for (var i = 0; i < list.Count; i++)
            {
                var prev = list[(i + list.Count - 1) % list.Count];
                var next = list[(i + 1) % list.Count];
                var dir = next - prev;
                var len = dir.Length;
                if (len <= 0) continue;
                var dist = (list[i] - prev).Cross(dir).Length / len;
                if (dist <= tol)
                {
                    list.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }
        return list;
    }
}
