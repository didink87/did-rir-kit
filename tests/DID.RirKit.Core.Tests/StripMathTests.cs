using System;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class StripMathTests
{
    private static Vec3 V(double x, double y, double z) => new(x, y, z);

    private static void Near(Vec3 e, Vec3 a)
    {
        Assert.True(e.DistanceTo(a) < 1e-9, $"expected {e} got {a}");
    }

    [Fact]
    public void Edges_Straight_OffsetsBothSides()
    {
        var (l, r) = StripMath.Edges(new[] { V(0, 0, 0), V(10, 0, 2) }, 1, false);
        Near(V(0, 1, 0), l[0]); Near(V(10, 1, 2), l[1]);
        Near(V(0, -1, 0), r[0]); Near(V(10, -1, 2), r[1]);
    }

    [Fact]
    public void Edges_LTurn_Miter()
    {
        var (l, r) = StripMath.Edges(new[] { V(0, 0, 0), V(10, 0, 0), V(10, 10, 5) }, 1, false);
        Near(V(9, 1, 0), l[1]);
        Near(V(11, -1, 0), r[1]);
        Near(V(9, 10, 5), l[2]);
    }

    [Fact]
    public void Edges_Closed_Square()
    {
        var (l, r) = StripMath.Edges(new[] { V(0, 0, 0), V(10, 0, 0), V(10, 10, 0), V(0, 10, 0) }, 1, true);
        Assert.Equal(4, l.Length);
        Near(V(1, 1, 0), l[0]);
        Near(V(-1, -1, 0), r[0]);
    }

    [Fact]
    public void Edges_SharpTurn_MiterClamped()
    {
        var (l, r) = StripMath.Edges(new[] { V(0, 0, 0), V(10, 0, 0), V(0, 1, 0) }, 1, false);
        var c = V(10, 0, 0);
        Assert.True(Math.Sqrt(Math.Pow(l[1].X - c.X, 2) + Math.Pow(l[1].Y - c.Y, 2)) <= 4 + 1e-9);
        Assert.True(Math.Sqrt(Math.Pow(r[1].X - c.X, 2) + Math.Pow(r[1].Y - c.Y, 2)) <= 4 + 1e-9);
    }

    [Fact]
    public void Edges_ZeroPlanSegment_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => StripMath.Edges(new[] { V(0, 0, 0), V(0, 0, 3) }, 1, false));
        Assert.Equal("Segment 0 has no length in plan.", ex.Message);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void Edges_NonPositiveHalfWidth_Throws(double halfWidth)
    {
        var ex = Assert.Throws<ArgumentException>(() => StripMath.Edges(new[] { V(0, 0, 0), V(10, 0, 0) }, halfWidth, false));
        Assert.Equal("Strip half width must be greater than zero.", ex.Message);
    }

    [Fact]
    public void Edges_TooFewPoints_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => StripMath.Edges(new[] { V(0, 0, 0) }, 1, false));
        Assert.Equal("A strip needs at least 2 points.", ex.Message);
    }

    [Fact]
    public void Edges_ClosedTooFewPoints_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(() => StripMath.Edges(new[] { V(0, 0, 0), V(1, 0, 0) }, 1, true));
        Assert.Equal("A closed strip needs at least 3 points.", ex.Message);
    }
}
