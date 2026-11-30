using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.Core;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>StairsFactory.Build against a live document. Run with LiveRunner.RunAllNoTransaction (see tests/live/README.md).</summary>
public static class StairsTests
{
    private const double MmPerFt = 304.8;
    private const double LevelHeightMm = 3000;

    private static int StairsCount(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(Stairs)).GetElementCount();

    private static int ExpectedRisers(Document doc) =>
        (int)Math.Ceiling(LevelHeightMm / (ComponentType(doc).MaxRiserHeight * MmPerFt) - 1e-9);

    /// <summary>Checks risers, run elevations (relative to the base level), the bounding box Z against the level elevations and the stored signature.
    /// <paramref name="expectMessage"/> false: the message must be empty (deleted warnings must not hide problems).</summary>
    private static void AssertReachesTop(Document doc, StairsResult r, Level b, Level top, bool expectMessage = false, double belowMm = 2)
    {
        var stairs = (Stairs)doc.GetElement(r.StairsId);
        var rise = top.ProjectElevation - b.ProjectElevation;
        var n = ExpectedRisers(doc);
        AssertTrue(r.Risers == n, $"risers {r.Risers}, expected ceil(height / max riser) = {n}");
        var sumRuns = r.RunIds.Sum(id => ((StairsRun)doc.GetElement(id)).ActualRisersNumber);
        AssertTrue(sumRuns == n, $"sum of run risers {sumRuns}, expected {n}");
        AssertNear(LevelHeightMm, rise * MmPerFt, 0.001, "fixture level height");
        AssertNear(LevelHeightMm, stairs.Height * MmPerFt, 1, "stair height");

        // Run elevations are relative to the base level: run k starts at (risers before it) * riser height; the last run ends at the level height.
        var h = rise / n;
        var before = 0;
        double minZ = double.MaxValue, maxZ = double.MinValue;
        foreach (var id in r.RunIds)
        {
            var run = (StairsRun)doc.GetElement(id);
            AssertTrue(run.IsValidObject, "run is not valid");
            AssertNear(before * h * MmPerFt, run.BaseElevation * MmPerFt, 1, $"run base elevation (risers before {before})");
            before += run.ActualRisersNumber;
            AssertNear(before * h * MmPerFt, run.TopElevation * MmPerFt, 1, "run top elevation");
            var bb = run.get_BoundingBox(null);
            minZ = Math.Min(minZ, bb.Min.Z); maxZ = Math.Max(maxZ, bb.Max.Z);
        }
        AssertNear(top.ProjectElevation * MmPerFt, maxZ * MmPerFt, 2, "highest point of the runs vs top level elevation");
        // Straight runs end exactly at the base level; a spiral run's bounding box reaches ~448 mm lower (measured: soffit/supports of the curved run), never above it.
        var minMm = (minZ - b.ProjectElevation) * MmPerFt;
        AssertTrue(minMm <= 2 && minMm >= -belowMm, $"lowest point of the runs is {minMm:0.#} mm from the base level elevation (allowed {-belowMm}..2)");

        var sig = StairsSource.TryRead(stairs, out var s);
        AssertTrue(sig && s == "test-sig", "signature not stored");
        if (!expectMessage) AssertTrue(r.Message.Length == 0, "unexpected message on a happy path: '" + r.Message + "'");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_StraightRun_ReachesTopLevel(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = StairSpec(doc, b, top, new[] { StairLine(0, 0, 4000, 0) });
        var r = StairsFactory.Build(doc, spec);
        AssertTrue(r.RunIds.Count == 1, $"expected 1 run, got {r.RunIds.Count}");
        AssertTrue(r.LandingIds.Count == 0, "no landing expected");
        AssertTrue(((Stairs)doc.GetElement(r.StairsId)).GetStairsRuns().Count == 1, "Stairs has not exactly one StairsRun");
        AssertReachesTop(doc, r, b, top);
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_ArcRun_90Degrees(Document doc)
    {
        foreach (var (sweep, baseMm) in new[] { (90.0, 0.0), (-90.0, 0.0), (90.0, 3500.0), (-90.0, 5000.0) })
        {
            var (b, top) = MakeLevels(doc, baseMm: baseMm);
            var r = StairsFactory.Build(doc, StairSpec(doc, b, top, new[] { StairArc(0, 0, 2500, 10, sweep) }));
            AssertTrue(r.RunIds.Count == 1, $"sweep {sweep}: expected 1 run, got {r.RunIds.Count}");
            AssertReachesTop(doc, r, b, top, belowMm: 500);
        }
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_ArcRun_355Degrees(Document doc)
    {
        foreach (var sweep in new[] { 355.0, -355.0 })
        {
            var (b, top) = MakeLevels(doc);
            var r = StairsFactory.Build(doc, StairSpec(doc, b, top, new[] { StairArc(0, 0, 1000, 0, sweep) }));
            AssertTrue(r.RunIds.Count == 1, $"sweep {sweep}: expected 1 run, got {r.RunIds.Count}");
            AssertReachesTop(doc, r, b, top, belowMm: 500);
        }
    }

    /// <summary>Elevation Base offset (Level.Elevation != Level.ProjectElevation): stairs must still land at the absolute Z of the levels.</summary>
    [LiveTest(NoTransaction = true)]
    public static void Build_NonZeroElevationBase(Document doc)
    {
        var cases = new (string Name, Func<StairRunInput[]> Runs, double LandingMm)[]
        {
            ("straight", () => new[] { StairLine(0, 0, 4000, 0) }, 0),
            ("landing", () => new[] { StairLine(0, 0, 3000, 0), StairLine(4000, 0, 7000, 0) }, 0),
            ("arc", () => new[] { StairArc(0, 0, 2500, 10, 90) }, 0),
        };
        foreach (var c in cases)
        {
            var (b, top) = MakeLevels(doc, baseMm: 1500);
            using (var t = new Transaction(doc, "offset elevation base"))
            {
                t.Start();
                var basePoint = BasePoint.GetProjectBasePoint(doc);
                if (basePoint.Pinned) basePoint.Pinned = false;
                ((LevelType)doc.GetElement(b.GetTypeId())).get_Parameter(BuiltInParameter.LEVEL_RELATIVE_BASE_TYPE)?.Set(0); // Project Base Point
                ElementTransformUtils.MoveElement(doc, basePoint.Id, new XYZ(0, 0, Ft(1000)));
                doc.Regenerate();
                t.Commit();
            }
            AssertTrue(Math.Abs(b.ProjectElevation - b.Elevation) * MmPerFt > 500, c.Name + $": fixture did not offset Elevation (offset {(b.ProjectElevation - b.Elevation) * MmPerFt:0.#} mm)");
            var r = StairsFactory.Build(doc, StairSpec(doc, b, top, c.Runs()));
            AssertReachesTop(doc, r, b, top, belowMm: c.Name == "arc" ? 500 : 2);
        }
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_StraightLandingStraight(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        // Two collinear 3 m lines with a landing-depth (1 m) gap between them.
        var r = StairsFactory.Build(doc, StairSpec(doc, b, top, new[] { StairLine(0, 0, 3000, 0), StairLine(4000, 0, 7000, 0) }));
        AssertTrue(r.RunIds.Count == 2, $"expected 2 runs, got {r.RunIds.Count}");
        AssertTrue(r.LandingIds.Count == 1, $"expected 1 landing, got {r.LandingIds.Count}");
        var stairs = (Stairs)doc.GetElement(r.StairsId);
        var sum = r.RunIds.Sum(id => ((StairsRun)doc.GetElement(id)).ActualRisersNumber);
        AssertTrue(sum == stairs.ActualRisersNumber, $"sum of run risers {sum} != Stairs.ActualRisersNumber {stairs.ActualRisersNumber}");
        AssertReachesTop(doc, r, b, top);
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_LandingAfterStep(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var r = StairsFactory.Build(doc, StairSpec(doc, b, top, new[] { StairLine(0, 0, 7000, 0) }, new[] { 6 }));
        AssertTrue(r.RunIds.Count == 2, $"expected 2 runs, got {r.RunIds.Count}");
        AssertTrue(r.LandingIds.Count == 1, $"expected 1 landing, got {r.LandingIds.Count}");
        var first = (StairsRun)doc.GetElement(r.RunIds[0]);
        AssertTrue(first.ActualRisersNumber == 6, $"first run has {first.ActualRisersNumber} risers, expected 6");
        AssertReachesTop(doc, r, b, top);
    }

    /// <summary>Regression: landing stairs on base levels that are not multiples of the riser height (187.5 mm). With run elevations SET after
    /// creation Revit rounded them to a riser grid from project zero (base 5000 gave runs +62.5 mm off and 27 risers); creating each run with its path
    /// at base level + riser offset avoids that. 3750 mm is the case where Stairs.ActualRisersNumber once read 20.</summary>
    [LiveTest(NoTransaction = true)]
    public static void Build_LandingStairs_AtNonGridBaseLevels(Document doc)
    {
        foreach (var baseMm in new[] { 5000.0, 3500.0, 3750.0, 4000.0 })
        {
            var (b, top) = MakeLevels(doc, baseMm: baseMm);
            var r = StairsFactory.Build(doc, StairSpec(doc, b, top, new[] { StairLine(0, 0, 7000, 0) }, new[] { 6 }));
            AssertTrue(r.RunIds.Count == 2 && r.LandingIds.Count == 1, $"base {baseMm}: expected 2 runs and 1 landing");
            AssertTrue(((StairsRun)doc.GetElement(r.RunIds[0])).ActualRisersNumber == 6, $"base {baseMm}: first run risers");
            AssertReachesTop(doc, r, b, top);
            var single = StairsFactory.Build(doc, StairSpec(doc, b, top, new[] { StairLine(0, 20000, 4000, 20000) }));
            AssertReachesTop(doc, single, b, top);
        }
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_SlopedCurve_UsesPlanProjection(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var r = StairsFactory.Build(doc, StairSpec(doc, b, top, new[] { StairLine(0, 0, 4000, 0, z2Mm: 1000) }));
        AssertTrue(r.Message.Contains("projected"), "message should mention the plan projection: '" + r.Message + "'");
        AssertReachesTop(doc, r, b, top, expectMessage: true);
    }

    private static void AssertRejects(Document doc, StairsSpec spec, string what)
    {
        var before = StairsCount(doc);
        var threw = false;
        try { StairsFactory.Build(doc, spec); }
        catch (ArgumentException) { threw = true; }
        AssertTrue(threw, what + ": expected ArgumentException");
        AssertTrue(StairsCount(doc) == before, what + ": Stairs count changed");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_RejectsBadInput(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var ok = new[] { StairLine(0, 0, 4000, 0) };
        AssertRejects(doc, StairSpec(doc, b, top, ok, widthMm: 0), "width 0");
        AssertRejects(doc, StairSpec(doc, b, top, ok, widthMm: -1), "width -1");
        AssertRejects(doc, StairSpec(doc, b, top, new[] { StairLine(0, 0, 0, 0) }), "zero-length line");
        AssertRejects(doc, StairSpec(doc, b, top, new[] { StairArc(0, 0, 2000, 0, 360) }), "360 degree arc");
        AssertRejects(doc, StairSpec(doc, b, top, new[] { StairArc(0, 0, 2000, 0, 359) }), "359 degree arc (limit is 355)");
        AssertRejects(doc, StairSpec(doc, b, top, new StairRunInput[0]), "empty runs");
        AssertRejects(doc, StairSpec(doc, b, top, ok, landingMm: -5), "negative landing depth");
        AssertRejects(doc, StairSpec(doc, b, top, ok, new[] { 99 }), "landing step out of range");
        AssertRejects(doc, StairSpec(doc, b, top, ok, new[] { 1 }), "landing after step 1 (one-riser piece)");
        AssertRejects(doc, StairSpec(doc, b, top, new[] { StairLine(0, 0, 1000, 0) }), "curve too short for the risers");
        AssertRejects(doc, StairSpec(doc, b, top, new[] { new StairRunInput(RunKind.Line, new Vec3(double.NaN, 0, 0), new Vec3(1, 0, 0), Vec3.Zero, 0, 0) }), "NaN point");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_RejectsTopBelowBase(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = StairSpec(doc, b, top, new[] { StairLine(0, 0, 4000, 0) }) with { BaseLevelId = top.Id, TopLevelId = b.Id };
        AssertRejects(doc, spec, "top below base");
        AssertRejects(doc, spec with { BaseLevelId = b.Id, TopLevelId = b.Id }, "top equals base");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_RejectsNonComponentType(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var ok = new[] { StairLine(0, 0, 4000, 0) };
        var mono = new FilteredElementCollector(doc).OfClass(typeof(StairsType)).Cast<StairsType>()
            .FirstOrDefault(t => t.ConstructionMethod != StairsConstructionMethod.Assembled);
        if (mono is not null) AssertRejects(doc, StairSpec(doc, b, top, ok) with { TypeId = mono.Id }, "monolithic type");
        AssertRejects(doc, StairSpec(doc, b, top, ok) with { TypeId = b.Id }, "foreign type id (a Level)");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_FailureLeavesNothing(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = StairSpec(doc, b, top, new[] { StairLine(0, 0, 7000, 0) }, new[] { 6 });
        StairsFactory.AfterRunsHook = (_, _) => throw new InvalidOperationException("forced failure");
        var threw = false;
        try { StairsFactory.Build(doc, spec); }
        catch (InvalidOperationException ex) { threw = ex.Message.Contains("forced failure"); }
        finally { StairsFactory.AfterRunsHook = null; }
        AssertTrue(threw, "expected the forced failure to surface");
        AssertTrue(!doc.IsModifiable, "document is still modifiable (open transaction left behind)");
        AssertTrue(StairsCount(doc) == 0, "Stairs left behind");
        AssertTrue(new FilteredElementCollector(doc).OfClass(typeof(StairsRun)).GetElementCount() == 0, "StairsRun left behind");
        AssertTrue(new FilteredElementCollector(doc).OfClass(typeof(StairsLanding)).GetElementCount() == 0, "StairsLanding left behind");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_WarningDoesNotBlock(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        // After the runs exist, stretch the run so the stair overshoots the top level: Revit raises a warning
        // ("Stair top end exceeds ..." in the spike) that must be deleted by the preprocessor, not shown as a dialog.
        StairsFactory.AfterRunsHook = (d, runs) =>
            StairsRun.SetLocationPathForStraightRun(runs[0], Autodesk.Revit.DB.Line.CreateBound(
                new XYZ(0, 0, b.ProjectElevation), new XYZ(Ft(4500), 0, b.ProjectElevation)));
        StairsResult r;
        try { r = StairsFactory.Build(doc, StairSpec(doc, b, top, new[] { StairLine(0, 0, 6000, 0) })); }
        finally { StairsFactory.AfterRunsHook = null; }
        AssertTrue(r.Message.Length > 0, "expected the warning text in Message");
        AssertTrue(!doc.IsModifiable, "document is still modifiable");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_RefusesWhenTransactionOpen(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = StairSpec(doc, b, top, new[] { StairLine(0, 0, 4000, 0) });
        using var t = new Transaction(doc, "open");
        t.Start();
        var threw = false;
        try { StairsFactory.Build(doc, spec); }
        catch (InvalidOperationException) { threw = true; }
        finally { t.RollBack(); }
        AssertTrue(threw, "Build should refuse when a transaction is open");
        AssertTrue(StairsCount(doc) == 0, "Stairs left behind");
    }

    // ---- Update (Task 5) ----

    private static void Pin(Document doc, ElementId stairsId)
    {
        using var t = new Transaction(doc, "pin");
        t.Start();
        doc.GetElement(stairsId).Pinned = true;
        t.Commit();
    }

    private static int Count<T>(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(T)).GetElementCount();
    private static int Railings(Document doc) => Count<Autodesk.Revit.DB.Architecture.Railing>(doc);

    private static void AssertNoOrphans(Document doc, StairsResult r, int expectedRuns)
    {
        var stairs = (Stairs)doc.GetElement(r.StairsId);
        AssertTrue(stairs.GetStairsRuns().Count == expectedRuns, $"stairs has {stairs.GetStairsRuns().Count} runs, expected {expectedRuns}");
        AssertTrue(Count<StairsRun>(doc) == stairs.GetStairsRuns().Count, $"StairsRun in document {Count<StairsRun>(doc)} != runs of the stairs {stairs.GetStairsRuns().Count}");
        AssertTrue(Count<StairsLanding>(doc) == stairs.GetStairsLandings().Count, "StairsLanding orphan");
        AssertTrue(Count<Stairs>(doc) == 1, $"{Count<Stairs>(doc)} stairs in the document, expected 1");
        AssertTrue(r.RunIds.Count == expectedRuns && r.RunIds.All(id => doc.GetElement(id) is StairsRun), "result run ids are not the live runs");
    }

    private static StairsResult BuildPinned(Document doc, StairsSpec spec)
    {
        var r = StairsFactory.Build(doc, spec);
        Pin(doc, r.StairsId);
        return r;
    }

    private static string Ids(IEnumerable<ElementId> ids) => string.Join(",", ids.Select(i => i.Value).OrderBy(v => v));

    [LiveTest(NoTransaction = true)]
    public static void Update_NoChange_SameIds(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = StairSpec(doc, b, top, new[] { StairLine(0, 0, 7000, 0) }, new[] { 6 });
        var r = BuildPinned(doc, spec);
        var all = new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
        var stairs = (Stairs)doc.GetElement(r.StairsId);
        AssertTrue(StairsFactory.IsUpToDate(stairs, spec), "IsUpToDate should be true right after Build");
        AssertTrue(!StairsFactory.IsUpToDate(stairs, spec with { Signature = "other" }), "IsUpToDate should be false for another signature");
        var u = StairsFactory.Update(doc, stairs, spec);
        AssertTrue(StairsFactory.LastUpdatePath == "none", "path " + StairsFactory.LastUpdatePath);
        AssertTrue(u.StairsId == r.StairsId, "stairs id changed");
        AssertTrue(Ids(u.RunIds) == Ids(r.RunIds), "run ids changed");
        AssertTrue(new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount() == all, "element count changed");
    }

    private static StairsResult UpdateKeepsId(Document doc, StairsSpec first, StairsSpec second, string label, int runs)
    {
        var r = BuildPinned(doc, first);
        var railings = Railings(doc);
        var u = StairsFactory.Update(doc, (Stairs)doc.GetElement(r.StairsId), second);
        AssertTrue(StairsFactory.LastUpdatePath == "in-place", label + ": path " + StairsFactory.LastUpdatePath + " (" + u.Message + ")");
        AssertTrue(u.StairsId == r.StairsId, label + ": stairs id changed");
        AssertNoOrphans(doc, u, runs);
        var stairs = (Stairs)doc.GetElement(u.StairsId);
        AssertTrue(stairs.GetAssociatedRailings().Count == railings && Railings(doc) == railings, label + $": railings {stairs.GetAssociatedRailings().Count}/{Railings(doc)}, expected {railings}");
        AssertTrue(StairsFactory.IsUpToDate(stairs, second), label + ": signature not updated");
        return u;
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_RadiusChange_KeepsStairId(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var a = StairSpec(doc, b, top, new[] { StairArc(0, 0, 2500, 10, 90) }) with { Signature = "a" };
        var c = StairSpec(doc, b, top, new[] { StairArc(0, 0, 3000, 10, 90) }) with { Signature = "c" };
        UpdateKeepsId(doc, a, c, "radius", 1);
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_WidthChange_KeepsStairId(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var a = StairSpec(doc, b, top, new[] { StairLine(0, 0, 4000, 0) }, widthMm: 1000) with { Signature = "a" };
        var c = StairSpec(doc, b, top, new[] { StairLine(0, 0, 4000, 0) }, widthMm: 1400) with { Signature = "c" };
        var u = UpdateKeepsId(doc, a, c, "width", 1);
        AssertNear(1400, ((StairsRun)doc.GetElement(u.RunIds[0])).ActualRunWidth * MmPerFt, 1, "run width after update");
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_LandingStepChange_RunCountCorrect(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var line = new[] { StairLine(0, 0, 7000, 0) };
        var a = StairSpec(doc, b, top, line) with { Signature = "a" };
        var withLanding = StairSpec(doc, b, top, line, new[] { 6 }) with { Signature = "c" };
        var u1 = UpdateKeepsId(doc, a, withLanding, "add landing", 2);   // 1 run -> 2 runs + landing
        AssertTrue(((Stairs)doc.GetElement(u1.StairsId)).GetStairsLandings().Count == 1, "landing count after add");
        var rail0 = Railings(doc);
        var r = StairsFactory.Update(doc, (Stairs)doc.GetElement(u1.StairsId), StairSpec(doc, b, top, line, new[] { 9 }) with { Signature = "d" });   // move landing
        AssertTrue(StairsFactory.LastUpdatePath == "in-place", "move landing: path " + StairsFactory.LastUpdatePath);
        AssertNoOrphans(doc, r, 2);
        AssertTrue(Railings(doc) == rail0, $"railings after landing move {Railings(doc)}, before {rail0}");
        AssertTrue(((StairsRun)doc.GetElement(r.RunIds[0])).ActualRisersNumber == 9, "first run risers after moving landing");
        var r2 = StairsFactory.Update(doc, (Stairs)doc.GetElement(r.StairsId), a with { Signature = "e" });   // remove landing
        AssertTrue(StairsFactory.LastUpdatePath == "in-place", "remove landing: path " + StairsFactory.LastUpdatePath);
        AssertNoOrphans(doc, r2, 1);
        AssertTrue(Railings(doc) == rail0, $"railings after landing removal {Railings(doc)}, before {rail0}");
        AssertTrue(((Stairs)doc.GetElement(r2.StairsId)).GetStairsLandings().Count == 0, "landing left after removal");
        AssertTrue(r2.Risers == ExpectedRisers(doc), "risers after removal " + r2.Risers);
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_TopLevelChange_RiserCountFollows(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var top2 = MakeLevels(doc, baseMm: 0, heightMm: 4500).Top;   // MakeLevels also makes a second base level at 0; unused
        var line = new[] { StairLine(0, 0, 9000, 0) };
        var r = BuildPinned(doc, StairSpec(doc, b, top, line) with { Signature = "a" });
        var oldId = r.StairsId;
        var u = StairsFactory.Update(doc, (Stairs)doc.GetElement(r.StairsId), StairSpec(doc, b, top2, line) with { Signature = "c" });
        var stairs = (Stairs)doc.GetElement(u.StairsId);
        var expect = (int)Math.Ceiling(4500 / (ComponentType(doc).MaxRiserHeight * MmPerFt) - 1e-9);
        AssertTrue(u.Risers == expect && stairs.ActualRisersNumber == expect, $"risers {u.Risers}/{stairs.ActualRisersNumber}, expected {expect} (path {StairsFactory.LastUpdatePath}: {u.Message})");
        AssertNear(4500, stairs.Height * MmPerFt, 1, "stair height");
        AssertNear(4500, stairs.get_Parameter(BuiltInParameter.STAIRS_TOP_LEVEL_PARAM) is { } p ? (doc.GetElement(p.AsElementId()) as Level)!.Elevation * MmPerFt : -1, 0.001, "top level of the stair");
        AssertNoOrphans(doc, u, 1);
        AssertTrue(StairsFactory.LastUpdatePath == "in-place" && u.StairsId == oldId, "top level change not in place: " + StairsFactory.LastUpdatePath + " " + u.Message);
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_TypeChange_NoOrphans(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var baseType = ComponentType(doc);
        ElementId type2;
        using (var t = new Transaction(doc, "dup type")) { t.Start(); type2 = baseType.Duplicate("DID test type 2").Id; t.Commit(); }
        var line = new[] { StairLine(0, 0, 4000, 0) };
        var r = BuildPinned(doc, StairSpec(doc, b, top, line) with { Signature = "a" });
        var railBefore = Railings(doc);
        var u = StairsFactory.Update(doc, (Stairs)doc.GetElement(r.StairsId), StairSpec(doc, b, top, line) with { Signature = "c", TypeId = type2 });
        AssertTrue(Railings(doc) == railBefore, $"railings after type change {Railings(doc)}, before {railBefore}");
        AssertTrue(((Stairs)doc.GetElement(u.StairsId)).GetTypeId() == type2, "type not changed (path " + StairsFactory.LastUpdatePath + ")");
        AssertTrue(StairsFactory.LastUpdatePath == "in-place" && u.StairsId == r.StairsId, "type change not in place: " + StairsFactory.LastUpdatePath + " " + u.Message);
        AssertNoOrphans(doc, u, 1);
        AssertTrue(Railings(doc) == ((Stairs)doc.GetElement(u.StairsId)).GetAssociatedRailings().Count, "railing orphans (path " + StairsFactory.LastUpdatePath + ")");
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_UnpinnedStair_ReturnsExisting(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var line = new[] { StairLine(0, 0, 4000, 0) };
        var r = StairsFactory.Build(doc, StairSpec(doc, b, top, line) with { Signature = "a" });   // Build does not pin
        var all = new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
        var u = StairsFactory.Update(doc, (Stairs)doc.GetElement(r.StairsId), StairSpec(doc, b, top, new[] { StairLine(0, 0, 5000, 0) }) with { Signature = "c" });
        AssertTrue(StairsFactory.LastUpdatePath == "unpinned", "path " + StairsFactory.LastUpdatePath);
        AssertTrue(u.StairsId == r.StairsId, "id changed");
        AssertTrue(Ids(u.RunIds) == Ids(r.RunIds), "runs changed on an unpinned stair");
        AssertTrue(u.Message.Contains("not pinned"), "message: '" + u.Message + "'");
        AssertTrue(new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount() == all, "element count changed on an unpinned stair");
        var s = (Stairs)doc.GetElement(r.StairsId);
        AssertTrue(!StairsFactory.IsUpToDate(s, StairSpec(doc, b, top, line) with { Signature = "c" }), "IsUpToDate must be false");
        AssertTrue(StairsFactory.IsUpToDate(s, StairSpec(doc, b, top, line) with { Signature = "a" }), "signature must be unchanged");
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_BaseLevelChange_Rebuilds(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var b2 = MakeLevels(doc, baseMm: 1000, heightMm: 2000).Base;   // base moves up, top stays (rise 3000 -> 2000)
        var line = new[] { StairLine(0, 0, 9000, 0) };
        var r = BuildPinned(doc, StairSpec(doc, b, top, line) with { Signature = "a" });
        var u = StairsFactory.Update(doc, (Stairs)doc.GetElement(r.StairsId), StairSpec(doc, b2, top, line) with { Signature = "c" });
        // Measured: changing the base level in the edit scope leaves the runs with a stale riser count (17 instead of 11); the post-commit
        // verification catches it and Update takes the rebuild path (new id, pinned like the old one, old stair deleted).
        AssertTrue(StairsFactory.LastUpdatePath == "rebuild" && u.StairsId != r.StairsId && doc.GetElement(r.StairsId) is null, "base change: path " + StairsFactory.LastUpdatePath + " " + u.Message);
        AssertTrue(doc.GetElement(u.StairsId).Pinned, "rebuilt stairs not pinned");
        var stairs = (Stairs)doc.GetElement(u.StairsId);
        var expect = (int)Math.Ceiling(2000 / (ComponentType(doc).MaxRiserHeight * MmPerFt) - 1e-9);
        AssertTrue(u.Risers == expect && stairs.ActualRisersNumber == expect, $"risers {u.Risers}/{stairs.ActualRisersNumber}, expected {expect}");
        AssertTrue(stairs.get_Parameter(BuiltInParameter.STAIRS_BASE_LEVEL_PARAM).AsElementId() == b2.Id, "base level not changed");
        AssertNear(2000, stairs.Height * MmPerFt, 1, "stair height");
        AssertNoOrphans(doc, u, 1);
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_InPlaceFailure_RebuildsPinned(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var line = new[] { StairLine(0, 0, 7000, 0) };
        var r = BuildPinned(doc, StairSpec(doc, b, top, line) with { Signature = "a" });
        var oldId = r.StairsId;
        var railBefore = Railings(doc);
        StairsFactory.AfterUpdateRunsHook = (_, _) => throw new InvalidOperationException("forced in-place failure");
        StairsResult u;
        try { u = StairsFactory.Update(doc, (Stairs)doc.GetElement(oldId), StairSpec(doc, b, top, line, new[] { 6 }) with { Signature = "c" }); }
        finally { StairsFactory.AfterUpdateRunsHook = null; }
        AssertTrue(StairsFactory.LastUpdatePath == "rebuild", "path " + StairsFactory.LastUpdatePath);
        AssertTrue(u.StairsId != oldId && doc.GetElement(oldId) is null, "old stair must be gone, new id expected");
        AssertTrue(u.Message.Contains("pinned"), "message should say the rebuilt stairs was pinned: '" + u.Message + "'");
        AssertTrue(doc.GetElement(u.StairsId).Pinned, "rebuilt stairs is not pinned");
        AssertNoOrphans(doc, u, 2);
        AssertTrue(Railings(doc) == railBefore, $"railings {Railings(doc)}, expected {railBefore} (defaults of the new stair only)");
        AssertTrue(StairsFactory.IsUpToDate((Stairs)doc.GetElement(u.StairsId), StairSpec(doc, b, top, line, new[] { 6 }) with { Signature = "c" }), "signature not stored on the rebuilt stair");
        AssertTrue(!doc.IsModifiable, "document left modifiable");
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_BothPathsFail_OldStairIntact(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var line = new[] { StairLine(0, 0, 7000, 0) };
        var r = BuildPinned(doc, StairSpec(doc, b, top, line, new[] { 6 }) with { Signature = "a" });
        var railBefore = Railings(doc);
        var all = new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
        StairsFactory.AfterUpdateRunsHook = (_, _) => throw new InvalidOperationException("forced in-place failure");
        StairsFactory.AfterRunsHook = (_, _) => throw new InvalidOperationException("forced build failure");
        var threw = false;
        try { StairsFactory.Update(doc, (Stairs)doc.GetElement(r.StairsId), StairSpec(doc, b, top, new[] { StairLine(0, 0, 8000, 0) }) with { Signature = "c" }); }
        catch (InvalidOperationException) { threw = true; }
        finally { StairsFactory.AfterUpdateRunsHook = null; StairsFactory.AfterRunsHook = null; }
        AssertTrue(threw, "Update should surface the failure");
        AssertTrue(!doc.IsModifiable, "document left modifiable");
        var s = doc.GetElement(r.StairsId) as Stairs;
        AssertTrue(s is not null && s.IsValidObject, "old stair is gone");
        AssertTrue(StairsSource.TryRead(s!, out var sig) && sig == "a", "old signature changed: " + sig);
        AssertTrue(Ids(s!.GetStairsRuns()) == Ids(r.RunIds) && s.GetStairsLandings().Count == 1, "old runs/landing changed");
        AssertNoOrphans(doc, new StairsResult(s.Id, r.RunIds, r.LandingIds, 0, ""), 2);
        AssertTrue(Railings(doc) == railBefore, "railings changed");
        AssertTrue(new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount() == all, "element count changed");
        AssertTrue(s.Pinned, "old stair lost its pin");
    }

    [LiveTest(NoTransaction = true)]
    public static void ScopeRunner_RunsWhenIdle(Document doc)
    {
        AssertTrue(StairsScopeRunner.Run(doc, () => 7) == 7, "runner did not return the value");
        using var t = new Transaction(doc, "open");
        t.Start();
        var threw = false;
        try { StairsScopeRunner.Run(doc, () => 7); }
        catch (InvalidOperationException) { threw = true; }
        finally { t.RollBack(); }
        AssertTrue(threw, "runner should throw while a transaction is open");
    }
}
