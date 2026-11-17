using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>SlopedRailingFactory against a live document (lowest level, type "1100mm", 200 mm strip).</summary>
public static class SlopedRailingTests
{
    private const double Mm = 304.8;
    private const double Tol = 20;

    // Points are level-relative; Spec adds the level's elevation to Z.
    private static XYZ P(double x, double y, double z) => new(x / Mm, y / Mm, z / Mm);

    private static SlopedRailingSpec Spec(Document doc, Level level, IReadOnlyList<XYZ> pts, bool closed, string sig = "t") =>
        new(pts.Select(p => new XYZ(p.X, p.Y, p.Z + level.ProjectElevation)).ToList(), closed, 100 / Mm, RailingTypeNamed(doc, "1100mm").Id,
            SlopedRailingFactory.ThinnestFloorTypeId(doc), level.Id, sig);

    // Height of the same railing type created flat.
    private static double FlatHeightMm(Document doc, Level level, string typeName = "1100mm")
    {
        var loop = new CurveLoop();
        loop.Append(Line.CreateBound(new XYZ(50, 50, level.ProjectElevation), new XYZ(50, 60, level.ProjectElevation)));
        var r = Railing.Create(doc, loop, RailingTypeNamed(doc, typeName).Id, level.Id);
        doc.Regenerate();
        var bb = r.get_BoundingBox(null);
        var h = (bb.Max.Z - level.ProjectElevation) * Mm;
        doc.Delete(r.Id);
        return h;
    }

    private static List<XYZ> Quarter(Func<int, double> z, int n = 8)
    {
        var pts = new List<XYZ>();
        for (var i = 0; i <= n; i++)
        {
            var a = Math.PI / 2 * i / n;
            pts.Add(P(3000 * Math.Cos(a), 3000 * Math.Sin(a), z(i)));
        }
        return pts;
    }

    private static (Railing r, Floor h, BoundingBoxXYZ bb) Build(Document doc, SlopedRailingSpec spec)
    {
        var host = SlopedRailingFactory.CreateHost(doc, spec);
        var r = SlopedRailingFactory.CreateRailing(doc, spec, host);
        doc.Regenerate();
        return (r, host, r.get_BoundingBox(null));
    }

    private static double MaxMm(BoundingBoxXYZ bb, Level l) => (bb.Max.Z - l.ProjectElevation) * Mm;
    private static double MinMm(BoundingBoxXYZ bb, Level l) => (bb.Min.Z - l.ProjectElevation) * Mm;

    [LiveTest]
    public static void Sloped_Straight_FollowsRise(Document doc)
    {
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        var spec = Spec(doc, level, new[] { P(0, 0, 0), P(0, 5000, 1000) }, false);
        var (r, host, bb) = Build(doc, spec);
        AssertNear(1000 + h, MaxMm(bb, level), Tol, "max Z");
        AssertTrue(r.HostId == host.Id, "railing host");
    }

    [LiveTest]
    public static void Sloped_Straight_DefaultWidth(Document doc)
    {
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        var spec = Spec(doc, level, new[] { P(0, 0, 0), P(0, 5000, 1000) }, false) with { HalfWidth = 50 / Mm };
        var (r, host, bb) = Build(doc, spec);
        AssertNear(1000 + h, MaxMm(bb, level), Tol, "max Z");
        AssertTrue(r.HostId == host.Id, "railing host");
    }

    [LiveTest]
    public static void Sloped_PolylineArc_FollowsRise(Document doc)
    {
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        var spec = Spec(doc, level, Quarter(i => 1200.0 * i / 8), false);
        var (_, _, bb) = Build(doc, spec);
        AssertNear(1200 + h, MaxMm(bb, level), Tol, "max Z");
    }

    [LiveTest]
    public static void Sloped_UpDown_FollowsPeak(Document doc)
    {
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        var spec = Spec(doc, level, Quarter(i => 1200 * Math.Sin(Math.PI * i / 8)), false);
        var (_, _, bb) = Build(doc, spec);
        AssertNear(1200 + h, MaxMm(bb, level), Tol, "max Z");
    }

