using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>
/// ManualFitting (manual placement of wye, lateral and cap families) and FittingPicker against a live
/// document. Ducts: 'Default' types, system 'Supply Air'; pipes: 'Default' pipe type. Joint point at 3000 mm.
/// </summary>
public static class ManualFittingTests
{
    private const double MmPerFoot = 304.8;
    private const double Z = 3000;
    private const double AngleTolDeg = 0.5;

    [LiveTest]
    public static void Manual_RoundWye_Y45(Document doc)
    {
        var round = DuctTypeOf(doc, ConnectorProfileType.Round);
        var p = Mm(0, 0, Z);
        double c = Math.Cos(Math.PI / 4), s = Math.Sin(Math.PI / 4);
        // Main leg ends at the joint from -X (end index 1); two branches leave at +-45 degrees (end index 0).
        var main = MakeDuct(doc, round, 400, 0, p + Mm(-3000, 0, 0), p);
        var b1 = MakeDuct(doc, round, 400, 0, p, p + Mm(3000 * c, 3000 * s, 0));
        var b2 = MakeDuct(doc, round, 400, 0, p, p + Mm(3000 * c, -3000 * s, 0));
        doc.Regenerate();

        var wye = ManualFitting.Place(doc, Symbol(doc, BuiltInCategory.OST_DuctFitting, "Round Wye"), p, new[]
        {
            new ManualTarget(main, 1), new ManualTarget(b1, 0), new ManualTarget(b2, 0),
        });
        doc.Regenerate();

        AssertConnected(wye, 3);
        AssertTrue(((MechanicalFitting)wye.MEPModel).PartType == PartType.Wye, "PartType should be Wye");
        AssertDirection(wye, main, new XYZ(-1, 0, 0));
        AssertDirection(wye, b1, new XYZ(c, s, 0));
        AssertDirection(wye, b2, new XYZ(c, -s, 0));
    }

    [LiveTest]
    public static void Manual_RoundLateral_60_AlongY(Document doc)
    {
        var round = DuctTypeOf(doc, ConnectorProfileType.Round);
        var p = Mm(0, 0, Z);
        double s = Math.Sin(Math.PI / 3), c = Math.Cos(Math.PI / 3);
        // Run along +Y through the joint, branch of 250 mm at 60 degrees to the run direction.
        var run1 = MakeDuct(doc, round, 400, 0, p + Mm(0, -3000, 0), p);
        var run2 = MakeDuct(doc, round, 400, 0, p, p + Mm(0, 3000, 0));
        var branch = MakeDuct(doc, round, 250, 0, p, p + Mm(3000 * s, 3000 * c, 0));
        doc.Regenerate();

        var lateral = ManualFitting.Place(doc, Symbol(doc, BuiltInCategory.OST_DuctFitting, "Round Tee - Lateral"), p, new[]
        {
            new ManualTarget(run1, 1), new ManualTarget(run2, 0), new ManualTarget(branch, 0),
        });
        doc.Regenerate();

        AssertConnected(lateral, 3);
        AssertDirection(lateral, run1, new XYZ(0, -1, 0));
        AssertDirection(lateral, run2, new XYZ(0, 1, 0));
        AssertDirection(lateral, branch, new XYZ(s, c, 0));
        var bc = FittingConnectorFor(lateral, branch);
        AssertNear(250, bc.Radius * 2 * MmPerFoot, 0.01, "branch connector diameter (mm)");
        AssertNear(400, FittingConnectorFor(lateral, run1).Radius * 2 * MmPerFoot, 0.01, "run connector diameter (mm)");
    }

    [LiveTest]
    public static void Manual_RectCap(Document doc)
    {
        var rect = DuctTypeOf(doc, ConnectorProfileType.Rectangular);
        var duct = MakeDuct(doc, rect, 600, 300, Mm(0, 0, Z), Mm(3000, 0, Z));
        doc.Regenerate();

        var cap = ManualFitting.PlaceCap(doc, Symbol(doc, BuiltInCategory.OST_DuctFitting, "Rectangular Endcap"), duct, 1);
        doc.Regenerate();

        AssertConnected(cap, 1);
        AssertTrue(((MechanicalFitting)cap.MEPModel).PartType == PartType.Cap, "PartType should be Cap");
        var c = FittingConnectorFor(cap, duct);
        AssertNear(600, c.Width * MmPerFoot, 0.01, "cap width (mm)");
        AssertNear(300, c.Height * MmPerFoot, 0.01, "cap height (mm)");
        AssertDirection(cap, duct, new XYZ(-1, 0, 0));
        var d = ConnectorNear(duct, Mm(3000, 0, Z));
        AssertTrue(c.CoordinateSystem.BasisX.IsAlmostEqualTo(d.CoordinateSystem.BasisX, 1e-3)
                   || c.CoordinateSystem.BasisX.IsAlmostEqualTo(-d.CoordinateSystem.BasisX, 1e-3),
            "cap width axis should line up with the duct width axis");
    }

