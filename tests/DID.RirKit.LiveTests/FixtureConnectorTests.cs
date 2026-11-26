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
