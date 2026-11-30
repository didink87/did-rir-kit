using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.Core;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>StairsRailingFactory against a live document (stairs need no open transaction: run with LiveRunner.RunAllNoTransaction).</summary>
public static class StairsRailingTests
{
    private static int Count<T>(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(T)).GetElementCount();
    private static int DocRailings(Document doc) => Count<Railing>(doc);
    private static string Ids(IEnumerable<ElementId> ids) => string.Join(",", ids.Select(i => i.Value).OrderBy(v => v));
    private static string Ids(IEnumerable<Railing> rs) => Ids(rs.Select(r => r.Id));

    private static void PinStairs(Document doc, Stairs s) => StairsFactory.Pin(doc, s.Id);

    /// <summary>Union bounding box (mm) of the elements.</summary>
    private static (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) Box(IEnumerable<Element> es)
    {
        double a = double.MaxValue, b = double.MaxValue, c = double.MaxValue, d = double.MinValue, e = double.MinValue, f = double.MinValue;
        foreach (var el in es)
        {
            var bb = el.get_BoundingBox(null) ?? throw new LiveAssertException("element has no bounding box");
            a = Math.Min(a, bb.Min.X); b = Math.Min(b, bb.Min.Y); c = Math.Min(c, bb.Min.Z);
            d = Math.Max(d, bb.Max.X); e = Math.Max(e, bb.Max.Y); f = Math.Max(f, bb.Max.Z);
        }
        return (a * MmPerFoot, b * MmPerFoot, c * MmPerFoot, d * MmPerFoot, e * MmPerFoot, f * MmPerFoot);
    }

