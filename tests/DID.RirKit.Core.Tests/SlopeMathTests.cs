using System;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class SlopeMathTests
{
    [Fact] public void Angle45_IsOne() => Assert.Equal(1.0, SlopeMath.RiseOverRunFromAngle(Math.PI / 4), 12);
    [Fact] public void Arrow_Rise1Run10() => Assert.Equal(0.1, SlopeMath.RiseOverRunFromArrow(new(new(0, 0, 0), new(0, 10, 1))), 12);
    [Fact] public void Arrow_Vertical_IsNaN() => Assert.True(double.IsNaN(SlopeMath.RiseOverRunFromArrow(new(new(0, 0, 0), new(0, 0, 5)))));
    [Fact] public void Format_TenPercent() => Assert.Equal("5.71° · 10.0%", SlopeMath.Format(0.1));
    [Fact] public void Format_NaN_IsFlat() => Assert.Equal("flat", SlopeMath.Format(double.NaN));
    [Fact] public void Span_PlusY_Is90Deg() => Assert.Equal(Math.PI / 2, SlopeMath.SpanDirectionAngle(new(new(0, 0, 0), new(0, 3, 0))), 12);
    [Fact] public void ArrowAcross_SlopedRect_RisesAlongY()
    {
        var v = new Vec3[] { new(0, 0, 0), new(10, 0, 0), new(10, 10, 1), new(0, 10, 1) };
        var n = (v[1] - v[0]).Cross(v[3] - v[0]).Unit();
        var a = SlopeMath.ArrowAcross(v, n, 1e-9);
        Assert.Equal(0.0, a.A.Z, 9);
        Assert.Equal(0.1, SlopeMath.RiseOverRunFromArrow(a), 9);
        Assert.Equal(Math.PI / 2, SlopeMath.SpanDirectionAngle(a), 9);
    }
    [Fact] public void ArrowAcross_FlatRect_HasZeroRise()
    {
        var v = new Vec3[] { new(0, 0, 3), new(10, 0, 3), new(10, 4, 3), new(0, 4, 3) };
        var a = SlopeMath.ArrowAcross(v, Vec3.UnitZ, 1e-9);
        Assert.Equal(0.0, a.B.Z - a.A.Z, 12);
        Assert.Equal(4.0, a.Length, 9);
    }
    // Found live in Task 12: a clockwise flat loop sent the arrow outward, so the floor sloped down away from its own region.
    [Fact] public void ArrowAcross_FlatRect_Clockwise_PointsInward()
    {
        var v = new Vec3[] { new(0, 0, 0), new(0, 4, 0), new(10, 4, 0), new(10, 0, 0) };
        var a = SlopeMath.ArrowAcross(v, Vec3.UnitZ, 1e-9);
        Assert.Equal(new Vec3(0, 0, 0), a.A);
        Assert.Equal(new Vec3(10, 0, 0), a.B);
    }
    [Fact] public void ArrowAcross_FlatRect_CounterClockwise_PointsInward()
    {
        var v = new Vec3[] { new(0, 0, 0), new(10, 0, 0), new(10, 4, 0), new(0, 4, 0) };
        var a = SlopeMath.ArrowAcross(v, Vec3.UnitZ, 1e-9);
        Assert.Equal(new Vec3(0, 4, 0), a.B);
    }
    [Fact] public void IsVertical_WallPlane() => Assert.True(SlopeMath.IsVertical(new Vec3(1, 0, 0), 1e-9));
}
