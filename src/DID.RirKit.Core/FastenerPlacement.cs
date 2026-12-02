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

        var direction = axis ?? plates[0].Outline.Normal;
        var a = direction.Unit();
        if (a == Vec3.Zero) throw new ArgumentException("The fastener axis has zero length.");

        var spans = new AxisSpan[plates.Count];
        for (var i = 0; i < plates.Count; i++)
            spans[i] = SpanThroughPlate(point, a, plates[i], i, tol);

        // Frame normalises the axis itself: passing the raw direction avoids normalising twice.
        return FastenerSpans.Frame(point, direction, spans);
    }

    /// <summary>
    /// Parameters along the line (point, unitAxis) of one plate's two faces. The axis must cross the plate's boundary
    /// plane inside its outline; <paramref name="index"/> is the plate's position in the list, used in error messages.
    /// </summary>
    public static AxisSpan SpanThroughPlate(Vec3 point, Vec3 unitAxis, PlateRecord plate, int index, double tol)
    {
        var n = plate.Outline.Normal.Unit();
        var den = n.Dot(unitAxis);
        if (Math.Abs(den) < 1e-9)
            throw new ArgumentException($"The fastener axis is parallel to plate {index}.");

        var (bottom, top) = SteelShapes.PlateFaces(plate.Thickness, plate.Justification);
        var baseDist = n.Dot(plate.Outline.Points[0] - point);

        // Where the axis crosses this plate's boundary plane must lie inside its boundary.
        var crossing = point + unitAxis * (baseDist / den);
        if (!FastenerFrame.IsInside(plate.Outline, crossing, tol))
            throw new ArgumentException(index == 0
                ? "The fastener point is outside the first plate's boundary."
                : $"The fastener axis misses plate {index}.");

        var sBottom = (baseDist + bottom) / den;
        var sTop = (baseDist + top) / den;
        return new AxisSpan(Math.Min(sBottom, sTop), Math.Max(sBottom, sTop));
    }
}
