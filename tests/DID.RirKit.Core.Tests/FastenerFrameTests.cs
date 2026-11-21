using System;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class FastenerFrameTests
{
    private static Vec3 V(double x, double y, double z) => new(x, y, z);

    private static void AssertNear(Vec3 e, Vec3 a)
    {
        Assert.True(e.DistanceTo(a) < 1e-9, $"expected {e} but was {a}");
    }

    private static PlateOutline Square() => PlateOutline.From(new[] { V(0, 0, 0), V(1, 0, 0), V(1, 1, 0), V(0, 1, 0) }, false, 1e-6);

    [Fact] public void At_AxisZ_XAxisIsWorldX()
    {
        var f = FastenerFrame.At(V(5, 6, 7), V(0, 0, 1));
        AssertNear(V(1, 0, 0), f.XAxis);
        AssertNear(V(0, 1, 0), f.YAxis);
        AssertNear(V(0, 0, 1), f.Axis);
        AssertNear(V(5, 6, 7), f.Origin);
    }

    [Fact] public void At_AxisX_FallsBackToWorldY()
    {
        var f = FastenerFrame.At(Vec3.Zero, V(1, 0, 0));
        AssertNear(V(0, 1, 0), f.XAxis);
        AssertNear(V(1, 0, 0), f.Axis);
    }

    [Fact] public void At_Sloped_IsOrthonormal()
    {
        var f = FastenerFrame.At(Vec3.Zero, V(0, -0.5, 0.866025403784));
        Assert.Equal(1.0, f.XAxis.Length, 9);
        Assert.Equal(1.0, f.YAxis.Length, 9);
        Assert.Equal(0.0, f.XAxis.Dot(f.YAxis), 9);
        AssertNear(f.Axis, f.XAxis.Cross(f.YAxis));
    }

    [Fact] public void ProjectToPlane_DropsNormalComponent() =>
        AssertNear(V(1, 2, 0), FastenerFrame.ProjectToPlane(V(1, 2, 5), Vec3.Zero, V(0, 0, 1)));

    [Fact] public void Inside_CenterOfSquare_True() =>
        Assert.True(FastenerFrame.IsInside(Square(), V(0.5, 0.5, 0), 1e-6));

    [Fact] public void Inside_OnEdge_True() =>
        Assert.True(FastenerFrame.IsInside(Square(), V(1, 0.5, 0), 1e-6));

    [Fact] public void Inside_OutsideLNotch_False()
    {
        var l = PlateOutline.From(new[] { V(0, 0, 0), V(2, 0, 0), V(2, 1, 0), V(1, 1, 0), V(1, 2, 0), V(0, 2, 0) }, false, 1e-6);
        Assert.False(FastenerFrame.IsInside(l, V(1.5, 1.5, 0), 1e-6));
        Assert.True(FastenerFrame.IsInside(l, V(0.5, 1.5, 0), 1e-6));
    }

    [Fact] public void Inside_SlopedPlate_True()
    {
        double s = Math.Sin(Math.PI / 6), c = Math.Cos(Math.PI / 6);
        var o = PlateOutline.From(new[] { V(0, 0, 0), V(1, 0, 0), V(1, c, s), V(0, c, s) }, false, 1e-6);
        Assert.True(FastenerFrame.IsInside(o, V(0.5, c / 2, s / 2), 1e-6));
        Assert.False(FastenerFrame.IsInside(o, V(2, c / 2, s / 2), 1e-6));
    }
}
