using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DID.RirKit.Core;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>
/// Steel plate / bolt / anchor DirectShapes against a live document. Sizes are written in mm and
/// converted to feet; each test runs inside the runner's rolled-back SubTransaction.
/// </summary>
public static class SteelDsTests
{
    private const double MmPerFoot = 304.8;
    private const double Tol = 0.001; // feet; outline tolerance

    [LiveTest]
    public static void SteelDs_Plate_Thickness_Exact(Document doc)
    {
        var ds = MakePlate(doc, 300, 200, 10, 0, Array.Empty<XYZ>(), 0);
        var box = BoxOf(doc, ds);
        AssertTrue(box is not null, "plate has no bounding box");
        AssertNear(10, (box!.Max.Z - box.Min.Z) * MmPerFoot, 0.01, "flat plate height (mm)");
    }

    [LiveTest]
    public static void SteelDs_Plate_Sloped30_Volume(Document doc)
    {
        var ds = MakePlate(doc, 300, 200, 10, 30, Array.Empty<XYZ>(), 0);
        double expected = 300.0 * 200 * 10;
        double actual = VolumeMm3(doc, ds);
        AssertNear(expected, actual, expected * 0.001, "sloped plate volume (mm3)");
    }

    [LiveTest]
    public static void SteelDs_Plate_TwoHoles_Volume(Document doc)
    {
        var holes = new[] { Mm(75, 100, 0), Mm(225, 100, 0) };
        var ds = MakePlate(doc, 300, 200, 10, 0, holes, 18);
        double expected = 300.0 * 200 * 10 - 2 * Math.PI * 9 * 9 * 10;
        double actual = VolumeMm3(doc, ds);
        AssertNear(expected, actual, expected * 0.001, "plate with two holes volume (mm3); tolerance is well below one hole (2545 mm3)");
    }

    [LiveTest]
    public static void SteelDs_Plate_HoleOutside_Throws(Document doc)
    {
        var record = Record(300, 200, 10, 0);
        var outside = new List<Vec3> { new(500 / MmPerFoot, 100 / MmPerFoot, 0) };
        bool threw = false;
        try { SteelShapes.ValidateHoles(record.Outline, outside, 18 / MmPerFoot, Tol); }
        catch (ArgumentException) { threw = true; }
        AssertTrue(threw, "ValidateHoles should throw for a hole outside the plate");
    }

    [LiveTest]
    public static void SteelDs_Bolt_Dimensions_Exact(Document doc)
    {
        double d = 16 / MmPerFoot, grip = 20 / MmPerFoot;
        var frame = FastenerFrame.At(Vec3.Zero, Vec3.UnitZ);
        var shape = SteelSolids.Bolt(frame, BoltLayout.For(d, grip), d, ElementId.InvalidElementId);
        var ds = SteelDirectShape.CreateOrUpdate(doc, null, SteelKind.Bolt, shape,
            SteelDirectShape.TypeName(SteelKind.Bolt, 16, 0), "bolt-test", string.Empty);
        var box = BoxOf(doc, ds);
        AssertTrue(box is not null, "bolt has no bounding box");
        AssertNear(0.625 * 16 + 20 + 0.8 * 16 + 0.3 * 16, (box!.Max.Z - box.Min.Z) * MmPerFoot, 0.05, "bolt length along Z (mm)");
    }

    [LiveTest]
    public static void SteelDs_Anchor_Length_Exact(Document doc)
    {
        double d = 20 / MmPerFoot, length = 400 / MmPerFoot, t = 20 / MmPerFoot;
        var frame = FastenerFrame.At(Vec3.Zero, Vec3.UnitZ);
        var shape = SteelSolids.Anchor(frame, AnchorLayout.For(d, length, t), d, ElementId.InvalidElementId);
        var ds = SteelDirectShape.CreateOrUpdate(doc, null, SteelKind.Anchor, shape,
            SteelDirectShape.TypeName(SteelKind.Anchor, 20, 400), "anchor-test", string.Empty);
        var box = BoxOf(doc, ds);
        AssertTrue(box is not null, "anchor has no bounding box");
        AssertNear(420 + 1.4 * 20, (box!.Max.Z - box.Min.Z) * MmPerFoot, 0.05, "anchor length along Z (mm)");
    }