    [LiveTest]
    public static void Sloped_Closed_Square(Document doc)
    {
        var pts = new[] { P(0, 0, 0), P(3000, 0, 0), P(3000, 3000, 600), P(0, 3000, 600) };
        ClosedSquareAsserts(doc, pts);
    }

    [LiveTest]
    public static void Sloped_Closed_Clockwise(Document doc)
    {
        var pts = new[] { P(0, 3000, 600), P(3000, 3000, 600), P(3000, 0, 0), P(0, 0, 0) };
        ClosedSquareAsserts(doc, pts);
    }

    private static void ClosedSquareAsserts(Document doc, XYZ[] pts)
    {
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        var spec = Spec(doc, level, pts, true);
        var (r, host, bb) = Build(doc, spec);
        AssertTrue(r.IsValidObject && host.IsValidObject, "railing and host valid");
        AssertNear(600 + h, MaxMm(bb, level), Tol, "max Z");
        AssertNear(0, MinMm(bb, level), Tol, "min Z");
        var verts = host.GetSlabShapeEditor().SlabShapeVertices.Cast<SlabShapeVertex>().ToList();
        AssertTrue(verts.Count == 8, $"host should have 8 shape vertices, had {verts.Count}");
        AssertNear(0, (verts.Min(v => v.Position.Z) - level.ProjectElevation) * Mm, Tol, "host min vertex Z");
        AssertNear(600, (verts.Max(v => v.Position.Z) - level.ProjectElevation) * Mm, Tol, "host max vertex Z");
    }

    [LiveTest]
    public static void Sloped_BelowLevel(Document doc)
    {
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        var spec = Spec(doc, level, new[] { P(0, 0, -500), P(0, 5000, 500) }, false);
        var (_, _, bb) = Build(doc, spec);
        AssertNear(-500, MinMm(bb, level), Tol, "min Z");
        AssertNear(500 + h, MaxMm(bb, level), Tol, "max Z");
    }

    [LiveTest]
    public static void Sloped_ElevationBaseOffset_HostAtPoints(Document doc)
    {
        // Level.Elevation is relative to the Elevation Base; the strip points are internal coordinates.
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        OffsetElevationBase(doc, level, 2500 / Mm);
        var spec = Spec(doc, level, new[] { P(0, 0, 0), P(3000, 0, 0), P(3000, 3000, 600), P(0, 3000, 600) }, true);
        var (r, host, bb) = Build(doc, spec);
        var verts = host.GetSlabShapeEditor().SlabShapeVertices.Cast<SlabShapeVertex>().ToList();
        AssertNear(0, (verts.Min(v => v.Position.Z) - level.ProjectElevation) * Mm, Tol, "host min vertex Z");
        AssertNear(600, (verts.Max(v => v.Position.Z) - level.ProjectElevation) * Mm, Tol, "host max vertex Z");
        AssertNear(0, MinMm(bb, level), Tol, "railing min Z");
        AssertNear(600 + h, MaxMm(bb, level), Tol, "railing max Z");
        AssertTrue(r.HostId == host.Id, "railing host");
    }

    [LiveTest]
    public static void LevelPicker_ElevationBaseOffset(Document doc)
    {
        var level = AnyLevel(doc);
        var upper = Level.Create(doc, level.ProjectElevation + 3000 / Mm);
        upper.ChangeTypeId(level.GetTypeId());
        doc.Regenerate();
        var gap = (upper.ProjectElevation - level.ProjectElevation) * Mm;
        AssertTrue(gap > 2000, $"setup: upper level is {gap:0} mm above the lowest level");
        OffsetElevationBase(doc, level, 2500 / Mm);
        // Below the upper level's real height, but above its Elevation (which dropped by 2500 mm).
        var z = upper.ProjectElevation - 500 / Mm;
        var picked = LevelPicker.AtOrBelow(doc, z);
        AssertTrue(picked is not null && picked.Id != upper.Id && picked.ProjectElevation <= z,
            $"picked '{picked?.Name}' for a point 500 mm below '{upper.Name}'");
        AssertTrue(LevelPicker.AtOrBelow(doc, upper.ProjectElevation + 100 / Mm)?.Id == upper.Id, "point just above the upper level");
        AssertTrue(LevelPicker.AtOrBelow(doc, level.ProjectElevation - 10000 / Mm)?.Id == level.Id, "point below every level picks the lowest");
    }

