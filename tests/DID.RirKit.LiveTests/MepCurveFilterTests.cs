using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>MepCurveFilter: the valid / invalid / repeated bookkeeping shared by the Connection components.</summary>
public static class MepCurveFilterTests
{
    private const double Z = 3000;

    [LiveTest]
    public static void MepCurves_FilterByKind(Document doc)
    {
        var pipe = PipeFactory.Create(doc, new PipeSpec(
            SystemNamed(doc, "Domestic Cold Water").Id, PipeTypeNamed(doc, "Default").Id, AnyLevel(doc).Id,
            Mm(0, 0, Z), Mm(2000, 0, Z), 50 / 304.8));
        var duct = MakeDuct(doc, DuctTypeOf(doc, ConnectorProfileType.Round), 300, 0, Mm(0, 5000, Z), Mm(2000, 5000, Z));
        doc.Regenerate();
        var items = new Element?[] { pipe, duct, duct, null };

        var ducts = MepCurveFilter.Filter<Duct>(items, doc);
        AssertTrue(ducts.Valid.Count == 1 && ducts.Valid[0].Id == duct.Id, $"Duct: expected 1 valid duct, got {ducts.Valid.Count}");
        AssertTrue(ducts.Invalid == 2, $"Duct: expected Invalid 2 (pipe, null), got {ducts.Invalid}");
        AssertTrue(ducts.Repeated == 1, $"Duct: expected Repeated 1, got {ducts.Repeated}");
        AssertTrue(ducts.OtherDocument == 0, $"Duct: expected OtherDocument 0, got {ducts.OtherDocument}");

        // Three of the four items are not pipes: the two ducts and the null (the brief's "Invalid 2" is a count slip).
        var pipes = MepCurveFilter.Filter<Pipe>(items, doc);
        AssertTrue(pipes.Valid.Count == 1 && pipes.Valid[0].Id == pipe.Id, $"Pipe: expected 1 valid pipe, got {pipes.Valid.Count}");
        AssertTrue(pipes.Invalid == 3, $"Pipe: expected Invalid 3 (duct, duct, null), got {pipes.Invalid}");
        AssertTrue(pipes.Repeated == 0, $"Pipe: expected Repeated 0, got {pipes.Repeated}");
    }
}