    [LiveTest]
    public static void SteelDs_DirectShape_Update_KeepsId(Document doc)
    {
        var first = MakePlate(doc, 300, 200, 10, 0, Array.Empty<XYZ>(), 0);
        var id = first.Id;

        var record = Record(300, 200, 20, 0);
        var shape = new List<GeometryObject> { SteelSolids.Plate(record, Array.Empty<XYZ>(), 0, ElementId.InvalidElementId) };
        var updated = SteelDirectShape.CreateOrUpdate(doc, first, SteelKind.Plate, shape,
            SteelDirectShape.TypeName(SteelKind.Plate, 20, 0), "plate-t20", record.Serialize());

        AssertTrue(updated.Id == id, "update should keep the element id");
        var box = BoxOf(doc, updated);
        AssertTrue(box is not null, "updated plate has no bounding box");
        AssertNear(20, (box!.Max.Z - box.Min.Z) * MmPerFoot, 0.01, "updated plate height (mm)");
        AssertTrue(SteelDirectShape.TypeApplied(doc, updated, "DID PL 20"),
            "real DirectShapeType 'DID PL 20' was not applied; the comment fallback was used (type is '"
            + doc.GetElement(updated.GetTypeId())?.Name + "')");
        AssertTrue(SteelDirectShape.AppliedTypeName(doc, updated) == "DID PL 20",
            $"type name should be 'DID PL 20', was '{SteelDirectShape.AppliedTypeName(doc, updated)}'");
    }

    [LiveTest]
    public static void SteelDs_Comments_CarryTypeName(Document doc)
    {
        const BuiltInParameter P = BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS;
        var ds = MakePlate(doc, 300, 200, 10, 0, Array.Empty<XYZ>(), 0);
        AssertTrue(ds.get_Parameter(P)?.AsString() == "DID PL 10", $"comments should be 'DID PL 10', was '{ds.get_Parameter(P)?.AsString()}'");

        var record = Record(300, 200, 20, 0);
        var shape = new List<GeometryObject> { SteelSolids.Plate(record, Array.Empty<XYZ>(), 0, ElementId.InvalidElementId) };
        var updated = SteelDirectShape.CreateOrUpdate(doc, ds, SteelKind.Plate, shape, "DID PL 20", "s20", record.Serialize());
        AssertTrue(updated.get_Parameter(P)?.AsString() == "DID PL 20", $"comments should be 'DID PL 20', was '{updated.get_Parameter(P)?.AsString()}'");

        updated.get_Parameter(P).Set("abc");
        var again = Record(300, 200, 30, 0);
        var shape30 = new List<GeometryObject> { SteelSolids.Plate(again, Array.Empty<XYZ>(), 0, ElementId.InvalidElementId) };
        var kept = SteelDirectShape.CreateOrUpdate(doc, updated, SteelKind.Plate, shape30, "DID PL 30", "s30", again.Serialize());
        AssertTrue(kept.get_Parameter(P)?.AsString() == "abc", "a user comment must be kept");

        kept.get_Parameter(P).Set("DID check");
        var again2 = Record(300, 200, 40, 0);
        var shape40 = new List<GeometryObject> { SteelSolids.Plate(again2, Array.Empty<XYZ>(), 0, ElementId.InvalidElementId) };
        var kept2 = SteelDirectShape.CreateOrUpdate(doc, kept, SteelKind.Plate, shape40, "DID PL 40", "s40", again2.Serialize());
        AssertTrue(kept2.get_Parameter(P)?.AsString() == "DID check", "a user note starting with 'DID ' must be kept");
    }

    [LiveTest]
    public static void SteelDs_Category_IsExpected(Document doc)
    {
        var frame = FastenerFrame.At(Vec3.Zero, Vec3.UnitZ);
        var plate = MakePlate(doc, 300, 200, 10, 0, Array.Empty<XYZ>(), 0);
        var d = 16 / MmPerFoot;
        var bolt = SteelDirectShape.CreateOrUpdate(doc, null, SteelKind.Bolt,
            SteelSolids.Bolt(frame, BoltLayout.For(d, 20 / MmPerFoot), d, ElementId.InvalidElementId),
            SteelDirectShape.TypeName(SteelKind.Bolt, 16, 0), "b", string.Empty);
        var anchor = SteelDirectShape.CreateOrUpdate(doc, null, SteelKind.Anchor,
            SteelSolids.Anchor(frame, AnchorLayout.For(d, 400 / MmPerFoot, 20 / MmPerFoot), d, ElementId.InvalidElementId),
            SteelDirectShape.TypeName(SteelKind.Anchor, 16, 400), "a", string.Empty);

        foreach (var (kind, ds) in new[] { (SteelKind.Plate, (Element)plate), (SteelKind.Bolt, bolt), (SteelKind.Anchor, anchor) })
        {
            var expected = SteelDirectShape.CategoryFor(doc, kind);
            AssertTrue(ds.Category is not null && ds.Category.Id == expected, $"{kind}: category should equal CategoryFor");
            var first = new ElementId(SteelDirectShape.Candidates(kind)[0]);
            if (DirectShape.IsValidCategoryId(first, doc))
                AssertTrue(expected == first, $"{kind}: the first-choice category is valid and must be used");
        }
    }