    /// <summary>The set is valid, hosted on the stair, of the wanted type/position, sorted by Id, equal to the stair's associated railings,
    /// and there is no other railing in the document (no orphans).</summary>
    private static void AssertSet(Document doc, Stairs stairs, IReadOnlyList<Railing> rails, ElementId typeId, RailingPlacementPosition pos, int expected = 2, string label = "")
    {
        var l = label.Length == 0 ? "" : label + ": ";
        AssertTrue(rails.Count == expected, $"{l}{rails.Count} railings, expected {expected}");
        AssertTrue(rails.All(r => r.IsValidObject && r.HostId == stairs.Id), l + "a railing is invalid or not hosted on the stair");
        AssertTrue(rails.All(r => r.GetTypeId() == typeId), l + "railing type differs");
        AssertTrue(rails.Select(r => r.Id.Value).SequenceEqual(rails.Select(r => r.Id.Value).OrderBy(v => v)), l + "result not sorted by Id");
        AssertTrue(Ids(stairs.GetAssociatedRailings()) == Ids(rails), l + $"associated railings {Ids(stairs.GetAssociatedRailings())} != result {Ids(rails)}");
        AssertTrue(DocRailings(doc) == expected, l + $"{DocRailings(doc)} railings in the document, expected {expected} (orphans or missing)");
        AssertTrue(rails.All(r => StairsRailingSource.TryRead(r, out var p, out var n) && p == pos.ToString() && n == expected), l + "marker (position/count) missing or wrong");
        AssertTrue(StairsRailingFactory.Existing(doc, stairs).Select(r => r.Id.Value).SequenceEqual(rails.Select(r => r.Id.Value)), l + "Existing differs from the result");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Build_BothSides(Document doc)
    {
        var s = BuildTestStair(doc);
        AssertTrue(s.GetAssociatedRailings().Count == 2 && DocRailings(doc) == 2, "fixture: a new stair should come with 2 default railings");
        var defaults = Ids(s.GetAssociatedRailings());
        var type = RailingTypeNamed(doc, "900mm");
        var rails = StairsRailingFactory.Build(doc, s, type.Id, RailingPlacementPosition.Treads);
        AssertSet(doc, s, rails, type.Id, RailingPlacementPosition.Treads);
        AssertTrue(Ids(rails) != defaults && s.GetAssociatedRailings().All(id => !defaults.Split(',').Contains(id.Value.ToString())), "Revit's default railings are still there");
        // both sides: one railing on each side of the 1000 mm wide run, each spanning the run length
        var mids = rails.Select(r => { var bb = r.get_BoundingBox(null); return (bb.Min.Y + bb.Max.Y) / 2 * MmPerFoot; }).OrderBy(v => v).ToList();
        AssertTrue(mids[0] < -300 && mids[1] > 300, $"railings are not on both sides: Y centres {mids[0]:0}, {mids[1]:0}");
        var box = Box(rails);
        AssertNear(3750, box.MaxX - box.MinX, 50, "railing span along the run");
        AssertTrue(box.MaxZ > 3000, $"railing top {box.MaxZ:0} mm should be above the top level (3000)");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Build_Stringer_BothSides(Document doc)
    {
        var s = BuildTestStair(doc);
        var type = RailingTypeNamed(doc, "900mm");
        var rails = StairsRailingFactory.Build(doc, s, type.Id, RailingPlacementPosition.Stringer);
        AssertSet(doc, s, rails, type.Id, RailingPlacementPosition.Stringer);
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Build_ArcStair_BothSides(Document doc)
    {
        var s = BuildTestStair(doc, new[] { StairArc(0, 0, 2500, 10, 90) });
        var type = RailingTypeNamed(doc, "900mm");
        var rails = StairsRailingFactory.Build(doc, s, type.Id, RailingPlacementPosition.Treads);
        AssertSet(doc, s, rails, type.Id, RailingPlacementPosition.Treads);
        AssertTrue(rails.All(r => r.GetPath().Count > 0), "arc railing has no path");
        var stairBox = Box(s.GetStairsRuns().Select(id => doc.GetElement(id)));
        var railBox = Box(rails);
        AssertTrue(railBox.MaxX - railBox.MinX > 1500 && railBox.MaxY - railBox.MinY > 1500, $"railings do not follow the arc: {railBox.MaxX - railBox.MinX:0} x {railBox.MaxY - railBox.MinY:0} mm");
        AssertTrue(railBox.MinX >= stairBox.MinX - 100 && railBox.MaxX <= stairBox.MaxX + 100, "arc railings leave the stair footprint in X");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Build_LandingStair_CoversLandings(Document doc)
    {
        var s = BuildTestStair(doc, new[] { StairLine(0, 0, 7000, 0) }, new[] { 6 });
        AssertTrue(s.GetStairsLandings().Count == 1, "fixture: landing stair needs 1 landing");
        var type = RailingTypeNamed(doc, "900mm");
        var rails = StairsRailingFactory.Build(doc, s, type.Id, RailingPlacementPosition.Treads);
        AssertSet(doc, s, rails, type.Id, RailingPlacementPosition.Treads);   // measured (Task 7 spike): one Create call gives 2 railings, also with a landing
        var landing = Box(s.GetStairsLandings().Select(id => doc.GetElement(id)));
        var box = Box(rails);
        const double tol = 100;
        AssertTrue(box.MinX <= landing.MinX + tol && box.MaxX >= landing.MaxX - tol, $"railings X {box.MinX:0}..{box.MaxX:0} do not span the landing X {landing.MinX:0}..{landing.MaxX:0}");
        AssertTrue(box.MinY <= landing.MinY + tol && box.MaxY >= landing.MaxY - tol, $"railings Y {box.MinY:0}..{box.MaxY:0} do not span the landing Y {landing.MinY:0}..{landing.MaxY:0}");
        AssertTrue(box.MaxZ > landing.MaxZ, "railings are not above the landing");
        var runs = Box(s.GetStairsRuns().Select(id => doc.GetElement(id)));
        AssertTrue(box.MaxX - box.MinX >= runs.MaxX - runs.MinX - tol, "railings do not span the whole stair length");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Update_NoChange_SameIds(Document doc)
    {
        var s = BuildTestStair(doc);
        PinStairs(doc, s);   // the GH component pins its stairs: railings must be creatable on a pinned stair
        var type = RailingTypeNamed(doc, "900mm");
        var defaults = Ids(s.GetAssociatedRailings());
        AssertTrue(!StairsRailingFactory.IsUpToDate(doc, s, type.Id, RailingPlacementPosition.Treads), "Revit's unmarked defaults must not count as up to date");
        var first = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Treads);   // takes over Revit's defaults
        AssertTrue(StairsRailingFactory.IsUpToDate(doc, s, type.Id, RailingPlacementPosition.Treads), "not up to date after Update");
        AssertTrue(!StairsRailingFactory.IsUpToDate(doc, s, type.Id, RailingPlacementPosition.Stringer), "another position must not be up to date");
        AssertSet(doc, s, first, type.Id, RailingPlacementPosition.Treads, label: "first update");
        AssertTrue(Ids(first) != defaults, "the default railings were not replaced");
        AssertTrue(defaults.Split(',').All(v => doc.GetElement(new ElementId(long.Parse(v))) is null), "a default railing is still in the document");
        var all = new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
        var second = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Treads);
        AssertTrue(Ids(second) == Ids(first), $"ids changed on a no-op update: {Ids(first)} -> {Ids(second)}");
        AssertSet(doc, s, second, type.Id, RailingPlacementPosition.Treads, label: "second update");
        AssertTrue(new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount() == all, "element count changed on a no-op update");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Update_TypeChange_SameIds_OrNew(Document doc)
    {
        var s = BuildTestStair(doc);
        PinStairs(doc, s);
        var t900 = RailingTypeNamed(doc, "900mm");
        var t1100 = RailingTypeNamed(doc, "1100mm");
        var first = StairsRailingFactory.Update(doc, s, t900.Id, RailingPlacementPosition.Treads);
        var before = Ids(first);
        var second = StairsRailingFactory.Update(doc, s, t1100.Id, RailingPlacementPosition.Treads);
        AssertSet(doc, s, second, t1100.Id, RailingPlacementPosition.Treads, label: "after type change");
        // Measured: ChangeTypeId keeps the ids (retype in place); the test insists on it so a Revit change is noticed.
        AssertTrue(Ids(second) == before, $"type change gave new ids: {before} -> {Ids(second)}");
        var back = StairsRailingFactory.Update(doc, s, t900.Id, RailingPlacementPosition.Treads);
        AssertSet(doc, s, back, t900.Id, RailingPlacementPosition.Treads, label: "back to the first type");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Update_PositionChange_Recreates(Document doc)
    {
        var s = BuildTestStair(doc);
        var type = RailingTypeNamed(doc, "900mm");
        var treads = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Treads);
        var oldIds = treads.Select(r => r.Id).ToList();
        var treadsBox = Box(treads);
        var stringer = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Stringer);
        AssertSet(doc, s, stringer, type.Id, RailingPlacementPosition.Stringer, label: "stringer");
        AssertTrue(oldIds.All(id => doc.GetElement(id) is null), "the Treads railings are still in the document");
        var stringerBox = Box(stringer);
        AssertTrue(Math.Abs(stringerBox.MinZ - treadsBox.MinZ) > 20, $"geometry did not change with the position (Z min {treadsBox.MinZ:0} vs {stringerBox.MinZ:0})");
        var again = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Stringer);
        AssertTrue(Ids(again) == Ids(stringer), "same position update changed the ids");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Update_MissingRailing_Recreates(Document doc)
    {
        var s = BuildTestStair(doc);
        var type = RailingTypeNamed(doc, "900mm");
        var first = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Treads);
        using (var t = new Transaction(doc, "delete one railing"))
        {
            t.Start();
            doc.Delete(first[0].Id);
            t.Commit();
        }
        AssertTrue(DocRailings(doc) <= 1, "fixture: deleting one railing should leave at most one (or none)");
        var again = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Treads);
        AssertSet(doc, s, again, type.Id, RailingPlacementPosition.Treads, label: "after one railing was deleted");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Update_StairEditedInPlace_KeepsRailingIds(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = StairSpec(doc, b, top, new[] { StairLine(0, 0, 4000, 0) }, widthMm: 1000) with { Signature = "a" };
        var built = StairsFactory.Build(doc, spec);
        StairsFactory.Pin(doc, built.StairsId);
        var s = (Stairs)doc.GetElement(built.StairsId);
        var type = RailingTypeNamed(doc, "900mm");
        var first = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Treads);
        var u = StairsFactory.Update(doc, s, StairSpec(doc, b, top, new[] { StairLine(0, 0, 4000, 0) }, widthMm: 1400) with { Signature = "c" });
        AssertTrue(StairsFactory.LastUpdatePath == "in-place" && u.StairsId == s.Id, "stair update was not in place: " + StairsFactory.LastUpdatePath);
        s = (Stairs)doc.GetElement(u.StairsId);
        var second = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Treads);
        AssertTrue(Ids(second) == Ids(first), $"railing ids changed after an in-place stair edit: {Ids(first)} -> {Ids(second)}");
        AssertSet(doc, s, second, type.Id, RailingPlacementPosition.Treads, label: "after in-place edit");
        var box = Box(second);
        AssertTrue(box.MaxY - box.MinY > 1300, $"railings did not follow the wider stair ({box.MaxY - box.MinY:0} mm across)");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Update_StairRebuilt_RecreatesRailings(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var b2 = MakeLevels(doc, baseMm: 1000, heightMm: 2000).Base;
        var line = new[] { StairLine(0, 0, 9000, 0) };
        var built = StairsFactory.Build(doc, StairSpec(doc, b, top, line) with { Signature = "a" });
        StairsFactory.Pin(doc, built.StairsId);
        var type = RailingTypeNamed(doc, "900mm");
        var first = StairsRailingFactory.Update(doc, (Stairs)doc.GetElement(built.StairsId), type.Id, RailingPlacementPosition.Treads);
        var oldRails = first.Select(r => r.Id).ToList();
        // a base level change rebuilds the stair (new id; the old stair and its railings are deleted; the new one comes with Revit's defaults)
        var u = StairsFactory.Update(doc, (Stairs)doc.GetElement(built.StairsId), StairSpec(doc, b2, top, line) with { Signature = "c" });
        AssertTrue(StairsFactory.LastUpdatePath == "rebuild" && u.StairsId != built.StairsId, "fixture: expected a rebuilt stair, path " + StairsFactory.LastUpdatePath);
        var s = (Stairs)doc.GetElement(u.StairsId);
        AssertTrue(oldRails.All(id => doc.GetElement(id) is null), "the old stair's railings survived the rebuild");
        AssertTrue(s.GetAssociatedRailings().Count == 2 && DocRailings(doc) == 2, "fixture: the rebuilt stair should have its 2 default railings");
        var second = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Treads);
        AssertSet(doc, s, second, type.Id, RailingPlacementPosition.Treads, label: "after rebuild");
        AssertTrue(second.All(r => !oldRails.Contains(r.Id)), "an old railing id came back");
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Update_InsideOpenTransaction_UsesSubTransaction(Document doc)
    {
        var s = BuildTestStair(doc);
        var type = RailingTypeNamed(doc, "900mm");
        var t1100 = RailingTypeNamed(doc, "1100mm");
        using var t = new Transaction(doc, "outer");
        t.Start();
        var rails = StairsRailingFactory.Update(doc, s, type.Id, RailingPlacementPosition.Treads);
        AssertTrue(doc.IsModifiable && t.GetStatus() == TransactionStatus.Started, "the outer transaction was ended by the factory");
        AssertSet(doc, s, rails, type.Id, RailingPlacementPosition.Treads, label: "inside transaction");
        var retyped = StairsRailingFactory.Update(doc, s, t1100.Id, RailingPlacementPosition.Treads);
        AssertSet(doc, s, retyped, t1100.Id, RailingPlacementPosition.Treads, label: "retype inside transaction");
        // a failing call must roll back only its own work and leave the outer transaction usable
        var threw = false;
        try { StairsRailingFactory.Update(doc, s, t1100.Id, RailingPlacementPosition.Undefined); }
        catch (ArgumentException) { threw = true; }
        AssertTrue(threw && t.GetStatus() == TransactionStatus.Started, "bad input must throw ArgumentException and keep the outer transaction");
        AssertTrue(DocRailings(doc) == 2, "railing count changed by the rejected call");
        t.RollBack();
    }

    [LiveTest(NoTransaction = true)]
    public static void Rail_Build_RejectsNonStairs(Document doc)
    {
        var s = BuildTestStair(doc);
        var type = RailingTypeNamed(doc, "900mm");
        ElementId wallId;
        using (var t = new Transaction(doc, "wall"))
        {
            t.Start();
            var level = AnyLevel(doc);
            wallId = Wall.Create(doc, Autodesk.Revit.DB.Line.CreateBound(new XYZ(0, 20, 0), new XYZ(10, 20, 0)), level.Id, false).Id;
            t.Commit();
        }
        var before = DocRailings(doc);
        void Rejects(Action a, string what, bool exactArgument = true)
        {
            Exception? ex = null;
            try { a(); } catch (Exception e) { ex = e; }
            AssertTrue(ex is ArgumentException, what + ": expected ArgumentException, got " + (ex?.GetType().Name ?? "nothing"));
            if (exactArgument) AssertTrue(ex!.GetType() == typeof(ArgumentException) || ex is ArgumentNullException, what + ": " + ex!.GetType().Name);
        }
        Rejects(() => StairsRailingFactory.Build(doc, wallId, type.Id, RailingPlacementPosition.Treads), "wall id (Build)");
        Rejects(() => StairsRailingFactory.Update(doc, wallId, type.Id, RailingPlacementPosition.Treads), "wall id (Update)");
        Rejects(() => StairsRailingFactory.Build(doc, ElementId.InvalidElementId, type.Id, RailingPlacementPosition.Treads), "invalid id");
        Rejects(() => StairsRailingFactory.Build(doc, (Stairs)null!, type.Id, RailingPlacementPosition.Treads), "null stairs");
        Rejects(() => StairsRailingFactory.Build(doc, s, wallId, RailingPlacementPosition.Treads), "wall as railing type");
        Rejects(() => StairsRailingFactory.Update(doc, s, ElementId.InvalidElementId, RailingPlacementPosition.Treads), "invalid railing type");
        Rejects(() => StairsRailingFactory.Build(doc, s, type.Id, RailingPlacementPosition.Undefined), "Undefined position");
        AssertTrue(DocRailings(doc) == before && s.GetAssociatedRailings().Count == before, "a rejected call changed the railings");
        AssertTrue(!doc.IsModifiable, "document left modifiable");
    }
}