    [LiveTest]
    public static void Rehost_KeepsRailing_WhenOldHostDeleted(Document doc)
    {
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        var specA = Spec(doc, level, new[] { P(0, 0, 0), P(0, 5000, 1000) }, false);
        var (r, a, _) = Build(doc, specA);
        var specB = Spec(doc, level, new[] { P(2000, 0, 0), P(2000, 5000, 800) }, false);
        var b = SlopedRailingFactory.CreateHost(doc, specB);
        r = SlopedRailingFactory.Rehost(r, specB, b);
        doc.Delete(a.Id);
        doc.Regenerate();
        AssertTrue(r.IsValidObject, "railing survives deleting the old host");
        AssertTrue(r.HostId == b.Id, "railing hosted on B");
        AssertNear(800 + h, MaxMm(r.get_BoundingBox(null), level), Tol, "max Z after rehost");
    }

    [LiveTest]
    public static void Rehost_ChangesLevel(Document doc)
    {
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        var level2 = Level.Create(doc, level.ProjectElevation + 3000 / Mm);
        var specA = Spec(doc, level, new[] { P(0, 0, 0), P(0, 5000, 1000) }, false);
        var (r, _, _) = Build(doc, specA);
        var specB = specA with { LevelId = level2.Id };
        var b = SlopedRailingFactory.CreateHost(doc, specB);
        r = SlopedRailingFactory.Rehost(r, specB, b);
        // The base level parameter reads -1 while hosted; Railing.LevelId carries the real level.
        AssertTrue(r.LevelId == level2.Id, "base level is level 2");
        AssertTrue(r.HostId == b.Id, "railing hosted on new host");
        doc.Regenerate();
        AssertNear(1000 + h, MaxMm(r.get_BoundingBox(null), level), Tol, "max Z after rehost");
    }

    [LiveTest]
    public static void Rehost_ChangesType(Document doc)
    {
        var level = AnyLevel(doc);
        var specA = Spec(doc, level, new[] { P(0, 0, 0), P(0, 5000, 1000) }, false);
        var (r, _, _) = Build(doc, specA);
        var t900 = RailingTypeNamed(doc, "900mm").Id;
        var specB = specA with { RailingTypeId = t900 };
        var b = SlopedRailingFactory.CreateHost(doc, specB);
        r = SlopedRailingFactory.Rehost(r, specB, b);
        AssertTrue(r.IsValidObject, "returned railing valid");
        AssertTrue(r.GetTypeId() == t900, "type is 900mm");
        AssertTrue(r.HostId == b.Id, "railing hosted on new host");
        doc.Regenerate();
        var h900 = FlatHeightMm(doc, level, "900mm");
        AssertNear(1000 + h900, MaxMm(r.get_BoundingBox(null), level), Tol, "max Z after rehost");
    }

    [LiveTest]
    public static void Source_RoundTrip(Document doc)
    {
        var level = AnyLevel(doc);
        var loop = new CurveLoop();
        loop.Append(Line.CreateBound(new XYZ(0, 0, level.ProjectElevation), new XYZ(0, 10, level.ProjectElevation)));
        var r = Railing.Create(doc, loop, RailingTypeNamed(doc, "1100mm").Id, level.Id);
        AssertTrue(!RailingSource.TryRead(r, out _), "no data before write");
        RailingSource.Write(r, "sig-123");
        AssertTrue(RailingSource.TryRead(r, out var s), "TryRead after write");
        AssertTrue(s == "sig-123", $"signature was '{s}'");
    }

