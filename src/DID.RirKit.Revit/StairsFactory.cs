using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.Core;

namespace DID.RirKit.Revit;

/// <summary>
/// Everything needed to build one stair. All lengths are internal feet. Run points are absolute model coordinates;
/// only X/Y are used (curves are plan-projected; runs are created at the base level's elevation).
/// </summary>
public sealed record StairsSpec(ElementId BaseLevelId, ElementId TopLevelId, ElementId TypeId, double Width,
    IReadOnlyList<StairRunInput> Runs, IReadOnlyList<int> LandingAfterSteps, double LandingDepth,
    StairsRunJustification Justification, string Signature);

public sealed record StairsResult(ElementId StairsId, IReadOnlyList<ElementId> RunIds, IReadOnlyList<ElementId> LandingIds,
    int Risers, string Message);

/// <summary>Deletes every warning (collecting its text) and rolls back on errors, so no modal dialog can freeze Revit.</summary>
internal sealed class StairsFailuresPreprocessor : IFailuresPreprocessor
{
    public readonly List<string> Warnings = new();

    public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
    {
        var rollback = false;
        foreach (var message in accessor.GetFailureMessages())
        {
            if (message.GetSeverity() == FailureSeverity.Warning)
            {
                var text = message.GetDescriptionText();
                if (!Warnings.Contains(text)) Warnings.Add(text);
                accessor.DeleteWarning(message);
            }
            else
            {
                Warnings.Add("ERROR: " + message.GetDescriptionText());
                rollback = true;
            }
        }
        return rollback ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
    }
}

/// <summary>
/// Builds native by-component stairs (runs + automatic landings) from line and arc runs.
/// <b>Precondition:</b> the caller has NO open transaction (strategy B/C of tests/live/stairs-spike.md): a StairsEditScope
/// cannot start inside one; <see cref="StairsScopeRunner"/> enforces that. The factory opens its own scope and transactions;
/// on any failure the scope is cancelled and nothing remains. The new stair keeps Revit's default railings.
/// </summary>
public static class StairsFactory
{
    /// <summary>Test hook: runs inside the run transaction after all runs exist (may throw or edit runs). Null in production.</summary>
    internal static Action<Document, IList<StairsRun>>? AfterRunsHook;

    private sealed record Prepared(Level Base, Level Top, StairsType Type, int Risers, double RiserHeight, double TreadDepth, StairPlan Plan);

    /// <summary>Throws <see cref="ArgumentException"/> for input that cannot make a stair. Changes nothing.</summary>
    public static void Validate(Document doc, StairsSpec spec) => Prepare(doc, spec);

