using System;
using System.Collections.Generic;
using System.Linq;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class SegmentSplitterTests
{
    static Segment3 S(double ax, double ay, double az, double bx, double by, double bz) => new(new(ax, ay, az), new(bx, by, bz));

    [Fact] public void T_SplitsMainOnly()
    {
        var r = SegmentSplitter.SplitAtTouchingEndpoints(new[] { S(0, 0, 0, 10, 0, 0), S(5, 0, 0, 5, 5, 0) }, 0.01, 0.1);
        Assert.Equal(2, r[0].Count); Assert.Single(r[1]);
        Assert.Equal(new Vec3(5, 0, 0), r[0][0].B); Assert.Equal(new Vec3(5, 0, 0), r[0][1].A);
    }

    [Fact] public void X_WithoutTouchingEndpoint_NotSplit()
    {
        var r = SegmentSplitter.SplitAtTouchingEndpoints(new[] { S(0, 0, 0, 10, 0, 0), S(5, -5, 0, 5, 5, 0) }, 0.01, 0.1);
        Assert.Single(r[0]); Assert.Single(r[1]);
    }

    [Fact] public void L_SharedEndpoint_NotSplit()
    {
        var r = SegmentSplitter.SplitAtTouchingEndpoints(new[] { S(0, 0, 0, 10, 0, 0), S(10, 0, 0, 10, 5, 0) }, 0.01, 0.1);
        Assert.Single(r[0]); Assert.Single(r[1]);
    }

    [Fact] public void TwoBranches_ThreePiecesInOrder()
    {
        var r = SegmentSplitter.SplitAtTouchingEndpoints(new[] { S(0, 0, 0, 10, 0, 0), S(7, 0, 0, 7, 0, -3), S(3, 0, 0, 3, 0, -3) }, 0.01, 0.1);
        Assert.Equal(new[] { 0.0, 3.0, 7.0 }, r[0].Select(p => p.A.X).ToArray());
    }

    [Fact] public void NearMiss_WithinTolerance_SplitsAtProjection()
    {
        var r = SegmentSplitter.SplitAtTouchingEndpoints(new[] { S(0, 0, 0, 10, 0, 0), S(5, 0.005, 0, 5, 5, 0) }, 0.01, 0.1);
        Assert.Equal(new Vec3(5, 0, 0), r[0][0].B);
    }

    [Fact] public void BranchTooCloseToEnd_NoSliver()
    {
        var r = SegmentSplitter.SplitAtTouchingEndpoints(new[] { S(0, 0, 0, 10, 0, 0), S(0.05, 0, 0, 0.05, 5, 0) }, 0.01, 0.1);
        Assert.Single(r[0]);
    }

    [Fact] public void TwoEndpointsWithinTolerance_MergeIntoOneCut()
    {
        // branches from opposite sides, 0.006 apart along the main -> same junction
        var r = SegmentSplitter.SplitAtTouchingEndpoints(new[] { S(0, 0, 0, 10, 0, 0), S(5, 0, 0, 5, 5, 0), S(5.006, 0, 0, 5.006, -5, 0) }, 0.01, 0.1);
        Assert.Equal(2, r[0].Count);
        var cut = r[0][0].B;
        Assert.Equal(cut, r[0][1].A);
        Assert.True(cut.DistanceTo(new Vec3(5, 0, 0)) <= 0.01);
        Assert.True(cut.DistanceTo(new Vec3(5.006, 0, 0)) <= 0.01);
    }

    [Fact] public void EndpointsBeyondTolerance_KeepBothCuts_DropSliver()
    {
        var r = SegmentSplitter.SplitAtTouchingEndpoints(new[] { S(0, 0, 0, 10, 0, 0), S(5, 0, 0, 5, 5, 0), S(5.05, 0, 0, 5.05, 5, 0) }, 0.01, 0.1);
        Assert.Equal(2, r[0].Count);
        Assert.Equal(5.00, r[0][0].B.X, 12);
        Assert.Equal(5.05, r[0][1].A.X, 12);
    }

    [Fact] public void ChainOfNearbyEndpoints_MergedCutsDoNotDrift()
    {
        var xs = new[] { 5.000, 5.008, 5.016, 5.024 };
        var segs = new List<Segment3> { S(0, 0, 0, 10, 0, 0) };
        segs.AddRange(xs.Select(x => S(x, 0, 0, x, 5, 0)));
        var r = SegmentSplitter.SplitAtTouchingEndpoints(segs, 0.01, 0.1);

        var cutXs = r[0].SelectMany(p => new[] { p.A.X, p.B.X }).Where(x => x > 0 && x < 10).Distinct().ToArray();
        // every branch endpoint still has a cut within tolerance (so Classify can join it), and every cut
        // lies within tolerance of an endpoint; an unbounded chain average (5.012) would fail the first check
        Assert.All(xs, x => Assert.Contains(cutXs, c => Math.Abs(c - x) <= 0.01));
        Assert.All(cutXs, c => Assert.Contains(xs, x => Math.Abs(c - x) <= 0.01));
    }
}
