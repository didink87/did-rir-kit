using System;
using System.Linq;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class SteelShapesTests
{
    private const double Tol = 0.001;
    private static Vec3 V(double x, double y, double z) => new(x, y, z);

    [Fact] public void PlateFaces_Center_IsSymmetric()
    {
        var (b, t) = SteelShapes.PlateFaces(10, PlateJustification.Center);
        Assert.Equal(-5, b, 9);
        Assert.Equal(5, t, 9);
    }

    [Fact] public void PlateFaces_BottomAndTop()
    {
        Assert.Equal((0.0, 10.0), SteelShapes.PlateFaces(10, PlateJustification.Bottom));
        Assert.Equal((-10.0, 0.0), SteelShapes.PlateFaces(10, PlateJustification.Top));
    }

    [Fact] public void Hexagon_FirstCorner_OnXAxis()
    {
        var f = FastenerFrame.At(V(1, 2, 3), V(0, 0, 1));
        var hex = SteelShapes.Hexagon(f, 24);
        Assert.Equal(6, hex.Count);
        Assert.True(hex[0].DistanceTo(f.Origin + f.XAxis * (24 / Math.Sqrt(3))) < 1e-9);
    }

    [Fact] public void Hexagon_AllCorners_AtCircumradius()
    {
        var f = FastenerFrame.At(V(1, 2, 3), V(0, 0, 1));
        foreach (var p in SteelShapes.Hexagon(f, 24))
            Assert.Equal(24 / Math.Sqrt(3), p.DistanceTo(f.Origin), 9);
    }

    [Fact] public void Hexagon_IsCounterClockwiseAroundAxis()
    {
        var f = FastenerFrame.At(V(0, 0, 0), V(0, 0, 1));
        var hex = SteelShapes.Hexagon(f, 24);
        Assert.True(hex[0].Cross(hex[1]).Dot(f.Axis) > 0);
    }

    [Fact] public void Bolt_M16_Grip20()
    {
        var b = BoltLayout.For(16, 20);
        Assert.Equal(0, b.HeadFrom, 9);
        Assert.Equal(10, b.HeadTo, 9);
        Assert.Equal(-32.8, b.NutFrom, 9);
        Assert.Equal(-20, b.NutTo, 9);
        Assert.Equal(-37.6, b.ShankFrom, 9);
        Assert.Equal(10, b.ShankTo, 9);
        Assert.Equal(24, b.AcrossFlats, 9);
    }

    [Fact] public void Bolt_ZeroDiameter_Throws() => Assert.Throws<ArgumentException>(() => BoltLayout.For(0, 20));
    [Fact] public void Bolt_ZeroGrip_Throws() => Assert.Throws<ArgumentException>(() => BoltLayout.For(16, 0));

    [Fact] public void Anchor_M20_L400_T20()
    {
        var a = AnchorLayout.For(20, 400, 20);
        Assert.Equal(-420, a.RodFrom, 9);
        Assert.Equal(28, a.RodTo, 9);
        Assert.Equal(0, a.WasherFrom, 9);
        Assert.Equal(6, a.WasherTo, 9);
        Assert.Equal(60, a.WasherSide, 9);
        Assert.Equal(6, a.NutFrom, 9);
        Assert.Equal(22, a.NutTo, 9);
        Assert.Equal(30, a.AcrossFlats, 9);
    }

    [Fact] public void Anchor_BadInput_Throws()
    {
        Assert.Throws<ArgumentException>(() => AnchorLayout.For(0, 400, 20));
        Assert.Throws<ArgumentException>(() => AnchorLayout.For(20, 0, 20));
    }

    private static PlateOutline Square() => PlateOutline.From(new[] { V(0, 0, 0), V(100, 0, 0), V(100, 100, 0), V(0, 100, 0) }, false, Tol);

    [Fact] public void Validate_HoleInside_Passes() =>
        SteelShapes.ValidateHoles(Square(), new[] { V(50, 50, 0) }, 18, Tol);

    [Fact] public void Validate_HoleOutside_ThrowsWithIndex()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            SteelShapes.ValidateHoles(Square(), new[] { V(50, 50, 0), V(150, 50, 0) }, 18, Tol));
        Assert.Contains("Hole 1", ex.Message);
    }

    [Fact] public void Validate_HoleTouchingEdge_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            SteelShapes.ValidateHoles(Square(), new[] { V(5, 50, 0) }, 18, Tol));
        Assert.Contains("Hole 0", ex.Message);
    }
}