    private static Prepared Prepare(Document doc, StairsSpec spec)
    {
        if (doc is null) throw new ArgumentNullException(nameof(doc));
        if (spec is null) throw new ArgumentNullException(nameof(spec));
        if (!(spec.Width > 0) || double.IsInfinity(spec.Width)) throw new ArgumentException("Width must be a positive number.");
        if (spec.Runs is null || spec.Runs.Count == 0) throw new ArgumentException("At least one run curve is required.");
        if (!(spec.LandingDepth >= 0) || double.IsInfinity(spec.LandingDepth)) throw new ArgumentException("Landing depth cannot be negative.");

        var baseLevel = doc.GetElement(spec.BaseLevelId) as Level ?? throw new ArgumentException("Base level not found.");
        var topLevel = doc.GetElement(spec.TopLevelId) as Level ?? throw new ArgumentException("Top level not found.");
        var rise = topLevel.Elevation - baseLevel.Elevation;
        if (!(rise > 0)) throw new ArgumentException("The top level must be above the base level.");

        if (doc.GetElement(spec.TypeId) is not StairsType type)
            throw new ArgumentException("The type is not a stairs type.");
        if (type.ConstructionMethod != StairsConstructionMethod.Assembled)
            throw new ArgumentException($"Stairs type '{type.Name}' is {type.ConstructionMethod}; only by-component (Assembled) stairs are supported.");

        var lengths = new List<double>();
        for (var i = 0; i < spec.Runs.Count; i++)
        {
            var r = spec.Runs[i];
            if (!Finite(r.Start) || !Finite(r.End)) throw new ArgumentException($"Run {i + 1} has invalid points.");
            if (r.Kind == RunKind.Line)
            {
                var len = Math.Sqrt(Math.Pow(r.End.X - r.Start.X, 2) + Math.Pow(r.End.Y - r.Start.Y, 2));
                if (!(len > doc.Application.ShortCurveTolerance)) throw new ArgumentException($"Run {i + 1} has no length in plan.");
                lengths.Add(len);
            }
            else
            {
                if (!Finite(r.Center) || !(r.Radius > 0) || double.IsInfinity(r.Radius) || double.IsNaN(r.SweepRadians))
                    throw new ArgumentException($"Run {i + 1} is not a valid arc.");
                var sweep = Math.Abs(r.SweepRadians);
                if (sweep < 1e-9) throw new ArgumentException($"Run {i + 1} is a zero-length arc.");
                if (sweep >= 2 * Math.PI - 1e-6) throw new ArgumentException($"Run {i + 1} is a full circle; an arc run must be less than 360 degrees.");
                lengths.Add(r.Radius * sweep);
            }
        }

        StairPlan plan;
        int risers;
        try
        {
            risers = StairPlanner.TotalRisers(rise, type.MaxRiserHeight);
            plan = StairPlanner.Plan(risers, lengths, spec.LandingAfterSteps ?? Array.Empty<int>(), type.MinTreadDepth, spec.LandingDepth);
        }
        catch (StairPlanException ex) { throw new ArgumentException(ex.Message, ex); }

        for (var i = 0; i < plan.Pieces.Count; i++)
            if (plan.Pieces[i].Risers < 2)
                throw new ArgumentException($"Run piece {i + 1} would have {plan.Pieces[i].Risers} riser(s); a run needs at least 2 (move the landing step or use fewer curves).");

        // Measured (tests/live/stairs-spike.md was done with a base level at 0): when run elevations are set (stairs with landings), Revit rounds them
        // to the nearest multiple of the riser height counted from project zero (base 5000 -> 5062.5, 4000 -> 3937.5 and an error). Only grid-aligned base levels are exact.
        if (plan.Pieces.Count > 1)
        {
            var h = rise / risers;
            var grid = baseLevel.Elevation / h;
            var offMm = Math.Abs(grid - Math.Round(grid)) * h * 304.8;
            if (offMm > 1.0)
                throw new ArgumentException($"Stairs with landings need the base level elevation ({baseLevel.Elevation * 304.8:0.#} mm) to be a multiple of the riser height ({h * 304.8:0.###} mm), " +
                    $"because Revit snaps run elevations to that grid (nearest: {Math.Round(grid) * h * 304.8:0.#} mm). Use a stair without landing, or a base level on that grid.");
        }

        return new Prepared(baseLevel, topLevel, type, risers, rise / risers, type.MinTreadDepth, plan);
    }

    private static bool Finite(Vec3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);

    public static StairsResult Build(Document doc, StairsSpec spec)
    {
        var prep = Prepare(doc, spec);
        if (doc.IsModifiable)
            throw new InvalidOperationException("A transaction is open; a stairs edit scope cannot start. Use StairsScopeRunner (strategy B) or defer (fallback C).");

        var pre = new StairsFailuresPreprocessor();
        var runIds = new List<ElementId>();
        var landingIds = new List<ElementId>();
        ElementId? stairsId = null;
        var committed = false;
        using var scope = new StairsEditScope(doc, "DID Stairs");
        try
        {
            stairsId = scope.Start(spec.BaseLevelId, spec.TopLevelId);
            using (var t = new Transaction(doc, "DID Stairs runs"))
            {
                Guard(t, pre);
                t.Start();
                try
                {
                    var stairs = (Stairs)doc.GetElement(stairsId);
                    if (stairs.GetTypeId() != spec.TypeId) stairs.ChangeTypeId(spec.TypeId);
                    var runs = CreateRuns(doc, stairsId, spec, prep);
                    foreach (var r in runs) runIds.Add(r.Id);
                    SetElevations(runs, prep);
                    AfterRunsHook?.Invoke(doc, runs);
                    foreach (var p in prep.Plan.LandingAfterPiece)
                        landingIds.AddRange(StairsLanding.CreateAutomaticLanding(doc, runs[p].Id, runs[p + 1].Id));
                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                    throw;
                }
            }
            scope.Commit(pre);
            committed = true;
        }
        catch (Exception ex)
        {
            if (scope.IsActive) scope.Cancel();
            if (committed) RemoveQuietly(doc, stairsId);
            var detail = pre.Warnings.Count > 0 ? " [" + string.Join("; ", pre.Warnings) + "]" : "";
            throw new InvalidOperationException("Stairs build failed: " + ex.Message + detail, ex);
        }

        try
        {
            if (stairsId is null || doc.GetElement(stairsId) is not Stairs built)
                throw new InvalidOperationException("Revit rolled the stairs back" + (pre.Warnings.Count > 0 ? ": " + string.Join("; ", pre.Warnings) : "."));
            using (var t = new Transaction(doc, "DID Stairs source"))
            {
                Guard(t, pre);
                t.Start();
                StairsSource.Write(built, spec.Signature);
                t.Commit();
            }

            var notes = new List<string>(pre.Warnings);
            var tol = doc.Application.ShortCurveTolerance;
            if (spec.Runs.Any(r => Math.Abs(r.End.Z - r.Start.Z) > tol))
                notes.Add("Curves are not horizontal: they were projected onto the plan (Z ignored).");
            return new StairsResult(stairsId, runIds, landingIds, built.ActualRisersNumber, string.Join("; ", notes));
        }
        catch
        {
            RemoveQuietly(doc, stairsId);
            throw;
        }
    }

