using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>PipeCaps for ducts (Round and Rectangular), and the pipe path left as it was.</summary>
public static class DuctCapTests
{
    private const double MmPerFoot = 304.8;
    private const double Z = 3000;

    [LiveTest]
    public static void Cap_Duct_RoundRect(Document doc)
    {
        var round = MakeDuct(doc, DuctTypeOf(doc, ConnectorProfileType.Round), 400, 0, Mm(0, 0, Z), Mm(3000, 0, Z));
        var rect = MakeDuct(doc, DuctTypeOf(doc, ConnectorProfileType.Rectangular), 600, 300, Mm(0, 5000, Z), Mm(3000, 5000, Z));
        doc.Regenerate();

        foreach (var duct in new[] { round, rect })
        {
            var shape = ((DuctType)doc.GetElement(duct.GetTypeId())).Shape;
            var caps = PipeCaps.CapOpenEnds(doc, duct, null, out var warnings);
            AssertTrue(caps.Length == 2 && caps[0] is not null && caps[1] is not null, $"{shape}: both ends should get a cap");
            AssertTrue(caps[0]!.Id != caps[1]!.Id, "two distinct caps");
            for (int e = 0; e < 2; e++)
            {
                AssertTrue(((MechanicalFitting)caps[e]!.MEPModel).PartType == PartType.Cap, $"{shape}: cap {e} PartType should be Cap");
                AssertTrue(FittingChain.At(duct, e).Select(f => f.Id).SequenceEqual(new[] { caps[e]!.Id }), $"{shape}: cap {e} should be the only fitting at end {e}");
                var c = ConnectorOn(caps[e]!, duct);
                if (shape == ConnectorProfileType.Round)
                    AssertNear(400, c.Radius * 2 * MmPerFoot, 0.01, "round cap diameter (mm)");
                else
                {
                    // The type's Caps-rule family may have fixed sizes; then the cap is placed anyway and the
                    // caller gets the "size not matched" warning instead of a silent mismatch.
                    bool sized = Math.Abs(c.Width * MmPerFoot - 600) <= 0.01 && Math.Abs(c.Height * MmPerFoot - 300) <= 0.01;
                    AssertTrue(sized || warnings.Any(w => w.Contains("size not matched")),
                        $"rect cap is {c.Width * MmPerFoot:0.##} x {c.Height * MmPerFoot:0.##} mm without a size warning (warnings: [{string.Join("; ", warnings)}])");
                }
            }
        }
    }

    [LiveTest]
    public static void Cap_Duct_Recompute_SameIds(Document doc)
    {
        var duct = MakeDuct(doc, DuctTypeOf(doc, ConnectorProfileType.Rectangular), 600, 300, Mm(0, 0, Z), Mm(3000, 0, Z));
        doc.Regenerate();
        var first = PipeCaps.CapOpenEnds(doc, duct, null);
        int count = FittingCount(doc);

        var second = PipeCaps.CapOpenEnds(doc, duct, first);

        AssertTrue(first[0] is not null && first[1] is not null, "first call should cap both ends");
        AssertTrue(second[0]?.Id == first[0]?.Id && second[1]?.Id == first[1]?.Id,
            $"cap ids changed: [{first[0]?.Id}, {first[1]?.Id}] -> [{second[0]?.Id}, {second[1]?.Id}]");
        AssertTrue(FittingCount(doc) == count, $"fitting count changed: {count} -> {FittingCount(doc)}");
    }

