using System;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class FastenerSpansTests
{
    private const double Tol = 0.001;
    private static Vec3 V(double x, double y, double z) => new(x, y, z);

    private static PlateRecord Flat(double z, double t) =>
        new(PlateOutline.From(new[] { V(-100, -100, z), V(100, -100, z), V(100, 100, z), V(-100, 100, z) }, false, Tol), t, PlateJustification.Bottom);

    /// <summary>Plate through the origin, rotated 30 degrees about the Y axis.</summary>
    private static PlateRecord Sloped(double t)
    {
        var k = Math.Tan(Math.PI / 6);
        return new(PlateOutline.From(new[] { V(-100, -100, -100 * k), V(100, -100, 100 * k), V(100, 100, 100 * k), V(-100, 100, -100 * k) }, false, Tol), t, PlateJustification.Center);
    }

    private static string Bolt(FastenerFrame frame, double grip) =>
        SteelSignature.Fastener("bolt", frame, 16, grip, 0, 1e-3);

    // Literals recorded from the implementation that predates FastenerSpans.
    [Fact] public void Flat_signature_unchanged()
    {
        var (stacked, stackedGrip) = FastenerPlacement.ThroughPlates(V(5.1234, -7.5, 2), null, new[] { Flat(0, 10), Flat(15, 12) }, Tol);
        Assert.Equal("bolt|5123,-7500,27000|1000000,0,0|0,0,1000000|16000|27000|0", Bolt(stacked, stackedGrip));
        Assert.Equal(27.0, stackedGrip);
        Assert.Equal(V(5.1234, -7.5, 27), stacked.Origin);

        var (sloped, slopedGrip) = FastenerPlacement.ThroughPlates(V(7.3, -3.1, 40), V(0, 0, 1), new[] { Sloped(10) }, Tol);
        Assert.Equal("bolt|7300,-3100,9988|1000000,0,0|0,0,1000000|16000|11547|0", Bolt(sloped, slopedGrip));
        Assert.Equal(11.547005383792516, slopedGrip);
        Assert.Equal(V(7.3, -3.1, 9.988159656980514), sloped.Origin);
    }

    // Messages recorded from the implementation that predates FastenerSpans.
    [Fact] public void Flat_error_messages_unchanged()
    {
        static string Message(Vec3 point, Vec3? axis, params PlateRecord[] plates) =>
            Assert.Throws<ArgumentException>(() => FastenerPlacement.ThroughPlates(point, axis, plates, Tol)).Message;

        var far = new PlateRecord(PlateOutline.From(new[] { V(1000, 1000, 10), V(1200, 1000, 10), V(1200, 1200, 10), V(1000, 1200, 10) }, false, Tol), 10, PlateJustification.Bottom);

        Assert.Equal("At least one plate is required.", Message(V(0, 0, 0), null));
        Assert.Equal("The fastener axis has zero length.", Message(V(0, 0, 0), Vec3.Zero, Flat(0, 10)));
        Assert.Equal("The fastener axis is parallel to plate 0.", Message(V(0, 0, 0), V(1, 0, 0), Flat(0, 10)));
        Assert.Equal("The fastener point is outside the first plate's boundary.", Message(V(500, 0, 0), null, Flat(0, 10)));
        Assert.Equal("The fastener axis misses plate 1.", Message(V(0, 0, 0), null, Flat(0, 10), far));
    }

    [Fact] public void Frame_merges_gap()
    {
        var (frame, grip) = FastenerSpans.Frame(V(0, 0, 0), V(0, 0, 1), new[] { new AxisSpan(0, 1), new AxisSpan(3, 4) });
        Assert.Equal(V(0, 0, 4), frame.Origin);
        Assert.Equal(V(0, 0, 1), frame.Axis);
        Assert.Equal(4.0, grip);
    }

    // Spans are lengths along the unit axis, whatever the length of the axis passed in; order does not matter.
    [Fact] public void Frame_normalises_axis_and_ignores_order()
    {
        var (frame, grip) = FastenerSpans.Frame(V(1, 2, 3), V(0, 0, 5), new[] { new AxisSpan(3, 4), new AxisSpan(-2, 1) });
        Assert.Equal(V(1, 2, 7), frame.Origin);
        Assert.Equal(6.0, grip);
    }

    [Fact] public void Frame_rejects_empty_and_inverted()
    {
        var z = V(0, 0, 1);
        Assert.Throws<ArgumentException>(() => FastenerSpans.Frame(Vec3.Zero, z, Array.Empty<AxisSpan>()));
        Assert.Throws<ArgumentException>(() => FastenerSpans.Frame(Vec3.Zero, Vec3.Zero, new[] { new AxisSpan(0, 1) }));
        Assert.Throws<ArgumentException>(() => FastenerSpans.Frame(Vec3.Zero, z, new[] { new AxisSpan(0, 1), new AxisSpan(4, 3) }));
        Assert.Throws<ArgumentException>(() => FastenerSpans.Frame(Vec3.Zero, z, new[] { new AxisSpan(2, 2) }));
        Assert.Throws<ArgumentException>(() => FastenerSpans.Frame(Vec3.Zero, z, new[] { new AxisSpan(0, double.NaN) }));
    }

    [Fact] public void SpanThroughPlate_returns_both_faces_along_the_axis()
    {
        Assert.Equal(new AxisSpan(10, 22), FastenerPlacement.SpanThroughPlate(V(0, 0, 0), V(0, 0, 1), Flat(10, 12), 0, Tol));
        Assert.Equal(new AxisSpan(-22, -10), FastenerPlacement.SpanThroughPlate(V(0, 0, 0), V(0, 0, -1), Flat(10, 12), 0, Tol));
        var ex = Assert.Throws<ArgumentException>(() => FastenerPlacement.SpanThroughPlate(V(500, 0, 0), V(0, 0, 1), Flat(0, 10), 2, Tol));
        Assert.Equal("The fastener axis misses plate 2.", ex.Message);
    }
}
