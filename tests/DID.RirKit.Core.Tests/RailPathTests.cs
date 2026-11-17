using System;
using System.Collections.Generic;
using System.Linq;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class RailPathTests
{
    private static Vec3 V(double x, double y, double z) => new(x, y, z);
    private static PathSeg L(Vec3 a, Vec3 b) => new(SegKind.Line, a, (a + b) * 0.5, b);
    private static PathSeg L(double x1, double y1, double z1, double x2, double y2, double z2) => L(V(x1, y1, z1), V(x2, y2, z2));

    private static List<PathSeg> Polyline() => new()
    {
        L(0, 0, 0, 1, 0, 0), L(1, 0, 0, 1, 1, 0), L(1, 1, 0, 2, 1, 0.5),
    };

    [Fact] public void IsContinuous_Polyline_True() => Assert.True(RailPath.IsContinuous(Polyline(), 0.001));

    [Fact]
    public void IsContinuous_Gap_False()
    {
        var s = new List<PathSeg> { L(0, 0, 0, 1, 0, 0), L(1.01, 0, 0, 2, 0, 0) };
        Assert.False(RailPath.IsContinuous(s, 0.001));
    }

    [Fact]
    public void IsClosed_Square_True()
    {
        var s = new List<PathSeg> { L(0, 0, 0, 1, 0, 0), L(1, 0, 0, 1, 1, 0), L(1, 1, 0, 0, 1, 0), L(0, 1, 0, 0, 0, 0) };
        Assert.True(RailPath.IsClosed(s, 0.001));
    }

    [Fact] public void IsClosed_Open_False() => Assert.False(RailPath.IsClosed(Polyline(), 0.001));

    [Fact]
    public void FirstVertical_UpSegment_ReturnsIndex()
    {
        var s = new List<PathSeg> { L(0, 0, 0, 1, 0, 0), L(0, 0, 0, 0, 0, 3) };
        Assert.Equal(1, RailPath.FirstVertical(s, 0.01));
        var slope = new List<PathSeg> { L(0, 0, 0, 1, 0, 1) };
        Assert.Equal(-1, RailPath.FirstVertical(slope, 0.01));
    }

    [Fact]
    public void FirstShort_ReturnsIndex()
    {
        var s = new List<PathSeg> { L(0, 0, 0, 1, 0, 0), L(1, 0, 0, 1.0005, 0, 0) };
        Assert.Equal(1, RailPath.FirstShort(s, 0.001));
        Assert.Equal(-1, RailPath.FirstShort(Polyline(), 0.001));
    }

    private static PathSeg Arc(Vec3 mid) => new(SegKind.Arc, V(0, 0, 0), mid, V(2, 0, 0));

    [Fact] public void SameAs_WithinTol_True() =>
        Assert.True(RailPath.SameAs(Polyline(), Polyline().Select(p => p with { End = p.End + V(0.0001, 0, 0) }).ToList(), 0.001));

    [Fact]
    public void SameAs_DifferentKind_False() =>
        Assert.False(RailPath.SameAs(new[] { L(V(0, 0, 0), V(2, 0, 0)) }, new[] { Arc(V(1, 0, 0)) }, 0.001));

    [Fact]
    public void SameAs_DifferentCount_False() =>
        Assert.False(RailPath.SameAs(Polyline(), Polyline().Take(2).ToList(), 0.001));

    [Fact]
    public void SameAs_MovedMid_False() =>
        Assert.False(RailPath.SameAs(new[] { Arc(V(1, 1, 0)) }, new[] { Arc(V(1, 1.01, 0)) }, 0.001));

    [Fact]
    public void MaxRiseOverRun_MixedPath()
    {
        var s = new List<PathSeg> { L(0, 0, 0, 5, 0, 0), L(0, 0, 0, 0, 10, 2) };
        Assert.Equal(0.2, RailPath.MaxRiseOverRun(s), 12);
        Assert.Equal(0.0, RailPath.MaxRiseOverRun(new List<PathSeg>()));
    }

    [Fact]
    public void Summary_TwoSegments()
    {
        var s = new List<PathSeg> { L(0, 0, 0, 5, 0, 0), L(0, 0, 0, 0, 10, 2) };
        Assert.Equal("2 seg · 11.31° · 20.0%", RailPath.Summary(s));
    }

    [Fact] public void Validate_Empty() =>
        Assert.Equal("Curve produced no railing segments.", RailPath.Validate(new List<PathSeg>(), 0.001, 0.001, 0.01));

    [Fact]
    public void Validate_TooMany()
    {
        var s = Enumerable.Range(0, 501).Select(i => L(i, 0, 0, i + 1, 0, 0)).ToList();
        Assert.Equal("Curve needs 501 segments (max 500). Increase 'Tolerance'.", RailPath.Validate(s, 0.001, 0.001, 0.01));
    }

    [Fact]
    public void Validate_Gap()
    {
        var s = new List<PathSeg> { L(0, 0, 0, 1, 0, 0), L(1.01, 0, 0, 2, 0, 0) };
        Assert.Equal("Curve is not continuous. Join it into one curve without gaps.", RailPath.Validate(s, 0.001, 0.001, 0.01));
    }

    [Fact]
    public void Validate_Short()
    {
        var s = new List<PathSeg> { L(0, 0, 0, 1, 0, 0), L(1, 0, 0, 1.0005, 0, 0) };
        Assert.Equal("Segment 1 is shorter than Revit's short-curve tolerance.", RailPath.Validate(s, 0.001, 0.001, 0.01));
    }

    [Fact]
    public void Validate_Vertical()
    {
        var s = new List<PathSeg> { L(0, 0, 0, 1, 0, 0), L(1, 0, 0, 1, 0, 3) };
        Assert.Equal("Segment 1 is vertical. A railing cannot run straight up.", RailPath.Validate(s, 0.001, 0.001, 0.01));
    }

    [Fact] public void Validate_Ok_ReturnsNull() => Assert.Null(RailPath.Validate(Polyline(), 0.001, 0.001, 0.01));
}
