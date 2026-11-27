using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Core;

namespace DID.RirKit.Revit;

/// <summary>What one fixture connector owns: the drop out of the connector, the armover, their elbow and the tap.</summary>
public sealed record FixtureSlot(Pipe? Drop, Pipe? Arm, FamilyInstance? Elbow, FamilyInstance? Tap)
{
    public static readonly FixtureSlot Empty = new(null, null, null, null);
}

/// <summary>One slot per piping connector (ordered by Connector.Id, at most MaxConnectors) and one detail line per connector.</summary>
public sealed record FixtureResult(IReadOnlyList<FixtureSlot> Slots, IReadOnlyList<string> Details);

/// <summary>
/// Revit's "Connect Into" for a fixture: from each piping connector a drop runs along the connector
/// direction, an armover runs perpendicular into the nearest branch of the same system classification,
/// and a tap joins it to the branch (the branch is never split or moved). All lengths are in feet.
/// Assumes an open transaction; each connector runs in its own SubTransaction, so one failure leaves
/// the document as it was for that connector and the others carry on.
/// </summary>
public static class FixtureConnector
{
    public const int MaxConnectors = 4;

    // Connector and pipe radii come from the same feet value; this only absorbs round-off.
    private const double SizeTolerance = 1e-6;

    public static FixtureResult Connect(Document doc, FamilyInstance fixture, IReadOnlyList<Pipe> branches,
        ElementId? pipeTypeId, double? armDiameterFeet, double maxDistanceFeet, IReadOnlyList<FixtureSlot?> previous,
        ICollection<ElementId>? ownedPipes = null)
    {
        doc.Regenerate();
        var slots = new List<FixtureSlot>();
        var details = new List<string>();

        var ids = PipingConnectors(fixture).Select(c => c.Id).OrderBy(id => id).ToList();
        if (ids.Count == 0) details.Add("fixture has no piping connector");
        if (ids.Count > MaxConnectors)
        {
            details.Add($"only first {MaxConnectors} of {ids.Count} piping connectors are connected");
            ids = ids.Take(MaxConnectors).ToList();
        }

        for (int i = 0; i < ids.Count; i++)
        {
            var prev = Valid(i < previous.Count ? previous[i] : null);
            var (slot, detail) = ConnectOne(doc, fixture, ids[i], branches, pipeTypeId, armDiameterFeet, maxDistanceFeet, prev, ownedPipes);
            slots.Add(slot);
            details.Add(detail);
        }
        return new FixtureResult(slots, details);
    }

    private static (FixtureSlot, string) ConnectOne(Document doc, FamilyInstance fixture, int connectorId,
        IReadOnlyList<Pipe> branches, ElementId? pipeTypeId, double? armDiameter, double maxDistance, FixtureSlot prev,
        ICollection<ElementId>? ownedPipes)
    {
        var fc = Lookup(fixture, connectorId);
        var classification = fc.PipeSystemType;
        var label = $"connector {connectorId} ({classification})";

        if (fc.IsConnected && !ConnectedToDrop(fc, prev.Drop))
        {
            // Joined to a drop the caller tracks at another position (the fixture list was reordered or an item
            // removed): that run is ours, so it is deleted and this slot is routed as usual. Anything else is
            // foreign: leave it and keep what the slot had.
            var stale = OwnedDropAt(doc, fc, ownedPipes);
            if (stale is null) return (prev, $"{label}: already connected");
            DeleteRun(doc, stale, ownedPipes!, prev);
            doc.Regenerate();
            fc = Lookup(fixture, connectorId);
            if (fc.IsConnected && !ConnectedToDrop(fc, prev.Drop)) return (prev, $"{label}: already connected");
        }

        var candidates = branches.Where(b => b is { IsValidObject: true } && (int?)ClassOf(b) == (int)classification).ToList();
        if (candidates.Count == 0) return (FixtureSlot.Empty, $"{label}: no matching pipe ({classification})");

        var tol = doc.Application.VertexTolerance * 10;
        var bodies = PipeJoiner.CollectBodies(candidates);
        var plan = FixtureRoute.Plan(ToVec(fc.Origin), ToVec(fc.CoordinateSystem.BasisZ),
            bodies.Select(b => new BranchCandidate(b.CurveIndex, b.A, b.B, MepSize.Of(candidates[b.CurveIndex]).Width)).ToList(),
            maxDistance, tol, out var reason);
        if (plan is null) return (FixtureSlot.Empty, $"{label}: no route: {reason}");

        var branch = candidates[plan.BranchIndex];
        var typeId = pipeTypeId ?? branch.GetTypeId();
        if (doc.GetElement(typeId) is not PipeType type) return (FixtureSlot.Empty, $"{label}: failed: pipe type {typeId} is not a pipe type");
        if (RoutingPreflight.Check(type, JointKind.Tap) is not null)
            return (FixtureSlot.Empty, $"{label}: failed: pipe type '{type.Name}' has no tap: add a Branch Connection/tap family to Junctions in Routing Preferences");

        var sub = new SubTransaction(doc);
        sub.Start();
        try
        {
            var slot = Route(doc, fixture, connectorId, branch, type.Id, armDiameter, plan, prev, out var joined);
            sub.Commit();
            var detail = $"{label}: connected to pipe {branch.Id} · {joined}";
            if (classification == PipeSystemType.Sanitary) detail += " · flat armover, check slope";
            return (slot, detail);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
            return (FixtureSlot.Empty, $"{label}: failed: {e.Message}");
        }
        finally
        {
            sub.Dispose();
        }
    }