    /// <summary>Failure handling for every transaction the factory opens: warnings are deleted, errors roll back, and no modal dialog may show
    /// (the journal showed an error dialog "Top elevation of the run should not be less than Extend Below Base" that froze Revit).</summary>
    private static void Guard(Transaction t, IFailuresPreprocessor pre)
    {
        var opts = t.GetFailureHandlingOptions();
        opts.SetFailuresPreprocessor(pre);
        opts.SetForcedModalHandling(false);
        opts.SetClearAfterRollback(true);
        t.SetFailureHandlingOptions(opts);
    }

    private static void RemoveQuietly(Document doc, ElementId? stairsId)
    {
        if (stairsId is null || doc.GetElement(stairsId) is null) return;
        try
        {
            using var t = new Transaction(doc, "DID Stairs cleanup");
            Guard(t, new StairsFailuresPreprocessor());
            t.Start();
            doc.Delete(stairsId);
            t.Commit();
        }
        catch { /* best effort */ }
    }

    private static List<StairsRun> CreateRuns(Document doc, ElementId stairsId, StairsSpec spec, Prepared prep)
    {
        var z = prep.Base.Elevation;
        var runs = new List<StairsRun>();
        foreach (var piece in prep.Plan.Pieces)
        {
            var input = spec.Runs[piece.CurveIndex];
            StairsRun run;
            if (input.Kind == RunKind.Line)
            {
                var dx = input.End.X - input.Start.X;
                var dy = input.End.Y - input.Start.Y;
                var len = Math.Sqrt(dx * dx + dy * dy);
                var a = new XYZ(input.Start.X + dx / len * piece.StartDistance, input.Start.Y + dy / len * piece.StartDistance, z);
                var b = new XYZ(input.Start.X + dx / len * piece.EndDistance, input.Start.Y + dy / len * piece.EndDistance, z);
                run = StairsRun.CreateStraightRun(doc, stairsId, Line.CreateBound(a, b), spec.Justification);
            }
            else
            {
                var sign = input.SweepRadians > 0 ? 1.0 : -1.0;
                var angle0 = Math.Atan2(input.Start.Y - input.Center.Y, input.Start.X - input.Center.X);
                var start = angle0 + sign * piece.StartDistance / input.Radius;
                var included = (piece.EndDistance - piece.StartDistance) / input.Radius;
                run = StairsRun.CreateSpiralRun(doc, stairsId, new XYZ(input.Center.X, input.Center.Y, z), input.Radius, start, included,
                    input.SweepRadians < 0, spec.Justification);
            }
            run.ActualRunWidth = spec.Width;
            runs.Add(run);
        }
        return runs;
    }

    // Spike order: upper run Top then Base, the run below gets its Top last. Done top-down over all runs.
    private static void SetElevations(IList<StairsRun> runs, Prepared prep)
    {
        if (runs.Count < 2) return;
        for (var i = runs.Count - 1; i >= 0; i--)
        {
            var piece = prep.Plan.Pieces[i];
            runs[i].TopElevation = prep.Base.Elevation + (piece.RiserOffset + piece.Risers) * prep.RiserHeight;
            runs[i].BaseElevation = prep.Base.Elevation + piece.RiserOffset * prep.RiserHeight;
        }
    }
}
