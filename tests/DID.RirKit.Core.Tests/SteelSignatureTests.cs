using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class SteelSignatureTests
{
    private const double Tol = 0.001;
    private static Vec3 V(double x, double y, double z) => new(x, y, z);

    private static PlateRecord Plate(double t, double noise = 0) =>
        new(PlateOutline.From(new[] { V(0, 0, 0), V(100 + noise, 0, 0), V(100, 100, 0), V(0, 100, 0) }, false, Tol), t, PlateJustification.Bottom);

    private static readonly Vec3[] Holes = { V(50, 50, 0) };

    [Fact] public void Signature_SameInput_Equal() =>
        Assert.Equal(SteelSignature.Plate(Plate(10), Holes, 18, 7, Tol), SteelSignature.Plate(Plate(10), Holes, 18, 7, Tol));

    [Fact] public void Signature_ThicknessChange_Differs() =>
        Assert.NotEqual(SteelSignature.Plate(Plate(10), Holes, 18, 7, Tol), SteelSignature.Plate(Plate(12), Holes, 18, 7, Tol));

    [Fact] public void Signature_NoiseBelowTol_Equal() =>
        Assert.Equal(SteelSignature.Plate(Plate(10), Holes, 18, 7, Tol), SteelSignature.Plate(Plate(10 + 1e-6, 1e-6), new[] { V(50 + 1e-6, 50, 0) }, 18, 7, Tol));

    [Fact] public void Signature_MaterialChange_Differs() =>
        Assert.NotEqual(SteelSignature.Plate(Plate(10), Holes, 18, 7, Tol), SteelSignature.Plate(Plate(10), Holes, 18, 8, Tol));

    [Fact] public void Fastener_NoiseBelowTol_Equal()
    {
        var f = FastenerFrame.At(V(1, 2, 3), V(0, 0, 1));
        var g = FastenerFrame.At(V(1 + 1e-6, 2, 3), V(0, 0, 1));
        Assert.Equal(SteelSignature.Fastener("bolt", f, 16, 20, 7, Tol), SteelSignature.Fastener("bolt", g, 16, 20 + 1e-6, 7, Tol));
        Assert.NotEqual(SteelSignature.Fastener("bolt", f, 16, 20, 7, Tol), SteelSignature.Fastener("anchor", f, 16, 20, 7, Tol));
    }

    [Fact] public void Signature_AnchorGripChange_Differs()
    {
        var f = FastenerFrame.At(V(1, 2, 3), V(0, 0, 1));
        Assert.NotEqual(SteelSignature.Fastener("anchor", f, 20, 400, 7, Tol, 10), SteelSignature.Fastener("anchor", f, 20, 400, 7, Tol, 12));
    }
}
