using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>
/// PipeSource, PipeFactory and FittingChain against a live document. Pipes use type 'Default',
/// system 'Domestic Cold Water', 50 mm diameter, at elevation 3000 mm.
/// </summary>
public static class PipeTests
{
    private const double MmPerFoot = 304.8;
    private const double Z = 3000;

    [LiveTest]
    public static void Pipe_Create_SetsDiameterAndSource(Document doc)
    {
        var spec = Spec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 50);
        var pipe = PipeFactory.Create(doc, spec);

        AssertNear(50, DiameterMm(pipe), 0.01, "pipe diameter (mm)");
        AssertTrue(PipeSource.TryRead(pipe, out var start, out var end), "PipeSource.TryRead should find the source");
        AssertTrue(start.IsAlmostEqualTo(spec.Start, 1e-9), $"stored start {start} != {spec.Start}");
        AssertTrue(end.IsAlmostEqualTo(spec.End, 1e-9), $"stored end {end} != {spec.End}");
    }

    [LiveTest]
    public static void Pipe_Update_Unchanged_ReturnsUnchanged(Document doc)
    {
        var spec = Spec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 50);
        var pipe = PipeFactory.Create(doc, spec);
        doc.Regenerate();

        var change = PipeFactory.Update(pipe, spec, doc.Application.VertexTolerance);
        AssertTrue(change == PipeChange.Unchanged, $"expected Unchanged, got {change}");
    }

    [LiveTest]
    public static void Pipe_Update_Unchanged_KeepsFittings(Document doc)
    {
        var (a, specA, b, specB, elbow) = ElbowPair(doc);
        var fullFeet = specA.Start.DistanceTo(specA.End);
        var trimmedA = CurveOf(a).Length;
        var trimmedB = CurveOf(b).Length;
        AssertTrue(trimmedA < fullFeet - 1 / MmPerFoot, $"pipe A should be trimmed by the elbow ({trimmedA * MmPerFoot:F1} mm)");

        var tol = doc.Application.VertexTolerance;
        var changeA = PipeFactory.Update(a, specA, tol);
        var changeB = PipeFactory.Update(b, specB, tol);
        doc.Regenerate();

        AssertTrue(changeA == PipeChange.Unchanged, $"pipe A: expected Unchanged, got {changeA}");
        AssertTrue(changeB == PipeChange.Unchanged, $"pipe B: expected Unchanged, got {changeB}");
        AssertTrue(elbow.IsValidObject && doc.GetElement(elbow.Id) is not null, "elbow should still exist");
        AssertNear(trimmedA, CurveOf(a).Length, 1e-9, "pipe A length should stay trimmed");
        AssertNear(trimmedB, CurveOf(b).Length, 1e-9, "pipe B length should stay trimmed");
        AssertTrue(FittingChain.At(a, 1).Any(f => f.Id == elbow.Id), "pipe A end 1 should still connect to the elbow");
    }

    [LiveTest]
    public static void Pipe_Update_Moved_DeletesFittingsAndMoves(Document doc)
    {
        var (a, specA, _, _, elbow) = ElbowPair(doc);
        var moved = specA with { End = Mm(3500, 0, Z) };

        var change = PipeFactory.Update(a, moved, doc.Application.VertexTolerance);
        doc.Regenerate();

        AssertTrue(change == PipeChange.Updated, $"expected Updated, got {change}");
        AssertTrue(!elbow.IsValidObject, "old elbow should be deleted");
        var curve = CurveOf(a);
        AssertTrue(curve.GetEndPoint(0).IsAlmostEqualTo(moved.Start, 1e-9), $"start {curve.GetEndPoint(0)} != {moved.Start}");
        AssertTrue(curve.GetEndPoint(1).IsAlmostEqualTo(moved.End, 1e-9), $"end {curve.GetEndPoint(1)} != {moved.End}");
        AssertTrue(PipeSource.TryRead(a, out _, out var storedEnd) && storedEnd.IsAlmostEqualTo(moved.End, 1e-9),
            "stored source should be the new spec");
    }

    [LiveTest]
    public static void Pipe_Update_DiameterChange_IsUpdated(Document doc)
    {
        var spec = Spec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 50);
        var pipe = PipeFactory.Create(doc, spec);
        doc.Regenerate();

        var change = PipeFactory.Update(pipe, spec with { Diameter = 80 / MmPerFoot }, doc.Application.VertexTolerance);
        doc.Regenerate();

        AssertTrue(change == PipeChange.Updated, $"expected Updated, got {change}");
        AssertNear(80, DiameterMm(pipe), 0.01, "pipe diameter (mm)");
    }

    [LiveTest]
    public static void Pipe_Update_SystemTypeChange_IsApplied(Document doc)
    {
        var spec = Spec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 50);
        var pipe = PipeFactory.Create(doc, spec);
        doc.Regenerate();

        var other = SystemNamed(doc, "Domestic Hot Water").Id;
        var change = PipeFactory.Update(pipe, spec with { SystemTypeId = other }, doc.Application.VertexTolerance);
        doc.Regenerate();

        AssertTrue(change == PipeChange.Updated, $"expected Updated, got {change}");
        var actual = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId();
        AssertTrue(actual == other, $"system type {actual} != {other}");
        AssertTrue(PipeFactory.Update(pipe, spec with { SystemTypeId = other }, doc.Application.VertexTolerance) == PipeChange.Unchanged,
            "second update with the same spec should be Unchanged");
    }

    /// <summary>
    /// Found in Task 12: a pipe in Project1 read system type -1 (undefined). Setting
    /// RBS_PIPING_SYSTEM_TYPE_PARAM then returned true but changed nothing, so every solve re-updated
    /// the pipe and Add Pipe Connection reported "mixed piping systems" at its joints. Deleting the
    /// pipe's MEP system element reproduces that state deterministically.
    /// </summary>
    [LiveTest]
    public static void Pipe_Update_UndefinedSystemType_IsRepaired(Document doc)
    {
        var spec = Spec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 50);
        var pipe = PipeFactory.Create(doc, spec);
        doc.Regenerate();
        AssertTrue(pipe.MEPSystem is not null, "setup: a new pipe should get its own MEP system");
        doc.Delete(pipe.MEPSystem!.Id);
        doc.Regenerate();
        var setup = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId();
        AssertTrue(setup == ElementId.InvalidElementId, $"setup: system type should read undefined (-1), reads {setup}");

        var tol = doc.Application.VertexTolerance;
        var change = PipeFactory.Update(pipe, spec, tol);
        doc.Regenerate();

        AssertTrue(change == PipeChange.Updated, $"expected Updated, got {change}");
        var actual = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId();
        AssertTrue(actual == spec.SystemTypeId, $"system type should be repaired to {spec.SystemTypeId}, is {actual}");
        var again = PipeFactory.Update(pipe, spec, tol);
        AssertTrue(again == PipeChange.Unchanged, $"second update should be Unchanged, got {again}");
    }

    [LiveTest]
    public static void Pipe_Update_OffTableDiameter_Unchanged(Document doc)
    {
        // 55 mm is not in the size table of 'Default'; the plan warns but still creates the pipe.
        var spec = Spec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), 55);
        var pipe = PipeFactory.Create(doc, spec);
        doc.Regenerate();
        AssertNear(55, DiameterMm(pipe), 0.01, "off-table diameter read back (mm)");

        var change = PipeFactory.Update(pipe, spec, doc.Application.VertexTolerance);
        AssertTrue(change == PipeChange.Unchanged, $"expected Unchanged, got {change}");

        var resized = PipeFactory.Update(pipe, spec with { Diameter = 80 / MmPerFoot }, doc.Application.VertexTolerance);
        AssertTrue(resized == PipeChange.Updated, $"55 -> 80 mm: expected Updated, got {resized}");
        AssertNear(80, DiameterMm(pipe), 0.01, "diameter after 55 -> 80 (mm)");
    }

    [LiveTest]
    public static void FittingChain_ReducingTee_FindsBothFittings(Document doc)
    {
        var (_, _, branch, created) = ReducingTee(doc);
        AssertTrue(created.Count == 2, $"setup: reducing tee should create 2 fittings, created {created.Count}");

        var chain = FittingChain.At(branch, 0);
        AssertTrue(chain.Count == 2, $"expected 2 fittings in the chain, found {chain.Count}");
        AssertTrue(created.All(id => chain.Any(f => f.Id == id)), "chain should be exactly the tee and the reducer");
    }

    [LiveTest]
    public static void FittingChain_DeleteAt_LeavesNoOrphans(Document doc)
    {
        int before = FittingCount(doc);
        var (_, _, branch, created) = ReducingTee(doc);
        AssertTrue(FittingCount(doc) == before + created.Count && created.Count == 2,
            $"setup: expected {before + 2} fittings after the tee, found {FittingCount(doc)}");

        int deleted = FittingChain.DeleteAt(branch, 0);
        doc.Regenerate();

        AssertTrue(deleted == 2, $"DeleteAt should report 2, reported {deleted}");
        AssertTrue(FittingCount(doc) == before, $"fitting count should return to {before}, is {FittingCount(doc)}");
    }

    [LiveTest]
    public static void CheckDiameter_InTable_IsNull(Document doc)
    {
        var message = PipeFactory.CheckDiameter(PipeTypeNamed(doc, "Default"), 50 / MmPerFoot);
        AssertTrue(message is null, $"expected null, got '{message}'");
    }

    [LiveTest]
    public static void CheckDiameter_NotInTable_SuggestsNearest(Document doc)
    {
        var message = PipeFactory.CheckDiameter(PipeTypeNamed(doc, "Default"), 55 / MmPerFoot);
        AssertTrue(message is not null && message.Contains("Nearest size"), $"expected a 'Nearest size' message, got '{message}'");
    }

    // ---- helpers ----

    private static PipeSpec Spec(Document doc, XYZ start, XYZ end, double diameterMm)
    {
        return new PipeSpec(SystemNamed(doc, "Domestic Cold Water").Id, PipeTypeNamed(doc, "Default").Id,
            AnyLevel(doc).Id, start, end, diameterMm / MmPerFoot);
    }

    /// <summary>Two 3000 mm pipes meeting at a right angle at (3000, 0), joined by an elbow.</summary>
    private static (Pipe A, PipeSpec SpecA, Pipe B, PipeSpec SpecB, FamilyInstance Elbow) ElbowPair(Document doc)
    {
        var corner = Mm(3000, 0, Z);
        var specA = Spec(doc, Mm(0, 0, Z), corner, 50);
        var specB = Spec(doc, corner, Mm(3000, 3000, Z), 50);
        var a = PipeFactory.Create(doc, specA);
        var b = PipeFactory.Create(doc, specB);
        doc.Regenerate();

        var elbow = doc.Create.NewElbowFitting(ConnectorNear(a, corner), ConnectorNear(b, corner));
        doc.Regenerate();
        return (a, specA, b, specB, elbow);
    }

    /// <summary>
    /// 100 mm main split at (3000, 0) plus a 50 mm branch towards +Y; returns the ids of every
    /// fitting the tee call created (tee + reducer).
    /// </summary>
    private static (Pipe Main1, Pipe Main2, Pipe Branch, System.Collections.Generic.List<ElementId> Created) ReducingTee(Document doc)
    {
        var node = Mm(3000, 0, Z);
        var main1 = PipeFactory.Create(doc, Spec(doc, Mm(0, 0, Z), node, 100));
        var main2 = PipeFactory.Create(doc, Spec(doc, node, Mm(6000, 0, Z), 100));
        var branch = PipeFactory.Create(doc, Spec(doc, node, Mm(3000, 3000, Z), 50));
        doc.Regenerate();

        var before = FittingIds(doc);
        doc.Create.NewTeeFitting(ConnectorNear(main1, node), ConnectorNear(main2, node), ConnectorNear(branch, node));
        doc.Regenerate();
        var created = FittingIds(doc).Where(id => !before.Contains(id)).ToList();
        return (main1, main2, branch, created);
    }

    private static System.Collections.Generic.HashSet<ElementId> FittingIds(Document doc)
    {
        return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_PipeFitting)
            .WhereElementIsNotElementType().ToElementIds().ToHashSet();
    }

    private static int FittingCount(Document doc) => FittingIds(doc).Count;

    private static Curve CurveOf(Pipe pipe) => ((LocationCurve)pipe.Location).Curve;

    private static double DiameterMm(Pipe pipe)
    {
        return pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble() * MmPerFoot;
    }
}