    [LiveTest]
    public static void Validate_Vertical_Message(Document doc)
    {
        var level = AnyLevel(doc);
        var spec = Spec(doc, level, new[] { P(0, 0, 0), P(0, 0, 1000) }, false);
        var msg = SlopedRailingFactory.Validate(doc, spec);
        AssertTrue(msg == "Segment 0 is vertical. A railing cannot run straight up.", $"message was '{msg}'");
    }

    [LiveTest]
    public static void ThinnestFloorType_IsFloorType(Document doc)
    {
        var id = SlopedRailingFactory.ThinnestFloorTypeId(doc);
        AssertTrue(id != ElementId.InvalidElementId, "id valid");
        var t = doc.GetElement(id) as FloorType;
        AssertTrue(t is not null && !t.IsFoundationSlab, "non-foundation FloorType");
    }

    [LiveTest]
    public static void EnsureHostType_CreatesOnce(Document doc)
    {
        foreach (var oldId in new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Where(t => t.Name == SlopedRailingFactory.HostTypeName).Select(t => t.Id).ToList()) doc.Delete(oldId);
        foreach (var oldId in new FilteredElementCollector(doc).OfClass(typeof(Material)).Where(t => t.Name == SlopedRailingFactory.HostMaterialName).Select(t => t.Id).ToList()) doc.Delete(oldId);
        var a = SlopedRailingFactory.EnsureHostTypeId(doc);
        var b = SlopedRailingFactory.EnsureHostTypeId(doc);
        AssertTrue(a == b, "same id on second call");
        var ft = (FloorType)doc.GetElement(a);
        var cs = ft.GetCompoundStructure();
        AssertNear(CompoundStructure.GetMinimumLayerThickness(), cs.GetWidth(), 1e-9, "width");
        var mat = (Material)doc.GetElement(cs.GetMaterialId(0));
        AssertTrue(mat.Name == SlopedRailingFactory.HostMaterialName, $"material name '{mat.Name}'");
        AssertTrue(mat.Transparency == 100, $"transparency {mat.Transparency}");
        var count = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>()
            .Count(t => t.Name == SlopedRailingFactory.HostTypeName);
        AssertTrue(count == 1, $"floor types named host: {count}");
    }

    [LiveTest]
    public static void EnsureHostType_ReusesExistingMaterial(Document doc)
    {
        foreach (var oldId in new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Where(t => t.Name == SlopedRailingFactory.HostTypeName).Select(t => t.Id).ToList()) doc.Delete(oldId);
        foreach (var oldId in new FilteredElementCollector(doc).OfClass(typeof(Material)).Where(t => t.Name == SlopedRailingFactory.HostMaterialName).Select(t => t.Id).ToList()) doc.Delete(oldId);
        var m = Material.Create(doc, SlopedRailingFactory.HostMaterialName);
        var id = SlopedRailingFactory.EnsureHostTypeId(doc);
        var cs = ((FloorType)doc.GetElement(id)).GetCompoundStructure();
        AssertTrue(cs.GetMaterialId(0) == m, "uses the existing material");
        var count = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
            .Count(x => x.Name == SlopedRailingFactory.HostMaterialName);
        AssertTrue(count == 1, $"materials named host: {count}");
    }

    [LiveTest]
    public static void Sloped_Straight_DidHostType(Document doc)
    {
        var level = AnyLevel(doc);
        var h = FlatHeightMm(doc, level);
        var spec = Spec(doc, level, new[] { P(0, 0, 0), P(0, 5000, 1000) }, false)
            with { HostTypeId = SlopedRailingFactory.EnsureHostTypeId(doc) };
        var (r, host, bb) = Build(doc, spec);
        AssertNear(1000 + h, MaxMm(bb, level), Tol, "max Z");
        AssertTrue(r.HostId == host.Id, "railing host");
    }
}
