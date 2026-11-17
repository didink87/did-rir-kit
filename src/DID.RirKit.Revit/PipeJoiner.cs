using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Core;

namespace DID.RirKit.Revit;

/// <summary>Outcome of one joint: the main fitting (null when none is made), a one-line detail, and whether it was kept.</summary>
public sealed record JoinResult(FamilyInstance? Fitting, string Detail, bool Reused);

/// <summary>
/// Creates the fitting for each joint between pipes, reusing a fitting that already connects the joint
/// exactly. All lengths are in feet. Every method assumes a transaction is already open; none creates one.
/// Usage: RestoreTrimmedFreeEnds → doc.Regenerate() → CollectEnds → JointClassifier.Classify → Join per joint.
/// </summary>
public static class PipeJoiner
{
    private const double MmPerFoot = 304.8;

    /// <summary>
    /// Two ends per pipe (EndIndex 0 = start, 1 = end). Point and Outward come from the stored source
    /// line (PipeSource, untrimmed) when present, otherwise from the LocationCurve. SystemKey is the
    /// pipe's piping system type id. Coordinates are feet, copied into Vec3 as they are.
    /// </summary>
    public static IReadOnlyList<PipeEnd> CollectEnds(IReadOnlyList<Pipe> pipes)
    {
        var ends = new List<PipeEnd>(pipes.Count * 2);
        for (int i = 0; i < pipes.Count; i++)
        {
            var pipe = pipes[i];
            var (start, end) = SourceOrCurve(pipe);
            var s = ToVec(start);
            var e = ToVec(end);
            double diameter = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble();
            long system = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId()?.Value ?? -1;
            ends.Add(new PipeEnd(i, 0, s, (s - e).Unit(), diameter, system));
            ends.Add(new PipeEnd(i, 1, e, (e - s).Unit(), diameter, system));
        }
        return ends;
    }

    /// <summary>
    /// The main fitting that already connects exactly the joint's ends (directly or through reducers):
    /// every joint end is connected, all ends reach the same fitting chain, every connector of the chain
    /// is connected or is a spare, and the chain's connections to non-chain elements are exactly these
    /// ends. Null otherwise. A spare is an unconnected connector with the same origin and direction as a
    /// connected connector of the same fitting (vendor families such as RUCIKA 'ELBOW AW' carry one); any
    /// other free connector (a tee's freed branch, a reducer's freed side) rejects the chain.
    /// The main fitting is chosen structurally, so families with an unexpected PartType (Wye, vendor
    /// content) are still found: among the chain members that connect a joint end directly, the one
    /// whose PartType matches the joint kind, then the one with the most connected physical connectors,
    /// then one that is not a straight two-way adapter (a reducer), then the lowest ElementId. The same
    /// chain therefore always yields the same element.
    /// </summary>
    public static FamilyInstance? FindExisting(Joint joint, IReadOnlyList<Pipe> pipes)
    {
        var chain = ExactChain(joint, pipes);
        if (chain is null) return null;

        var endKeys = joint.Ends
            .Select(e => Key(FittingChain.EndConnector(pipes[e.PipeIndex], e.EndIndex)))
            .ToHashSet();
        var partType = PartTypeOf(joint.Kind);
        return chain
            .Where(f => ConnectedPhysical(f).Any(c => c.AllRefs.Cast<Connector>().Any(r => endKeys.Contains(Key(r)))))
            .OrderBy(f => PartType(f) == partType ? 0 : 1)
            .ThenByDescending(f => ConnectedPhysical(f).Count())
            .ThenBy(f => IsStraightAdapter(f) ? 1 : 0)
            .ThenBy(f => f.Id.Value)
            .FirstOrDefault();
    }

    private static IEnumerable<Connector> PhysicalConnectors(FamilyInstance fitting) =>
        fitting.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>().Where(IsPhysical)
        ?? Enumerable.Empty<Connector>();

    private static IEnumerable<Connector> ConnectedPhysical(FamilyInstance fitting) =>
        PhysicalConnectors(fitting).Where(c => c.IsConnected);

    // Same position (feet) and direction as a connected connector of the same fitting: an unused duplicate.
    private const double SpareTolerance = 1e-6;

    private static bool IsSpare(Connector free, FamilyInstance fitting) =>
        PhysicalConnectors(fitting).Any(c =>
            c.Id != free.Id && c.IsConnected &&
            c.Origin.DistanceTo(free.Origin) <= SpareTolerance &&
            c.CoordinateSystem.BasisZ.IsAlmostEqualTo(free.CoordinateSystem.BasisZ, SpareTolerance));

    // Exactly two connected connectors facing opposite ways: a reducer or coupling, never an elbow or tee.
    private static bool IsStraightAdapter(FamilyInstance fitting)
    {
        var connected = ConnectedPhysical(fitting).ToList();
        return connected.Count == 2 &&
               connected[0].CoordinateSystem.BasisZ.DotProduct(connected[1].CoordinateSystem.BasisZ) <= -1 + SpareTolerance;
    }

