using System;
using System.Collections.Generic;

namespace DID.RirKit.Core;

/// <summary>Where the plate thickness sits relative to the boundary plane, along the plate normal.</summary>
public enum PlateJustification { Bottom = 0, Center = 1, Top = 2 }

/// <summary>Bolt layout along the fastener axis, measured from the top face of the first plate.</summary>
public sealed record BoltLayout(double HeadFrom, double HeadTo, double ShankFrom, double ShankTo, double NutFrom, double NutTo, double AcrossFlats)
{
    public static BoltLayout For(double d, double grip)
    {
        if (!(d > 0)) throw new ArgumentException("Bolt diameter must be greater than zero.");
        if (!(grip > 0)) throw new ArgumentException("Bolt grip must be greater than zero.");
        var nutFrom = -grip - 0.8 * d;
        return new BoltLayout(0, 0.625 * d, nutFrom - 0.3 * d, 0.625 * d, nutFrom, -grip, 1.5 * d);
    }
}

/// <summary>Anchor rod layout along the fastener axis, measured from the top face of the plate.</summary>
public sealed record AnchorLayout(double RodFrom, double RodTo, double WasherFrom, double WasherTo, double WasherSide, double NutFrom, double NutTo, double AcrossFlats)
{
    public static AnchorLayout For(double d, double length, double plateThickness)
    {
        if (!(d > 0)) throw new ArgumentException("Anchor diameter must be greater than zero.");
        if (!(length > 0)) throw new ArgumentException("Anchor length must be greater than zero.");
        if (!(plateThickness > 0)) throw new ArgumentException("Plate thickness must be greater than zero.");
        return new AnchorLayout(-(plateThickness + length), 1.4 * d, 0, 0.3 * d, 3 * d, 0.3 * d, 1.1 * d, 1.5 * d);
    }
}

public static class SteelShapes
{
    /// <summary>Offsets of the (bottom, top) plate faces along the normal from the boundary plane.</summary>
    public static (double Bottom, double Top) PlateFaces(double thickness, PlateJustification j) => j switch
    {
        PlateJustification.Bottom => (0, thickness),
        PlateJustification.Center => (-thickness / 2, thickness / 2),
        PlateJustification.Top => (-thickness, 0),
        _ => throw new ArgumentException($"Unknown justification {j}."),
    };

    /// <summary>Six corners of a hexagon in the frame's plane, counter-clockwise around Axis; corner 0 lies on the X axis.</summary>
    public static IReadOnlyList<Vec3> Hexagon(FastenerFrame f, double acrossFlats)
    {
        if (!(acrossFlats > 0)) throw new ArgumentException("Across-flats must be greater than zero.");
        var r = acrossFlats / Math.Sqrt(3);
        var pts = new Vec3[6];
        for (var i = 0; i < 6; i++)
        {
            var a = i * Math.PI / 3;
            pts[i] = f.Origin + f.XAxis * (r * Math.Cos(a)) + f.YAxis * (r * Math.Sin(a));
        }
        return pts;
    }

    /// <summary>Throws when a hole centre (projected onto the outline plane) is outside the polygon or closer than holeD/2 to an edge.</summary>
    public static void ValidateHoles(PlateOutline o, IReadOnlyList<Vec3> holes, double holeD, double tol)
    {
        var pts = o.Points;
        for (var i = 0; i < holes.Count; i++)
        {
            var c = FastenerFrame.ProjectToPlane(holes[i], pts[0], o.Normal);
            if (!FastenerFrame.IsInside(o, c, tol))
                throw new ArgumentException($"Hole {i} is outside the plate boundary.");

            for (var e = 0; e < pts.Count; e++)
            {
                var a = pts[e];
                var ab = pts[(e + 1) % pts.Count] - a;
                var len2 = ab.Dot(ab);
                var t = len2 == 0 ? 0 : Math.Clamp((c - a).Dot(ab) / len2, 0, 1);
                if (c.DistanceTo(a + ab * t) < holeD / 2)
                    throw new ArgumentException($"Hole {i} is too close to the plate edge (edge distance < hole radius {holeD / 2:0.###}).");
            }
        }
    }
}