    [LiveTest]
    public static void Manual_RoundCap(Document doc)
    {
        var round = DuctTypeOf(doc, ConnectorProfileType.Round);
        var duct = MakeDuct(doc, round, 400, 0, Mm(0, 0, Z), Mm(3000, 0, Z));
        doc.Regenerate();

        var cap = ManualFitting.PlaceCap(doc, Symbol(doc, BuiltInCategory.OST_DuctFitting, "Round Endcap"), duct, 0);
        doc.Regenerate();

        AssertConnected(cap, 1);
        AssertNear(400, FittingConnectorFor(cap, duct).Radius * 2 * MmPerFoot, 0.01, "cap diameter (mm)");
        AssertDirection(cap, duct, new XYZ(1, 0, 0));
    }

    [LiveTest]
    public static void Manual_PipeWye(Document doc)
    {
        PipeJoint(doc, "Wye 45 Deg - PVC - Sch 40 - DWV");
    }

    [LiveTest]
    public static void Manual_PipeLateral(Document doc)
    {
        PipeJoint(doc, "Lateral 45 Deg - Flanged - CS - Class 150");
    }

    [LiveTest]
    public static void Manual_WrongFamily_FailsClean(Document doc)
    {
        var round = DuctTypeOf(doc, ConnectorProfileType.Round);
        var p = Mm(0, 0, Z);
        var a = MakeDuct(doc, round, 400, 0, p + Mm(-3000, 0, 0), p);
        var b = MakeDuct(doc, round, 400, 0, p, p + Mm(3000, 0, 0));
        var c = MakeDuct(doc, round, 400, 0, p, p + Mm(0, 3000, 0));
        doc.Regenerate();
        int before = FittingCount(doc);
        var curveA = ((LocationCurve)a.Location).Curve;

        InvalidOperationException? caught = null;
        try
        {
            ManualFitting.Place(doc, Symbol(doc, BuiltInCategory.OST_DuctFitting, "Rectangular Endcap"), p, new[]
            {
                new ManualTarget(a, 1), new ManualTarget(b, 0), new ManualTarget(c, 0),
            });
        }
        catch (InvalidOperationException ex) { caught = ex; }

        AssertTrue(caught is not null, "expected InvalidOperationException");
        AssertTrue(caught!.Message.Contains("Rectangular Endcap"), $"message should name the family: '{caught.Message}'");
        doc.Regenerate();
        AssertTrue(FittingCount(doc) == before, $"fitting count should stay {before}, is {FittingCount(doc)}");
        AssertTrue(((LocationCurve)a.Location).Curve.GetEndPoint(1).IsAlmostEqualTo(curveA.GetEndPoint(1), 1e-9), "duct should be left unchanged");
    }

    [LiveTest]
    public static void Picker_RoundWye_Found(Document doc)
    {
        var symbol = FittingPicker.Pick(doc, BuiltInCategory.OST_DuctFitting, new[] { PartType.Wye },
            ConnectorProfileType.Round, 3, false);
        AssertTrue(symbol is not null, "a round wye should be found");
        AssertTrue(PartTypeOf(symbol!) == PartType.Wye, $"PartType should be Wye, is {PartTypeOf(symbol!)}");
        var again = FittingPicker.Pick(doc, BuiltInCategory.OST_DuctFitting, new[] { PartType.Wye },
            ConnectorProfileType.Round, 3, false);
        AssertTrue(again is not null && again.Id == symbol!.Id, "cached pick should give the same symbol");
    }

    [LiveTest]
    public static void Picker_RectWye_None(Document doc)
    {
        var symbol = FittingPicker.Pick(doc, BuiltInCategory.OST_DuctFitting, new[] { PartType.Wye },
            ConnectorProfileType.Rectangular, 3, false);
        AssertTrue(symbol is null, $"no rectangular wye should exist, got {symbol?.FamilyName}");
    }

