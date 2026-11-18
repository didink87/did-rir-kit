using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;

namespace DID.RirKit.Revit;

/// <summary>
/// What a duct should be. Points and sizes in feet; a null size is left as Revit has it.
/// Diameter applies to a Round duct type, Width and Height to Rectangular and Oval types.
/// </summary>
public readonly record struct DuctSpec(ElementId SystemTypeId, ElementId DuctTypeId, ElementId LevelId,
                                       XYZ Start, XYZ End, double? Diameter, double? Width, double? Height);

public enum DuctChange { Unchanged, Updated }

/// <summary>
/// Creates ducts and updates them idempotently against their stored source line (PipeSource, shared
/// with pipes). All lengths are in feet. Every method assumes a transaction is already open; none creates one.
/// </summary>
public static class DuctFactory
{
    private const double MmPerFoot = 304.8;

    // Sizes in the duct size table are millimetres apart; this only absorbs mm/ft round-off.
    private const double SizeTableTolerance = 1e-6;

    // Duct size parameters are stored as set (like pipe diameters), so round-off tolerance is enough.
    private const double SizeTolerance = 1e-6;

    /// <summary>Duct.Create, then the size for the type's shape (when given), then the source line.</summary>
    public static Duct Create(Document doc, DuctSpec spec)
    {
        var duct = Duct.Create(doc, spec.SystemTypeId, spec.DuctTypeId, spec.LevelId, spec.Start, spec.End);
        ApplySize(duct, ShapeOf(doc, spec.DuctTypeId), spec);
        PipeSource.Write(duct, spec.Start, spec.End);
        return duct;
    }

    /// <summary>
    /// Unchanged when the stored source equals the spec (within <paramref name="vertexTolerance"/>) and
    /// type, system, level and size match: the duct and its fittings are not touched at all.
    /// Otherwise deletes the fitting chains at both ends, applies the spec, rewrites the source: Updated.
    /// </summary>
    public static DuctChange Update(Duct duct, DuctSpec spec, double vertexTolerance)
    {
        var shape = ShapeOf(duct.Document, spec.DuctTypeId);
        if (Matches(duct, spec, shape, vertexTolerance)) return DuctChange.Unchanged;

        // Before moving anything: a connected fitting would otherwise be dragged along or break.
        FittingChain.DeleteAt(duct, 0);
        FittingChain.DeleteAt(duct, 1);
        // A direct (fitting-less) union would stay linked to the old neighbour and block SetSystemType.
        FittingChain.DisconnectDirect(duct, 0);
        FittingChain.DisconnectDirect(duct, 1);

        // Level before the curve, so a level change cannot shift the new curve afterwards.
        SetIdIfDifferent(duct, BuiltInParameter.RBS_START_LEVEL_PARAM, spec.LevelId);
        ((LocationCurve)duct.Location).Curve = Line.CreateBound(spec.Start, spec.End);
        if (duct.GetTypeId() != spec.DuctTypeId) duct.ChangeTypeId(spec.DuctTypeId);
        // Duct.SetSystemType, not the parameter (same trap as pipes, see PipeFactory.Update).
        if (IdOf(duct, BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM) != spec.SystemTypeId)
            duct.SetSystemType(spec.SystemTypeId);
        ApplySize(duct, shape, spec);

        PipeSource.Write(duct, spec.Start, spec.End);
        return DuctChange.Updated;
    }

    /// <summary>
    /// True when the new duct type has another shape (Round, Rectangular, Oval) than the duct has now.
    /// ChangeTypeId would work, but recreating keeps sizes of the old shape from lingering.
    /// </summary>
    public static bool NeedsRecreate(Duct duct, ElementId newDuctTypeId)
    {
        return ShapeOf(duct.Document, newDuctTypeId) != MepSize.Shape(duct);
    }

