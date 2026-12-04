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

/// <summary>Fitting families chosen by the user for manually placed joints; null = pick automatically.</summary>
public sealed record JoinOptions(FamilySymbol? Lateral = null, FamilySymbol? Wye = null);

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
    public static IReadOnlyList<PipeEnd> CollectEnds(IReadOnlyList<MEPCurve> pipes)
    {
        var ends = new List<PipeEnd>(pipes.Count * 2);
        for (int i = 0; i < pipes.Count; i++)
        {
            var pipe = pipes[i];
            var (start, end) = SourceOrCurve(pipe);
            var s = ToVec(start);
            var e = ToVec(end);
            var (diameter, height) = MepSize.Of(pipe);
            long system = MepSize.SystemKey(pipe);
            ends.Add(new PipeEnd(i, 0, s, (s - e).Unit(), diameter, system, height));
            ends.Add(new PipeEnd(i, 1, e, (e - s).Unit(), diameter, system, height));
        }
        return ends;
    }

    /// <summary>One straight body per curve (source line when stored), in feet, for tap detection.</summary>
    public static IReadOnlyList<CurveBody> CollectBodies(IReadOnlyList<MEPCurve> curves)
    {
        var bodies = new List<CurveBody>(curves.Count);
        for (int i = 0; i < curves.Count; i++)
        {
            var (start, end) = SourceOrCurve(curves[i]);
            bodies.Add(new CurveBody(i, ToVec(start), ToVec(end), MepSize.SystemKey(curves[i])));
        }
        return bodies;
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
    public static FamilyInstance? FindExisting(Joint joint, IReadOnlyList<MEPCurve> pipes)
    {
        if (joint.Kind == JointKind.Tap) return FindExistingTap(joint, pipes);

        var chain = ExactChain(joint, pipes);
        if (chain is null) return null;

        var endKeys = joint.Ends
            .Select(e => Key(FittingChain.EndConnector(pipes[e.PipeIndex], e.EndIndex)))
            .ToHashSet();
        var partTypes = PartTypesOf(joint.Kind);
        return chain
            .Where(f => ConnectedPhysical(f).Any(c => c.AllRefs.Cast<Connector>().Any(r => endKeys.Contains(Key(r)))))
            .OrderBy(f => partTypes.Contains(PartTypeOfFitting(f)) ? 0 : 1)
            .ThenByDescending(f => ConnectedPhysical(f).Count())
            .ThenBy(f => IsStraightAdapter(f) ? 1 : 0)
            .ThenBy(f => f.Id.Value)
            .FirstOrDefault();
    }

    // The tap fitting joined to the branch end whose other connector sits on the host's Curve connector.
    private static FamilyInstance? FindExistingTap(Joint joint, IReadOnlyList<MEPCurve> curves)
    {
        if (joint.Ends.Count != 1 || joint.TapHost < 0 || joint.TapHost >= curves.Count) return null;
        var end = joint.Ends[0];
        var connector = FittingChain.EndConnector(curves[end.PipeIndex], end.EndIndex);
        if (!connector.IsConnected) return null;
        var hostId = curves[joint.TapHost].Id;
        foreach (Connector other in connector.AllRefs)
        {
            if (!IsPhysical(other) || other.Owner is not FamilyInstance fitting) continue;
            bool onHost = PhysicalConnectors(fitting).Any(c => c.IsConnected &&
                c.AllRefs.Cast<Connector>().Any(r => r.ConnectorType == ConnectorType.Curve && r.Owner.Id == hostId));
            if (onHost) return fitting;
        }
        return null;
    }

    // Two union ends joined straight to each other (no fitting between them).
    private static bool FindDirect(Joint joint, IReadOnlyList<MEPCurve> curves)
    {
        if (joint.Kind != JointKind.Union || joint.Ends.Count != 2) return false;
        var a = FittingChain.EndConnector(curves[joint.Ends[0].PipeIndex], joint.Ends[0].EndIndex);
        var b = FittingChain.EndConnector(curves[joint.Ends[1].PipeIndex], joint.Ends[1].EndIndex);
        return a.IsConnected && a.AllRefs.Cast<Connector>().Any(r => Key(r) == Key(b));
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
    public static JoinResult Join(Document doc, Joint joint, IReadOnlyList<MEPCurve> pipes, FamilyInstance? previous,
                                  ICollection<ElementId>? keep = null, JoinOptions? options = null)
    {
        if (joint.Kind == JointKind.OpenEnd)
            return new JoinResult(null, $"OpenEnd @ {Point(joint.Point)} · pipe {joint.Ends[0].PipeIndex} · no fitting", false);
        if (joint.Kind == JointKind.Unsupported)
        {
            ReleasePrevious(previous, keep);
            return new JoinResult(null, $"Unsupported @ {Point(joint.Point)} · {joint.Note}", false);
        }

        if (FindDirect(joint, pipes))
        {
            ReleasePrevious(previous, keep);
            return new JoinResult(null, Detail(joint, 0) + " · direct · kept", true);
        }

        var existing = FindExisting(joint, pipes);
        if (existing is not null && previous is { IsValidObject: true } && previous.Id == existing.Id)
            return new JoinResult(existing, Detail(joint, ReducerCount(joint, pipes)) + " · kept", true);

        // The previous fitting is not this joint's: the caller's tracking will drop it, so its reducers go now.
        ReleasePrevious(previous, keep);

        // Clear whatever is attached here (the old fitting with its reducers, a cap, a stale fitting).
        foreach (var end in joint.Ends)
        {
            FittingChain.DeleteAt(pipes[end.PipeIndex], end.EndIndex);
            if (joint.Kind != JointKind.Tap) FittingChain.DisconnectDirect(pipes[end.PipeIndex], end.EndIndex);
        }

        var types = joint.Ends.Select(e => MepSize.TypeOf(pipes[e.PipeIndex])).GroupBy(t => t.Id).Select(g => g.First()).ToList();
        string suffix = "";
        FamilyInstance? created;
        switch (joint.Kind)
        {
            case JointKind.Lateral:
                created = JoinLateral(doc, joint, pipes, types, options, out suffix);
                break;
            case JointKind.Wye:
                created = PlaceManual(doc, joint, pipes, options?.Wye, new[] { Autodesk.Revit.DB.PartType.Wye }, false, "wye", out suffix);
                break;
            case JointKind.Tap:
                created = JoinTap(doc, joint, pipes, types);
                break;
            case JointKind.Union:
                created = JoinUnion(doc, joint, pipes, types);
                if (created is null) return new JoinResult(null, Detail(joint, 0) + " · direct", false);
                break;
            default:
                foreach (var type in types)
                {
                    var message = RoutingPreflight.Check(type, joint.Kind);
                    if (message is not null) throw new InvalidOperationException(message);
                }
                created = joint.Kind == JointKind.Cross && IsOblique(joint)
                    ? JoinObliqueCross(doc, joint, pipes, types, out suffix)
                    : CreateClassic(doc, joint, pipes);
                break;
        }

        // A created fitting that the exact-chain check rejects (e.g. an unexpected spare connector) is
        // still returned, but marked: the next solve will not recognise it and will recreate it.
        var main = FindExisting(joint, pipes);
        if (main is not null) return new JoinResult(main, Detail(joint, ReducerCount(joint, pipes)) + suffix, false);
        return new JoinResult(created, Detail(joint, 0) + suffix + " · not verified", false);
    }

    // The API path used for elbow, tee, cross, transition and union: unchanged since the pipe-only version.
    private static FamilyInstance CreateClassic(Document doc, Joint joint, IReadOnlyList<MEPCurve> pipes)
    {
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
        return created;
    }

    // Runs the classic creation in a SubTransaction so a failure leaves the document as it was.
    private static FamilyInstance? TryClassic(Document doc, Joint joint, IReadOnlyList<MEPCurve> pipes, out Exception? error,
                                              Func<FamilyInstance, bool>? accept = null)
    {
        error = null;
        var sub = new SubTransaction(doc);
        sub.Start();
        try
        {
            var created = CreateClassic(doc, joint, pipes);
            if (accept is not null && !accept(created))
            {
                error = new InvalidOperationException("The fitting does not match the joint geometry.");
                sub.RollBack();
                return null;
            }
            sub.Commit();
            return created;
        }
        catch (Exception ex)
        {
            error = ex;
            if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
            return null;
        }
        finally
        {
            sub.Dispose();
        }
    }

    // Null means the two ends were joined straight (no fitting).
    private static FamilyInstance? JoinUnion(Document doc, Joint joint, IReadOnlyList<MEPCurve> pipes, List<MEPCurveType> types)
    {
        var message = types.Select(t => RoutingPreflight.Check(t, JointKind.Union)).FirstOrDefault(m => m is not null);
        Exception? error = message is null ? null : new InvalidOperationException(message);
        if (message is null)
        {
            var created = TryClassic(doc, joint, pipes, out error);
            if (created is not null) return created;
        }

        // No union family, or Revit refused: equal ends can still be joined straight.
        var a = pipes[joint.Ends[0].PipeIndex];
        var b = pipes[joint.Ends[1].PipeIndex];
        var (aw, ah) = MepSize.Of(a);
        var (bw, bh) = MepSize.Of(b);
        bool same = MepSize.Shape(a) == MepSize.Shape(b) && Math.Abs(aw - bw) <= 1e-9 && Math.Abs(ah - bh) <= 1e-9;
        if (!same) throw error is InvalidOperationException ? error : new InvalidOperationException(error!.Message, error);

        doc.Regenerate();
        FittingChain.EndConnector(a, joint.Ends[0].EndIndex).ConnectTo(FittingChain.EndConnector(b, joint.Ends[1].EndIndex));
        doc.Regenerate();
        return null;
    }

    private static FamilyInstance JoinLateral(Document doc, Joint joint, IReadOnlyList<MEPCurve> pipes, List<MEPCurveType> types,
                                              JoinOptions? options, out string suffix)
    {
        suffix = "";
        // A branch that is nearly perpendicular still goes through the Tee rule, as it always did.
        if (types.All(t => RoutingPreflight.Check(t, JointKind.Tee) is null))
        {
            var created = TryClassic(doc, new Joint(JointKind.Tee, joint.Point, joint.Ends, joint.Note), pipes, out _,
                f => TeeMatchesLateral(f, joint, pipes));
            if (created is not null) return created;
        }
        return PlaceManual(doc, joint, pipes, options?.Lateral, new[] { Autodesk.Revit.DB.PartType.Tee, Autodesk.Revit.DB.PartType.LateralTee }, true, "lateral", out suffix);
    }

    // Tee tolerance (degrees): the 89.9 degree near-perpendicular branch must still pass; a real oblique branch
    // that came out as 90 degree geometry must not.
    private const double LateralAngleToleranceDeg = 0.5;

    // Every physical connector is connected, and the branch leaves the nearer run connector at the joint's angle.
    private static bool TeeMatchesLateral(FamilyInstance fitting, Joint joint, IReadOnlyList<MEPCurve> pipes)
    {
        var connectors = PhysicalConnectors(fitting).ToList();
        if (connectors.Count != 3 || connectors.Any(c => !c.IsConnected)) return false;
        // The run is the pair of connectors facing most nearly opposite ways; the third one is the branch
        // (a reducer may sit between the branch connector and its pipe, so ownership cannot identify it).
        var dirs = connectors.Select(c => c.CoordinateSystem.BasisZ).ToList();
        (int I, int J) run = (0, 1);
        double widest = -1;
        for (int i = 0; i < 3; i++)
            for (int j = i + 1; j < 3; j++)
            {
                double a2 = dirs[i].AngleTo(dirs[j]);
                if (a2 > widest) { widest = a2; run = (i, j); }
            }
        int branch = 3 - run.I - run.J;
        double actual = Math.Min(dirs[branch].AngleTo(dirs[run.I]), dirs[branch].AngleTo(dirs[run.J])) * 180 / Math.PI;
        double expected = Math.Min(Angle(joint.Ends[2].Outward, joint.Ends[0].Outward), Angle(joint.Ends[2].Outward, joint.Ends[1].Outward));
        return Math.Abs(actual - expected) <= LateralAngleToleranceDeg;
    }

    private static double Angle(Vec3 a, Vec3 b) =>
        Math.Acos(Math.Clamp(a.Unit().Dot(b.Unit()), -1, 1)) * 180 / Math.PI;

    private static FamilyInstance PlaceManual(Document doc, Joint joint, IReadOnlyList<MEPCurve> pipes, FamilySymbol? chosen,
                                              Autodesk.Revit.DB.PartType[] partTypes, bool needsAngle, string noun, out string suffix)
    {
        suffix = "";
        var branch = pipes[joint.Ends[^1].PipeIndex];
        bool duct = branch is Duct;
        var shape = MepSize.Shape(branch);
        var candidates = chosen is not null
            ? new[] { chosen }
            : FittingPicker.PickAll(doc, duct ? BuiltInCategory.OST_DuctFitting : BuiltInCategory.OST_PipeFitting,
                                    partTypes, shape, 3, needsAngle);

        doc.Regenerate();
        var targets = joint.Ends.Select(e => new ManualTarget(pipes[e.PipeIndex], e.EndIndex)).ToList();
        var point = new XYZ(joint.Point.X, joint.Point.Y, joint.Point.Z);
        InvalidOperationException? lastError = null;
        foreach (var symbol in candidates)
        {
            try
            {
                var fitting = ManualFitting.Place(doc, symbol, point, targets, out var warning);
                if (warning is not null) suffix = " · " + warning;
                doc.Regenerate();
                return fitting;
            }
            catch (InvalidOperationException ex) when (chosen is null)
            {
                lastError = ex; // this family does not fit the geometry (it was rolled back); try the next
            }
        }
        if (lastError is not null) throw lastError;
        throw new InvalidOperationException(
            $"No loaded {(duct ? "duct" : "pipe")} fitting family for a {shape} {noun}. " +
            $"Load one or connect '{(noun == "wye" ? "Wye" : "Lateral")} Fitting'." +
            (duct && shape == ConnectorProfileType.Rectangular ? " For rectangular branches use 'Taps'." : ""));
    }

    // Revit's NewCrossFitting only takes right angles with two straight runs; 0.1 degree is the slack.
    private static bool IsOblique(Joint joint) =>
        Math.Abs(Angle(joint.Ends[2].Outward, joint.Ends[0].Outward) - 90) > 0.1 ||
        Math.Abs(Angle(joint.Ends[3].Outward, joint.Ends[0].Outward) - 90) > 0.1;

    // Places the routing preference's cross family by hand and sets the angle of each branch.
    private static FamilyInstance JoinObliqueCross(Document doc, Joint joint, IReadOnlyList<MEPCurve> pipes,
                                                   List<MEPCurveType> types, out string suffix)
    {
        var manager = types[0].RoutingPreferenceManager;
        const RoutingPreferenceRuleGroupType group = RoutingPreferenceRuleGroupType.Crosses;
        var symbols = Enumerable.Range(0, manager.GetNumberOfRules(group))
            .Select(i => doc.GetElement(manager.GetRule(group, i).MEPPartId) as FamilySymbol)
            .OfType<FamilySymbol>()
            .ToList();

        doc.Regenerate();
        var targets = joint.Ends.Select(e => new ManualTarget(pipes[e.PipeIndex], e.EndIndex)).ToList();
        var point = new XYZ(joint.Point.X, joint.Point.Y, joint.Point.Z);
        InvalidOperationException? lastError = null;
        foreach (var symbol in symbols)
        {
            try
            {
                var fitting = ManualFitting.Place(doc, symbol, point, targets, out var warning);
                suffix = warning is null ? " · angled" : " · angled · " + warning;
                doc.Regenerate();
                return fitting;
            }
            catch (InvalidOperationException ex)
            {
                lastError = ex; // rolled back; try the next rule
            }
        }
        throw lastError ?? new InvalidOperationException("The routing preferences have no cross family that can be placed.");
    }

    private static FamilyInstance JoinTap(Document doc, Joint joint, IReadOnlyList<MEPCurve> pipes, List<MEPCurveType> types)
    {
        foreach (var type in types)
        {
            var message = RoutingPreflight.Check(type, JointKind.Tap);
            if (message is not null) throw new InvalidOperationException(message);
        }
        doc.Regenerate();
        var end = joint.Ends[0];
        var branch = FittingChain.EndConnector(pipes[end.PipeIndex], end.EndIndex);
        var sub = new SubTransaction(doc);
        sub.Start();
        try
        {
            var tap = Takeoff(doc, branch, pipes[end.PipeIndex], pipes[joint.TapHost]);
            sub.Commit();
            doc.Regenerate();
            return tap;
        }
        catch
        {
            if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
            throw;
        }
        finally
        {
            sub.Dispose();
        }
    }

    // NewTakeoffFitting fails ("Failed to insert takeoff") when a pipe taps a main from above or below and the
    // main is not exactly along X or Y in plan. A horizontal side tap works at any plan angle.
    private static FamilyInstance Takeoff(Document doc, Connector branch, MEPCurve branchCurve, MEPCurve host)
    {
        var attempt = new SubTransaction(doc);
        attempt.Start();
        try
        {
            var tap = doc.Create.NewTakeoffFitting(branch, host);
            attempt.Commit();
            return tap;
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            attempt.RollBack();
            if (branchCurve is not Pipe pipe || host is not Pipe main) throw;
            return RolledTakeoff(doc, branch, pipe, main) ?? throw e;
        }
        finally
        {
            attempt.Dispose();
        }
    }

    // Taps a temporary stub from the side of the main, rolls stub and tap around the main's axis to the real
    // branch direction, then swaps the stub for the real pipe. Null when the case does not apply.
    // The caller's SubTransaction undoes everything if a later step throws.
    private static FamilyInstance? RolledTakeoff(Document doc, Connector branch, Pipe pipe, Pipe main)
    {
        var line = (Line)((LocationCurve)main.Location).Curve;
        var axis = line.Direction;
        var side = axis.CrossProduct(XYZ.BasisZ);
        if (side.IsZeroLength()) return null; // vertical main
        side = side.Normalize();

        var atStart = branch.Origin;
        var run = ((LocationCurve)pipe.Location).Curve;
        int near = run.GetEndPoint(0).DistanceTo(atStart) <= run.GetEndPoint(1).DistanceTo(atStart) ? 0 : 1;
        var far = run.GetEndPoint(1 - near);
        var point = line.Origin + axis * (atStart - line.Origin).DotProduct(axis);
        if (Math.Abs((far - point).Normalize().DotProduct(axis)) > 1e-3) return null; // pipe taps are 90 degrees only
        var outward = far - point;
        outward -= axis * outward.DotProduct(axis);
        if (outward.IsZeroLength()) return null;
        outward = outward.Normalize();
        if (Math.Abs(outward.DotProduct(side)) > 1 - 1e-6) return null; // already a side tap: rolling cannot help

        var stub = Pipe.Create(doc, main.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId(),
            pipe.GetTypeId(), pipe.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM).AsElementId(),
            point + side * Math.Max(3.0, branch.Radius * 20), point);
        stub.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(branch.Radius * 2);
        doc.Regenerate();
        var tap = doc.Create.NewTakeoffFitting(FittingChain.EndConnector(stub, 1), main);
        doc.Regenerate();

        var angle = Math.Atan2(side.CrossProduct(outward).DotProduct(axis), side.DotProduct(outward));
        ElementTransformUtils.RotateElements(doc, new List<ElementId> { stub.Id, tap.Id },
            Line.CreateUnbound(point, axis), angle);
        doc.Regenerate();

        var socket = PhysicalConnectors(tap).First(c => c.AllRefs.Cast<Connector>().Any(r => r.Owner.Id == stub.Id));
        var end = socket.Origin;
        foreach (var r in socket.AllRefs.Cast<Connector>().Where(r => r.Owner.Id == stub.Id).ToList())
            socket.DisconnectFrom(r);
        doc.Delete(stub.Id);

        ((LocationCurve)pipe.Location).Curve = near == 0 ? Line.CreateBound(end, far) : Line.CreateBound(far, end);
        doc.Regenerate();
        var trimmed = pipe.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End).OrderBy(c => c.Origin.DistanceTo(end)).First();
        trimmed.ConnectTo(PhysicalConnectors(tap).OrderBy(c => c.Origin.DistanceTo(end)).First());
        return tap;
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
    public static int RestoreTrimmedFreeEnds(IReadOnlyList<MEPCurve> pipes, double vertexTolerance)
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
    private static IReadOnlyList<FamilyInstance>? ExactChain(Joint joint, IReadOnlyList<MEPCurve> pipes)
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

    private static int ReducerCount(Joint joint, IReadOnlyList<MEPCurve> pipes)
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

    private static (XYZ Start, XYZ End) SourceOrCurve(MEPCurve pipe)
    {
        if (PipeSource.TryRead(pipe, out var start, out var end)) return (start, end);
        var curve = ((LocationCurve)pipe.Location).Curve;
        return (curve.GetEndPoint(0), curve.GetEndPoint(1));
    }

    private static Vec3 ToVec(XYZ p) => new(p.X, p.Y, p.Z);

    private static (ElementId, int) Key(Connector c) => (c.Owner.Id, c.Id);

    private static bool IsPhysical(Connector c) => (c.ConnectorType & ConnectorType.Physical) != 0;

    private static PartType[] PartTypesOf(JointKind kind) => kind switch
    {
        JointKind.Elbow => new[] { Autodesk.Revit.DB.PartType.Elbow },
        JointKind.Tee => new[] { Autodesk.Revit.DB.PartType.Tee },
        JointKind.Lateral => new[] { Autodesk.Revit.DB.PartType.Tee, Autodesk.Revit.DB.PartType.LateralTee },
        JointKind.Wye => new[] { Autodesk.Revit.DB.PartType.Wye },
        JointKind.Cross => new[] { Autodesk.Revit.DB.PartType.Cross },
        JointKind.Transition => new[] { Autodesk.Revit.DB.PartType.Transition },
        JointKind.Union => new[] { Autodesk.Revit.DB.PartType.Union },
        _ => new[] { Autodesk.Revit.DB.PartType.Undefined },
    };

    private static PartType PartTypeOfFitting(FamilyInstance f) =>
        (f.MEPModel as MechanicalFitting)?.PartType ?? Autodesk.Revit.DB.PartType.Undefined;
}
