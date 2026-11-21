using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DID.RirKit.Core;

/// <summary>Deterministic strings describing steel elements; numbers are rounded to multiples of the tolerance so noise below it does not change them.</summary>
public static class SteelSignature
{
    private static string Q(double v, double tol)
    {
        var q = Math.Round(v / tol, MidpointRounding.AwayFromZero);
        if (q == 0) q = 0; // normalise -0
        return q.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string V(Vec3 v, double tol) => $"{Q(v.X, tol)},{Q(v.Y, tol)},{Q(v.Z, tol)}";

    public static string Plate(PlateRecord r, IReadOnlyList<Vec3> holes, double holeDiameter, long materialId, double tol)
    {
        if (!(tol > 0)) throw new ArgumentException("Tolerance must be greater than zero.");
        return string.Join("|",
            "plate",
            string.Join(";", r.Outline.Points.Select(p => V(p, tol))),
            V(r.Outline.Normal, 1e-6),
            Q(r.Thickness, tol),
            (int)r.Justification,
            string.Join(";", holes.Select(h => V(h, tol))),
            Q(holeDiameter, tol),
            materialId.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>For anchors pass the plate grip as <paramref name="grip"/> too: the layout depends on it. Null leaves the string as for bolts.</summary>
    public static string Fastener(string kind, FastenerFrame f, double d, double lengthOrGrip, long materialId, double tol, double? grip = null)
    {
        if (!(tol > 0)) throw new ArgumentException("Tolerance must be greater than zero.");
        return string.Join("|",
            kind,
            V(f.Origin, tol),
            V(f.XAxis, 1e-6),
            V(f.Axis, 1e-6),
            Q(d, tol),
            Q(lengthOrGrip, tol),
            materialId.ToString(CultureInfo.InvariantCulture))
            + (grip is double g ? "|grip" + Q(g, tol) : "");
    }
}
