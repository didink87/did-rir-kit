using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using DID.RirKit.Core;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>
/// FixtureConnector in repit.rvt. Sprinkler fixture: a 100 mm branch on system 'Sprinkler' (pipe type
/// 'Baja Sch 40 - Sprinkler (ulir)', which has a threaded tap rule) along X at z 3000 mm from (0, 0) to
/// (4000, 0), and a 'Sprinkler - Pendent : 1/2" Pendent' head below it. Everything is rolled back.
/// </summary>
public static class FixtureConnectorTests
{
    private const double MmPerFoot = 304.8;
    private const string SprinklerType = "Baja Sch 40 - Sprinkler (ulir)";
    private const string TapFolder = @"D:\Library\Revit\Families\MEP Plumbing Kebakaran\OOTB Revit 2026\Pipe\Fittings\Generic";
    private const string LavatoryFolder = @"D:\Library\Revit\Families\MEP Plumbing Kebakaran\OOTB Revit 2026\Plumbing";
    private static readonly double MaxDistance = 2000 / MmPerFoot;

    [LiveTest]
    public static void Fixture_Sprinkler_ConnectsWithTap(Document doc)
    {
        var branch = SprinklerBranch(doc, SprinklerTapType(doc));
        var (a, b) = Ends(branch);
        var head = Sprinkler(doc, 2000, 600, 2700);

        var r = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());

