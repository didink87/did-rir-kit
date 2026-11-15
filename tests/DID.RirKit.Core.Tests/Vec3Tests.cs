using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class Vec3Tests
{
    [Fact] public void Unit_OfZero_IsZero() => Assert.Equal(Vec3.Zero, Vec3.Zero.Unit());
    [Fact] public void Cross_XY_IsZ() => Assert.Equal(new Vec3(0, 0, 1), new Vec3(1, 0, 0).Cross(new Vec3(0, 1, 0)));
    [Fact] public void Segment_Direction_IsUnit() => Assert.Equal(new Vec3(0, 1, 0), new Segment3(new(0, 0, 0), new(0, 5, 0)).Direction);
    [Fact] public void Segment_Length() => Assert.Equal(5.0, new Segment3(new(0, 0, 0), new(3, 4, 0)).Length, 12);
}
