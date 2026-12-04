using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace DID.RirKit.Revit;

/// <summary>What a pipe should be. Points and diameter in feet; a null diameter keeps Revit's.</summary>
public readonly record struct PipeSpec(ElementId SystemTypeId, ElementId PipeTypeId, ElementId LevelId,
                                       XYZ Start, XYZ End, double? Diameter);

public enum PipeChange { Unchanged, Updated }

/// <summary>
/// Creates pipes and updates them idempotently against their stored source line (PipeSource).
/// All lengths are in feet. Every method assumes a transaction is already open; none creates one.
/// </summary>
public static class PipeFactory
{
    private const double MmPerFoot = 304.8;

    // Two sizes in a segment table are millimetres apart; this only absorbs mm/ft round-off.
    private const double SizeTableTolerance = 1e-6;

    // Revit stores RBS_PIPE_DIAMETER_PARAM exactly as set, also for sizes not in the segment table
    // (55 mm reads back 55 mm, verified live), so a round-off tolerance is enough.
    private const double DiameterTolerance = 1e-6;

    /// <summary>Pipe.Create, then the diameter (when given), then the source line.</summary>
    public static Pipe Create(Document doc, PipeSpec spec)
    {
        var pipe = Pipe.Create(doc, spec.SystemTypeId, spec.PipeTypeId, spec.LevelId, spec.Start, spec.End);
        if (spec.Diameter is double diameter)
            pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(diameter);
        PipeSource.Write(pipe, spec.Start, spec.End);
        return pipe;
    }

    /// <summary>
    /// Unchanged when the stored source equals the spec (within <paramref name="vertexTolerance"/>) and
    /// type, system, level and diameter match: the pipe and its fittings are not touched at all.
    /// Otherwise deletes the fitting chains at both ends, applies the spec, rewrites the source: Updated.
    /// </summary>
    public static PipeChange Update(Pipe pipe, PipeSpec spec, double vertexTolerance)
    {
        if (Matches(pipe, spec, vertexTolerance)) return PipeChange.Unchanged;

        // Before moving anything: a connected fitting would otherwise be dragged along or break.
        FittingChain.DeleteAt(pipe, 0);
        FittingChain.DeleteAt(pipe, 1);
        // A direct (fitting-less) union would stay linked to the old neighbour and block SetSystemType.
        FittingChain.DisconnectDirect(pipe, 0);
        FittingChain.DisconnectDirect(pipe, 1);

        // Level before the curve, so a level change cannot shift the new curve afterwards.
        SetIdIfDifferent(pipe, BuiltInParameter.RBS_START_LEVEL_PARAM, spec.LevelId);
        ((LocationCurve)pipe.Location).Curve = Line.CreateBound(spec.Start, spec.End);
        if (pipe.GetTypeId() != spec.PipeTypeId) pipe.ChangeTypeId(spec.PipeTypeId);
        // Pipe.SetSystemType, not the parameter: on a pipe whose system type reads undefined (-1, seen live
        // after its fittings were deleted) Parameter.Set returns true but changes nothing.
        if (IdOf(pipe, BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM) != spec.SystemTypeId)
            pipe.SetSystemType(spec.SystemTypeId);
        if (spec.Diameter is double diameter)
            pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(diameter);

        PipeSource.Write(pipe, spec.Start, spec.End);
        return PipeChange.Updated;
    }

    /// <summary>
    /// Null when <paramref name="diameterFeet"/> is a nominal size of a segment in the pipe type's
    /// routing preferences; otherwise a message naming the nearest size.
    /// </summary>
    public static string? CheckDiameter(PipeType type, double diameterFeet)
    {
        var sizes = SegmentSizes(type);
        if (sizes.Count == 0)
            return $"Pipe type '{type.Name}' has no pipe segment sizes in its routing preferences.";

        var nearest = sizes.OrderBy(s => Math.Abs(s - diameterFeet)).ThenBy(s => s).First();
        if (Math.Abs(nearest - diameterFeet) <= SizeTableTolerance) return null;

        return $"Diameter {Mm(diameterFeet)} mm is not in the size table of pipe type '{type.Name}'. " +
               $"Nearest size: {Mm(nearest)} mm.";
    }

    /// <summary>
    /// <paramref name="diameterFeet"/> when it is a nominal size of the pipe type's segments (or the type has no
    /// sizes); otherwise the smallest size above it, or the largest size when every size is smaller.
    /// </summary>
    public static double FitDiameter(PipeType type, double diameterFeet)
    {
        var sizes = SegmentSizes(type);
        if (sizes.Count == 0 || sizes.Any(s => Math.Abs(s - diameterFeet) <= SizeTableTolerance)) return diameterFeet;
        var larger = sizes.Where(s => s > diameterFeet).ToList();
        return larger.Count > 0 ? larger.Min() : sizes.Max();
    }

    private static bool Matches(Pipe pipe, PipeSpec spec, double tol)
    {
        if (!PipeSource.TryRead(pipe, out var start, out var end)) return false;
        if (!start.IsAlmostEqualTo(spec.Start, tol) || !end.IsAlmostEqualTo(spec.End, tol)) return false;
        if (pipe.GetTypeId() != spec.PipeTypeId) return false;
        if (IdOf(pipe, BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM) != spec.SystemTypeId) return false;
        if (IdOf(pipe, BuiltInParameter.RBS_START_LEVEL_PARAM) != spec.LevelId) return false;
        if (spec.Diameter is double diameter &&
            Math.Abs(pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble() - diameter) > DiameterTolerance)
            return false;
        return true;
    }

    private static ElementId? IdOf(Element e, BuiltInParameter bip) => e.get_Parameter(bip)?.AsElementId();

    private static void SetIdIfDifferent(Element e, BuiltInParameter bip, ElementId value)
    {
        var parameter = e.get_Parameter(bip)
            ?? throw new InvalidOperationException($"Element {e.Id} has no parameter {bip}.");
        if (parameter.AsElementId() != value) parameter.Set(value);
    }

    private static List<double> SegmentSizes(PipeType type)
    {
        var doc = type.Document;
        var manager = type.RoutingPreferenceManager;
        var sizes = new List<double>();
        int count = manager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Segments);
        for (int i = 0; i < count; i++)
        {
            var rule = manager.GetRule(RoutingPreferenceRuleGroupType.Segments, i);
            if (doc.GetElement(rule.MEPPartId) is PipeSegment segment)
                sizes.AddRange(segment.GetSizes().Select(s => s.NominalDiameter));
        }
        return sizes;
    }

    private static string Mm(double feet) =>
        Math.Round(feet * MmPerFoot, 2).ToString("0.##", CultureInfo.InvariantCulture);
}