        AssertTrue(r.Slots.Count == 1, $"slots {r.Slots.Count}; {Text(r)}");
        var s = r.Slots[0];
        AssertTrue(s.Drop is not null && s.Arm is not null && s.Elbow is not null && s.Tap is not null, $"slot {s}; {Text(r)}");
        AssertTrue(HeadConnector(head).IsConnected, "sprinkler connector is not connected");
        AssertTrue(branch.IsValidObject, "branch was deleted");
        var (a2, b2) = Ends(branch);
        AssertTrue(a.IsAlmostEqualTo(a2, 1e-6) && b.IsAlmostEqualTo(b2, 1e-6), "branch endpoints changed");
        AssertNear(12.7, s.Drop!.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble() * MmPerFoot, 0.01, "drop diameter mm");
    }

    [LiveTest]
    public static void Fixture_Rerun_KeepsIds(Document doc)
    {
        var branch = SprinklerBranch(doc, SprinklerTapType(doc));
        var head = Sprinkler(doc, 2000, 600, 2700);
        var r1 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        var r2 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, r1.Slots.ToArray());

        var s1 = r1.Slots[0];
        var s2 = r2.Slots[0];
        AssertTrue(s1.Tap is not null, $"first run did not connect: {Text(r1)}");
        AssertTrue(s2.Drop?.Id == s1.Drop?.Id && s2.Arm?.Id == s1.Arm?.Id && s2.Elbow?.Id == s1.Elbow?.Id && s2.Tap?.Id == s1.Tap?.Id,
            $"ids changed: {s1} -> {s2}; {Text(r2)}");
        AssertTrue(HeadConnector(head).IsConnected, "sprinkler connector is not connected after rerun");
    }

    [LiveTest]
    public static void Fixture_HeadMoved_RerunReroutes(Document doc)
    {
        var branch = SprinklerBranch(doc, SprinklerTapType(doc));
        var (a, b) = Ends(branch);
        var head = Sprinkler(doc, 2000, 600, 2700);
        int pipes0 = PipeCount(doc);
        var r1 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        var s1 = r1.Slots[0];
        AssertTrue(s1.Tap is not null, $"first run did not connect: {Text(r1)}");

        ElementTransformUtils.MoveElement(doc, head.Id, Mm(300, 0, 0));
        doc.Regenerate();
        var moved = HeadConnector(head).Origin;
        AssertTrue(moved.IsAlmostEqualTo(Mm(2300, 600, 2700), 1 / MmPerFoot), $"head did not move: {moved}");

        var r2 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, r1.Slots.ToArray());
        var s2 = r2.Slots[0];
        AssertTrue(s2.Drop?.Id == s1.Drop?.Id && s2.Arm?.Id == s1.Arm?.Id, $"pipe ids changed: {s1} -> {s2}; {Text(r2)}");
        AssertTrue(s2.Tap is not null && s2.Elbow is not null, $"rerun did not reconnect: {Text(r2)}");
        AssertTrue(HeadConnector(head).IsConnected, "sprinkler connector is not connected after the move");
        var start = ((LocationCurve)s2.Drop!.Location).Curve.GetEndPoint(0);
        AssertTrue(start.IsAlmostEqualTo(moved, 1 / MmPerFoot), $"drop starts at {start}, head at {moved}");
        var tapOnBranch = s2.Tap!.MEPModel.ConnectorManager.Connectors.Cast<Connector>()
            .Any(c => c.IsConnected && c.AllRefs.Cast<Connector>().Any(r => r.Owner.Id == branch.Id));
        AssertTrue(tapOnBranch, "tap is not on the branch");
        var armEnd = ((LocationCurve)s2.Arm!.Location).Curve;
        AssertTrue(Math.Abs(armEnd.GetEndPoint(0).X - moved.X) < 1 / MmPerFoot, "arm did not follow the head in X");
        AssertTrue(branch.IsValidObject, "branch was deleted");
        var (a2, b2) = Ends(branch);
        AssertTrue(a.IsAlmostEqualTo(a2, 1e-6) && b.IsAlmostEqualTo(b2, 1e-6), "branch endpoints changed");
        AssertTrue(PipeCount(doc) == pipes0 + 2, $"pipes {pipes0} -> {PipeCount(doc)}, expected + drop + arm");
    }

    [LiveTest]
    public static void Fixture_DirectlyBelow_StraightNoElbow(Document doc)
    {
        var branch = SprinklerBranch(doc, SprinklerTapType(doc));
        var head = Sprinkler(doc, 2000, 0, 2700);
        var r = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());

        var s = r.Slots[0];
        AssertTrue(s.Drop is not null && s.Tap is not null, $"not connected: {Text(r)}");
        AssertTrue(s.Arm is null && s.Elbow is null, $"expected no arm/elbow: {s}");
        AssertTrue(HeadConnector(head).IsConnected, "sprinkler connector is not connected");
    }

    // NewTakeoffFitting fails for a vertical branch into a main that is skewed in plan; the kit rolls a side tap.
    [LiveTest]
    public static void Fixture_SkewedBranch_DirectlyBelow_ConnectsAndRerunKeepsIds(Document doc)
    {
        var branch = PipeFactory.Create(doc, new PipeSpec(SprinklerSystem(doc).Id, SprinklerTapType(doc).Id, LevelAtZero(doc).Id,
            Mm(0, 0, 3000), Mm(1800, 3560, 3000), 32 / MmPerFoot));
        doc.Regenerate();
        var (a, b) = Ends(branch);
        var head = Sprinkler(doc, 900, 1780, 2000);

        var r1 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        var s1 = r1.Slots[0];
        AssertTrue(s1.Drop is not null && s1.Tap is not null && s1.Arm is null, $"not connected: {Text(r1)}");
        AssertTrue(HeadConnector(head).IsConnected, "sprinkler connector is not connected");
        AssertTrue(s1.Tap!.MEPModel.ConnectorManager.Connectors.Cast<Connector>()
            .Count(c => c.IsConnected && c.AllRefs.Cast<Connector>().Any(r => r.Owner.Id == branch.Id || r.Owner.Id == s1.Drop!.Id)) == 2,
            "tap does not join drop and branch");
        var (a2, b2) = Ends(branch);
        AssertTrue(a.IsAlmostEqualTo(a2, 1e-6) && b.IsAlmostEqualTo(b2, 1e-6), "branch endpoints changed");

        int pipes = PipeCount(doc);
        var r2 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, r1.Slots.ToArray());
        AssertTrue(r2.Slots[0].Drop?.Id == s1.Drop!.Id && r2.Slots[0].Tap?.Id == s1.Tap.Id, $"ids changed: {Text(r2)}");
        AssertTrue(PipeCount(doc) == pipes, "rerun changed the pipe count");

        ElementTransformUtils.MoveElement(doc, head.Id, Mm(180, 356, 0)); // along the branch: still straight below
        doc.Regenerate();
        var r3 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, r2.Slots.ToArray());
        AssertTrue(r3.Slots[0].Drop?.Id == s1.Drop.Id && r3.Slots[0].Tap is not null, $"moved head: {Text(r3)}");
        AssertTrue(HeadConnector(head).IsConnected, "sprinkler connector is not connected after the move");
        AssertTrue(PipeCount(doc) == pipes, "move changed the pipe count");
    }

    [LiveTest]
    public static void Fixture_Lavatory_OnlyColdConnected(Document doc)
    {
        var lavatory = Lavatory(doc);
        var cw = PipingConnectors(lavatory).Single(c => c.PipeSystemType == PipeSystemType.DomesticColdWater);
        // The OOTB lavatory stubs point horizontally (-Y), not down: put the pipe 400 mm out along the
        // connector direction, 300 mm off to the side, running perpendicular to that direction.
        var d = cw.CoordinateSystem.BasisZ;
        var u = Math.Abs(d.X) < 0.9 ? XYZ.BasisX : XYZ.BasisY;
        var w = d.CrossProduct(u).Normalize();
        var mid = cw.Origin + d * (400 / MmPerFoot) - w * (300 / MmPerFoot);
        var type = PipeTapType(doc) ?? throw new LiveAssertException("fixture: no tap family for the DCW pipe type");
        var cold = PipeFactory.Create(doc, new PipeSpec(SystemNamed(doc, "Domestic Cold Water").Id, type.Id, LevelAtZero(doc).Id,
            mid - u * (1500 / MmPerFoot), mid + u * (1500 / MmPerFoot), 50 / MmPerFoot));
        doc.Regenerate();
        int cwId = cw.Id;

        var r = FixtureConnector.Connect(doc, lavatory, new[] { cold }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());

        AssertTrue(r.Slots.Count == 3, $"slots {r.Slots.Count}; {Text(r)}");
        var cwIndex = PipingConnectors(lavatory).Select(c => c.Id).OrderBy(i => i).ToList().IndexOf(cwId);
        AssertTrue(r.Slots[cwIndex].Tap is not null, $"CW not connected: {Text(r)}");
        AssertTrue(PipingConnectors(lavatory).Single(c => c.Id == cwId).IsConnected, "CW connector is not connected");
        AssertTrue(r.Details.Count(d => d.Contains("no matching pipe")) == 2, $"details: {Text(r)}");
        AssertTrue(r.Slots.Where((_, i) => i != cwIndex).All(s => s.Drop is null), "other connectors got pipes");
    }

    [LiveTest]
    public static void Fixture_AlreadyConnected_NoDuplicates(Document doc)
    {
        var branch = SprinklerBranch(doc, SprinklerTapType(doc));
        var head = Sprinkler(doc, 2000, 600, 2700);
        var r1 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        AssertTrue(r1.Slots[0].Tap is not null, $"first run did not connect: {Text(r1)}");
        int pipes = PipeCount(doc), fittings = FittingCount(doc);

        var r2 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());

        AssertTrue(PipeCount(doc) == pipes && FittingCount(doc) == fittings,
            $"pipes {pipes}->{PipeCount(doc)}, fittings {fittings}->{FittingCount(doc)}");
        AssertTrue(r2.Details.Any(d => d.Contains("already connected")), $"details: {Text(r2)}");
    }

    [LiveTest]
    public static void Fixture_NoTapRule_FailsWithDetail(Document doc)
    {
        // A duplicate of the sprinkler pipe type with every Junction rule removed: no tap family.
        var type = (PipeType)BaseSprinklerType(doc).Duplicate("DID Test No Tap");
        var manager = type.RoutingPreferenceManager;
        for (int i = manager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Junctions) - 1; i >= 0; i--)
            manager.RemoveRule(RoutingPreferenceRuleGroupType.Junctions, i);
        var branch = SprinklerBranch(doc, type);
        var head = Sprinkler(doc, 2000, 600, 2700);
        int pipes = PipeCount(doc);

        var r = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());

        AssertTrue(r.Details.Any(d => d.Contains("pipe type 'DID Test No Tap' has no tap: add a Branch Connection/tap family to Junctions in Routing Preferences")),
            $"details: {Text(r)}");
        AssertTrue(PipeCount(doc) == pipes && !HeadConnector(head).IsConnected && r.Slots[0].Drop is null, "something was created");
    }

    [LiveTest]
    public static void Fixture_OwnedDropFromOtherSlot_Reroutes(Document doc)
    {
        var branch = SprinklerBranch(doc, SprinklerTapType(doc));
        var h1 = Sprinkler(doc, 1000, 600, 2700);
        var h2 = Sprinkler(doc, 3000, 600, 2700);
        var r1 = FixtureConnector.Connect(doc, h1, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        var r2 = FixtureConnector.Connect(doc, h2, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        AssertTrue(r1.Slots[0].Tap is not null && r2.Slots[0].Tap is not null, $"first run: {Text(r1)} / {Text(r2)}");
        int pipes = PipeCount(doc), fittings = FittingCount(doc);
        var owned = Owned(r1, r2);

        // The fixture list was swapped: each head now gets the other head's previous slot.
        var a = FixtureConnector.Connect(doc, h1, new[] { branch }, null, null, MaxDistance, r2.Slots.ToArray(), owned);
        var b = FixtureConnector.Connect(doc, h2, new[] { branch }, null, null, MaxDistance, r1.Slots.ToArray(), owned);

        AssertTrue(!a.Details.Concat(b.Details).Any(d => d.Contains("already connected")), $"false already connected: {Text(a)} / {Text(b)}");
        AssertTrue(a.Slots[0].Drop?.Id == r2.Slots[0].Drop?.Id && a.Slots[0].Arm?.Id == r2.Slots[0].Arm?.Id,
            $"h1 did not reuse its previous slot's pipes: {a.Slots[0]}; {Text(a)}");
        foreach (var (head, r) in new[] { (h1, a), (h2, b) })
        {
            var s = r.Slots[0];
            AssertTrue(s.Drop is { IsValidObject: true } && s.Arm is { IsValidObject: true } && s.Elbow is { IsValidObject: true } && s.Tap is { IsValidObject: true },
                $"head {head.Id} slot {s}; {Text(r)}");
            AssertTrue(HeadConnector(head).IsConnected, $"head {head.Id} is not connected");
            var start = ((LocationCurve)s.Drop!.Location).Curve.GetEndPoint(0);
            AssertTrue(start.IsAlmostEqualTo(HeadConnector(head).Origin, 1 / MmPerFoot), $"head {head.Id}: its drop starts at {start}");
            AssertTrue(HeadConnector(head).AllRefs.Cast<Connector>().Any(c => c.Owner.Id == s.Drop.Id), $"head {head.Id} is joined to another drop");
        }
        AssertTrue(PipeCount(doc) == pipes && FittingCount(doc) == fittings,
            $"pipes {pipes}->{PipeCount(doc)}, fittings {fittings}->{FittingCount(doc)}");
    }

    [LiveTest]
    public static void Fixture_OwnedDrop_RemovedMiddleHeadEndsDisconnected(Document doc)
    {
        var branch = SprinklerBranch(doc, SprinklerTapType(doc));
        var ha = Sprinkler(doc, 800, 600, 2700);
        var hb = Sprinkler(doc, 2000, 600, 2700);
        var hc = Sprinkler(doc, 3200, 600, 2700);
        int pipes0 = PipeCount(doc), fittings0 = FittingCount(doc);
        var ra = FixtureConnector.Connect(doc, ha, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        var rb = FixtureConnector.Connect(doc, hb, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        var rc = FixtureConnector.Connect(doc, hc, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        var owned = Owned(ra, rb, rc);

        // [A, B, C] -> [A, C]: C gets B's slot; C's old position is no longer written (tracking deletes it).
        var a = FixtureConnector.Connect(doc, ha, new[] { branch }, null, null, MaxDistance, ra.Slots.ToArray(), owned);
        var c = FixtureConnector.Connect(doc, hc, new[] { branch }, null, null, MaxDistance, rb.Slots.ToArray(), owned);
        foreach (var e in new Element?[] { rc.Slots[0].Drop, rc.Slots[0].Arm, rc.Slots[0].Elbow, rc.Slots[0].Tap })
            if (e is { IsValidObject: true }) doc.Delete(e.Id);
        doc.Regenerate();

        AssertTrue(a.Slots[0].Tap is not null && c.Slots[0].Tap is not null && !c.Details.Any(d => d.Contains("already connected")), $"A: {Text(a)}; C: {Text(c)}");
        AssertTrue(HeadConnector(ha).IsConnected && HeadConnector(hc).IsConnected, "A or C is not connected");
        AssertTrue(!HeadConnector(hb).IsConnected, "removed head B is still connected");
        AssertTrue(PipeCount(doc) == pipes0 + 4 && FittingCount(doc) == fittings0 + 4,
            $"pipes +{PipeCount(doc) - pipes0}, fittings +{FittingCount(doc) - fittings0}, expected +4/+4");
    }

    [LiveTest]
    public static void Fixture_ArmDiameter25_RerunKeepsIds(Document doc)
    {
        var branch = SprinklerBranch(doc, SprinklerTapType(doc));
        var head = Sprinkler(doc, 2000, 600, 2700);
        var arm = 25 / MmPerFoot;
        var r1 = FixtureConnector.Connect(doc, head, new[] { branch }, null, arm, MaxDistance, Array.Empty<FixtureSlot?>());
        var s1 = r1.Slots[0];
        AssertTrue(s1.Drop is not null && s1.Arm is not null && s1.Elbow is not null && s1.Tap is not null, $"slot {s1}; {Text(r1)}");
        AssertNear(12.7, s1.Drop!.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble() * MmPerFoot, 0.01, "drop diameter mm");
        AssertNear(25, s1.Arm!.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble() * MmPerFoot, 0.01, "arm diameter mm");
        int pipes = PipeCount(doc), fittings = FittingCount(doc);

        var r2 = FixtureConnector.Connect(doc, head, new[] { branch }, null, arm, MaxDistance, r1.Slots.ToArray());
        var s2 = r2.Slots[0];
        AssertTrue(s2.Drop?.Id == s1.Drop?.Id && s2.Arm?.Id == s1.Arm?.Id && s2.Elbow?.Id == s1.Elbow?.Id && s2.Tap?.Id == s1.Tap?.Id,
            $"ids changed: {s1} -> {s2}; {Text(r2)}");
        AssertTrue(PipeCount(doc) == pipes && FittingCount(doc) == fittings, $"pipes {pipes}->{PipeCount(doc)}, fittings {fittings}->{FittingCount(doc)}");
        AssertTrue(HeadConnector(head).IsConnected, "sprinkler connector is not connected after rerun");
    }

    [LiveTest]
    public static void Fixture_ConnectorSizeMissing_TransitionRerunKeepsIds(Document doc)
    {
        var type = MinSizeType(doc, 25);
        var branch = SprinklerBranch(doc, type);
        var head = Sprinkler(doc, 2000, 600, 2700);
        int pipes0 = PipeCount(doc), fittings0 = FittingCount(doc);

        var r1 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, Array.Empty<FixtureSlot?>());
        var s1 = r1.Slots[0];
        AssertTrue(s1.Drop is not null && s1.Tap is not null, $"not connected: {Text(r1)}");
        // The smallest size of the type at or above 25 mm (25.4 mm in the imperial Sch 40 table).
        var fitted = PipeFactory.FitDiameter(type, 12.7 / MmPerFoot) * MmPerFoot;
        AssertTrue(fitted >= 25 - 0.01, $"fitted size {fitted} mm");
        AssertNear(fitted, s1.Drop!.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble() * MmPerFoot, 0.01, "drop diameter mm");
        var transition = HeadFitting(head) ?? throw new LiveAssertException($"no transition at the head; {Text(r1)}");
        AssertTrue(FittingCount(doc) == fittings0 + 3, $"fittings +{FittingCount(doc) - fittings0}, expected elbow + tap + transition");

        var r2 = FixtureConnector.Connect(doc, head, new[] { branch }, null, null, MaxDistance, r1.Slots.ToArray());
        var s2 = r2.Slots[0];
        AssertTrue(s2.Drop?.Id == s1.Drop?.Id && s2.Arm?.Id == s1.Arm?.Id && s2.Elbow?.Id == s1.Elbow?.Id && s2.Tap?.Id == s1.Tap?.Id,
            $"ids changed: {s1} -> {s2}; {Text(r2)}");
        AssertTrue(HeadFitting(head)?.Id == transition.Id, "transition was replaced");
        AssertTrue(PipeCount(doc) == pipes0 + 2 && FittingCount(doc) == fittings0 + 3, $"rerun: pipes +{PipeCount(doc) - pipes0}, fittings +{FittingCount(doc) - fittings0}");

        // Clearing the slot as the component does (ReleaseClearedDrops, then tracking deletes the slot's elements).
        FittingChain.DeleteAt(s2.Drop!, 0);
        doc.Delete(new[] { s2.Drop!.Id, s2.Arm!.Id, s2.Elbow!.Id, s2.Tap!.Id });
        doc.Regenerate();
        AssertTrue(FittingCount(doc) == fittings0 && PipeCount(doc) == pipes0 && !HeadConnector(head).IsConnected,
            $"after clearing: pipes +{PipeCount(doc) - pipes0}, fittings +{FittingCount(doc) - fittings0} (orphan transition?)");
    }

    private static System.Collections.Generic.HashSet<ElementId> Owned(params FixtureResult[] results) =>
        new(results.SelectMany(r => r.Slots).SelectMany(s => new Element?[] { s.Drop, s.Arm }).Where(e => e is not null).Select(e => e!.Id));

    private static FamilyInstance? HeadFitting(FamilyInstance head) =>
        HeadConnector(head).AllRefs.Cast<Connector>().Select(c => c.Owner).OfType<FamilyInstance>()
            .FirstOrDefault(f => f.Category?.BuiltInCategory == BuiltInCategory.OST_PipeFitting);

    /// <summary>
    /// The tap test type with its segments replaced by one new segment (own schedule) holding only the sizes of
    /// at least <paramref name="minMm"/> mm: the 12.7 mm head size is missing.
    /// </summary>
    private static PipeType MinSizeType(Document doc, double minMm)
    {
        var type = SprinklerTapType(doc);
        var manager = type.RoutingPreferenceManager;
        const RoutingPreferenceRuleGroupType group = RoutingPreferenceRuleGroupType.Segments;
        var source = Enumerable.Range(0, manager.GetNumberOfRules(group)).Select(i => doc.GetElement(manager.GetRule(group, i).MEPPartId))
            .OfType<PipeSegment>().FirstOrDefault() ?? throw new LiveAssertException("fixture: tap type has no pipe segment");
        var sizes = source.GetSizes().Where(z => z.NominalDiameter * MmPerFoot >= minMm - 0.01)
            .Select(z => new MEPSize(z.NominalDiameter, z.InnerDiameter, z.OuterDiameter, true, true)).ToList();
        var schedule = PipeScheduleType.Create(doc, "DID Test " + minMm + "+");
        var segment = PipeSegment.Create(doc, source.MaterialId, schedule.Id, sizes);
        for (int i = manager.GetNumberOfRules(group) - 1; i >= 0; i--) manager.RemoveRule(group, i);
        manager.AddRule(group, new RoutingPreferenceRule(segment.Id, "min " + minMm), 0);
        doc.Regenerate();
        AssertTrue(PipeFactory.CheckDiameter(type, 12.7 / MmPerFoot) is not null, "fixture: 12.7 mm is still in the size table");
        return type;
    }

    private static PipeType BaseSprinklerType(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>().FirstOrDefault(t => t.Name == SprinklerType)
        ?? PipeTypeNamed(doc, "Default");

    /// <summary>
    /// A duplicate of the sprinkler pipe type with a threaded tap rule in its Junctions (added when missing; the
    /// family is loaded when absent), so the tests do not depend on the user's routing preferences.
    /// </summary>
    private static PipeType SprinklerTapType(Document doc)
    {
        var type = (PipeType)BaseSprinklerType(doc).Duplicate("DID Test Sprinkler Tap");
        var manager = type.RoutingPreferenceManager;
        const RoutingPreferenceRuleGroupType group = RoutingPreferenceRuleGroupType.Junctions;
        // Drop any inherited tap rule (repit may carry an unsaved one), so the rule below is always ours.
        for (int i = manager.GetNumberOfRules(group) - 1; i >= 0; i--)
            if (doc.GetElement(manager.GetRule(group, i).MEPPartId) is FamilySymbol old &&
                (PartType)(old.Family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)?.AsInteger() ?? 0)
                    is PartType.TapPerpendicular or PartType.TapAdjustable or PartType.SpudPerpendicular or PartType.SpudAdjustable)
                manager.RemoveRule(group, i);
        AssertTrue(RoutingPreflight.Check(type, JointKind.Tap) is not null, "fixture: tap rules were not removed");
        var symbol = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .FirstOrDefault(s => s.FamilyName is "Branch Connection - Threaded - Generic" or "M_Branch Connection - Threaded - Generic");
        if (symbol is null)
        {
            var path = Path.Combine(TapFolder, "M_Branch Connection - Threaded - Generic.rfa");
            AssertTrue(doc.LoadFamily(path, out var family), "fixture: LoadFamily failed for " + path);
            symbol = (FamilySymbol)doc.GetElement(family.GetFamilySymbolIds().First());
        }
        manager.AddRule(group, new RoutingPreferenceRule(symbol.Id, "Tap"), manager.GetNumberOfRules(group));
        doc.Regenerate(); // without it NewTakeoffFitting fails ("Failed to insert takeoff", spike item 3)
        AssertTrue(RoutingPreflight.Check(type, JointKind.Tap) is null, "fixture: tap rule not recognised");
        return type;
    }

    /// <summary>Piping system type 'Sprinkler', or a duplicate of a Fire Protection Wet one named so.</summary>
    private static PipingSystemType SprinklerSystem(Document doc)
    {
        var all = new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>().ToList();
        return all.FirstOrDefault(t => t.Name == "Sprinkler")
            ?? (PipingSystemType)(all.FirstOrDefault(t => t.SystemClassification == MEPSystemClassification.FireProtectWet)
                ?? throw new LiveAssertException("fixture: no Fire Protection Wet system type")).Duplicate("Sprinkler");
    }

    private static Pipe SprinklerBranch(Document doc, PipeType type)
    {
        var pipe = PipeFactory.Create(doc, new PipeSpec(SprinklerSystem(doc).Id, type.Id, LevelAtZero(doc).Id,
            Mm(0, 0, 3000), Mm(4000, 0, 3000), 100 / MmPerFoot));
        doc.Regenerate();
        return pipe;
    }

    private static FamilyInstance Sprinkler(Document doc, double x, double y, double z)
    {
        var symbol = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .FirstOrDefault(s => s.FamilyName == "Sprinkler - Pendent" && s.Name == "1/2\" Pendent")
            ?? throw new LiveAssertException("fixture: 'Sprinkler - Pendent : 1/2\" Pendent' not loaded");
        if (!symbol.IsActive) symbol.Activate();
        var head = doc.Create.NewFamilyInstance(Mm(x, y, z), symbol, LevelAtZero(doc), StructuralType.NonStructural);
        doc.Regenerate();
        AssertTrue(HeadConnector(head).Origin.IsAlmostEqualTo(Mm(x, y, z), 1 / MmPerFoot), $"head connector at {HeadConnector(head).Origin}");
        return head;
    }

    private static FamilyInstance Lavatory(Document doc)
    {
        var symbol = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .FirstOrDefault(s => s.FamilyName.StartsWith("M_Lavatory"));
        if (symbol is null)
        {
            var path = Directory.EnumerateFiles(LavatoryFolder, "M_Lavatory*.rfa", SearchOption.AllDirectories).OrderBy(p => p).FirstOrDefault()
                ?? throw new LiveAssertException("fixture: no M_Lavatory*.rfa under " + LavatoryFolder);
            AssertTrue(doc.LoadFamily(path, out var family), "fixture: LoadFamily failed for " + path);
            symbol = (FamilySymbol)doc.GetElement(family.GetFamilySymbolIds().First());
        }
        if (!symbol.IsActive) symbol.Activate();
        var lavatory = doc.Create.NewFamilyInstance(Mm(2000, 3000, 0), symbol, LevelAtZero(doc), StructuralType.NonStructural);
        doc.Regenerate();
        return lavatory;
    }

    private static Level LevelAtZero(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => Math.Abs(l.ProjectElevation)).First();

    private static System.Collections.Generic.IEnumerable<Connector> PipingConnectors(FamilyInstance f) =>
        f.MEPModel.ConnectorManager.Connectors.Cast<Connector>().Where(c => c.Domain == Domain.DomainPiping);

    private static Connector HeadConnector(FamilyInstance head) => PipingConnectors(head).Single();

    private static (XYZ, XYZ) Ends(Pipe p)
    {
        var c = ((LocationCurve)p.Location).Curve;
        return (c.GetEndPoint(0), c.GetEndPoint(1));
    }

    private static int PipeCount(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(Pipe)).GetElementCount();

    private static int FittingCount(Document doc) =>
        new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_PipeFitting).WhereElementIsNotElementType().GetElementCount();

    private static string Text(FixtureResult r) => string.Join(" | ", r.Details);
}