    private static FixtureSlot Route(Document doc, FamilyInstance fixture, int connectorId, Pipe branch, ElementId typeId,
        double? armDiameter, RoutePlan plan, FixtureSlot prev, out string joined)
    {
        var vtol = doc.Application.VertexTolerance;
        var fc = Lookup(fixture, connectorId);
        // The connector size, or the next size the pipe type has: ConnectToFixture then puts a transition at the head.
        var dropDiameter = doc.GetElement(typeId) is PipeType pipeType ? PipeFactory.FitDiameter(pipeType, fc.Radius * 2) : fc.Radius * 2;
        var systemId = branch.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId();
        var levelId = branch.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM).AsElementId();

        // A straight drop ends on the connector axis (Knee); within tolerance of the branch, so it still taps.
        var dropSpec = new PipeSpec(systemId, typeId, levelId, ToXyz(plan.Start), ToXyz(plan.Knee), dropDiameter);
        var drop = Place(doc, prev.Drop, dropSpec, vtol);
        Pipe? arm = null;
        if (!plan.Straight)
            arm = Place(doc, prev.Arm, new PipeSpec(systemId, typeId, levelId, ToXyz(plan.Knee), ToXyz(plan.Tap), armDiameter ?? dropDiameter), vtol);
        doc.Regenerate();

        ConnectToFixture(doc, drop, Lookup(fixture, connectorId));
        doc.Regenerate();

        // Join the drop/arm ends (elbow at the knee, tap on the branch); the drop's fixture end is an open end.
        var pipes = new List<MEPCurve> { drop };
        if (arm is not null) pipes.Add(arm);
        var ends = PipeJoiner.CollectEnds(pipes);
        pipes.Add(branch);
        var joints = JointClassifier.Classify(ends, vtol * 10, 1e-3, PipeJoiner.CollectBodies(pipes));

        FamilyInstance? elbow = null, tap = null;
        var notes = new List<string>();
        foreach (var joint in joints)
        {
            if (joint.Kind == JointKind.OpenEnd) continue;
            if (joint.Kind is not (JointKind.Elbow or JointKind.Tap) || (joint.Kind == JointKind.Tap && joint.TapHost != pipes.Count - 1))
                throw new InvalidOperationException($"unexpected joint {PipeJoiner.Describe(joint)} {joint.Note}".TrimEnd());
            var result = PipeJoiner.Join(doc, joint, pipes, joint.Kind == JointKind.Elbow ? prev.Elbow : prev.Tap);
            if (result.Fitting is null) throw new InvalidOperationException($"no fitting: {result.Detail}");
            if (joint.Kind == JointKind.Elbow) elbow = result.Fitting; else tap = result.Fitting;
            notes.Add($"{joint.Kind}{(result.Reused ? " kept" : "")}");
        }
        if (tap is null) throw new InvalidOperationException("the route does not end on the branch");

