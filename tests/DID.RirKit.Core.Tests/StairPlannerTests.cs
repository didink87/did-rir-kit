using System.Linq;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class StairPlannerTests
{
    // Run length rule from the spike: (risers - 1) * treadDepth (path-driven).
    [Fact]
    public void TotalRisers_RoundsUp()
    {
        Assert.Equal(16, StairPlanner.TotalRisers(3000, 190));
        Assert.Equal(16, StairPlanner.TotalRisers(3040, 190));
        Assert.Equal(17, StairPlanner.TotalRisers(3041, 190));
        Assert.Equal(1, StairPlanner.TotalRisers(100, 190));
    }

    [Fact]
    public void RunLength_IsRisersMinusOneTimesTread()
    {
        Assert.Equal(1750, StairPlanner.RunLength(8, 250));
        Assert.Equal(0, StairPlanner.RunLength(1, 250));
    }

    [Fact]
    public void DistributeRisers_Proportional()
    {
        Assert.Equal(new[] { 8, 8 }, StairPlanner.DistributeRisers(16, new[] { 4000.0, 4000.0 }));
        Assert.Equal(new[] { 12, 4 }, StairPlanner.DistributeRisers(16, new[] { 6000.0, 2000.0 }));
        var r = StairPlanner.DistributeRisers(5, new[] { 1.0, 1.0, 1.0 });
        Assert.Equal(5, r.Sum());
        Assert.All(r, x => Assert.True(x >= 1));
        Assert.Equal(new[] { 1, 1 }, StairPlanner.DistributeRisers(2, new[] { 9000.0, 10.0 }));
    }

    [Fact]
    public void DistributeRisers_RejectsTooFewRisers()
    {
        Assert.Throws<StairPlanException>(() => StairPlanner.DistributeRisers(2, new[] { 1.0, 1.0, 1.0 }));
    }

    [Fact]
    public void Plan_TwoCurves_LandingBetween()
    {
        var p = StairPlanner.Plan(16, new[] { 4000.0, 4000.0 }, new int[0], 250, 1000);
        Assert.Equal(new[] { new RunPiece(0, 0, 1750, 8, 0), new RunPiece(1, 0, 1750, 8, 8) }, p.Pieces);
        Assert.Equal(new[] { 0 }, p.LandingAfterPiece);
    }

    [Fact]
    public void Plan_StepCutsSingleCurve()
    {
        var p = StairPlanner.Plan(16, new[] { 5000.0 }, new[] { 5 }, 250, 1000);
        Assert.Equal(new[] { new RunPiece(0, 0, 1000, 5, 0), new RunPiece(0, 2000, 4500, 11, 5) }, p.Pieces);
        Assert.Equal(new[] { 0 }, p.LandingAfterPiece);
    }

    [Fact]
    public void Plan_StepOnSecondCurve()
    {
        var p = StairPlanner.Plan(16, new[] { 4000.0, 4000.0 }, new[] { 12 }, 250, 1000);
        Assert.Equal(new[]
        {
            new RunPiece(0, 0, 1750, 8, 0),
            new RunPiece(1, 0, 750, 4, 8),
            new RunPiece(1, 1750, 2500, 4, 12),
        }, p.Pieces);
        Assert.Equal(new[] { 0, 1 }, p.LandingAfterPiece);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(8)]
    public void Plan_RejectsBadSteps(int step)
    {
        var ex = Assert.Throws<StairPlanException>(() =>
            StairPlanner.Plan(16, new[] { 4000.0, 4000.0 }, new[] { step }, 250, 1000));
        Assert.Contains(step.ToString(), ex.Message);
    }

    [Fact]
    public void Plan_RejectsDuplicateSteps()
    {
        var ex = Assert.Throws<StairPlanException>(() =>
            StairPlanner.Plan(16, new[] { 4000.0, 4000.0 }, new[] { 5, 5 }, 250, 1000));
        Assert.Contains("5", ex.Message);
    }

    [Fact]
    public void Plan_RejectsShortCurve()
    {
        var ex = Assert.Throws<StairPlanException>(() =>
            StairPlanner.Plan(16, new[] { 2000.0 }, new[] { 5 }, 250, 1000));
        Assert.Contains("too short", ex.Message);
    }
}

public class StairPlannerGuardTests
{
    [Theory]
    [InlineData(0.0)]
    [InlineData(-250.0)]
    [InlineData(double.NaN)]
    public void Plan_RejectsBadTreadDepth(double tread) =>
        Assert.Throws<StairPlanException>(() => StairPlanner.Plan(16, new[] { 4000.0 }, new int[0], tread, 1000));

    [Theory]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void Plan_RejectsBadLandingDepth(double landing) =>
        Assert.Throws<StairPlanException>(() => StairPlanner.Plan(16, new[] { 4000.0 }, new int[0], 250, landing));

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(double.NaN)]
    public void Plan_RejectsBadCurveLength(double len) =>
        Assert.Throws<StairPlanException>(() => StairPlanner.Plan(16, new[] { 4000.0, len }, new int[0], 250, 1000));

    [Fact]
    public void Plan_RejectsNoRisers() =>
        Assert.Throws<StairPlanException>(() => StairPlanner.Plan(0, new[] { 4000.0 }, new int[0], 250, 1000));

    [Fact]
    public void TotalRisers_RejectsNonFiniteRise()
    {
        Assert.Throws<StairPlanException>(() => StairPlanner.TotalRisers(double.NaN, 190));
        Assert.Throws<StairPlanException>(() => StairPlanner.TotalRisers(0, 190));
        Assert.Throws<StairPlanException>(() => StairPlanner.TotalRisers(-3000, 190));
    }
}
