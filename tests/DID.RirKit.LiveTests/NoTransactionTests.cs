using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>Deletes warnings (and logs them) and rolls back on errors, so no modal dialog can appear.</summary>
public sealed class DeleteWarningsPreprocessor : IFailuresPreprocessor
{
    public readonly List<string> Deleted = new();

    public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
    {
        bool rollback = false;
        foreach (var message in accessor.GetFailureMessages())
        {
            if (message.GetSeverity() == FailureSeverity.Warning)
            {
                Deleted.Add(message.GetDescriptionText());
                accessor.DeleteWarning(message);
            }
            else rollback = true;
        }
        return rollback ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
    }
}

/// <summary>
/// Tests that need no transaction open (StairsEditScope). Run with <c>LiveRunner.RunAllNoTransaction</c>.
/// </summary>
public static class NoTransactionTests
{
    const double Mm = 304.8;

    /// <summary>Trivial: proves the runner really runs without an open transaction.</summary>
    [LiveTest(NoTransaction = true)]
    public static void NoTransaction_Smoke(Document doc)
    {
        AssertTrue(!doc.IsModifiable, "document must not be modifiable at the start of a no-transaction test");
    }

    /// <summary>Builds a level and a one-run stair inside a StairsEditScope; the runner's group rollback must remove everything.</summary>
    [LiveTest(NoTransaction = true)]
    public static void NoTransaction_StairBuild_LeavesCountUnchanged(Document doc)
    {
        var l1 = AnyLevel(doc);
        ElementId topId;
        using (var t = new Transaction(doc, "test level"))
        {
            t.Start();
            var top = Level.Create(doc, l1.ProjectElevation + 3000 / Mm);
            topId = top.Id;
            t.Commit();
        }

        var preprocessor = new DeleteWarningsPreprocessor();
        using var scope = new StairsEditScope(doc, "test stairs");
        try
        {
            var stairsId = scope.Start(l1.Id, topId);
            using (var t = new Transaction(doc, "test run"))
            {
                t.Start();
                // 16 risers of 187.5 mm = 15 treads of 250 mm = 3750 mm of run (see tests/live/stairs-spike.md, Run length rule).
                var run = StairsRun.CreateStraightRun(doc, stairsId,
                    Line.CreateBound(new XYZ(0, 0, l1.ProjectElevation), new XYZ(3750 / Mm, 0, l1.ProjectElevation)), StairsRunJustification.Center);
                run.ActualRunWidth = 1000 / Mm;
                t.Commit();
            }
            scope.Commit(preprocessor);
            var stairs = (Stairs)doc.GetElement(stairsId);
            AssertTrue(stairs.ActualRisersNumber == 16, "expected 16 risers, got " + stairs.ActualRisersNumber);
            AssertTrue(stairs.GetStairsRuns().Count == 1, "expected one run");
        }
        finally
        {
            if (scope.IsActive) scope.Cancel();
        }
    }
}
