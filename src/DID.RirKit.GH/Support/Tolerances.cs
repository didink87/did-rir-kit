using RhinoInside.Revit.Convert.Geometry;
using ARDB = Autodesk.Revit.DB;

namespace DID.RirKit.GH.Support;

/// <summary>
/// Revit tolerances expressed in Rhino model units. RIR's own GeometryTolerance and Revit.ModelUnits are
/// internal in 1.35, so the feet values are scaled with the public GeometryDecoder.ToModelLength.
/// </summary>
static class Tolerances
{
    /// <summary>Application.VertexTolerance in Rhino model units.</summary>
    public static double Vertex(ARDB.Document doc) => GeometryDecoder.ToModelLength(doc.Application.VertexTolerance);

    /// <summary>Application.ShortCurveTolerance in Rhino model units.</summary>
    public static double ShortCurve(ARDB.Document doc) => GeometryDecoder.ToModelLength(doc.Application.ShortCurveTolerance);

    /// <summary>Angle tolerance in radians.</summary>
    public const double Angle = 1e-3;
}
