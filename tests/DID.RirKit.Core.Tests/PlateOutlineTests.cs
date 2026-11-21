using System;
using System.Linq;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class PlateOutlineTests
{
    private const double Tol = 0.001;
    private static Vec3 V(double x, double y, double z) => new(x, y, z);

    private static Vec3[] Square() => new[] { V(0, 0, 0), V(1, 0, 0), V(1, 1, 0), V(0, 1, 0) };

    private static void AssertNear(Vec3 e, Vec3 a)
    {
        Assert.True(e.DistanceTo(a) < 1e-9, $"expected {e} but was {a}");
    }

    [Fact] public void From_Square_ClosingPointDropped()
    {
        var pts = Square().Append(V(0, 0, 0)).ToArray();
        Assert.Equal(4, PlateOutline.From(pts, false, Tol).Points.Count);
    }

    [Fact] public void From_CollinearMidpoint_Removed()
    {
        var pts = new[] { V(0, 0, 0), V(0.5, 0, 0), V(1, 0, 0), V(1, 1, 0), V(0, 1, 0) };
        Assert.Equal(4, PlateOutline.From(pts, false, Tol).Points.Count);
    }

    [Fact] public void Normal_FlatClockwise_PointsUp()
    {
        var cw = new[] { V(0, 0, 0), V(0, 1, 0), V(1, 1, 0), V(1, 0, 0) };
        var o = PlateOutline.From(cw, false, Tol);
        AssertNear(V(0, 0, 1), o.Normal);
        // points were reversed with the normal, so they stay right-handed around it
        var newell = o.Points.Select((p, i) => p.Cross(o.Points[(i + 1) % o.Points.Count])).Aggregate(Vec3.Zero, (a, b) => a + b);
        Assert.True(newell.Z > 0);
    }

    [Fact] public void Normal_Sloped30_PointsUpward()
    {
        double s = Math.Sin(Math.PI / 6), c = Math.Cos(Math.PI / 6);
        var pts = new[] { V(0, 0, 0), V(1, 0, 0), V(1, c, s), V(0, c, s) };
        var o = PlateOutline.From(pts, false, Tol);
        Assert.Equal(c, o.Normal.Z, 9);
        Assert.True(o.Normal.Z > 0);
        Assert.Equal(-s, o.Normal.Y, 9);
    }

    [Fact] public void Normal_Vertical_KeepsRightHand()
    {
        var pts = new[] { V(0, 0, 0), V(1, 0, 0), V(1, 0, 1), V(0, 0, 1) };
        AssertNear(V(0, -1, 0), PlateOutline.From(pts, false, Tol).Normal);
    }

    [Fact] public void Flip_ReversesNormal()
    {
        var cw = new[] { V(0, 0, 0), V(0, 1, 0), V(1, 1, 0), V(1, 0, 0) };
        AssertNear(V(0, 0, -1), PlateOutline.From(cw, true, Tol).Normal);
    }

    [Fact] public void From_NonPlanar_Throws()
    {
        var pts = new[] { V(0, 0, 0), V(1, 0, 0), V(1, 1, 0.01), V(0, 1, 0) };
        var ex = Assert.Throws<ArgumentException>(() => PlateOutline.From(pts, false, Tol));
        Assert.Contains("not planar", ex.Message);
    }

    [Fact] public void From_TwoPoints_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => PlateOutline.From(new[] { V(0, 0, 0), V(1, 0, 0) }, false, Tol));
        Assert.Contains("at least 3", ex.Message);
    }

    [Fact] public void From_AllCollinear_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => PlateOutline.From(new[] { V(0, 0, 0), V(1, 0, 0), V(2, 0, 0) }, false, Tol));
        Assert.Contains("collinear", ex.Message);
    }

    [Fact] public void From_ShortEdge_Throws()
    {
        var pts = new[] { V(0, 0, 0), V(0.0005, 0, 0), V(1, 0, 0), V(1, 1, 0), V(0, 1, 0) };
        var ex = Assert.Throws<ArgumentException>(() => PlateOutline.From(pts, false, Tol));
        Assert.Contains("shorter than", ex.Message);
    }

    [Fact] public void From_LShape_KeepsSixCorners()
    {
        var pts = new[] { V(0, 0, 0), V(2, 0, 0), V(2, 1, 0), V(1, 1, 0), V(1, 2, 0), V(0, 2, 0) };
        Assert.Equal(6, PlateOutline.From(pts, false, Tol).Points.Count);
    }
}
