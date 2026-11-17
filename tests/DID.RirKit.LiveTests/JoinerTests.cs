using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Core;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>
/// PipeJoiner, RoutingPreflight and PipeCaps against a live document. The test network (Network):
/// a 100 mm main along +X from (0, 0) to (8000, 0) split at three branch points (2000, 4000, 6000),
/// three 50 mm branches going down 1500 mm from those points, an elbow at (8000, 0) into a 100 mm
/// riser along +Y to (8000, 2000), and an inline 100 → 50 mm transition there into a 50 mm pipe to
/// (8000, 4000). System 'Domestic Cold Water', elevation 3000 mm.
/// </summary>
public static class JoinerTests
{
    private const double MmPerFoot = 304.8;
    private const double Z = 3000;
    private static readonly double[] BranchXs = { 2000, 4000, 6000 };

    // Elbow 1 + Tee 3 (each 100/100/50, so + 1 reducer each) + Transition 1.
    private const int NetworkFittingCount = 8;

    [LiveTest]
    public static void Joiner_Network_CountsMatch(Document doc)
    {
        int before = FittingCount(doc);
        var pipes = Network(doc);
        var (joints, results) = JoinAll(doc, pipes, null);

        var summary = JointClassifier.Summarize(joints);
        AssertTrue(summary == "Elbow 1, Tee 3, Transition 1", $"summary: '{summary}'");
        AssertTrue(Connected(joints).All(i => results[i].Fitting is not null), "every connection should return a fitting");
        AssertTrue(FittingCount(doc) == before + NetworkFittingCount,
            $"expected {NetworkFittingCount} new fitting instances, found {FittingCount(doc) - before}");
    }

    /// <summary>Per-type outcome of the last Joiner_Rerun_KeepsFittingIds_AllPipeTypes run (read by reflection).</summary>
    public static string LastAllPipeTypesSummary { get; private set; } = "";

