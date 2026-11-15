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
}