    /// <summary>
    /// OpenEnd/Unsupported: no fitting, Detail explains. A valid <paramref name="previous"/> that is the
    /// existing fitting (FindExisting) is returned with Reused = true. Otherwise the fitting chains at
    /// every end of the joint are deleted, the routing preferences are checked
    /// (InvalidOperationException with the preflight message on failure) and a new fitting is made.
    /// </summary>
    public static JoinResult Join(Document doc, Joint joint, IReadOnlyList<Pipe> pipes, FamilyInstance? previous,
                                  ICollection<ElementId>? keep = null)
    {
        if (joint.Kind == JointKind.OpenEnd)
            return new JoinResult(null, $"OpenEnd @ {Point(joint.Point)} · pipe {joint.Ends[0].PipeIndex} · no fitting", false);
        if (joint.Kind == JointKind.Unsupported)
        {
            ReleasePrevious(previous, keep);
            return new JoinResult(null, $"Unsupported @ {Point(joint.Point)} · {joint.Note}", false);
        }

        var existing = FindExisting(joint, pipes);
        if (existing is not null && previous is { IsValidObject: true } && previous.Id == existing.Id)
            return new JoinResult(existing, Detail(joint, ReducerCount(joint, pipes)) + " · kept", true);

        // The previous fitting is not this joint's: the caller's tracking will drop it, so its reducers go now.
        ReleasePrevious(previous, keep);

        // Clear whatever is attached here (the old fitting with its reducers, a cap, a stale fitting).
        foreach (var end in joint.Ends)
            FittingChain.DeleteAt(pipes[end.PipeIndex], end.EndIndex);

        foreach (var type in joint.Ends.Select(e => pipes[e.PipeIndex].PipeType).GroupBy(t => t.Id).Select(g => g.First()))
        {
            var message = RoutingPreflight.Check(type, joint.Kind);
            if (message is not null) throw new InvalidOperationException(message);
        }

        // Pipes made or changed in this transaction have no usable connectors until regenerated.
        doc.Regenerate();
        var c = joint.Ends.Select(e => FittingChain.EndConnector(pipes[e.PipeIndex], e.EndIndex)).ToArray();
        FamilyInstance created = joint.Kind switch
        {
            JointKind.Elbow => doc.Create.NewElbowFitting(c[0], c[1]),
            JointKind.Tee => doc.Create.NewTeeFitting(c[0], c[1], c[2]),     // ends: main, main, branch
            JointKind.Cross => doc.Create.NewCrossFitting(c[0], c[1], c[2], c[3]), // ends: run 1, run 2
            JointKind.Transition => doc.Create.NewTransitionFitting(c[0], c[1]),
            JointKind.Union => doc.Create.NewUnionFitting(c[0], c[1]),
            _ => throw new InvalidOperationException($"No fitting for joint kind {joint.Kind}."),
        };
        doc.Regenerate();

        // A created fitting that the exact-chain check rejects (e.g. an unexpected spare connector) is
        // still returned, but marked: the next solve will not recognise it and will recreate it.
        var main = FindExisting(joint, pipes);
        if (main is not null) return new JoinResult(main, Detail(joint, ReducerCount(joint, pipes)), false);
        return new JoinResult(created, Detail(joint, 0) + " · not verified", false);
    }

    /// <summary>
    /// Deletes <paramref name="previous"/> together with its reducers (FittingChain.DeleteChainOf) when it
    /// is still valid. RIR's tracking deletes only the tracked main fitting it replaces or no longer
    /// receives, which would leave the reducers of that fitting behind, unconnected or dangling on a pipe
    /// end. Call it for every tracked fitting that is not written back. Fittings in <paramref name="keep"/>
    /// (written this solve) are never deleted. Returns how many were deleted.
    /// </summary>
    public static int ReleasePrevious(FamilyInstance? previous, ICollection<ElementId>? keep = null) =>
        previous is { IsValidObject: true } ? FittingChain.DeleteChainOf(previous, keep) : 0;

    /// <summary>"Kind @ (x, y, z) mm · pipes a, b": the joint as shown in details and messages.</summary>
    public static string Describe(Joint joint) => Detail(joint, 0);

