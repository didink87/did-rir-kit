using System;
using System.Collections.Generic;

namespace DID.RirKit.Core;

public static class FastenerPlacement
{
    /// <summary>
    /// Intersects the line (point, axis) with both faces of every plate. The frame origin is the point at the
    /// largest parameter s along the axis; the grip is the span between the largest and smallest s. The axis must cross
    /// every plate's boundary plane inside its outline.
    /// </summary>
    public static (FastenerFrame Frame, double Grip) ThroughPlates(Vec3 point, Vec3? axis, IReadOnlyList<PlateRecord> plates, double tol)
    {
        if (plates == null || plates.Count == 0) throw new ArgumentException("At least one plate is required.");

        var a = (axis ?? plates[0].Outline.Normal).Unit();
        if (a == Vec3.Zero) throw new ArgumentException("The fastener axis has zero length.");

        double sMin = double.PositiveInfinity, sMax = double.NegativeInfinity;
        for (var i = 0; i < plates.Count; i++)
        {
            var plate = plates[i];
            var n = plate.Outline.Normal.Unit();
            var den = n.Dot(a);
            if (Math.Abs(den) < 1e-9)
                throw new ArgumentException($"The fastener axis is parallel to plate {i}.");

            var (bottom, top) = SteelShapes.PlateFaces(plate.Thickness, plate.Justification);
            var baseDist = n.Dot(plate.Outline.Points[0] - point);

            // Where the axis crosses this plate's boundary plane must lie inside its boundary.
            var crossing = point + a * (baseDist / den);
            if (!FastenerFrame.IsInside(plate.Outline, crossing, tol))
                throw new ArgumentException(i == 0
                    ? "The fastener point is outside the first plate's boundary."
                    : $"The fastener axis misses plate {i}.");

            foreach (var off in new[] { bottom, top })
            {
                var s = (baseDist + off) / den;
                sMin = Math.Min(sMin, s);
                sMax = Math.Max(sMax, s);
            }
        }

        return (FastenerFrame.At(point + a * sMax, a), sMax - sMin);
    }
}
