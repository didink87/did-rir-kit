using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

public static class SmokeTests
{
    /// <summary>Creates one pipe and checks its length; the runner rolls it back.</summary>
    [LiveTest]
    public static void Smoke_PipeCreate_RollsBack(Document doc)
    {
        var level = AnyLevel(doc);
        var pipeType = PipeTypeNamed(doc, "Default");
        var system = SystemNamed(doc, "Domestic Cold Water");

        var pipe = Pipe.Create(doc, system.Id, pipeType.Id, level.Id,
            Mm(0, 0, 3000), Mm(3000, 0, 3000));

        AssertTrue(pipe is not null, "Pipe.Create returned null");
        var curve = (pipe!.Location as LocationCurve)?.Curve;
        AssertTrue(curve is not null, "pipe has no location curve");
        AssertNear(3000 / 304.8, curve!.Length, 1e-6, "pipe length should be 3000 mm");
    }
}
