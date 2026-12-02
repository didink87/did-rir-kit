using System;
using System.Collections.Generic;

namespace DID.RirKit.Core;

/// <summary>Where a fastener line enters and leaves one plate, as parameters along its unit axis measured from the input point.</summary>
public readonly record struct AxisSpan(double From, double To);

public static class FastenerSpans
{
    /// <summary>
    /// Merges the spans of all plates, gaps included. The frame origin is the point at the largest To along the axis
    /// (normalised here); the grip runs from the smallest From to the largest To.
    /// </summary>
    public static (FastenerFrame Frame, double Grip) Frame(Vec3 point, Vec3 axis, IReadOnlyList<AxisSpan> spans)
    {
        if (spans == null || spans.Count == 0) throw new ArgumentException("At least one plate span is required.");

        var a = axis.Unit();
        if (a == Vec3.Zero) throw new ArgumentException("The fastener axis has zero length.");

        double sMin = double.PositiveInfinity, sMax = double.NegativeInfinity;
        for (var i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            if (!(span.To > span.From))
                throw new ArgumentException($"Plate span {i} is empty or inverted.");
            sMin = Math.Min(sMin, span.From);
            sMax = Math.Max(sMax, span.To);
        }

        return (FastenerFrame.At(point + a * sMax, a), sMax - sMin);
    }
}
