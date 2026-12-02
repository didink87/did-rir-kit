using System.Collections.Generic;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class RunAlignerTests
{
    // Revit refuses an automatic landing between two straight runs that are collinear only to ~0.4 mm / 0.009 degrees
    // (hand-drawn curves). Measured live 2026-12-01: the same curves made exactly collinear build fine.
    static StairRunInput Line(double x0, double y0, double x1, double y1) =>
        new(RunKind.Line, new Vec3(x0, y0, 0), new Vec3(x1, y1, 0), Vec3.Zero, 0, 0);

    const double Lat = 0.0164;   // 5 mm in feet
    const double Ang = 0.0087;   // 0.5 degrees in radians

    [Fact]
    public void NearlyCollinearSecondRun_IsSnappedOntoFirstAxis_KeepingAlongDistanceAndLength()
    {
        var first = Line(0, 0, 10, 0);
        var second = Line(15, 0.0014, 25, 0.0015);   // ~0.4 mm off axis, ~0.005 deg

        var result = RunAligner.SnapCollinear(new[] { first, second }, Lat, Ang);

        Assert.Equal(first, result[0]);
        Assert.Equal(15, result[1].Start.X, 9);
        Assert.Equal(0, result[1].Start.Y, 12);
        Assert.Equal(0, result[1].End.Y, 12);
        Assert.Equal(10.0, result[1].End.DistanceTo(result[1].Start), 6);
    }

    [Fact]
    public void ObviousTurn_IsLeftAlone()
    {
        var first = Line(0, 0, 10, 0);
        var second = Line(10, 0, 10, 10);   // 90 degrees

        var result = RunAligner.SnapCollinear(new[] { first, second }, Lat, Ang);

        Assert.Equal(second, result[1]);
    }

    [Fact]
    public void ParallelButFarSideways_IsLeftAlone()
    {
        var first = Line(0, 0, 10, 0);
        var second = Line(15, 3, 25, 3);    // parallel, 3 ft sideways (an offset flight, not collinear)

        var result = RunAligner.SnapCollinear(new[] { first, second }, Lat, Ang);

        Assert.Equal(second, result[1]);
    }

    [Fact]
    public void UTurn_OppositeDirection_IsLeftAlone()
    {
        var first = Line(0, 0, 10, 0);
        var second = Line(10, 0.001, 0, 0.001);   // back the way it came

        var result = RunAligner.SnapCollinear(new[] { first, second }, Lat, Ang);

        Assert.Equal(second, result[1]);
    }

    [Fact]
    public void Chain_EachRunSnapsToThePreviousSnappedRun()
    {
        var a = Line(0, 0, 10, 0);
        var b = Line(15, 0.008, 25, 0.008);
        var c = Line(30, 0.015, 40, 0.015);

        var result = RunAligner.SnapCollinear(new[] { a, b, c }, Lat, Ang);

        Assert.Equal(0, result[1].Start.Y, 12);
        Assert.Equal(0, result[2].Start.Y, 12);
        Assert.Equal(0, result[2].End.Y, 12);
    }

    [Fact]
    public void ArcsAndSingleRuns_PassThrough()
    {
        var arc = new StairRunInput(RunKind.Arc, new Vec3(0, 0, 0), new Vec3(1, 1, 0), new Vec3(0, 1, 0), 1, 1.5);
        var line = Line(0, 0, 10, 0);

        Assert.Equal(new[] { line }, RunAligner.SnapCollinear(new[] { line }, Lat, Ang));
        Assert.Equal(new[] { arc, line }, RunAligner.SnapCollinear(new[] { arc, line }, Lat, Ang));
    }
}

