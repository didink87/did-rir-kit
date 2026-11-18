using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>
/// DuctSource (shared PipeSource storage) and DuctFactory against a live document. Ducts use the
/// 'Default' types, system 'Supply Air', at elevation 3000 mm unless a test says otherwise.
/// </summary>
public static class DuctTests
{
    private const double MmPerFoot = 304.8;
    private const double Z = 3000;

    [LiveTest]
    public static void Duct_CreateRound_SetsDiameterAndSource(Document doc)
    {
        var spec = RoundSpec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 300);
        var duct = DuctFactory.Create(doc, spec);
        doc.Regenerate();

        AssertNear(300, Param(duct, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM) * MmPerFoot, 0.01, "duct diameter (mm)");
        AssertTrue(PipeSource.TryRead(duct, out var start, out var end), "source should be stored");
        AssertTrue(start.IsAlmostEqualTo(spec.Start, 1e-9), $"stored start {start} != {spec.Start}");
        AssertTrue(end.IsAlmostEqualTo(spec.End, 1e-9), $"stored end {end} != {spec.End}");
    }

    [LiveTest]
    public static void Duct_CreateRect_SetsWidthHeight(Document doc)
    {
        var duct = DuctFactory.Create(doc, RectSpec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 400, 300));
        doc.Regenerate();

        AssertNear(400, Param(duct, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) * MmPerFoot, 0.01, "width (mm)");
        AssertNear(300, Param(duct, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) * MmPerFoot, 0.01, "height (mm)");
    }

    [LiveTest]
    public static void Duct_CreateSloped_KeepsZ(Document doc)
    {
        var spec = RectSpec(doc, Mm(0, 0, 2500), Mm(4000, 0, 3500), 400, 300);
        var duct = DuctFactory.Create(doc, spec);
        doc.Regenerate();

        var curve = CurveOf(duct);
        AssertNear(2500, curve.GetEndPoint(0).Z * MmPerFoot, 0.5, "start Z (mm)");
        AssertNear(3500, curve.GetEndPoint(1).Z * MmPerFoot, 0.5, "end Z (mm)");
    }

    [LiveTest]
    public static void Duct_Update_Unchanged_ReturnsUnchanged(Document doc)
    {
        var spec = RectSpec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 400, 300);
        var duct = DuctFactory.Create(doc, spec);
        doc.Regenerate();

        var change = DuctFactory.Update(duct, spec, doc.Application.VertexTolerance);
        AssertTrue(change == DuctChange.Unchanged, $"expected Unchanged, got {change}");
    }

    [LiveTest]
    public static void Duct_Update_Unchanged_KeepsElbow(Document doc)
    {
        var corner = Mm(3000, 0, Z);
        var specA = RectSpec(doc, Mm(0, 0, Z), corner, 400, 300);
        var specB = RectSpec(doc, corner, Mm(3000, 3000, Z), 400, 300);
        var a = DuctFactory.Create(doc, specA);
        var b = DuctFactory.Create(doc, specB);
        doc.Regenerate();
        var elbow = doc.Create.NewElbowFitting(ConnectorNear(a, corner), ConnectorNear(b, corner));
        doc.Regenerate();

        var trimmedA = CurveOf(a).Length;
        var trimmedB = CurveOf(b).Length;
        AssertTrue(trimmedA < specA.Start.DistanceTo(specA.End) - 1 / MmPerFoot, "duct A should be trimmed by the elbow");

        var tol = doc.Application.VertexTolerance;
        var changeA = DuctFactory.Update(a, specA, tol);
        var changeB = DuctFactory.Update(b, specB, tol);
        doc.Regenerate();

        AssertTrue(changeA == DuctChange.Unchanged && changeB == DuctChange.Unchanged, $"expected Unchanged, got {changeA}/{changeB}");
        AssertTrue(elbow.IsValidObject && doc.GetElement(elbow.Id) is not null, "elbow should still exist");
        AssertNear(trimmedA, CurveOf(a).Length, 1e-9, "duct A length should stay trimmed");
        AssertNear(trimmedB, CurveOf(b).Length, 1e-9, "duct B length should stay trimmed");
        AssertTrue(FittingChain.At(a, 1).Any(f => f.Id == elbow.Id), "duct A end 1 should still connect to the elbow");
    }

    [LiveTest]
    public static void Duct_Update_MovedEnd_Updated(Document doc)
    {
        var spec = RectSpec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 400, 300);
        var duct = DuctFactory.Create(doc, spec);
        doc.Regenerate();

        var moved = spec with { End = Mm(3500, 0, Z) };
        var change = DuctFactory.Update(duct, moved, doc.Application.VertexTolerance);
        doc.Regenerate();

        AssertTrue(change == DuctChange.Updated, $"expected Updated, got {change}");
        var curve = CurveOf(duct);
        AssertTrue(curve.GetEndPoint(1).IsAlmostEqualTo(moved.End, 1e-9), $"end {curve.GetEndPoint(1)} != {moved.End}");
        AssertTrue(PipeSource.TryRead(duct, out _, out var storedEnd) && storedEnd.IsAlmostEqualTo(moved.End, 1e-9),
            "stored source should be the new spec");
    }

    [LiveTest]
    public static void Duct_Update_SizeChange_SameId(Document doc)
    {
        var spec = RectSpec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 400, 300);
        var duct = DuctFactory.Create(doc, spec);
        doc.Regenerate();
        var id = duct.Id;

        var change = DuctFactory.Update(duct, spec with { Width = 500 / MmPerFoot, Height = 250 / MmPerFoot }, doc.Application.VertexTolerance);
        doc.Regenerate();

        AssertTrue(change == DuctChange.Updated, $"expected Updated, got {change}");
        AssertTrue(duct.Id == id, "ElementId should not change");
        AssertNear(500, Param(duct, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) * MmPerFoot, 0.01, "width (mm)");
        AssertNear(250, Param(duct, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) * MmPerFoot, 0.01, "height (mm)");
    }

    [LiveTest]
    public static void Duct_ShapeChange_NeedsRecreate(Document doc)
    {
        var round = DuctFactory.Create(doc, RoundSpec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 300));
        doc.Regenerate();
        var rectType = DuctTypeOf(doc, ConnectorProfileType.Rectangular);
        var roundType = DuctTypeOf(doc, ConnectorProfileType.Round);

        AssertTrue(DuctFactory.NeedsRecreate(round, rectType.Id), "round -> rectangular should need recreate");
        AssertTrue(!DuctFactory.NeedsRecreate(round, roundType.Id), "round -> round should not need recreate");
    }

    [LiveTest]
    public static void Duct_CheckSize_OffTable_Warns(Document doc)
    {
        var rect = DuctTypeOf(doc, ConnectorProfileType.Rectangular);
        var round = DuctTypeOf(doc, ConnectorProfileType.Round);

        // 700 mm is not an entry of the imperial default table (nearest 711.2 / 660.4); 609.6 mm (2 ft) is.
        var off = DuctFactory.CheckSize(rect, null, 700 / MmPerFoot, 300 / MmPerFoot);
        AssertTrue(off is not null && off.Contains("Width 700 mm") && off.Contains("Nearest size"), $"expected a width warning, got '{off}'");
        AssertTrue(DuctFactory.CheckSize(rect, null, 609.6 / MmPerFoot, 304.8 / MmPerFoot) is null, "609.6 x 304.8 should be in the table");
        var offRound = DuctFactory.CheckSize(round, 305 / MmPerFoot, null, null);
        AssertTrue(offRound is not null && offRound.Contains("Diameter 305 mm"), $"expected a diameter warning, got '{offRound}'");
        AssertTrue(DuctFactory.CheckSize(round, 304.8 / MmPerFoot, null, null) is null, "304.8 mm round should be in the table");
    }

    // ---- helpers ----

    private static DuctSpec RoundSpec(Document doc, XYZ start, XYZ end, double diameterMm) =>
        new(DuctSystemNamed(doc, "Supply Air").Id, DuctTypeOf(doc, ConnectorProfileType.Round).Id,
            AnyLevel(doc).Id, start, end, diameterMm / MmPerFoot, null, null);

    private static DuctSpec RectSpec(Document doc, XYZ start, XYZ end, double wMm, double hMm) =>
        new(DuctSystemNamed(doc, "Supply Air").Id, DuctTypeOf(doc, ConnectorProfileType.Rectangular).Id,
            AnyLevel(doc).Id, start, end, null, wMm / MmPerFoot, hMm / MmPerFoot);

    private static double Param(Element e, BuiltInParameter bip) => e.get_Parameter(bip).AsDouble();

    private static Curve CurveOf(Duct duct) => ((LocationCurve)duct.Location).Curve;
}