    /// <summary>
    /// Null when every given size is an entry of the document's duct size table for the type's shape;
    /// otherwise a message naming the nearest size. Uses DuctSizeSettings.GetDuctSizeSettings(doc)[shape].
    /// </summary>
    public static string? CheckSize(DuctType type, double? diameter, double? width, double? height)
    {
        var shape = type.Shape;
        var sizes = TableSizes(type.Document, shape);
        if (sizes.Count == 0)
            return $"The document has no duct sizes for {ShapeName(shape)} ducts.";

        var messages = new List<string>();
        if (shape == ConnectorProfileType.Round)
        {
            Add(messages, "Diameter", diameter, sizes, shape);
        }
        else
        {
            Add(messages, "Width", width, sizes, shape);
            Add(messages, "Height", height, sizes, shape);
        }
        return messages.Count == 0 ? null : string.Join(" ", messages);
    }

    private static void Add(List<string> messages, string label, double? value, List<double> sizes, ConnectorProfileType shape)
    {
        if (value is not double v) return;
        var nearest = sizes.OrderBy(s => Math.Abs(s - v)).ThenBy(s => s).First();
        if (Math.Abs(nearest - v) <= SizeTableTolerance) return;
        messages.Add($"{label} {Mm(v)} mm is not in the duct size table for {ShapeName(shape)} ducts. " +
                     $"Nearest size: {Mm(nearest)} mm.");
    }

    private static List<double> TableSizes(Document doc, ConnectorProfileType shape)
    {
        var table = DuctSizeSettings.GetDuctSizeSettings(doc)[shape switch
        {
            ConnectorProfileType.Round => DuctShape.Round,
            ConnectorProfileType.Rectangular => DuctShape.Rectangular,
            _ => DuctShape.Oval,
        }];
        return table.Select(s => s.NominalDiameter).ToList();
    }

    private static ConnectorProfileType ShapeOf(Document doc, ElementId ductTypeId) =>
        ((DuctType)doc.GetElement(ductTypeId)).Shape;

    private static void ApplySize(Duct duct, ConnectorProfileType shape, DuctSpec spec)
    {
        if (shape == ConnectorProfileType.Round)
        {
            if (spec.Diameter is double d)
                duct.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM).Set(d);
        }
        else
        {
            if (spec.Width is double w) duct.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(w);
            if (spec.Height is double h) duct.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(h);
        }
    }

    private static bool Matches(Duct duct, DuctSpec spec, ConnectorProfileType shape, double tol)
    {
        if (!PipeSource.TryRead(duct, out var start, out var end)) return false;
        if (!start.IsAlmostEqualTo(spec.Start, tol) || !end.IsAlmostEqualTo(spec.End, tol)) return false;
        if (duct.GetTypeId() != spec.DuctTypeId) return false;
        if (IdOf(duct, BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM) != spec.SystemTypeId) return false;
        if (IdOf(duct, BuiltInParameter.RBS_START_LEVEL_PARAM) != spec.LevelId) return false;
        if (shape == ConnectorProfileType.Round)
            return SizeMatches(duct, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, spec.Diameter);
        return SizeMatches(duct, BuiltInParameter.RBS_CURVE_WIDTH_PARAM, spec.Width) &&
               SizeMatches(duct, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, spec.Height);
    }

    private static bool SizeMatches(Duct duct, BuiltInParameter bip, double? wanted) =>
        wanted is not double w || Math.Abs(duct.get_Parameter(bip).AsDouble() - w) <= SizeTolerance;

    private static ElementId? IdOf(Element e, BuiltInParameter bip) => e.get_Parameter(bip)?.AsElementId();

    private static void SetIdIfDifferent(Element e, BuiltInParameter bip, ElementId value)
    {
        var parameter = e.get_Parameter(bip)
            ?? throw new InvalidOperationException($"Element {e.Id} has no parameter {bip}.");
        if (parameter.AsElementId() != value) parameter.Set(value);
    }

    private static string ShapeName(ConnectorProfileType shape) => shape.ToString();

    private static string Mm(double feet) =>
        Math.Round(feet * MmPerFoot, 2).ToString("0.##", CultureInfo.InvariantCulture);
}
