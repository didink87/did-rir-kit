using System;
using System.Collections.Generic;
using System.Linq;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class JointClassifierTests
{
    const double Tol = 0.01;
    const double Ang = 1e-3;

    static PipeEnd E(int pipe, int end, double x, double y, double z, double ox, double oy, double oz, double dia, long sys = 1)
        => new(pipe, end, new(x, y, z), new(ox, oy, oz), dia, sys);

    static IReadOnlyList<Joint> C(params PipeEnd[] ends) => JointClassifier.Classify(ends, Tol, Ang);

    static int[] Pipes(Joint j) => j.Ends.Select(e => e.PipeIndex).ToArray();

    [Fact] public void TwoPerpendicular_IsElbow()
    {
        // pipe 0 runs (0,0,0)->(10,0,0); pipe 1 runs (10,0,0)->(10,5,0)
        var r = C(E(0, 1, 10, 0, 0, 1, 0, 0, 0.1), E(1, 0, 10, 0, 0, 0, -1, 0, 0.1));
        var j = Assert.Single(r);
        Assert.Equal(JointKind.Elbow, j.Kind);
        Assert.Equal(new Vec3(10, 0, 0), j.Point);
        Assert.Equal(new[] { 0, 1 }, Pipes(j));
        Assert.Equal("", j.Note);
    }

    [Fact] public void TwoCollinear_SameDia_IsUnion()
    {
        // ends 0.004 apart (within tolerance) -> one joint at the average point
        var r = C(E(1, 0, 10.004, 0, 0, -1, 0, 0, 0.1), E(0, 1, 10, 0, 0, 1, 0, 0, 0.1));
        var j = Assert.Single(r);
        Assert.Equal(JointKind.Union, j.Kind);
        Assert.Equal(10.002, j.Point.X, 12);
        Assert.Equal(new[] { 0, 1 }, Pipes(j));
        Assert.Equal("", j.Note);
    }

    [Fact] public void TwoCollinear_DiffDia_IsTransition_LargerFirst()
    {
        var r = C(E(0, 1, 10, 0, 0, 1, 0, 0, 0.2), E(1, 0, 10, 0, 0, -1, 0, 0, 0.4));
        var j = Assert.Single(r);
        Assert.Equal(JointKind.Transition, j.Kind);
        Assert.True(j.Ends[0].Diameter > j.Ends[1].Diameter);
        Assert.Equal(new[] { 1, 0 }, Pipes(j));
        Assert.Equal("", j.Note);
    }

    [Fact] public void Three_WithStraightRun_IsTee_BranchLast()
    {
        // branch (pipe 2) is listed first and is the largest, but must still come last
        var r = C(
            E(2, 0, 5, 0, 0, 0, -1, 0, 0.5),
            E(1, 0, 5, 0, 0, -1, 0, 0, 0.3),
            E(0, 1, 5, 0, 0, 1, 0, 0, 0.3));
        var j = Assert.Single(r);
        Assert.Equal(JointKind.Tee, j.Kind);
        Assert.Equal(new[] { 0, 1, 2 }, Pipes(j));
        Assert.Equal("", j.Note);
    }

    [Fact] public void Three_Corner_IsUnsupported()
    {
        var r = C(E(0, 1, 0, 0, 0, 1, 0, 0, 0.1), E(1, 1, 0, 0, 0, 0, 1, 0, 0.1), E(2, 1, 0, 0, 0, 0, 0, 1, 0.1));
        var j = Assert.Single(r);
        Assert.Equal(JointKind.Unsupported, j.Kind);
        Assert.Equal("no straight run through this junction", j.Note);
        Assert.Equal(3, j.Ends.Count);
    }

    [Fact] public void Four_TwoRuns_IsCross()
    {
        // X run (pipes 0,1) is 0.2; Y run (pipes 2,3) is 0.4 -> Y run is main
        var r = C(
            E(0, 1, 5, 5, 0, 1, 0, 0, 0.2),
            E(2, 1, 5, 5, 0, 0, 1, 0, 0.4),
            E(1, 0, 5, 5, 0, -1, 0, 0, 0.2),
            E(3, 0, 5, 5, 0, 0, -1, 0, 0.4));
        var j = Assert.Single(r);
        Assert.Equal(JointKind.Cross, j.Kind);
        Assert.Equal(new[] { 2, 3, 0, 1 }, Pipes(j));
        Assert.Equal("", j.Note);
    }

    // main run X (pipes 0,1) straight; branches cross it obliquely at angle 'a' and kink by 'k' degrees
    static IReadOnlyList<Joint> Oblique(double a, double k, double mainKink = 0)
    {
        static double R(double d) => d * Math.PI / 180;
        return C(
            E(0, 1, 5, 5, 0, 1, 0, 0, 0.2),
            E(1, 0, 5, 5, 0, -Math.Cos(R(mainKink)), -Math.Sin(R(mainKink)), 0, 0.2),
            E(2, 1, 5, 5, 0, Math.Cos(R(a)), Math.Sin(R(a)), 0, 0.4),
            E(3, 0, 5, 5, 0, Math.Cos(R(a + 180 + k)), Math.Sin(R(a + 180 + k)), 0, 0.4));
    }

    [Theory, InlineData(94.7, 1.1), InlineData(85.4, -1.1), InlineData(90, 2.9)]
    public void Four_KinkedBranches_IsCross_StraightRunFirst(double angle, double kink)
    {
        var j = Assert.Single(Oblique(angle, kink));
        Assert.Equal(JointKind.Cross, j.Kind);
        Assert.Equal(new[] { 0, 1, 2, 3 }, Pipes(j));
    }

    [Theory, InlineData(95, 3.5, 0), InlineData(95, 1.0, 1.0)]
    public void Four_TooBent_IsUnsupported(double angle, double kink, double mainKink)
        => Assert.Equal(JointKind.Unsupported, Assert.Single(Oblique(angle, kink, mainKink)).Kind);

    [Fact] public void Five_IsUnsupported()
    {
        var r = C(
            E(0, 1, 5, 5, 0, 1, 0, 0, 0.2),
            E(1, 0, 5, 5, 0, -1, 0, 0, 0.2),
            E(2, 1, 5, 5, 0, 0, 1, 0, 0.2),
            E(3, 0, 5, 5, 0, 0, -1, 0, 0.2),
            E(4, 0, 5, 5, 0, 0, 0, 1, 0.2));
        var j = Assert.Single(r);
        Assert.Equal(JointKind.Unsupported, j.Kind);
        Assert.Equal("more than 4 pipes meet here", j.Note);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Pipes(j));
    }

    [Fact] public void MixedSystems_IsUnsupported()
    {
        var r = C(E(0, 1, 10, 0, 0, 1, 0, 0, 0.1, sys: 1), E(1, 0, 10, 0, 0, -1, 0, 0, 0.1, sys: 2));
        var j = Assert.Single(r);
        Assert.Equal(JointKind.Unsupported, j.Kind);
        Assert.Equal("mixed piping systems", j.Note);
        Assert.Equal(new[] { 0, 1 }, Pipes(j));
    }

    [Fact] public void Lone_IsOpenEnd()
    {
        var r = C(E(0, 0, 0, 0, 0, -1, 0, 0, 0.1), E(0, 1, 10, 0, 0, 1, 0, 0, 0.1));
        Assert.Equal(2, r.Count);
        Assert.All(r, j => Assert.Equal(JointKind.OpenEnd, j.Kind));
        Assert.All(r, j => Assert.Single(j.Ends));
        Assert.Equal(new Vec3(0, 0, 0), r[0].Point);
        Assert.Equal(new Vec3(10, 0, 0), r[1].Point);
        Assert.Equal("", r[0].Note);
    }

    [Fact] public void Order_IsSortedByXThenYThenZ_RegardlessOfInputOrder()
    {
        var ends = new List<PipeEnd>
        {
            E(0, 0, 0, 0, 0, -1, 0, 0, 0.1),
            E(1, 0, 2, 0, 1, 0, 0, -1, 0.1),
            E(2, 0, 2, 0, 0, 0, 0, 1, 0.1),
            // same X bucket (500) -> Y decides, so 5.004 comes before 5.001
            E(3, 0, 5.001, 3, 0, 0, 1, 0, 0.1),
            E(4, 0, 5.004, 1, 0, 0, -1, 0, 0.1),
            // elbow whose ends are 0.004 apart -> averaged point (8, 0, 0)
            E(5, 1, 7.998, 0, 0, 1, 0, 0, 0.1),
            E(6, 0, 8.002, 0, 0, 0, 1, 0, 0.1),
        };
        var expected = new[]
        {
            new Vec3(0, 0, 0), new Vec3(2, 0, 0), new Vec3(2, 0, 1),
            new Vec3(5.004, 1, 0), new Vec3(5.001, 3, 0), new Vec3(8, 0, 0),
        };

        var baseline = JointClassifier.Classify(ends, Tol, Ang);
        Assert.Equal(expected.Length, baseline.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].X, baseline[i].Point.X, 12);
            Assert.Equal(expected[i].Y, baseline[i].Point.Y, 12);
            Assert.Equal(expected[i].Z, baseline[i].Point.Z, 12);
        }
        Assert.Equal(JointKind.Elbow, baseline[5].Kind);

        var orders = new List<List<PipeEnd>> { Enumerable.Reverse(ends).ToList() };
        var rng = new Random(12345);
        for (int k = 0; k < 10; k++) orders.Add(ends.OrderBy(_ => rng.Next()).ToList());

        foreach (var order in orders)
        {
            var r = JointClassifier.Classify(order, Tol, Ang);
            Assert.Equal(baseline.Select(j => j.Point), r.Select(j => j.Point));
            Assert.Equal(baseline.Select(j => j.Kind), r.Select(j => j.Kind));
            Assert.Equal(baseline.SelectMany(j => j.Ends), r.SelectMany(j => j.Ends));
        }
    }

    [Fact] public void Summarize_VideoExample()
    {
        static Joint J(JointKind k) => new(k, Vec3.Zero, Array.Empty<PipeEnd>(), "");
        var joints = Enumerable.Repeat(JointKind.Tee, 19)
            .Concat(Enumerable.Repeat(JointKind.OpenEnd, 3))
            .Concat(Enumerable.Repeat(JointKind.Elbow, 8))
            .Select(J).ToList();
        Assert.Equal("Elbow 8, Tee 19", JointClassifier.Summarize(joints));
    }

    [Fact] public void Summarize_Empty()
    {
        Assert.Equal("No connections", JointClassifier.Summarize(Array.Empty<Joint>()));
    }

    // ---- rectangular sizes, lateral, wye, tap ----
    static PipeEnd R(int pipe, int end, double x, double y, double z, double ox, double oy, double oz, double w, double h, long sys = 1)
        => new(pipe, end, new(x, y, z), new(ox, oy, oz), w, sys, h);

    static readonly double S2 = Math.Sqrt(0.5);

    [Fact] public void Classify_SameWidthDifferentHeight_IsTransition()
    {
        var j = Assert.Single(C(R(0, 1, 5, 0, 0, 1, 0, 0, 600, 300), R(1, 0, 5, 0, 0, -1, 0, 0, 600, 200)));
        Assert.Equal(JointKind.Transition, j.Kind);
    }

    [Fact] public void Classify_SameRectSize_IsUnion()
    {
        var j = Assert.Single(C(R(0, 1, 5, 0, 0, 1, 0, 0, 600, 300), R(1, 0, 5, 0, 0, -1, 0, 0, 600, 300)));
        Assert.Equal(JointKind.Union, j.Kind);
    }

    [Fact] public void Classify_RoundVsRectSameWidth_IsTransition()
    {
        var j = Assert.Single(C(R(0, 1, 5, 0, 0, 1, 0, 0, 300, 0), R(1, 0, 5, 0, 0, -1, 0, 0, 300, 300)));
        Assert.Equal(JointKind.Transition, j.Kind);
    }

    [Fact] public void Classify_Tee_OrdersMainByArea()
    {
        var j = Assert.Single(C(
            R(0, 1, 5, 0, 0, 1, 0, 0, 600, 300),
            R(1, 0, 5, 0, 0, -1, 0, 0, 600, 300),
            R(2, 0, 5, 0, 0, 0, 1, 0, 400, 400)));
        Assert.Equal(JointKind.Tee, j.Kind);
        Assert.Equal(2, j.Ends[2].PipeIndex);
    }

    [Fact] public void Classify_Branch45_IsLateral()
    {
        var j = Assert.Single(C(
            E(0, 1, 5, 0, 0, 1, 0, 0, 0.2),
            E(1, 0, 5, 0, 0, -1, 0, 0, 0.2),
            E(2, 0, 5, 0, 0, S2, S2, 0, 0.1)));
        Assert.Equal(JointKind.Lateral, j.Kind);
        Assert.Equal(2, j.Ends[2].PipeIndex);
    }

    [Fact] public void Classify_Branch90_StaysTee()
    {
        var j = Assert.Single(C(
            E(0, 1, 5, 0, 0, 1, 0, 0, 0.2),
            E(1, 0, 5, 0, 0, -1, 0, 0, 0.2),
            E(2, 0, 5, 0, 0, 0, 1, 0, 0.1)));
        Assert.Equal(JointKind.Tee, j.Kind);
    }

    [Fact] public void Classify_ThreeNoStraightRun_IsWye()
    {
        var j = Assert.Single(C(
            E(0, 1, 5, 0, 0, 1, 0, 0, 0.1),
            E(1, 0, 5, 0, 0, -S2, S2, 0, 0.3),
            E(2, 0, 5, 0, 0, -S2, -S2, 0, 0.2)));
        Assert.Equal(JointKind.Wye, j.Kind);
        Assert.Equal(1, j.Ends[0].PipeIndex);
    }

    // Host body 0 runs (0,0,0)->(10,0,0); pipe 1 ends in the middle of it, pointing into it.
    static PipeEnd TapEnd() => E(1, 0, 5, 0, 0, 0, -1, 0, 0.1);
    static readonly CurveBody Host = new(0, new Vec3(0, 0, 0), new Vec3(10, 0, 0), 1);

    [Fact] public void Classify_TapsOff_TouchingEnd_IsOpenEnd()
    {
        var j = Assert.Single(JointClassifier.Classify(new[] { TapEnd() }, Tol, Ang, null));
        Assert.Equal(JointKind.OpenEnd, j.Kind);
    }

    [Fact] public void Classify_TapsOn_TouchingEnd_IsTap()
    {
        var j = Assert.Single(JointClassifier.Classify(new[] { TapEnd() }, Tol, Ang, new[] { Host }));
        Assert.Equal(JointKind.Tap, j.Kind);
        Assert.Equal(0, j.TapHost);
        Assert.Equal(new Vec3(5, 0, 0), j.Point);
    }

    [Fact] public void Classify_TapsOn_SplitMain_StaysTee()
    {
        var r = JointClassifier.Classify(new[]
        {
            E(0, 1, 5, 0, 0, 1, 0, 0, 0.2), E(2, 0, 5, 0, 0, -1, 0, 0, 0.2), TapEnd(),
        }, Tol, Ang, new[] { new CurveBody(0, new Vec3(0, 0, 0), new Vec3(5, 0, 0), 1), new CurveBody(2, new Vec3(5, 0, 0), new Vec3(10, 0, 0), 1) });
        var j = Assert.Single(r);
        Assert.Equal(JointKind.Tee, j.Kind);
    }

    [Fact] public void Classify_TapsOn_EndAtBodyEnd_NotTap()
    {
        var end = E(1, 0, 10, 0, 0, 0, -1, 0, 0.1);
        var j = Assert.Single(JointClassifier.Classify(new[] { end }, Tol, Ang, new[] { Host }));
        Assert.NotEqual(JointKind.Tap, j.Kind);
    }

    [Fact] public void Summarize_NewKindsOrder()
    {
        static Joint J(JointKind k) => new(k, Vec3.Zero, Array.Empty<PipeEnd>(), "");
        var joints = new[] { JointKind.Tap, JointKind.Lateral, JointKind.Tap, JointKind.Elbow }.Select(J).ToList();
        Assert.Equal("Elbow 1, Lateral 1, Tap 2", JointClassifier.Summarize(joints));
    }
}
