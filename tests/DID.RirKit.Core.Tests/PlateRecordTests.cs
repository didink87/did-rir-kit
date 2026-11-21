using System;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class PlateRecordTests
{
    private static Vec3 V(double x, double y, double z) => new(x, y, z);

    [Fact] public void PlateRecord_RoundTrip_Sloped30()
    {
        var c = Math.Cos(Math.PI / 6);
        var s = Math.Sin(Math.PI / 6);
        var o = PlateOutline.From(new[] { V(0, 0, 0), V(100.123456789, 0, 0), V(100.123456789, 100 * c, 100 * s), V(0, 100 * c, 100 * s) }, false, 0.001);
        var rec = new PlateRecord(o, 12.5, PlateJustification.Top);

        var back = PlateRecord.Parse(rec.Serialize());

        Assert.Equal(rec.Outline.Points.Count, back.Outline.Points.Count);
        for (var i = 0; i < rec.Outline.Points.Count; i++)
            Assert.True(rec.Outline.Points[i].DistanceTo(back.Outline.Points[i]) < 1e-12);
        Assert.True(rec.Outline.Normal.DistanceTo(back.Outline.Normal) < 1e-12);
        Assert.Equal(12.5, back.Thickness);
        Assert.Equal(PlateJustification.Top, back.Justification);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("1,2;3|0,0,1|10|Top")]
    public void PlateRecord_Parse_Garbage_Throws(string s) =>
        Assert.Throws<ArgumentException>(() => PlateRecord.Parse(s));
}