    /// <summary>
    /// For every pipe end that has a stored source (PipeSource), is not connected to anything, and whose
    /// end connector lies farther than <paramref name="vertexTolerance"/> from its source point: sets
    /// that end back to the source point. A connected end keeps its current position, so its fitting is
    /// not dragged. Pipes without a source are skipped. Writes nothing when nothing needs restoring.
    /// Returns the number of pipes restored. Reads connectors, so regenerate first when pipes changed in
    /// this transaction; call doc.Regenerate() before reading connectors afterwards.
    /// </summary>
    public static int RestoreTrimmedFreeEnds(IReadOnlyList<Pipe> pipes, double vertexTolerance)
    {
        int restored = 0;
        foreach (var pipe in pipes)
        {
            if (!PipeSource.TryRead(pipe, out var source0, out var source1)) continue;

            var c0 = FittingChain.EndConnector(pipe, 0);
            var c1 = FittingChain.EndConnector(pipe, 1);
            bool restore0 = !c0.IsConnected && c0.Origin.DistanceTo(source0) > vertexTolerance;
            bool restore1 = !c1.IsConnected && c1.Origin.DistanceTo(source1) > vertexTolerance;
            if (!restore0 && !restore1) continue;

            var start = restore0 ? source0 : c0.Origin;
            var end = restore1 ? source1 : c1.Origin;
            ((LocationCurve)pipe.Location).Curve = Line.CreateBound(start, end);
            restored++;
        }
        return restored;
    }

    // Null unless all ends reach one identical chain that connects exactly these ends and nothing else.
    private static IReadOnlyList<FamilyInstance>? ExactChain(Joint joint, IReadOnlyList<Pipe> pipes)
    {
        if (joint.Kind is JointKind.OpenEnd or JointKind.Unsupported) return null;

        var endConnectors = joint.Ends.Select(e => FittingChain.EndConnector(pipes[e.PipeIndex], e.EndIndex)).ToList();
        if (endConnectors.Any(c => !c.IsConnected)) return null;

        var chain = FittingChain.At(pipes[joint.Ends[0].PipeIndex], joint.Ends[0].EndIndex);
        if (chain.Count == 0) return null;
        var chainIds = chain.Select(f => f.Id).ToHashSet();
        foreach (var end in joint.Ends.Skip(1))
        {
            var other = FittingChain.At(pipes[end.PipeIndex], end.EndIndex);
            if (other.Count != chainIds.Count || !other.All(f => chainIds.Contains(f.Id))) return null;
        }

        var allowed = endConnectors.Select(Key).ToHashSet();
        var reached = new HashSet<(ElementId, int)>();
        foreach (var fitting in chain)
        {
            var connectors = fitting.MEPModel?.ConnectorManager?.Connectors;
            if (connectors is null) return null;
            foreach (Connector fc in connectors)
            {
                if (!IsPhysical(fc)) continue;
                if (!fc.IsConnected)
                {
                    if (IsSpare(fc, fitting)) continue;
                    return null; // a free arm: this fitting belongs to a different joint shape
                }
                foreach (Connector other in fc.AllRefs)
                {
                    if (!IsPhysical(other) || chainIds.Contains(other.Owner.Id)) continue;
                    if (!allowed.Contains(Key(other))) return null;
                    reached.Add(Key(other));
                }
            }
        }
        return reached.Count == allowed.Count ? chain : null;
    }

    private static int ReducerCount(Joint joint, IReadOnlyList<Pipe> pipes)
    {
        var chain = ExactChain(joint, pipes);
        return chain is null ? 0 : chain.Count - 1;
    }

    private static string Detail(Joint joint, int reducers)
    {
        var text = $"{joint.Kind} @ {Point(joint.Point)} · pipes {string.Join(", ", joint.Ends.Select(e => e.PipeIndex))}";
        if (reducers > 0) text += $" · +{reducers} reducer{(reducers == 1 ? "" : "s")}";
        return text;
    }

    private static string Point(Vec3 p) =>
        $"({Mm(p.X)}, {Mm(p.Y)}, {Mm(p.Z)}) mm";

    private static string Mm(double feet) =>
        Math.Round(feet * MmPerFoot, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private static (XYZ Start, XYZ End) SourceOrCurve(Pipe pipe)
    {
        if (PipeSource.TryRead(pipe, out var start, out var end)) return (start, end);
        var curve = ((LocationCurve)pipe.Location).Curve;
        return (curve.GetEndPoint(0), curve.GetEndPoint(1));
    }

    private static Vec3 ToVec(XYZ p) => new(p.X, p.Y, p.Z);

    private static (ElementId, int) Key(Connector c) => (c.Owner.Id, c.Id);

    private static bool IsPhysical(Connector c) => (c.ConnectorType & ConnectorType.Physical) != 0;

    private static PartType PartTypeOf(JointKind kind) => kind switch
    {
        JointKind.Elbow => Autodesk.Revit.DB.PartType.Elbow,
        JointKind.Tee => Autodesk.Revit.DB.PartType.Tee,
        JointKind.Cross => Autodesk.Revit.DB.PartType.Cross,
        JointKind.Transition => Autodesk.Revit.DB.PartType.Transition,
        JointKind.Union => Autodesk.Revit.DB.PartType.Union,
        _ => Autodesk.Revit.DB.PartType.Undefined,
    };

    private static PartType PartType(FamilyInstance f) =>
        (f.MEPModel as MechanicalFitting)?.PartType ?? Autodesk.Revit.DB.PartType.Undefined;
}
