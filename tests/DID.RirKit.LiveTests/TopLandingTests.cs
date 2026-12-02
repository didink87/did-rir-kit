using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.Core;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>Top landing (sketched StairsLanding at the top level, joined to the last run). Run with LiveRunner.RunAllNoTransaction.</summary>
public static class TopLandingTests
{
    private const double MmPerFt = 304.8;

    /// <summary>A 1000 mm wide rectangle directly past the end of a straight run along +X that starts at (0,0).</summary>
    private static (StairsSpec Spec, double EndXFt) SpecWithLanding(Document doc, Level b, Level top, double baseOffsetMm = 0)
    {
        var type = ComponentType(doc);
        var risers = StairPlanner.TotalRisers(top.ProjectElevation - b.ProjectElevation, type.MaxRiserHeight);
        var endX = (risers - 1) * type.MinTreadDepth;
        var depth = Ft(1000);
        var half = Ft(500);
        var corners = new[]
        {
            new Vec3(endX, -half, 0), new Vec3(endX + depth, -half, 0), new Vec3(endX + depth, half, 0), new Vec3(endX, half, 0),
        };
        var spec = StairSpec(doc, b, top, new[] { StairLine(0, 0, 8000, 0) }) with { TopLanding = corners };
        return (spec, endX);
    }

    [LiveTest(NoTransaction = true)]
    public static void Build_TopLanding_JoinsLastRunAtTopLevel(Document doc)
    {
        var (b, top) = MakeLevels(doc, baseMm: 500);
        var (spec, endX) = SpecWithLanding(doc, b, top);
        var r = StairsFactory.Build(doc, spec);
        var stairs = (Stairs)doc.GetElement(r.StairsId);
        AssertTrue(r.RunIds.Count == 1, $"runs {r.RunIds.Count}");
        AssertTrue(r.LandingIds.Count == 1 && stairs.GetStairsLandings().Count == 1, $"landings {r.LandingIds.Count}");
        AssertTrue(r.Message.Length == 0, "unexpected message: " + r.Message);
        var landing = (StairsLanding)doc.GetElement(r.LandingIds[0]);
        AssertTrue(!landing.IsAutomaticLanding, "the top landing must be a sketched landing");
        var bb = landing.get_BoundingBox(null);
        AssertNear(top.ProjectElevation * MmPerFt, bb.Max.Z * MmPerFt, 2, "landing surface vs top level elevation");
        AssertNear(endX * MmPerFt, bb.Min.X * MmPerFt, 2, "landing starts where the run ends");
        AssertNear((endX + Ft(1000)) * MmPerFt, bb.Max.X * MmPerFt, 2, "landing far edge");
        AssertNear(-500, bb.Min.Y * MmPerFt, 2, "landing min Y");
        AssertNear(500, bb.Max.Y * MmPerFt, 2, "landing max Y");
        var run = (StairsRun)doc.GetElement(r.RunIds[0]);
        AssertNear((top.ProjectElevation - b.ProjectElevation) * MmPerFt, run.TopElevation * MmPerFt, 1, "run top elevation (relative) is unchanged by the landing");
        AssertTrue(StairsSource.TryRead(stairs, out var sig) && sig == "test-sig", "signature not stored");
    }

    [LiveTest(NoTransaction = true)]
    public static void Update_AddTopLanding_InPlace_KeepsStairs(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var plain = StairSpec(doc, b, top, new[] { StairLine(0, 0, 8000, 0) });
        var built = StairsFactory.Build(doc, plain);
        StairsFactory.Pin(doc, built.StairsId);
        var stairs = (Stairs)doc.GetElement(built.StairsId);
        AssertTrue(built.LandingIds.Count == 0, "no landing yet");

        var (withLanding, _) = SpecWithLanding(doc, b, top);
        var r = StairsFactory.Update(doc, stairs, withLanding with { Signature = "test-sig-2" });
        AssertTrue(StairsFactory.LastUpdatePath == "in-place", "path " + StairsFactory.LastUpdatePath);
        AssertTrue(r.StairsId == built.StairsId, "the stairs keeps its ElementId");
        AssertTrue(r.LandingIds.Count == 1 && ((Stairs)doc.GetElement(r.StairsId)).GetStairsLandings().Count == 1, "one landing after the update");

        // And removing it again.
        var r2 = StairsFactory.Update(doc, (Stairs)doc.GetElement(r.StairsId), plain with { Signature = "test-sig-3" });
        AssertTrue(r2.LandingIds.Count == 0 && ((Stairs)doc.GetElement(r2.StairsId)).GetStairsLandings().Count == 0, "no landing after removing it");
    }

    [LiveTest(NoTransaction = true)]
    public static void Validate_TopLandingWithTwoCorners_Throws(Document doc)
    {
        var (b, top) = MakeLevels(doc);
        var spec = StairSpec(doc, b, top, new[] { StairLine(0, 0, 8000, 0) }) with { TopLanding = new[] { new Vec3(0, 0, 0), new Vec3(1, 0, 0) } };
        try { StairsFactory.Validate(doc, spec); }
        catch (ArgumentException) { return; }
        AssertTrue(false, "two corners must be refused");
    }
}
