using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.Core;
using DID.RirKit.Revit;

namespace DID.RirKit.LiveTests;

public static class StairsProbe
{
    [LiveTest(NoTransaction = true)]
    public static void Probe_Landing(Document doc)
    {
        const double mm = 304.8;
        Level b, top;
        using (var t = new Transaction(doc, "lv")) { t.Start(); b = Level.Create(doc, 5000 / mm); top = Level.Create(doc, 8000 / mm); t.Commit(); }
        var type = new FilteredElementCollector(doc).OfClass(typeof(StairsType)).Cast<StairsType>().Where(x => x.ConstructionMethod == StairsConstructionMethod.Assembled).OrderBy(x => x.Id.Value).First();
        var spec = new StairsSpec(b.Id, top.Id, type.Id, 1000 / mm,
            new[] { new StairRunInput(RunKind.Line, new Vec3(0, 0, 0), new Vec3(7000 / mm, 0, 0), Vec3.Zero, 0, 0) },
            new[] { 6 }, 1000 / mm, StairsRunJustification.Center, "p");
        var r = StairsFactory.Build(doc, spec);
        var s = (Stairs)doc.GetElement(r.StairsId);
        var info = $"LEVEL elev {b.Elevation * mm:0.###} projElev {b.ProjectElevation * mm:0.###} top {top.Elevation * mm:0.###}/{top.ProjectElevation * mm:0.###}; stairs base {s.BaseElevation * mm:0.#} top {s.TopElevation * mm:0.#} h {s.Height * mm:0.#} risers {s.ActualRisersNumber} treads {s.ActualTreadsNumber} riserH {s.ActualRiserHeight * mm:0.#} msg[{r.Message}]";
        foreach (var id in r.RunIds)
        {
            var run = (StairsRun)doc.GetElement(id);
            info += $" | run base {run.BaseElevation * mm:0.#} top {run.TopElevation * mm:0.#} risers {run.ActualRisersNumber} treads {run.ActualTreadsNumber}";
        }
        foreach (var id in r.LandingIds) { var l = (StairsLanding)doc.GetElement(id); info += $" | landing base {l.BaseElevation * mm:0.#}"; }
        throw new LiveAssertException(info);
    }
}