    [LiveTest]
    public static void Joiner_Rerun_KeepsFittingIds_AllPipeTypes(Document doc)
    {
        // Every pipe type that can make an elbow, a tee and a reducer, with the table sizes nearest
        // 100 mm (big) and 50 mm (small): an elbow (big/big), an equal tee (big/big/big) and a reducing
        // tee (big/big/small), joined twice.
        var lines = new List<string>();
        var failures = new List<string>();
        int tested = 0;
        try
        {
            foreach (var type in new FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>()
                         .OrderBy(t => t.Name, StringComparer.Ordinal).ToList())
            {
                var skip = new[] { JointKind.Elbow, JointKind.Tee, JointKind.Transition }
                    .Select(k => RoutingPreflight.Check(type, k))
                    .FirstOrDefault(m => m is not null);
                var sizes = TableSizesMm(type);
                double big = sizes.OrderBy(d => Math.Abs(d - 100)).FirstOrDefault();
                double small = sizes.Where(d => d < big).OrderBy(d => Math.Abs(d - 50)).FirstOrDefault();
                if (skip is null && small <= 0) skip = "no two sizes in the size table";
                if (skip is not null) { lines.Add($"SKIP '{type.Name}': {skip}"); continue; }

                var sub = new SubTransaction(doc);
                sub.Start();
                try
                {
                    var problems = RerunProblems(doc, type, big, small, out var line);
                    lines.Add(line);
                    tested++;
                    if (problems.Count > 0) failures.Add($"'{type.Name}': {string.Join("; ", problems)}");
                }
                finally
                {
                    if (sub.HasStarted() && !sub.HasEnded()) sub.RollBack();
                    sub.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            lines.Add("EXCEPTION " + ex);
            throw;
        }
        finally
        {
            LastAllPipeTypesSummary = string.Join(Environment.NewLine, lines);
        }
        var skipped = string.Join(" | ", lines.Where(l => l.StartsWith("SKIP")));
        AssertTrue(tested > 0, "no pipe type could be tested: " + string.Join(" | ", lines));
        AssertTrue(failures.Count == 0, "rerun failed: " + string.Join(" | ", failures) + " || skipped: " + skipped);
    }

    /// <summary>The problems of one type (empty = OK). A type that passed preflight must also join the first time.</summary>
    private static List<string> RerunProblems(Document doc, PipeType type, double big, double small, out string line)
    {
        var pipes = SmallNetworkSpecs(doc, type.Id, big, small).Select(s => PipeFactory.Create(doc, s)).ToList();
        doc.Regenerate();
        List<JoinResult> first;
        try { first = JoinAll(doc, pipes, null).Results; }
        catch (Exception ex)
        {
            line = $"FAIL '{type.Name}': first join failed: {ex.GetType().Name}: {ex.Message}";
            return new List<string> { $"first join failed: {ex.GetType().Name}: {ex.Message}" };
        }

        int count = FittingCount(doc);
        var firstIds = first.Select(r => r.Fitting?.Id.Value).ToList(); // read now: a rerun may delete them
        var firstDetails = first.Select(r => r.Detail).ToList();
        var (joints, second) = JoinAll(doc, pipes, first.Select(r => r.Fitting).ToArray());
        var connected = Connected(joints).ToList();
        var problems = connected
            .Where(i => !second[i].Reused || second[i].Fitting?.Id.Value != firstIds[i])
            .Select(i => $"{firstDetails[i]} -> {second[i].Detail} (reused {second[i].Reused}, {firstIds[i]} -> {second[i].Fitting?.Id.Value})")
            .ToList();
        if (connected.Count != 3) problems.Add($"expected 3 connections, got {JointClassifier.Summarize(joints)}");
        if (FittingCount(doc) != count) problems.Add($"fitting count {count} -> {FittingCount(doc)}");
        line = $"{(problems.Count == 0 ? "OK" : "FAIL")} '{type.Name}' {big}/{small} mm: {JointClassifier.Summarize(joints)}, {count} fittings" +
               (problems.Count == 0 ? "" : " — " + string.Join("; ", problems));
        return problems;
    }

    [LiveTest]
    public static void Joiner_TeeWithFreedBranch_IsRebuiltAsStraightJoint(Document doc)
    {
        FreedBranchRejoin(doc, 100);
    }

    [LiveTest]
    public static void Joiner_ReducingTeeWithFreedBranch_NoOrphanReducer(Document doc)
    {
        FreedBranchRejoin(doc, 50);
    }

    /// <summary>
    /// Tee from two 100 mm mains and a branch of <paramref name="branchMm"/>; the branch pipe is deleted and the
    /// two mains are joined again with the old tee as previous. The tee (and any reducer) must go and one
    /// fully connected union must join the mains.
    /// </summary>
    private static void FreedBranchRejoin(Document doc, double branchMm)
    {
        int before = FittingCount(doc);
        var type = PipeTypeNamed(doc, "Default").Id;
        var node = Mm(3000, 0, Z);
        var main1 = PipeFactory.Create(doc, Spec(doc, Mm(0, 0, Z), node, 100, type));
        var main2 = PipeFactory.Create(doc, Spec(doc, node, Mm(6000, 0, Z), 100, type));
        var branch = PipeFactory.Create(doc, Spec(doc, node, Mm(3000, 3000, Z), branchMm, type));
        doc.Regenerate();
        var (_, first) = JoinAll(doc, new[] { main1, main2, branch }, null);
        var tee = first.Single(r => r.Fitting is not null).Fitting!;
        var teeId = tee.Id;
        int expectedSetup = branchMm < 100 ? 2 : 1;
        AssertTrue(FittingCount(doc) == before + expectedSetup, $"setup: expected {expectedSetup} fitting(s), found {FittingCount(doc) - before}");

        doc.Delete(branch.Id);
        doc.Regenerate();
        AssertTrue(tee.IsValidObject, "setup: the tee survives deleting the branch pipe");

        var pipes = new[] { main1, main2 };
        PipeJoiner.RestoreTrimmedFreeEnds(pipes, doc.Application.VertexTolerance);
        doc.Regenerate();
        var joints = JointClassifier.Classify(PipeJoiner.CollectEnds(pipes), 1 / MmPerFoot, 1e-3);
        var previous = joints.Select(j => j.Kind == JointKind.OpenEnd ? null : tee).ToArray();
        var results = joints.Select((j, i) => PipeJoiner.Join(doc, j, pipes, previous[i])).ToList();
        doc.Regenerate();

        var k = Connected(joints).Single();
        AssertTrue(joints[k].Kind == JointKind.Union, $"expected a Union joint, got {joints[k].Kind}");
        AssertTrue(!results[k].Reused, $"the tee with a free branch must not be reused: {results[k].Detail}");
        AssertTrue(!tee.IsValidObject || doc.GetElement(teeId) is null, "the old tee should be deleted");
        var fitting = results[k].Fitting;
        AssertTrue(fitting is not null && fitting.Id != teeId, "a new fitting joins the mains");
        AssertTrue(fitting!.MEPModel.ConnectorManager.Connectors.Cast<Connector>()
                .Where(c => (c.ConnectorType & ConnectorType.Physical) != 0).All(c => c.IsConnected),
            "every physical connector of the new fitting is connected");
        AssertAllEndsConnected(joints, pipes);
        AssertTrue(FittingCount(doc) == before + 1,
            $"exactly one fitting should remain (no orphan tee or reducer), found {FittingCount(doc) - before}");
    }

    [LiveTest]
    public static void Joiner_AllJointEndsConnected(Document doc)
    {
        var pipes = Network(doc);
        var (joints, _) = JoinAll(doc, pipes, null);
        AssertAllEndsConnected(joints, pipes);
    }

    [LiveTest]
    public static void Joiner_Rerun_KeepsFittingIds(Document doc)
    {
        var pipes = Network(doc);
        var (joints, first) = JoinAll(doc, pipes, null);
        int countAfterFirst = FittingCount(doc);
        var firstIds = Connected(joints).Select(i => first[i].Fitting!.Id).ToList();

        var (joints2, second) = JoinAll(doc, pipes, first.Select(r => r.Fitting).ToArray());

        AssertTrue(joints2.Count == joints.Count, "rerun should see the same joints");
        foreach (var i in Connected(joints2))
            AssertTrue(second[i].Reused, $"joint {i} should be reused: {second[i].Detail}");
        var secondIds = Connected(joints2).Select(i => second[i].Fitting!.Id).ToList();
        AssertTrue(firstIds.SequenceEqual(secondIds),
            $"fitting ids changed: [{Ids(firstIds)}] -> [{Ids(secondIds)}]");
        AssertTrue(Connected(joints2).All(i => second[i].Detail.EndsWith(" · kept")), "reused details end with ' · kept'");
        AssertTrue(FittingCount(doc) == countAfterFirst,
            $"fitting count changed on rerun: {countAfterFirst} -> {FittingCount(doc)}");
    }

    [LiveTest]
    public static void Joiner_Reordered_NoOrphans(Document doc)
    {
        var pipes = Network(doc);
        var (joints, first) = JoinAll(doc, pipes, null);
        int countAfterFirst = FittingCount(doc);

        // Shift previous by one position: joint i receives the fitting of joint i + 1.
        int n = first.Count;
        var shifted = Enumerable.Range(0, n).Select(i => first[(i + 1) % n].Fitting).ToArray();
        var ownIds = first.Select(r => r.Fitting?.Id).ToArray();
        bool foreignPrevious = Connected(joints).Any(i =>
            shifted[i] is { IsValidObject: true } p && p.Id != ownIds[i]);
        AssertTrue(foreignPrevious, "setup: some connection should receive another joint's fitting as previous");

        var reversed = pipes.AsEnumerable().Reverse().ToList();
        var (joints2, second) = JoinAll(doc, reversed, shifted);

        AssertTrue(JointClassifier.Summarize(joints2) == "Elbow 1, Tee 3, Transition 1", "reordered network classifies the same");
        AssertTrue(Connected(joints2).All(i => second[i].Fitting is { IsValidObject: true }), "every connection has a valid fitting");
        AssertTrue(FittingCount(doc) == countAfterFirst,
            $"fitting count should stay {countAfterFirst} (no orphans), is {FittingCount(doc)}");
        AssertAllEndsConnected(joints2, reversed);
    }

    [LiveTest]
    public static void Joiner_AfterPipeMoved_RecreatesOnlyThatJoint(Document doc)
    {
        var pipes = Network(doc);
        var (joints, first) = JoinAll(doc, pipes, null);

        // Move the middle branch 300 mm along the main; the helper re-splits the main there.
        var moved = NetworkSpecs(doc, new[] { 2000.0, 4300.0, 6000.0 }, PipeTypeNamed(doc, "Default").Id);
        var updated = new HashSet<int>();
        for (int i = 0; i < pipes.Count; i++)
            if (PipeFactory.Update(pipes[i], moved[i], doc.Application.VertexTolerance) == PipeChange.Updated)
                updated.Add(i);
        doc.Regenerate();
        AssertTrue(updated.Count == 3, $"setup: expected 3 updated pipes (2 main parts + branch), got {updated.Count}");

        var (joints2, second) = JoinAll(doc, pipes, first.Select(r => r.Fitting).ToArray());

        AssertTrue(joints2.Count == joints.Count, "same number of joints after the move");
        AssertAllEndsConnected(joints2, pipes);
        foreach (var i in Connected(joints2))
        {
            bool touched = joints2[i].Ends.Any(e => updated.Contains(e.PipeIndex));
            if (touched)
                AssertTrue(!second[i].Reused, $"joint {i} touches a moved pipe and should be recreated: {second[i].Detail}");
            else
                AssertTrue(second[i].Reused && second[i].Fitting!.Id == first[i].Fitting!.Id,
                    $"joint {i} is untouched and should keep its fitting: {second[i].Detail}");
        }
        AssertTrue(Connected(joints2).Count(i => second[i].Reused) == 2, "exactly the elbow and the transition are kept");
    }

    [LiveTest]
    public static void Preflight_MissingElbowRule_NamesRule(Document doc)
    {
        var standard = PipeTypeNamed(doc, "Default");
        AssertTrue(RoutingPreflight.Check(standard, JointKind.Elbow) is null, "setup: 'Default' has an elbow rule");

        var type = TypeWithoutElbows(doc);
        var message = RoutingPreflight.Check(type, JointKind.Elbow);
        AssertTrue(message is not null && message.Contains("no Elbow rule") && message.Contains(type.Name),
            $"expected a 'no Elbow rule' message naming the type, got '{message}'");
        AssertTrue(RoutingPreflight.Check(type, JointKind.Tee) is null, "the tee rule is still there");
    }

    [LiveTest]
    public static void Join_MissingRule_Throws_AndOtherJointsStillWork(Document doc)
    {
        var type = TypeWithoutElbows(doc);
        var pipes = NetworkSpecs(doc, BranchXs, type.Id).Select(s => PipeFactory.Create(doc, s)).ToList();
        PipeJoiner.RestoreTrimmedFreeEnds(pipes, doc.Application.VertexTolerance);
        doc.Regenerate();
        var joints = JointClassifier.Classify(PipeJoiner.CollectEnds(pipes), 1 / MmPerFoot, 1e-3);

        var elbow = joints.Single(j => j.Kind == JointKind.Elbow);
        string? thrown = null;
        try { PipeJoiner.Join(doc, elbow, pipes, null); }
        catch (InvalidOperationException ex) { thrown = ex.Message; }
        AssertTrue(thrown is not null && thrown.Contains("no Elbow rule"), $"expected InvalidOperationException 'no Elbow rule', got '{thrown}'");

        foreach (var joint in joints.Where(j => j.Kind is not (JointKind.OpenEnd or JointKind.Elbow)))
        {
            var result = PipeJoiner.Join(doc, joint, pipes, null);
            AssertTrue(result.Fitting is not null, $"{joint.Kind} should still be joined: {result.Detail}");
            foreach (var end in joint.Ends)
                AssertTrue(FittingChain.EndConnector(pipes[end.PipeIndex], end.EndIndex).IsConnected,
                    $"{joint.Kind}: pipe {end.PipeIndex} end {end.EndIndex} should be connected");
        }
    }

    [LiveTest]
    public static void Caps_OpenPipe_TwoCaps(Document doc)
    {
        var pipe = PipeFactory.Create(doc, Spec(doc, Mm(0, 0, Z), Mm(2000, 0, Z), 50, PipeTypeNamed(doc, "Default").Id));
        doc.Regenerate();

        var caps = PipeCaps.CapOpenEnds(doc, pipe, null);

        AssertTrue(caps.Length == 2, $"expected 2 results, got {caps.Length}");
        AssertTrue(caps[0] is not null && caps[1] is not null, "both ends should get a cap");
        AssertTrue(caps[0]!.Id != caps[1]!.Id, "two distinct caps");
        for (int e = 0; e < 2; e++)
            AssertTrue(FittingChain.At(pipe, e).Select(f => f.Id).SequenceEqual(new[] { caps[e]!.Id }),
                $"cap {e} should be the only fitting at end {e}");
    }

    [LiveTest]
    public static void Caps_Rerun_KeepsIds(Document doc)
    {
        var pipe = PipeFactory.Create(doc, Spec(doc, Mm(0, 0, Z), Mm(2000, 0, Z), 50, PipeTypeNamed(doc, "Default").Id));
        doc.Regenerate();
        var first = PipeCaps.CapOpenEnds(doc, pipe, null);
        int count = FittingCount(doc);

        var second = PipeCaps.CapOpenEnds(doc, pipe, first);

        AssertTrue(second[0]?.Id == first[0]?.Id && second[1]?.Id == first[1]?.Id && second[0] is not null && second[1] is not null,
            $"cap ids changed: [{first[0]?.Id}, {first[1]?.Id}] -> [{second[0]?.Id}, {second[1]?.Id}]");
        AssertTrue(FittingCount(doc) == count, $"fitting count changed: {count} -> {FittingCount(doc)}");
    }

    [LiveTest]
    public static void Caps_ConnectedEnd_IsNull(Document doc)
    {
        var (a, _, _, _, elbow) = ElbowPair(doc, PipeTypeNamed(doc, "Default").Id);

        var caps = PipeCaps.CapOpenEnds(doc, a, null);

        AssertTrue(caps[0] is not null, "the free start should get a cap");
        AssertTrue(caps[1] is null, $"the end with the elbow should be null, got {caps[1]?.Id}");
        AssertTrue(elbow.IsValidObject && FittingChain.At(a, 1).Any(f => f.Id == elbow.Id), "the elbow stays connected");
    }

    [LiveTest]
    public static void Restore_AfterNeighbourMoved_RestoresSourceLength(Document doc)
    {
        var (a, specA, b, specB, elbow) = ElbowPair(doc, PipeTypeNamed(doc, "Default").Id);
        var far = specB with { Start = Mm(20000, 20000, Z), End = Mm(23000, 20000, Z) };
        PipeFactory.Update(b, far, doc.Application.VertexTolerance);
        doc.Regenerate();
        AssertTrue(!elbow.IsValidObject, "setup: moving B should delete the elbow");
        AssertTrue(CurveOf(a).Length < specA.Start.DistanceTo(specA.End) - 1 / MmPerFoot, "setup: A should still be trimmed");

        int restored = PipeJoiner.RestoreTrimmedFreeEnds(new[] { a, b }, doc.Application.VertexTolerance);
        doc.Regenerate();

        AssertTrue(restored == 1, $"expected 1 restored pipe, got {restored}");
        var curve = CurveOf(a);
        AssertTrue(curve.GetEndPoint(0).IsAlmostEqualTo(specA.Start, 1e-9), $"A start {curve.GetEndPoint(0)} != {specA.Start}");
        AssertTrue(curve.GetEndPoint(1).IsAlmostEqualTo(specA.End, 1e-9), $"A end {curve.GetEndPoint(1)} != {specA.End}");
    }

    [LiveTest]
    public static void Restore_NothingToDo_ReturnsZero(Document doc)
    {
        var pipes = Network(doc);
        JoinAll(doc, pipes, null);
        var before = pipes.Select(p => (CurveOf(p).GetEndPoint(0), CurveOf(p).GetEndPoint(1))).ToList();

        int restored = PipeJoiner.RestoreTrimmedFreeEnds(pipes, doc.Application.VertexTolerance);
        doc.Regenerate();

        AssertTrue(restored == 0, $"expected 0 restored pipes, got {restored}");
        for (int i = 0; i < pipes.Count; i++)
            AssertTrue(CurveOf(pipes[i]).GetEndPoint(0).IsAlmostEqualTo(before[i].Item1, 1e-12) &&
                       CurveOf(pipes[i]).GetEndPoint(1).IsAlmostEqualTo(before[i].Item2, 1e-12),
                $"pipe {i} curve changed");
    }

    [LiveTest]
    public static void Restore_OneEndConnected_KeepsOtherFitting(Document doc)
    {
        // U shape: L (up +Y) — M (along +X) — R (down -Y); M has an elbow at each end.
        var type = PipeTypeNamed(doc, "Default").Id;
        var p0 = Mm(0, 0, Z); var p1 = Mm(0, 3000, Z); var p2 = Mm(3000, 3000, Z); var p3 = Mm(3000, 0, Z);
        var left = PipeFactory.Create(doc, Spec(doc, p0, p1, 50, type));
        var specM = Spec(doc, p1, p2, 50, type);
        var middle = PipeFactory.Create(doc, specM);
        var right = PipeFactory.Create(doc, Spec(doc, p2, p3, 50, type));
        doc.Regenerate();
        doc.Create.NewElbowFitting(ConnectorNear(left, p1), ConnectorNear(middle, p1));
        var kept = doc.Create.NewElbowFitting(ConnectorNear(middle, p2), ConnectorNear(right, p2));
        doc.Regenerate();
        var keptOrigin = ((LocationPoint)kept.Location).Point;

        FittingChain.DeleteAt(middle, 0);
        doc.Regenerate();
        AssertTrue(!FittingChain.EndConnector(middle, 0).Origin.IsAlmostEqualTo(p1, 1e-6), "setup: M start should be trimmed");

        int restored = PipeJoiner.RestoreTrimmedFreeEnds(new[] { left, middle, right }, doc.Application.VertexTolerance);
        doc.Regenerate();

        AssertTrue(restored == 2, $"expected 2 restored pipes (L end and M start), got {restored}");
        AssertTrue(kept.IsValidObject, "the remaining elbow should still exist");
        AssertTrue(FittingChain.At(middle, 1).Any(f => f.Id == kept.Id), "M end 1 should still connect to the remaining elbow");
        AssertTrue(((LocationPoint)kept.Location).Point.IsAlmostEqualTo(keptOrigin, 1e-9), "the remaining elbow should not move");
        AssertTrue(CurveOf(middle).GetEndPoint(0).IsAlmostEqualTo(p1, 1e-9), $"M start {CurveOf(middle).GetEndPoint(0)} != source {p1}");
        AssertTrue(FittingChain.EndConnector(middle, 1).IsConnected, "M end 1 stays connected");
    }

    /// <summary>
    /// Found in Task 12: a 50/40 mm elbow gets a transition next to it. RIR's tracking deleted only the
    /// elbow when its joint went away, leaving the transition unconnected or dangling on a pipe end.
    /// </summary>
    [LiveTest]
    public static void FittingChain_DeleteChainOf_RemovesReducers(Document doc)
    {
        int before = FittingCount(doc);
        var (a, _, _, elbow) = ReducingElbow(doc, Mm(0, 0, Z));
        int made = FittingCount(doc) - before;
        AssertTrue(made == 2, $"setup: 50/40 elbow should make elbow + transition, made {made}");

        var chain = FittingChain.Of(elbow);
        AssertTrue(chain.Count == 2 && chain[0].Id == elbow.Id, $"Of(elbow) should be elbow then transition, got {Ids(chain.Select(f => f.Id))}");

        int deleted = FittingChain.DeleteChainOf(elbow);
        doc.Regenerate();
        AssertTrue(deleted == 2, $"DeleteChainOf should report 2, reported {deleted}");
        AssertTrue(FittingCount(doc) == before, $"fitting count should return to {before}, is {FittingCount(doc)}");
        AssertTrue(FittingChain.Of(elbow).Count == 0, "Of(deleted fitting) should be empty");
        AssertTrue(FittingChain.At(a, 1).Count == 0, "pipe A end 1 should have no fitting left");
    }

    [LiveTest]
    public static void FittingChain_DeleteChainOf_SparesKeptFittings(Document doc)
    {
        int before = FittingCount(doc);
        var (_, _, _, elbow) = ReducingElbow(doc, Mm(0, 0, Z));
        var transition = FittingChain.Of(elbow).Single(f => f.Id != elbow.Id);

        var keep = new HashSet<ElementId> { transition.Id };
        AssertTrue(FittingChain.Of(elbow, keep).Select(f => f.Id).SequenceEqual(new[] { elbow.Id }), "a kept reducer is not part of the chain");
        AssertTrue(FittingChain.Of(transition, keep).Count == 0, "a kept fitting has no chain");

        int deleted = FittingChain.DeleteChainOf(elbow, keep);
        doc.Regenerate();
        AssertTrue(deleted == 1 && !elbow.IsValidObject && transition.IsValidObject, $"only the elbow should go (deleted {deleted})");
        AssertTrue(FittingCount(doc) == before + 1, $"the kept transition stays, found {FittingCount(doc) - before:+0;-0}");
    }

    [LiveTest]
    public static void FittingChain_Of_StopsAtNonReducer(Document doc)
    {
        // A reducing tee: tee (3 connectors) + reducer. From the reducer, the tee is another joint's main
        // fitting and must not be pulled into the reducer's chain; from the tee, the reducer is.
        var node = Mm(0, 0, Z);
        var type = PipeTypeNamed(doc, "Default").Id;
        var m1 = PipeFactory.Create(doc, Spec(doc, Mm(-3000, 0, Z), node, 100, type));
        var m2 = PipeFactory.Create(doc, Spec(doc, node, Mm(3000, 0, Z), 100, type));
        var br = PipeFactory.Create(doc, Spec(doc, node, Mm(0, 3000, Z), 50, type));
        doc.Regenerate();
        var tee = doc.Create.NewTeeFitting(ConnectorNear(m1, node), ConnectorNear(m2, node), ConnectorNear(br, node));
        doc.Regenerate();
        var fromTee = FittingChain.Of(tee);
        AssertTrue(fromTee.Count == 2, $"setup: tee + reducer expected, chain has {fromTee.Count}");
        var reducer = fromTee.Single(f => f.Id != tee.Id);

        var fromReducer = FittingChain.Of(reducer);
        AssertTrue(fromReducer.Count == 1 && fromReducer[0].Id == reducer.Id, $"chain from the reducer should not include the tee, got {Ids(fromReducer.Select(f => f.Id))}");
    }

    [LiveTest]
    public static void Joiner_NeighbourRemoved_ReleasePrevious_FreesAndRestoresEnd(Document doc)
    {
        // The component's flow when one pipe of an elbow leaves the input: the elbow is a tracked fitting
        // nobody writes back, so it is released with its transition, then the free end is restored.
        int before = FittingCount(doc);
        var corner = Mm(0, 0, Z);
        var (a, specA, b, elbow) = ReducingElbow(doc, corner);
        doc.Delete(b.Id);
        doc.Regenerate();
        AssertTrue(FittingCount(doc) == before + 2, "setup: elbow and transition stay after the neighbour is deleted");

        int released = PipeJoiner.ReleasePrevious(elbow);
        doc.Regenerate();
        int restored = PipeJoiner.RestoreTrimmedFreeEnds(new[] { a }, doc.Application.VertexTolerance);
        doc.Regenerate();

        AssertTrue(released == 2, $"expected 2 released fittings, got {released}");
        AssertTrue(FittingCount(doc) == before, $"fitting count should return to {before}, is {FittingCount(doc)}");
        AssertTrue(restored == 1, $"expected pipe A restored, got {restored}");
        AssertTrue(CurveOf(a).GetEndPoint(1).IsAlmostEqualTo(specA.End, 1e-9), $"A end {CurveOf(a).GetEndPoint(1)} != source {specA.End}");
        AssertTrue(PipeJoiner.ReleasePrevious(elbow) == 0, "releasing a deleted fitting again does nothing");
    }

    [LiveTest]
    public static void Join_PreviousOfOtherJoint_IsReleasedWithReducer(Document doc)
    {
        // Positions shift when joints come and go: a joint may be handed another joint's fitting as previous.
        int before = FittingCount(doc);
        var (_, _, _, otherElbow) = ReducingElbow(doc, Mm(0, 0, Z));
        var type = PipeTypeNamed(doc, "Default").Id;
        var p = Mm(0, 10000, Z);
        var a = PipeFactory.Create(doc, Spec(doc, Mm(-3000, 10000, Z), p, 50, type));
        var b = PipeFactory.Create(doc, Spec(doc, p, Mm(0, 13000, Z), 50, type));
        doc.Regenerate();
        var pipes = new[] { a, b };
        var joint = JointClassifier.Classify(PipeJoiner.CollectEnds(pipes), 1 / MmPerFoot, 1e-3).Single(j => j.Kind == JointKind.Elbow);

        var result = PipeJoiner.Join(doc, joint, pipes, otherElbow);
        doc.Regenerate();

        AssertTrue(!result.Reused && result.Fitting is { IsValidObject: true }, "the joint should get a new fitting");
        AssertTrue(!otherElbow.IsValidObject, "the other joint's elbow should be released");
        AssertTrue(FittingCount(doc) == before + 1, $"expected only the new elbow left (+1), found {FittingCount(doc) - before:+0;-0}");
    }

    [LiveTest]
    public static void Join_Unsupported_ReleasesPrevious(Document doc)
    {
        int before = FittingCount(doc);
        var (_, _, _, elbow) = ReducingElbow(doc, Mm(0, 0, Z));
        var joint = new Joint(JointKind.Unsupported, new Vec3(0, 0, 0), Array.Empty<PipeEnd>(), "test");

        var result = PipeJoiner.Join(doc, joint, Array.Empty<Pipe>(), elbow);
        doc.Regenerate();

        AssertTrue(result.Fitting is null, "unsupported joint gets no fitting");
        AssertTrue(FittingCount(doc) == before, $"previous elbow and its transition should be gone, {FittingCount(doc) - before} left");
    }

    // ---- helpers ----

    /// <summary>A 50 mm pipe along +X into <paramref name="corner"/>, then a 40 mm pipe along +Y, joined by NewElbowFitting (elbow + transition).</summary>
    private static (Pipe A, PipeSpec SpecA, Pipe B, FamilyInstance Elbow) ReducingElbow(Document doc, XYZ corner)
    {
        var type = PipeTypeNamed(doc, "Default").Id;
        var specA = Spec(doc, corner - Mm(3000, 0, 0), corner, 50, type);
        var a = PipeFactory.Create(doc, specA);
        var b = PipeFactory.Create(doc, Spec(doc, corner, corner + Mm(0, 3000, 0), 40, type));
        doc.Regenerate();
        var elbow = doc.Create.NewElbowFitting(ConnectorNear(a, corner), ConnectorNear(b, corner));
        doc.Regenerate();
        return (a, specA, b, elbow);
    }

    /// <summary>Restore → Regenerate → CollectEnds → Classify → Join per joint (the component's contract).</summary>
    private static (IReadOnlyList<Joint> Joints, List<JoinResult> Results) JoinAll(
        Document doc, IReadOnlyList<Pipe> pipes, FamilyInstance?[]? previous)
    {
        PipeJoiner.RestoreTrimmedFreeEnds(pipes, doc.Application.VertexTolerance);
        doc.Regenerate();
        var joints = JointClassifier.Classify(PipeJoiner.CollectEnds(pipes), 1 / MmPerFoot, 1e-3);
        var results = new List<JoinResult>();
        for (int i = 0; i < joints.Count; i++)
        {
            var prev = previous is not null && i < previous.Length ? previous[i] : null;
            results.Add(PipeJoiner.Join(doc, joints[i], pipes, prev));
        }
        doc.Regenerate();
        return (joints, results);
    }

    private static List<Pipe> Network(Document doc)
    {
        var pipes = NetworkSpecs(doc, BranchXs, PipeTypeNamed(doc, "Default").Id)
            .Select(s => PipeFactory.Create(doc, s)).ToList();
        doc.Regenerate();
        return pipes;
    }

    /// <summary>Main parts (one more than branches), then branches, then riser and the 50 mm pipe after the transition.</summary>
    private static List<PipeSpec> NetworkSpecs(Document doc, double[] branchXs, ElementId pipeTypeId)
    {
        var specs = new List<PipeSpec>();
        var xs = new[] { 0.0 }.Concat(branchXs).Concat(new[] { 8000.0 }).ToArray();
        for (int i = 0; i + 1 < xs.Length; i++)
            specs.Add(Spec(doc, Mm(xs[i], 0, Z), Mm(xs[i + 1], 0, Z), 100, pipeTypeId));
        foreach (var x in branchXs)
            specs.Add(Spec(doc, Mm(x, 0, Z), Mm(x, 0, Z - 1500), 50, pipeTypeId));
        specs.Add(Spec(doc, Mm(8000, 0, Z), Mm(8000, 2000, Z), 100, pipeTypeId));
        specs.Add(Spec(doc, Mm(8000, 2000, Z), Mm(8000, 4000, Z), 50, pipeTypeId));
        return specs;
    }

    /// <summary>Main <paramref name="big"/> mm (0 → 9000 along X, split at 3000 and 6000): equal tee at 3000,
    /// reducing tee (<paramref name="small"/> mm) at 6000, elbow at 9000.</summary>
    private static List<PipeSpec> SmallNetworkSpecs(Document doc, ElementId pipeTypeId, double big, double small)
    {
        return new List<PipeSpec>
        {
            Spec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), big, pipeTypeId),
            Spec(doc, Mm(3000, 0, Z), Mm(6000, 0, Z), big, pipeTypeId),
            Spec(doc, Mm(6000, 0, Z), Mm(9000, 0, Z), big, pipeTypeId),
            Spec(doc, Mm(3000, 0, Z), Mm(3000, 3000, Z), big, pipeTypeId),
            Spec(doc, Mm(6000, 0, Z), Mm(6000, 3000, Z), small, pipeTypeId),
            Spec(doc, Mm(9000, 0, Z), Mm(9000, 3000, Z), big, pipeTypeId),
        };
    }

