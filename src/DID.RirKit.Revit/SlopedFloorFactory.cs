using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace DID.RirKit.Revit;

/// <summary>
/// Creates and updates floors sloped by a sketch slope arrow. All lengths are in feet.
/// Every method assumes a transaction is already open; none creates one.
/// </summary>
public static class SlopedFloorFactory
{
    /// <summary>
    /// Creates a floor from closed loops on one horizontal plane, sloped by <paramref name="slopeArrow"/>
    /// (a horizontal line at the same Z). A NaN <paramref name="riseOverRun"/> is treated as 0.
    /// </summary>
    public static Floor Create(Document doc, IList<CurveLoop> horizontalLoops, ElementId floorTypeId,
                               ElementId levelId, bool structural, Line slopeArrow, double riseOverRun)
    {
        var slope = double.IsNaN(riseOverRun) ? 0.0 : riseOverRun;
        var floor = Floor.Create(doc, horizontalLoops, floorTypeId, levelId, structural, slopeArrow, slope);

        // Same order as the official RIR component: analytical model off, then the structural flag.
        var analytical = floor.get_Parameter(BuiltInParameter.STRUCTURAL_ANALYTICAL_MODEL);
        if (analytical is not null && !analytical.IsReadOnly) analytical.Set(0);

        var isStructural = floor.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL);
        if (isStructural is not null && !isStructural.IsReadOnly) isStructural.Set(structural ? 1 : 0);

        return floor;
    }

    /// <summary>The slope-arrow line element of the floor's sketch, or null when it has none.</summary>
    public static CurveElement? FindSlopeArrow(Floor floor)
    {
        if (floor.Document.GetElement(floor.SketchId) is not Sketch sketch) return null;

        return sketch.GetDependentElements(new ElementClassFilter(typeof(CurveElement)))
            .Select(id => floor.Document.GetElement(id))
            .OfType<CurveElement>()
            .FirstOrDefault(c => c.get_Parameter(BuiltInParameter.SPECIFY_SLOPE_OR_OFFSET) is not null);
    }

    /// <summary>
    /// Moves the existing slope arrow to <paramref name="slopeArrow"/> (kept at the old arrow's Z; skipped
    /// when null) and sets the slope. Returns false when the floor has no arrow; the caller must recreate it.
    /// </summary>
    public static bool TryUpdateSlope(Floor floor, Line? slopeArrow, double riseOverRun)
    {
        var arrow = FindSlopeArrow(floor);
        if (arrow is null) return false;

        if (slopeArrow is not null)
        {
            var z = arrow.GeometryCurve.GetEndPoint(0).Z;
            var a = slopeArrow.GetEndPoint(0);
            var b = slopeArrow.GetEndPoint(1);
            arrow.SetGeometryCurve(Line.CreateBound(new XYZ(a.X, a.Y, z), new XYZ(b.X, b.Y, z)), true);
        }

        arrow.get_Parameter(BuiltInParameter.SPECIFY_SLOPE_OR_OFFSET).Set(1);
        arrow.get_Parameter(BuiltInParameter.ROOF_SLOPE).Set(double.IsNaN(riseOverRun) ? 0.0 : riseOverRun);
        return true;
    }

    /// <summary>Aligns the floor's span direction with the arrow (angle of its XY direction).</summary>
    public static void SetSpanDirection(Floor floor, Line slopeArrow)
    {
        var d = slopeArrow.GetEndPoint(1) - slopeArrow.GetEndPoint(0);
        floor.SpanDirectionAngle = Math.Atan2(d.Y, d.X);
    }

    /// <summary>Sets the floor's height offset from its level (FLOOR_HEIGHTABOVELEVEL_PARAM).</summary>
    public static void SetHeightAboveLevel(Floor floor, double offsetFeet)
    {
        floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).Set(offsetFeet);
    }
}