    [LiveTest]
    public static void Cap_Duct_Recompute_KeepsSizeWarning(Document doc)
    {
        var duct = MakeDuct(doc, DuctTypeOf(doc, ConnectorProfileType.Rectangular), 600, 300, Mm(0, 0, Z), Mm(3000, 0, Z));
        doc.Regenerate();
        var first = PipeCaps.CapOpenEnds(doc, duct, null, out var firstWarnings);
        var second = PipeCaps.CapOpenEnds(doc, duct, first, out var secondWarnings);

        AssertTrue(first[0] is not null && first[1] is not null, "first call should cap both ends");
        AssertTrue(second[0]?.Id == first[0]?.Id && second[1]?.Id == first[1]?.Id, "cap ids should stay the same");
        for (int e = 0; e < 2; e++)
        {
            var c = ConnectorOn(first[e]!, duct);
            bool sized = Math.Abs(c.Width * MmPerFoot - 600) <= 0.01 && Math.Abs(c.Height * MmPerFoot - 300) <= 0.01;
            AssertTrue(secondWarnings.Count(w => w == "size not matched") >= (sized ? 0 : 1),
                $"end {e}: cap {c.Width * MmPerFoot:0.##} x {c.Height * MmPerFoot:0.##} mm, recompute warnings [{string.Join("; ", secondWarnings)}]");
        }
        bool anyMismatch = Enumerable.Range(0, 2).Any(e =>
        {
            var c = ConnectorOn(first[e]!, duct);
            return Math.Abs(c.Width * MmPerFoot - 600) > 0.01 || Math.Abs(c.Height * MmPerFoot - 300) > 0.01;
        });
        AssertTrue(anyMismatch == secondWarnings.Contains("size not matched"),
            $"warning present must equal a measured mismatch (mismatch {anyMismatch}, warnings [{string.Join("; ", secondWarnings)}])");
        AssertTrue(anyMismatch == firstWarnings.Contains("size not matched"), "first-call warning must agree with the measured size");
    }

    [LiveTest]
    public static void Cap_Duct_NoCapRule_Throws(Document doc)
    {
        var type = (DuctType)DuctTypeOf(doc, ConnectorProfileType.Round).Duplicate("DID Test No Cap");
        var manager = type.RoutingPreferenceManager;
        for (int i = manager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Caps) - 1; i >= 0; i--)
            manager.RemoveRule(RoutingPreferenceRuleGroupType.Caps, i);
        var duct = MakeDuct(doc, type, 300, 0, Mm(0, 0, Z), Mm(3000, 0, Z));
        doc.Regenerate();

        string? thrown = null;
        try { PipeCaps.CapOpenEnds(doc, duct, null); }
        catch (InvalidOperationException ex) { thrown = ex.Message; }
        AssertTrue(thrown == "Duct type 'DID Test No Cap' has no Cap rule in its Routing Preferences.", $"unexpected message: '{thrown}'");
    }

    [LiveTest]
    public static void Cap_Pipe_Unchanged(Document doc)
    {
        var pipe = PipeFactory.Create(doc, new PipeSpec(
            SystemNamed(doc, "Domestic Cold Water").Id, PipeTypeNamed(doc, "Default").Id, AnyLevel(doc).Id,
            Mm(0, 0, Z), Mm(2000, 0, Z), 50 / MmPerFoot));
        doc.Regenerate();

        var first = PipeCaps.CapOpenEnds(doc, pipe, null);
        int count = FittingCount(doc);
        var second = PipeCaps.CapOpenEnds(doc, pipe, first);

        AssertTrue(first[0] is not null && first[1] is not null && first[0]!.Id != first[1]!.Id, "pipe: both ends get their own cap");
        for (int e = 0; e < 2; e++)
        {
            AssertTrue(((MechanicalFitting)first[e]!.MEPModel).PartType == PartType.Cap, $"pipe cap {e} PartType should be Cap");
            AssertTrue(FittingChain.At(pipe, e).Select(f => f.Id).SequenceEqual(new[] { first[e]!.Id }), $"pipe cap {e} should be the only fitting at end {e}");
        }
        AssertTrue(second[0]?.Id == first[0]!.Id && second[1]?.Id == first[1]!.Id, "pipe: recompute keeps the cap ids");
        AssertTrue(FittingCount(doc) == count, $"pipe: fitting count changed {count} -> {FittingCount(doc)}");
    }

    private static Connector ConnectorOn(FamilyInstance fitting, MEPCurve curve)
    {
        foreach (Connector c in fitting.MEPModel.ConnectorManager.Connectors)
            foreach (Connector other in c.AllRefs)
                if (other.Owner.Id == curve.Id) return c;
        throw new LiveAssertException($"no fitting connector is connected to curve {curve.Id}");
    }

    private static int FittingCount(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance))
            .Count(e => e.Category?.BuiltInCategory is BuiltInCategory.OST_PipeFitting or BuiltInCategory.OST_DuctFitting);
}
