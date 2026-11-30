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
    private const double BaseMm = 0;

    private static double Ft(double mm) => mm / MmPerFt;

    private static (Level Base, Level Top) MakeLevels(Document doc, double baseMm = BaseMm, double heightMm = LevelHeightMm)
    {
        using var t = new Transaction(doc, "test levels");
        t.Start();
        var b = Level.Create(doc, Ft(baseMm));
        var top = Level.Create(doc, Ft(baseMm + heightMm));
        t.Commit();
        return (b, top);
    }

    private static StairsType ComponentType(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(StairsType)).Cast<StairsType>()
            .Where(t => t.ConstructionMethod == StairsConstructionMethod.Assembled)
            .OrderBy(t => t.Id.Value).FirstOrDefault()
        ?? throw new LiveAssertException("fixture: no by-component stairs type");

    private static StairRunInput Line(double x1, double y1, double x2, double y2, double z2Mm = 0) =>
        new(RunKind.Line, new Vec3(Ft(x1), Ft(y1), 0), new Vec3(Ft(x2), Ft(y2), Ft(z2Mm)), Vec3.Zero, 0, 0);

    private static StairRunInput Arc(double cx, double cy, double radiusMm, double startDeg, double sweepDeg)
    {
        var a0 = startDeg * Math.PI / 180;
        var a1 = (startDeg + sweepDeg) * Math.PI / 180;
        return new StairRunInput(RunKind.Arc,
            new Vec3(Ft(cx + radiusMm * Math.Cos(a0)), Ft(cy + radiusMm * Math.Sin(a0)), 0),
            new Vec3(Ft(cx + radiusMm * Math.Cos(a1)), Ft(cy + radiusMm * Math.Sin(a1)), 0),
            new Vec3(Ft(cx), Ft(cy), 0), Ft(radiusMm), sweepDeg * Math.PI / 180);
    }

    private static StairsSpec Spec(Document doc, Level b, Level top, IReadOnlyList<StairRunInput> runs,
        IReadOnlyList<int>? landingSteps = null, double widthMm = 1000, double landingMm = 1000) =>
        new(b.Id, top.Id, ComponentType(doc).Id, Ft(widthMm), runs, landingSteps ?? new int[0], Ft(landingMm),
            StairsRunJustification.Center, "test-sig");

    private static int StairsCount(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(Stairs)).GetElementCount();

    private static int ExpectedRisers(Document doc) =>
        (int)Math.Ceiling(LevelHeightMm / (ComponentType(doc).MaxRiserHeight * MmPerFt) - 1e-9);

    /// <summary>Checks risers, run elevations (relative to the base level), the bounding box Z against the level elevations and the stored signature.
    /// <paramref name="expectMessage"/> false: the message must be empty (deleted warnings must not hide problems).</summary>
    private static void AssertReachesTop(Document doc, StairsResult r, Level b, Level top, bool expectMessage = false, double belowMm = 2)
    {
        var stairs = (Stairs)doc.GetElement(r.StairsId);
        var rise = top.Elevation - b.Elevation;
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
        AssertNear(top.Elevation * MmPerFt, maxZ * MmPerFt, 2, "highest point of the runs vs top level elevation");
        // Straight runs end exactly at the base level; a spiral run's bounding box reaches ~448 mm lower (measured: soffit/supports of the curved run), never above it.
        var minMm = (minZ - b.Elevation) * MmPerFt;
        AssertTrue(minMm <= 2 && minMm >= -belowMm, $"lowest point of the runs is {minMm:0.#} mm from the base level elevation (allowed {-belowMm}..2)");

        var sig = StairsSource.TryRead(stairs, out var s);
        AssertTrue(sig && s == "test-sig", "signature not stored");
        if (!expectMessage) AssertTrue(r.Message.Length == 0, "unexpected message on a happy path: '" + r.Message + "'");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_StraightRun_ReachesTopLevel(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = Spec(doc, b, top, new[] { Line(0, 0, 4000, 0) });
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
            var r = StairsFactory.Build(doc, Spec(doc, b, top, new[] { Arc(0, 0, 2500, 10, sweep) }));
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
            var r = StairsFactory.Build(doc, Spec(doc, b, top, new[] { Arc(0, 0, 1000, 0, sweep) }));
            AssertTrue(r.RunIds.Count == 1, $"sweep {sweep}: expected 1 run, got {r.RunIds.Count}");
            AssertReachesTop(doc, r, b, top, belowMm: 500);
        }
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_StraightLandingStraight(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        // Two collinear 3 m lines with a landing-depth (1 m) gap between them.
        var r = StairsFactory.Build(doc, Spec(doc, b, top, new[] { Line(0, 0, 3000, 0), Line(4000, 0, 7000, 0) }));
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
        var r = StairsFactory.Build(doc, Spec(doc, b, top, new[] { Line(0, 0, 7000, 0) }, new[] { 6 }));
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
            var r = StairsFactory.Build(doc, Spec(doc, b, top, new[] { Line(0, 0, 7000, 0) }, new[] { 6 }));
            AssertTrue(r.RunIds.Count == 2 && r.LandingIds.Count == 1, $"base {baseMm}: expected 2 runs and 1 landing");
            AssertTrue(((StairsRun)doc.GetElement(r.RunIds[0])).ActualRisersNumber == 6, $"base {baseMm}: first run risers");
            AssertReachesTop(doc, r, b, top);
            var single = StairsFactory.Build(doc, Spec(doc, b, top, new[] { Line(0, 20000, 4000, 20000) }));
            AssertReachesTop(doc, single, b, top);
        }
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_SlopedCurve_UsesPlanProjection(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var r = StairsFactory.Build(doc, Spec(doc, b, top, new[] { Line(0, 0, 4000, 0, z2Mm: 1000) }));
        AssertTrue(r.Message.Contains("projected"), "message should mention the plan projection: '" + r.Message + "'");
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
        var ok = new[] { Line(0, 0, 4000, 0) };
        AssertRejects(doc, Spec(doc, b, top, ok, widthMm: 0), "width 0");
        AssertRejects(doc, Spec(doc, b, top, ok, widthMm: -1), "width -1");
        AssertRejects(doc, Spec(doc, b, top, new[] { Line(0, 0, 0, 0) }), "zero-length line");
        AssertRejects(doc, Spec(doc, b, top, new[] { Arc(0, 0, 2000, 0, 360) }), "360 degree arc");
        AssertRejects(doc, Spec(doc, b, top, new StairRunInput[0]), "empty runs");
        AssertRejects(doc, Spec(doc, b, top, ok, landingMm: -5), "negative landing depth");
        AssertRejects(doc, Spec(doc, b, top, ok, new[] { 99 }), "landing step out of range");
        AssertRejects(doc, Spec(doc, b, top, ok, new[] { 1 }), "landing after step 1 (one-riser piece)");
        AssertRejects(doc, Spec(doc, b, top, new[] { Line(0, 0, 1000, 0) }), "curve too short for the risers");
        AssertRejects(doc, Spec(doc, b, top, new[] { new StairRunInput(RunKind.Line, new Vec3(double.NaN, 0, 0), new Vec3(1, 0, 0), Vec3.Zero, 0, 0) }), "NaN point");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_RejectsTopBelowBase(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = Spec(doc, b, top, new[] { Line(0, 0, 4000, 0) }) with { BaseLevelId = top.Id, TopLevelId = b.Id };
        AssertRejects(doc, spec, "top below base");
        AssertRejects(doc, spec with { BaseLevelId = b.Id, TopLevelId = b.Id }, "top equals base");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_RejectsNonComponentType(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var ok = new[] { Line(0, 0, 4000, 0) };
        var mono = new FilteredElementCollector(doc).OfClass(typeof(StairsType)).Cast<StairsType>()
            .FirstOrDefault(t => t.ConstructionMethod != StairsConstructionMethod.Assembled);
        if (mono is not null) AssertRejects(doc, Spec(doc, b, top, ok) with { TypeId = mono.Id }, "monolithic type");
        AssertRejects(doc, Spec(doc, b, top, ok) with { TypeId = b.Id }, "foreign type id (a Level)");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_FailureLeavesNothing(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = Spec(doc, b, top, new[] { Line(0, 0, 7000, 0) }, new[] { 6 });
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
                new XYZ(0, 0, b.Elevation), new XYZ(Ft(4500), 0, b.Elevation)));
        StairsResult r;
        try { r = StairsFactory.Build(doc, Spec(doc, b, top, new[] { Line(0, 0, 6000, 0) })); }
        finally { StairsFactory.AfterRunsHook = null; }
        AssertTrue(r.Message.Length > 0, "expected the warning text in Message");
        AssertTrue(!doc.IsModifiable, "document is still modifiable");
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_RefusesWhenTransactionOpen(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = Spec(doc, b, top, new[] { Line(0, 0, 4000, 0) });
        using var t = new Transaction(doc, "open");
        t.Start();
        var threw = false;
        try { StairsFactory.Build(doc, spec); }
        catch (InvalidOperationException) { threw = true; }
        finally { t.RollBack(); }
        AssertTrue(threw, "Build should refuse when a transaction is open");
        AssertTrue(StairsCount(doc) == 0, "Stairs left behind");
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