    private static List<double> TableSizesMm(PipeType type)
    {
        var manager = type.RoutingPreferenceManager;
        var sizes = new List<double>();
        for (int i = 0; i < manager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Segments); i++)
            if (type.Document.GetElement(manager.GetRule(RoutingPreferenceRuleGroupType.Segments, i).MEPPartId) is PipeSegment segment)
                sizes.AddRange(segment.GetSizes().Select(z => Math.Round(z.NominalDiameter * MmPerFoot, 6)));
        return sizes.Distinct().ToList();
    }

    private static PipeSpec Spec(Document doc, XYZ start, XYZ end, double diameterMm, ElementId pipeTypeId)
    {
        return new PipeSpec(SystemNamed(doc, "Domestic Cold Water").Id, pipeTypeId, AnyLevel(doc).Id,
            start, end, diameterMm / MmPerFoot);
    }

    /// <summary>Two 3000 mm, 50 mm pipes meeting at a right angle at (3000, 0), joined by an elbow.</summary>
    private static (Pipe A, PipeSpec SpecA, Pipe B, PipeSpec SpecB, FamilyInstance Elbow) ElbowPair(Document doc, ElementId type)
    {
        var corner = Mm(3000, 0, Z);
        var specA = Spec(doc, Mm(0, 0, Z), corner, 50, type);
        var specB = Spec(doc, corner, Mm(3000, 3000, Z), 50, type);
        var a = PipeFactory.Create(doc, specA);
        var b = PipeFactory.Create(doc, specB);
        doc.Regenerate();
        var elbow = doc.Create.NewElbowFitting(ConnectorNear(a, corner), ConnectorNear(b, corner));
        doc.Regenerate();
        return (a, specA, b, specB, elbow);
    }

    /// <summary>A duplicate of 'Default' with every Elbows rule removed (rolled back with the test).</summary>
    private static PipeType TypeWithoutElbows(Document doc)
    {
        var type = (PipeType)PipeTypeNamed(doc, "Default").Duplicate("DID test no elbow " + Guid.NewGuid().ToString("N"));
        var manager = type.RoutingPreferenceManager;
        while (manager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Elbows) > 0)
            manager.RemoveRule(RoutingPreferenceRuleGroupType.Elbows, 0);
        return type;
    }

    private static IEnumerable<int> Connected(IReadOnlyList<Joint> joints) =>
        Enumerable.Range(0, joints.Count).Where(i => joints[i].Kind is not (JointKind.OpenEnd or JointKind.Unsupported));

    private static void AssertAllEndsConnected(IReadOnlyList<Joint> joints, IReadOnlyList<Pipe> pipes)
    {
        foreach (var i in Connected(joints))
            foreach (var end in joints[i].Ends)
                AssertTrue(FittingChain.EndConnector(pipes[end.PipeIndex], end.EndIndex).IsConnected,
                    $"{joints[i].Kind} {i}: pipe {end.PipeIndex} end {end.EndIndex} is not connected");
    }

    private static int FittingCount(Document doc)
    {
        return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_PipeFitting)
            .WhereElementIsNotElementType().GetElementCount();
    }

    private static string Ids(IEnumerable<ElementId> ids) => string.Join(", ", ids.Select(i => i.Value));

    private static Curve CurveOf(Pipe pipe) => ((LocationCurve)pipe.Location).Curve;
}
