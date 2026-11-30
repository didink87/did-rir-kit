using System.Collections.Generic;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class StairSignatureTests
{
    private static StairRunInput Line(double x0, double x1, Vec3? c = null, double r = 0, double s = 0) =>
        new(RunKind.Line, new Vec3(x0, 0, 0), new Vec3(x1, 0, 0), c ?? Vec3.Zero, r, s);

    private static string Sig(IReadOnlyList<StairRunInput>? runs = null, long b = 1, long t = 2, long ty = 3,
        double w = 4, IReadOnlyList<int>? ls = null, double ld = 5, int j = 0) =>
        StairSignature.Compute(runs ?? new[] { Line(0, 10), Line(10, 20) }, b, t, ty, w, ls ?? new[] { 3 }, ld, j);

    [Fact] public void Signature_SameInput_Equal() => Assert.Equal(Sig(), Sig());
    [Fact] public void Signature_WidthChange_Differs() => Assert.NotEqual(Sig(), Sig(w: 4.5));
    [Fact] public void Signature_CurveOrderChange_Differs() =>
        Assert.NotEqual(Sig(), Sig(runs: new[] { Line(10, 20), Line(0, 10) }));
    [Fact] public void Signature_LevelOrTypeChange_Differs()
    {
        Assert.NotEqual(Sig(), Sig(b: 9));
        Assert.NotEqual(Sig(), Sig(t: 9));
        Assert.NotEqual(Sig(), Sig(ty: 9));
    }
    [Fact] public void Signature_LandingStepsChange_Differs() => Assert.NotEqual(Sig(), Sig(ls: new[] { 4 }));
    [Fact] public void Signature_NoiseBelow1e7_Equal() =>
        Assert.Equal(Sig(), Sig(runs: new[] { Line(0, 10), Line(10 + 1e-8, 20) }));
    [Fact] public void Signature_NegativeZeroEqualsZero() =>
        Assert.Equal(Sig(runs: new[] { Line(0, 10) }), Sig(runs: new[] { Line(-0.0, 10) }));
    [Fact] public void Signature_LineIgnoresArcFields() =>
        Assert.Equal(Sig(runs: new[] { Line(0, 10) }),
            Sig(runs: new[] { Line(0, 10, new Vec3(7, 8, 9), 3, 1.2) }));
    [Fact] public void Signature_ArcFieldsMatter() =>
        Assert.NotEqual(
            Sig(runs: new[] { new StairRunInput(RunKind.Arc, Vec3.Zero, Vec3.UnitZ, Vec3.Zero, 2, 1) }),
            Sig(runs: new[] { new StairRunInput(RunKind.Arc, Vec3.Zero, Vec3.UnitZ, Vec3.Zero, 2, -1) }));

    [Fact] public void Signature_ExtrasChange_Differs()
    {
        var runs = new[] { Line(0, 10) };
        var a = StairSignature.Compute(runs, 1, 2, 3, 4, new int[0], 5, 0, new[] { 0.0, 10.0 });
        var b = StairSignature.Compute(runs, 1, 2, 3, 4, new int[0], 5, 0, new[] { 0.0, 11.0 });
        Assert.NotEqual(a, b);
        Assert.Equal(a, StairSignature.Compute(runs, 1, 2, 3, 4, new int[0], 5, 0, new[] { 0.0, 10.0 }));
    }

    [Fact] public void Signature_NoExtras_SameAsBefore() =>
        Assert.Equal(StairSignature.Compute(new[] { Line(0, 10) }, 1, 2, 3, 4, new int[0], 5, 0),
            StairSignature.Compute(new[] { Line(0, 10) }, 1, 2, 3, 4, new int[0], 5, 0, new double[0]));
}
