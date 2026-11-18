using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>MepSize and the duct-aware FittingChain, against a live document.</summary>
public static class MepSizeTests
{
    private const double MmPerFoot = 304.8;

    [LiveTest]
    public static void MepSize_Pipe_DiameterZeroHeight(Document doc)
    {
        var pipe = Pipe.Create(doc, SystemNamed(doc, "Domestic Cold Water").Id, PipeTypeNamed(doc, "Default").Id,
            AnyLevel(doc).Id, Mm(0, 0, 3000), Mm(3000, 0, 3000));
        pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(50 / MmPerFoot);
        doc.Regenerate();

        var (w, h) = MepSize.Of(pipe);
        AssertNear(50, w * MmPerFoot, 1e-6, "pipe width = diameter (mm)");
        AssertNear(0, h, 1e-9, "pipe height");
        AssertTrue(MepSize.SystemKey(pipe) == SystemNamed(doc, "Domestic Cold Water").Id.Value, "pipe system key");
        AssertTrue(MepSize.Shape(pipe) == ConnectorProfileType.Round, "pipe shape round");
        AssertTrue(MepSize.TypeOf(pipe).Id == PipeTypeNamed(doc, "Default").Id, "pipe type");
    }

    [LiveTest]
    public static void MepSize_RoundDuct(Document doc)
    {
        var type = DuctTypeOf(doc, ConnectorProfileType.Round);
        var duct = MakeDuct(doc, type, 300, 0, Mm(0, 0, 3000), Mm(3000, 0, 3000));
        doc.Regenerate();

        var (w, h) = MepSize.Of(duct);
        AssertNear(300, w * MmPerFoot, 1e-6, "round duct diameter (mm)");
        AssertNear(0, h, 1e-9, "round duct height");
        AssertTrue(MepSize.Shape(duct) == ConnectorProfileType.Round, "round duct shape");
        AssertTrue(MepSize.TypeOf(duct).Id == type.Id, "duct type");
    }

    [LiveTest]
    public static void MepSize_RectDuct(Document doc)
    {
        var type = DuctTypeOf(doc, ConnectorProfileType.Rectangular);
        var duct = MakeDuct(doc, type, 600, 300, Mm(0, 0, 3000), Mm(3000, 0, 3000));
        doc.Regenerate();

        var (w, h) = MepSize.Of(duct);
        AssertNear(600, w * MmPerFoot, 1e-6, "rect duct width (mm)");
        AssertNear(300, h * MmPerFoot, 1e-6, "rect duct height (mm)");
        AssertTrue(MepSize.SystemKey(duct) == DuctSystemNamed(doc, "Supply Air").Id.Value, "duct system key");
        AssertTrue(MepSize.Shape(duct) == ConnectorProfileType.Rectangular, "rect duct shape");
    }

    [LiveTest]
    public static void FittingChain_DuctElbow_Found(Document doc)
    {
        var type = DuctTypeOf(doc, ConnectorProfileType.Round);
        var a = MakeDuct(doc, type, 300, 0, Mm(0, 0, 3000), Mm(3000, 0, 3000));
        var b = MakeDuct(doc, type, 300, 0, Mm(3000, 0, 3000), Mm(3000, 3000, 3000));
        doc.Regenerate();

        var elbow = doc.Create.NewElbowFitting(ConnectorNear(a, Mm(3000, 0, 3000)), ConnectorNear(b, Mm(3000, 0, 3000)));
        doc.Regenerate();

        var chain = FittingChain.At(a, 1);
        AssertTrue(chain.Count == 1 && chain[0].Id == elbow.Id, $"expected only the elbow, found {chain.Count} fittings");
        AssertTrue(FittingChain.At(a, 0).Count == 0, "free start has no fittings");
    }
}