    [LiveTest]
    public static void SteelDs_Source_RoundTrip(Document doc)
    {
        var record = Record(300, 200, 10, 0);
        var ds = MakePlate(doc, 300, 200, 10, 0, Array.Empty<XYZ>(), 0);

        AssertTrue(SteelSource.TryReadSignature(ds, out var sig) && sig == "plate-sig", "signature should round-trip");
        AssertTrue(SteelSource.TryReadPlate(ds, out var read), "plate record should be readable");
        AssertTrue(read.Serialize() == record.Serialize(), "plate record should round-trip");

        var frame = FastenerFrame.At(Vec3.Zero, Vec3.UnitZ);
        var d = 16 / MmPerFoot;
        var bolt = SteelDirectShape.CreateOrUpdate(doc, null, SteelKind.Bolt,
            SteelSolids.Bolt(frame, BoltLayout.For(d, 20 / MmPerFoot), d, ElementId.InvalidElementId),
            SteelDirectShape.TypeName(SteelKind.Bolt, 16, 0), "bolt-sig", string.Empty);
        AssertTrue(SteelSource.TryReadSignature(bolt, out var bsig) && bsig == "bolt-sig", "bolt signature should round-trip");
        AssertTrue(!SteelSource.TryReadPlate(bolt, out _), "a bolt has no plate record");
    }

    [LiveTest]
    public static void SteelDs_Source_NonDidElement_ReturnsFalse(Document doc)
    {
        var level = AnyLevel(doc);
        AssertTrue(!SteelSource.TryReadSignature(level, out _), "a level has no steel signature");
        AssertTrue(!SteelSource.TryReadPlate(level, out _), "a level has no plate record");
    }

    [LiveTest]
    public static void SteelDs_IsUnchanged_SameSignature_True(Document doc)
    {
        var ds = MakePlate(doc, 300, 200, 10, 0, Array.Empty<XYZ>(), 0);
        AssertTrue(SteelDirectShape.IsUnchanged(ds, "plate-sig"), "same signature should be unchanged");
        AssertTrue(!SteelDirectShape.IsUnchanged(ds, "other"), "different signature should be changed");
        AssertTrue(!SteelDirectShape.IsUnchanged(null, "plate-sig"), "no old element should be changed");
    }

    // ---- helpers ----

    /// <summary>Rectangle w x d mm tilted about X by slopeDeg, thickness t mm, justification Bottom (feet).</summary>
    private static PlateRecord Record(double wMm, double dMm, double tMm, double slopeDeg)
    {
        double a = slopeDeg * Math.PI / 180.0;
        double y = dMm * Math.Cos(a), z = dMm * Math.Sin(a);
        var pts = new List<Vec3>
        {
            new(0, 0, 0),
            new(wMm / MmPerFoot, 0, 0),
            new(wMm / MmPerFoot, y / MmPerFoot, z / MmPerFoot),
            new(0, y / MmPerFoot, z / MmPerFoot),
        };
        var outline = PlateOutline.From(pts, false, Tol);
        return new PlateRecord(outline, tMm / MmPerFoot, PlateJustification.Bottom);
    }

    private static DirectShape MakePlate(Document doc, double wMm, double dMm, double tMm, double slopeDeg, IReadOnlyList<XYZ> holes, double holeMm)
    {
        var record = Record(wMm, dMm, tMm, slopeDeg);
        var shape = new List<GeometryObject> { SteelSolids.Plate(record, holes, holeMm / MmPerFoot, ElementId.InvalidElementId) };
        return SteelDirectShape.CreateOrUpdate(doc, null, SteelKind.Plate, shape,
            SteelDirectShape.TypeName(SteelKind.Plate, tMm, 0), "plate-sig", record.Serialize());
    }

    private static BoundingBoxXYZ? BoxOf(Document doc, Element e)
    {
        doc.Regenerate();
        return e.get_BoundingBox(null);
    }

    private static double VolumeMm3(Document doc, Element e)
    {
        doc.Regenerate();
        var geometry = e.get_Geometry(new Options());
        AssertTrue(geometry is not null, "element has no geometry after Regenerate");
        double feet3 = 0;
        foreach (var obj in geometry!)
            if (obj is Solid s && s.Volume > 0) feet3 += s.Volume;
        AssertTrue(feet3 > 0, "element has no solid geometry");
        return feet3 * MmPerFoot * MmPerFoot * MmPerFoot;
    }
}
