using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace DID.RirKit.Revit;

/// <summary>
/// Size, system and type of an MEPCurve (Pipe or Duct) read the same way for both. Lengths are feet.
/// </summary>
public static class MepSize
{
    /// <summary>
    /// Pipe: (diameter, 0). Round duct: (diameter, 0). Rectangular or oval duct: (width, height).
    /// </summary>
    public static (double Width, double Height) Of(MEPCurve c)
    {
        switch (c)
        {
            case Pipe:
                return (c.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble(), 0);
            case Duct:
                if (Shape(c) == ConnectorProfileType.Round)
                    return (c.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM).AsDouble(), 0);
                return (c.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).AsDouble(),
                        c.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).AsDouble());
            default:
                throw new NotSupportedException($"MEP curve {c.GetType().Name} is not supported.");
        }
    }

    /// <summary>Element id of the piping or duct system type; -1 when the curve has no system.</summary>
    public static long SystemKey(MEPCurve c)
    {
        var bip = c is Duct ? BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM : BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM;
        return c.get_Parameter(bip)?.AsElementId()?.Value ?? -1;
    }

    /// <summary>The PipeType or DuctType of the curve.</summary>
    public static MEPCurveType TypeOf(MEPCurve c) => (MEPCurveType)c.Document.GetElement(c.GetTypeId());

    /// <summary>Round for a pipe; the DuctType's shape (Round, Rectangular, Oval) for a duct.</summary>
    public static ConnectorProfileType Shape(MEPCurve c) =>
        c is Duct ? ((DuctType)TypeOf(c)).Shape : ConnectorProfileType.Round;
}