        if (!Lookup(fixture, connectorId).IsConnected) throw new InvalidOperationException("the fixture connector did not connect");
        joined = string.Join(", ", notes);
        return new FixtureSlot(drop, arm, elbow, tap);
    }

    private static Pipe Place(Document doc, Pipe? previous, PipeSpec spec, double vtol)
    {
        if (previous is null) return PipeFactory.Create(doc, spec);
        // Moving a pipe end that is joined to the fixture would drag or break the fixture: let go first.
        var start = FittingChain.EndConnector(previous, 0);
        bool sameStart = start.Origin.IsAlmostEqualTo(spec.Start, vtol) && Math.Abs(start.Radius * 2 - (spec.Diameter ?? 0)) <= SizeTolerance;
        if (!sameStart) DisconnectNonCurves(start);
        PipeFactory.Update(previous, spec, vtol);
        return previous;
    }

    // ConnectTo at equal size; a transition otherwise (ConnectTo would join a size mismatch silently).
    private static void ConnectToFixture(Document doc, Pipe drop, Connector fc)
    {
        var start = FittingChain.EndConnector(drop, 0);
        if (start.IsConnected && start.AllRefs.Cast<Connector>().Any(r => Key(r) == Key(fc))) return;
        if (ConnectedToDrop(fc, drop)) return; // through a transition that is still in place
        if (Math.Abs(start.Radius - fc.Radius) <= SizeTolerance) start.ConnectTo(fc);
        else doc.Create.NewTransitionFitting(start, fc);
    }

    // fc is joined to the drop directly, or through one fitting (a transition) whose other side is the drop.
    private static bool ConnectedToDrop(Connector fc, Pipe? drop)
    {
        if (drop is null || !fc.IsConnected) return false;
        foreach (Connector r in fc.AllRefs)
        {
            if (r.Owner.Id == drop.Id) return true;
            if (r.Owner is FamilyInstance { MEPModel.ConnectorManager: { } cm } fitting && fitting.Id != fc.Owner.Id &&
                cm.Connectors.Cast<Connector>().Any(c => c.IsConnected && c.AllRefs.Cast<Connector>().Any(x => x.Owner.Id == drop.Id)))
                return true;
        }
        return false;
    }

    // A pipe of ownedPipes joined to fc directly or through a transition.
    private static Pipe? OwnedDropAt(Document doc, Connector fc, ICollection<ElementId>? ownedPipes)
    {
        if (ownedPipes is null || ownedPipes.Count == 0) return null;
        foreach (var id in ownedPipes)
            if (doc.GetElement(id) is Pipe { IsValidObject: true } pipe && ConnectedToDrop(fc, pipe)) return pipe;
        return null;
    }

    /// <summary>
    /// Deletes a run this caller owns: the drop, the fittings at both of its ends (transition, elbow or tap) and,
    /// when the elbow leads to an owned armover, that armover with the fittings at its far end. Elements of
    /// <paramref name="keep"/> (the slot being routed now) are never deleted; pipes not in
    /// <paramref name="ownedPipes"/> (the branch, the user's pipes) are never reached.
    /// </summary>
    private static void DeleteRun(Document doc, Pipe drop, ICollection<ElementId> ownedPipes, FixtureSlot keep)
    {
        var keepIds = new HashSet<ElementId>(new Element?[] { keep.Drop, keep.Arm, keep.Elbow, keep.Tap }
            .Where(e => e is not null).Select(e => e!.Id));
        var ids = new HashSet<ElementId> { drop.Id };
        foreach (var f in FittingChain.At(drop, 0)) ids.Add(f.Id);
        foreach (var f in FittingChain.At(drop, 1))
        {
            ids.Add(f.Id);
            foreach (Connector c in f.MEPModel.ConnectorManager.Connectors)
            {
                if (!c.IsConnected) continue;
                foreach (Connector r in c.AllRefs)
                    if (r.Owner is Pipe arm && arm.Id != drop.Id && ownedPipes.Contains(arm.Id) && ids.Add(arm.Id))
                        foreach (var g in FittingChain.At(arm, 1).Concat(FittingChain.At(arm, 0))) ids.Add(g.Id);
            }
        }
        ids.ExceptWith(keepIds);
        if (ids.Count > 0) doc.Delete(ids.ToList());
    }

    private static void DisconnectNonCurves(Connector c)
    {
        if (!c.IsConnected) return;
        foreach (Connector other in c.AllRefs.Cast<Connector>().ToList())
            if ((other.ConnectorType & ConnectorType.Physical) != 0 && other.Owner is not MEPCurve && other.Owner is FamilyInstance
                { Category.BuiltInCategory: not BuiltInCategory.OST_PipeFitting })
                c.DisconnectFrom(other);
    }

    private static IEnumerable<Connector> PipingConnectors(FamilyInstance fixture) =>
        fixture.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>().Where(c => c.Domain == Domain.DomainPiping)
        ?? Enumerable.Empty<Connector>();

    // Connectors are re-fetched by id after every regenerate or fitting insert; a cached one goes stale.
    private static Connector Lookup(FamilyInstance fixture, int id) =>
        PipingConnectors(fixture).FirstOrDefault(c => c.Id == id)
        ?? throw new InvalidOperationException($"fixture connector {id} not found");

    private static MEPSystemClassification? ClassOf(Pipe pipe) =>
        (pipe.Document.GetElement(pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId)
            as PipingSystemType)?.SystemClassification;

    private static FixtureSlot Valid(FixtureSlot? s) => s is null ? FixtureSlot.Empty : new FixtureSlot(
        s.Drop is { IsValidObject: true } ? s.Drop : null, s.Arm is { IsValidObject: true } ? s.Arm : null,
        s.Elbow is { IsValidObject: true } ? s.Elbow : null, s.Tap is { IsValidObject: true } ? s.Tap : null);

    private static (ElementId, int) Key(Connector c) => (c.Owner.Id, c.Id);
    private static Vec3 ToVec(XYZ p) => new(p.X, p.Y, p.Z);
    private static XYZ ToXyz(Vec3 v) => new(v.X, v.Y, v.Z);
}
