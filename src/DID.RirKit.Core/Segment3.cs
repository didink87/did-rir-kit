namespace DID.RirKit.Core;

public readonly record struct Segment3(Vec3 A, Vec3 B)
{
    public double Length => A.DistanceTo(B);

    /// <summary>Unit direction from A to B.</summary>
    public Vec3 Direction => (B - A).Unit();
}
