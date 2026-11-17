using DID.RirKit.Core;
using Rhino.Geometry;
using ARDB = Autodesk.Revit.DB;

namespace DID.RirKit.GH.Support;

/// <summary>
/// Plain value conversions between RhinoCommon, Revit and Core types. No unit scaling happens here:
/// lengths keep the units of their source. Rhino ↔ Revit scaling goes through RIR's GeometryEncoder/Decoder.
/// </summary>
static class Conversions
{
    public static Vec3 ToVec3(this Point3d p) => new(p.X, p.Y, p.Z);

    public static Vec3 ToVec3(this Vector3d v) => new(v.X, v.Y, v.Z);

    public static Vec3 ToVec3(this ARDB.XYZ p) => new(p.X, p.Y, p.Z);

    public static Point3d ToPoint3d(this Vec3 v) => new(v.X, v.Y, v.Z);

    /// <summary>True when <paramref name="curve"/> is a straight segment within <paramref name="tolerance"/>.</summary>
    public static bool TryGetLine(Curve curve, double tolerance, out Line line)
    {
        line = Line.Unset;
        if (curve is null || !curve.IsValid || curve.IsClosed) return false;
        if (!curve.IsLinear(tolerance)) return false;

        line = new Line(curve.PointAtStart, curve.PointAtEnd);
        return line.IsValid && line.Length > tolerance;
    }
}
