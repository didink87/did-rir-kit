using System.Collections.Generic;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class FixtureRouteTests
{
    private const double Tol = 0.01;

    private static BranchCandidate B(int i, double ax, double ay, double az, double bx, double by, double bz, double d = 0.1)
        => new(i, new Vec3(ax, ay, az), new Vec3(bx, by, bz), d);

    private static void Near(Vec3 e, Vec3 a)
    {
        Assert.True(e.DistanceTo(a) < Tol, $"expected {e} got {a}");
    }

    [Fact]
    public void DropThenArmover()
    {
        var plan = FixtureRoute.Plan(Vec3.Zero, Vec3.UnitZ, new[] { B(0, -5, 2, 3, 5, 2, 3) }, 10, Tol, out _);
        Assert.NotNull(plan);
        Near(new Vec3(0, 0, 3), plan!.Knee);
        Near(new Vec3(0, 2, 3), plan.Tap);
        Assert.False(plan.Straight);
        Assert.Equal(5, plan.Length, 2);
    }

    [Fact]
    public void BranchDirectlyAbove_IsStraight()
    {
        var plan = FixtureRoute.Plan(Vec3.Zero, Vec3.UnitZ, new[] { B(0, -5, 0, 3, 5, 0, 3) }, 10, Tol, out _);
        Assert.NotNull(plan);
        Assert.True(plan!.Straight);
        Near(new Vec3(0, 0, 3), plan.Knee);
        Near(new Vec3(0, 0, 3), plan.Tap);
    }

    [Fact]
    public void BranchBehind_Rejected()
    {
        var plan = FixtureRoute.Plan(Vec3.Zero, Vec3.UnitZ, new[] { B(0, -5, 2, -3, 5, 2, -3) }, 10, Tol, out var reason);
        Assert.Null(plan);
        Assert.Contains("behind", reason);
    }

    [Fact]
    public void TapNearEnd_TriesNext()
    {
        var plan = FixtureRoute.Plan(Vec3.Zero, Vec3.UnitZ,
            new[] { B(0, 0, 2, 3, 5, 2, 3), B(1, -5, 4, 3, 5, 4, 3) }, 10, Tol, out _);
        Assert.NotNull(plan);
        Assert.Equal(1, plan!.BranchIndex);
    }

    [Fact]
    public void TooFar_Rejected()
    {
        var plan = FixtureRoute.Plan(Vec3.Zero, Vec3.UnitZ, new[] { B(0, -5, 2, 3, 5, 2, 3) }, 1, Tol, out var reason);
        Assert.Null(plan);
        Assert.Contains("Max Distance", reason);
    }

    [Fact]
    public void Parallel_Rejected()
    {
        var plan = FixtureRoute.Plan(Vec3.Zero, Vec3.UnitZ, new[] { B(0, 0, 2, 0, 0, 2, 9) }, 10, Tol, out var reason);
        Assert.Null(plan);
        Assert.False(string.IsNullOrEmpty(reason));
    }

    [Fact]
    public void PicksShortest()
    {
        var plan = FixtureRoute.Plan(Vec3.Zero, Vec3.UnitZ,
            new[] { B(0, -5, 2, 3, 5, 2, 3), B(1, -5, 1, 3, 5, 1, 3) }, 10, Tol, out _);
        Assert.NotNull(plan);
        Assert.Equal(1, plan!.BranchIndex);
    }

    [Fact]
    public void HorizontalConnector_Works()
    {
        var plan = FixtureRoute.Plan(Vec3.Zero, new Vec3(0, 1, 0), new[] { B(0, -5, 3, -1, 5, 3, -1) }, 10, Tol, out _);
        Assert.NotNull(plan);
        Near(new Vec3(0, 3, 0), plan!.Knee);
        Near(new Vec3(0, 3, -1), plan.Tap);
        Assert.False(plan.Straight);
        Assert.Equal(4, plan.Length, 2);
    }

    [Fact]
    public void ShortArmover_RejectedWithReason()
    {
        // 0.05 off the axis of a 0.1 diameter branch: neither on the axis nor room for an elbow and a tap.
        var plan = FixtureRoute.Plan(Vec3.Zero, Vec3.UnitZ, new[] { B(0, -5, 0.05, 3, 5, 0.05, 3) }, 10, Tol, out var reason);
        Assert.Null(plan);
        Assert.Contains("too short for an elbow and a tap", reason);
    }

    [Fact]
    public void ShortArmover_TriesNext()
    {
        var plan = FixtureRoute.Plan(Vec3.Zero, Vec3.UnitZ,
            new[] { B(0, -5, 0.05, 3, 5, 0.05, 3), B(1, -5, 1, 4, 5, 1, 4) }, 10, Tol, out _);
        Assert.NotNull(plan);
        Assert.Equal(1, plan!.BranchIndex);
    }
}
