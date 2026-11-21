using System;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class FastenerPlacementTests
{
    private const double Tol = 0.001;
    private static Vec3 V(double x, double y, double z) => new(x, y, z);

    private static PlateRecord Flat(double z, double t, PlateJustification j = PlateJustification.Bottom) =>
        new(PlateOutline.From(new[] { V(-100, -100, z), V(100, -100, z), V(100, 100, z), V(-100, 100, z) }, false, Tol), t, j);

    [Fact] public void ThroughPlates_TwoStackedPlates_GripIsSum()
    {
        var (frame, grip) = FastenerPlacement.ThroughPlates(V(5, 5, 0), null, new[] { Flat(0, 10), Flat(10, 12) }, Tol);
        Assert.Equal(22, grip, 9);
        Assert.Equal(22, frame.Origin.Z, 9);
        Assert.True(frame.Axis.DistanceTo(V(0, 0, 1)) < 1e-9);
    }

    [Fact] public void ThroughPlates_TiltedAxis_GripIsLonger()
    {
        var a = Math.PI / 6;
        var axis = V(Math.Sin(a), 0, Math.Cos(a));
        var (_, grip) = FastenerPlacement.ThroughPlates(V(0, 0, 0), axis, new[] { Flat(0, 10) }, Tol);
        Assert.Equal(10 / Math.Cos(a), grip, 9);
    }

    [Fact] public void ThroughPlates_AxisInPlane_Throws() =>
        Assert.Throws<ArgumentException>(() => FastenerPlacement.ThroughPlates(V(0, 0, 0), V(1, 0, 0), new[] { Flat(0, 10) }, Tol));

    [Fact] public void ThroughPlates_PointOutside_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => FastenerPlacement.ThroughPlates(V(500, 0, 0), null, new[] { Flat(0, 10) }, Tol));
        Assert.Contains("outside", ex.Message);
    }

    [Fact] public void ThroughPlates_LaterallyOffsetSecondPlate_Throws()
    {
        var far = new PlateRecord(PlateOutline.From(new[] { V(1000, 1000, 10), V(1200, 1000, 10), V(1200, 1200, 10), V(1000, 1200, 10) }, false, Tol), 10, PlateJustification.Bottom);
        var ex = Assert.Throws<ArgumentException>(() => FastenerPlacement.ThroughPlates(V(0, 0, 0), null, new[] { Flat(0, 10), far }, Tol));
        Assert.Contains("plate 1", ex.Message);
    }

    [Fact] public void ThroughPlates_TiltedAxis_ChecksAxisCrossing()
    {
        // Point 100 above the plate at x=50, axis (-1,0,1): crossing at z=0 is x=150 (outside 100) although the
        // normal projection (x=50) is inside.
        Assert.Throws<ArgumentException>(() => FastenerPlacement.ThroughPlates(V(50, 0, 100), V(-1, 0, 1), new[] { Flat(0, 10) }, Tol));
        // Opposite: projection (x=150) is outside but the crossing (x=150-100=50) is inside.
        var (_, grip) = FastenerPlacement.ThroughPlates(V(150, 0, 100), V(1, 0, 1), new[] { Flat(0, 10) }, Tol);
        Assert.True(grip > 10);
    }

    [Fact] public void ValidateSizes_TooSmall_Throws()
    {
        var o = Flat(0, 10).Outline;
        Assert.Throws<ArgumentException>(() => SteelShapes.ValidatePlateEdges(o, 0, 500));
        SteelShapes.ValidatePlateEdges(o, 18, 0.01);
        Assert.Throws<ArgumentException>(() => SteelShapes.ValidatePlateEdges(o, 0.001, 0.01));
        Assert.Throws<ArgumentException>(() => SteelShapes.ValidateFastenerDiameter(0.001, 0.01));
        SteelShapes.ValidateFastenerDiameter(16, 0.01);
    }

    [Fact] public void ThroughPlates_NoPlates_Throws() =>
        Assert.Throws<ArgumentException>(() => FastenerPlacement.ThroughPlates(V(0, 0, 0), null, Array.Empty<PlateRecord>(), Tol));
}