    [LiveTest]
    public static void Picker_CapFor_ReturnsRuleFamily(Document doc)
    {
        var round = FittingPicker.CapFor(DuctTypeOf(doc, ConnectorProfileType.Round));
        AssertTrue(round is not null && round.FamilyName.Contains("Endcap"), $"round cap: {round?.FamilyName}");
        var rect = FittingPicker.CapFor(DuctTypeOf(doc, ConnectorProfileType.Rectangular));
        AssertTrue(rect is not null && rect.FamilyName.Contains("Endcap"), $"rect cap: {rect?.FamilyName}");
        AssertTrue(FittingPicker.CapFor(DuctTypeOf(doc, ConnectorProfileType.Oval)) is null, "oval type has no cap rule");
    }

    // ---- pipes ----

    private static void PipeJoint(Document doc, string familyName)
    {
        var type = PipeTypeNamed(doc, "Default");
        var sys = SystemNamed(doc, "Domestic Cold Water");
        var p = Mm(0, 0, Z);
        double c = Math.Cos(Math.PI / 4), s = Math.Sin(Math.PI / 4);
        var main1 = MakePipe(doc, type, sys, 100, p + Mm(-3000, 0, 0), p);
        var main2 = MakePipe(doc, type, sys, 100, p, p + Mm(3000, 0, 0));
        var branch = MakePipe(doc, type, sys, 50, p, p + Mm(3000 * c, -3000 * s, 0));
        doc.Regenerate();

        var fitting = ManualFitting.Place(doc, Symbol(doc, BuiltInCategory.OST_PipeFitting, familyName), p, new[]
        {
            new ManualTarget(main1, 1), new ManualTarget(main2, 0), new ManualTarget(branch, 0),
        });
        doc.Regenerate();

        AssertConnected(fitting, 3);
        AssertDirection(fitting, main1, new XYZ(-1, 0, 0));
        AssertDirection(fitting, main2, new XYZ(1, 0, 0));
        AssertDirection(fitting, branch, new XYZ(c, -s, 0));
    }

    private static Pipe MakePipe(Document doc, PipeType type, PipingSystemType sys, double diameterMm, XYZ a, XYZ b)
    {
        var pipe = Pipe.Create(doc, sys.Id, type.Id, AnyLevel(doc).Id, a, b);
        pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(diameterMm / MmPerFoot);
        return pipe;
    }

    // ---- helpers ----

    private static FamilySymbol Symbol(Document doc, BuiltInCategory category, string familyName)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(category)
            .Cast<FamilySymbol>().Where(s => s.FamilyName == familyName)
            .OrderBy(s => s.Name, StringComparer.Ordinal).FirstOrDefault()
            ?? throw new LiveAssertException($"fixture: family '{familyName}' is not loaded");
    }

    private static PartType PartTypeOf(FamilySymbol symbol)
    {
        var p = symbol.Family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
        return (PartType)(p?.AsInteger() ?? 0);
    }

    private static int FittingCount(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance))
            .OfCategory(BuiltInCategory.OST_DuctFitting).GetElementCount()
        + new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance))
            .OfCategory(BuiltInCategory.OST_PipeFitting).GetElementCount();

    private static List<Connector> Physical(FamilyInstance f) =>
        f.MEPModel.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => (c.ConnectorType & ConnectorType.Physical) != 0).ToList();

    private static void AssertConnected(FamilyInstance f, int expected)
    {
        var all = Physical(f);
        AssertTrue(all.Count == expected, $"fitting should have {expected} connectors, has {all.Count}");
        AssertTrue(all.All(c => c.IsConnected), $"all connectors should be connected: {string.Join(",", all.Select(c => c.IsConnected))}");
    }

    private static Connector FittingConnectorFor(FamilyInstance f, MEPCurve curve)
    {
        foreach (var c in Physical(f))
            foreach (Connector other in c.AllRefs)
                if (other.Owner.Id == curve.Id) return c;
        throw new LiveAssertException($"no fitting connector is connected to curve {curve.Id}");
    }

    /// <summary>The connector joined to <paramref name="curve"/> must point along <paramref name="expected"/> (into the curve, i.e. -Outward) (0.5 degrees).</summary>
    private static void AssertDirection(FamilyInstance f, MEPCurve curve, XYZ expected)
    {
        var dir = FittingConnectorFor(f, curve).CoordinateSystem.BasisZ;
        double deg = dir.AngleTo(expected.Normalize()) * 180 / Math.PI;
        AssertTrue(deg <= AngleTolDeg, $"connector direction off by {deg:0.###} deg (dir {dir}, expected {expected})");
    }
}
