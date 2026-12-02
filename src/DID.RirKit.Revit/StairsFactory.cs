using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.Core;

namespace DID.RirKit.Revit;

/// <summary>
/// Everything needed to build one stair. All lengths are internal feet. Run points are absolute model coordinates;
/// only X/Y are used (curves are plan-projected; each run's path is placed at base level + its riser offset, which sets its elevations).
/// <paramref name="TopLanding"/> (optional): the corners of a closed polygon in plan, in order; a sketched landing of that shape is added at the top level,
/// joined to the last run.
/// </summary>
public sealed record StairsSpec(ElementId BaseLevelId, ElementId TopLevelId, ElementId TypeId, double Width,
    IReadOnlyList<StairRunInput> Runs, IReadOnlyList<int> LandingAfterSteps, double LandingDepth,
    StairsRunJustification Justification, string Signature, IReadOnlyList<Vec3>? TopLanding = null);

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
/// <see cref="Update"/> has the same precondition: in place it keeps the ElementId; a failure, or a base level change that leaves a stale riser count, rebuilds (new ElementId).
/// </summary>
public static class StairsFactory
{
    /// <summary>Test-only hook (null in production, not thread-safe: tests run one at a time on the Revit thread): runs inside the run transaction after all runs exist.</summary>
    internal static Action<Document, IList<StairsRun>>? AfterRunsHook;

    private sealed record Prepared(Level Base, Level Top, StairsType Type, int Risers, double RiserHeight, double TreadDepth, StairPlan Plan);

    /// <summary>Throws <see cref="ArgumentException"/> for input that cannot make a stair. Changes nothing.</summary>
    public static void Validate(Document doc, StairsSpec spec) => Prepare(doc, spec);

    /// <summary>Largest arc sweep accepted (355 degrees plus a small epsilon).</summary>
    private const double MaxArcSweep = 355 * Math.PI / 180 + 1e-6;

    private static Prepared Prepare(Document doc, StairsSpec spec)
    {
        if (doc is null) throw new ArgumentNullException(nameof(doc));
        if (spec is null) throw new ArgumentNullException(nameof(spec));
        if (!(spec.Width > 0) || double.IsInfinity(spec.Width)) throw new ArgumentException("Width must be a positive number.");
        if (spec.Runs is null || spec.Runs.Count == 0) throw new ArgumentException("At least one run curve is required.");
        if (!(spec.LandingDepth >= 0) || double.IsInfinity(spec.LandingDepth)) throw new ArgumentException("Landing depth cannot be negative.");

        if (spec.TopLanding is { Count: > 0 } corners)
        {
            if (corners.Count < 3) throw new ArgumentException("The top landing needs at least 3 corners.");
            if (corners.Any(c => !Finite(c))) throw new ArgumentException("The top landing has invalid points.");
        }

        var baseLevel = doc.GetElement(spec.BaseLevelId) as Level ?? throw new ArgumentException("Base level not found.");
        var topLevel = doc.GetElement(spec.TopLevelId) as Level ?? throw new ArgumentException("Top level not found.");
        var rise = topLevel.ProjectElevation - baseLevel.ProjectElevation;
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
                if (sweep > MaxArcSweep) throw new ArgumentException($"Run {i + 1} is an arc of {sweep * 180 / Math.PI:0.#} degrees; an arc run can be at most 355 degrees (use two arcs for more).");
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
        // No `using`: once Commit has started the scope must never be cancelled or disposed (see CommitScope).
        var scope = new StairsEditScope(doc, "DID Stairs");
        var commitStarted = false;
        string? commitNote = null;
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
                    AfterRunsHook?.Invoke(doc, runs);
                    foreach (var p in prep.Plan.LandingAfterPiece)
                        landingIds.AddRange(StairsLanding.CreateAutomaticLanding(doc, runs[p].Id, runs[p + 1].Id));
                    if (spec.TopLanding is { Count: >= 3 }) landingIds.Add(CreateTopLanding(doc, stairsId, spec, prep));
                    RequireCommitted(t.Commit(), "runs", pre);
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                    throw;
                }
            }
            commitStarted = true;
            commitNote = CommitScope(scope, pre);
        }
        catch (Exception ex)
        {
            if (!commitStarted) CancelScope(scope);
            var detail = pre.Warnings.Count > 0 ? " [" + string.Join("; ", pre.Warnings) + "]" : "";
            throw new InvalidOperationException("Stairs build failed: " + ex.Message + detail, ex);
        }
        finally
        {
            if (!commitStarted) scope.Dispose();
        }
        if (commitNote is not null) pre.Warnings.Add(commitNote);

        try
        {
            if (stairsId is null || doc.GetElement(stairsId) is not Stairs built)
                throw new InvalidOperationException("Revit rolled the stairs back" + (pre.Warnings.Count > 0 ? ": " + string.Join("; ", pre.Warnings) : "."));
            using (var t = new Transaction(doc, "DID Stairs source"))
            {
                Guard(t, pre);
                t.Start();
                StairsSource.Write(built, spec.Signature);
                RequireCommitted(t.Commit(), "source", pre);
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

    /// <summary>Test-only (not thread-safe): which path the last <see cref="Update"/> took ("none", "unpinned", "in-place", "rebuild").</summary>
    internal static string? LastUpdatePath;

    /// <summary>Test-only (null in production): runs inside the in-place update transaction after the new runs exist (inject a failure to exercise the rebuild fallback).</summary>
    internal static Action<Document, IList<StairsRun>>? AfterUpdateRunsHook;

    /// <summary>True when the stair is valid and its stored signature equals the spec's signature.</summary>
    public static bool IsUpToDate(Stairs stairs, StairsSpec spec)
    {
        if (stairs is null || spec is null || !stairs.IsValidObject) return false;
        return StairsSource.TryRead(stairs, out var sig) && sig == spec.Signature;
    }

    /// <summary>
    /// Brings <paramref name="existing"/> in line with <paramref name="spec"/>. Same precondition as <see cref="Build"/> (no open transaction).
    /// <list type="bullet">
    /// <item>Up to date: returned as is (path "none").</item>
    /// <item>Not pinned: returned untouched with an explanatory Message (path "unpinned").</item>
    /// <item>Otherwise path "in-place": <c>StairsEditScope.Start(existing.Id)</c>, new runs and landings are created, the old ones deleted, type and top level
    /// set when they differ; the stair keeps its ElementId and its railings (see stairs-spike.md). Measured live (Project1): radius, width, landing
    /// add/move/remove, top level and type changes work in place.</item>
    /// <item>Path "rebuild": a BASE level change rebuilds when it changes the riser count (the edit scope leaves a stale count, which the post-commit check catches;
    /// measured through the component: base 0 to 500 mm under a 3000 mm top gave a new stair id with 14 instead of 16 risers and run elevations relative to the new base);
    /// when the riser count stays the same the stair is updated in place (same ElementId). Any in-place failure also rebuilds (scope cancelled, nothing changed). <see cref="Build"/> makes a new stair, pins it when the old one was pinned, then deletes the old one:
    /// new ElementId and Revit's default railings (tested: Update_BaseLevelChange_Rebuilds, Update_InPlaceFailure_RebuildsPinned).</item>
    /// </list>
    /// The signature is written after success. Validation errors (ArgumentException) are thrown before anything is touched.
    /// <b>Failure window:</b> when the post-commit verification of an in-place update fails and the rebuild then fails too, the stale old stair is left
    /// in the document with its OLD signature (never two stairs); the next Update sees the signature mismatch and tries again, so it self-heals.
    /// </summary>
    public static StairsResult Update(Document doc, Stairs existing, StairsSpec spec)
    {
        if (existing is null) throw new ArgumentNullException(nameof(existing));
        var prep = Prepare(doc, spec);
        if (IsUpToDate(existing, spec))
        {
            LastUpdatePath = "none";
            return Describe(existing, "");
        }
        if (!existing.Pinned)
        {
            LastUpdatePath = "unpinned";
            return Describe(existing, "The stairs is not pinned (the user moved or unpinned it), so it was left unchanged.");
        }
        if (doc.IsModifiable)
            throw new InvalidOperationException("A transaction is open; a stairs edit scope cannot start. Use StairsScopeRunner (strategy B) or defer (fallback C).");

        try
        {
            var r = UpdateInPlace(doc, existing, spec, prep);
            LastUpdatePath = "in-place";
            return r;
        }
        catch (Exception ex) when (ex is not ArgumentException)
        {
            var inPlaceError = ex.Message;
            var oldId = existing.Id;
            var wasPinned = existing.Pinned;
            var built = Build(doc, spec);   // on failure Build leaves nothing behind and the old stair stays untouched
            try
            {
                if (wasPinned) SetPinned(doc, built.StairsId);
                DeleteOld(doc, oldId);
            }
            catch
            {
                RemoveQuietly(doc, built.StairsId);   // never leave two stairs; the old one stays intact
                throw;
            }
            LastUpdatePath = "rebuild";
            var note = "Updated by rebuilding (in-place edit failed: " + inPlaceError + ")" + (wasPinned ? "; the rebuilt stairs was pinned like the old one" : "");
            return built with { Message = Join(built.Message, note) };
        }
    }

    /// <summary>Pins the element in its own transaction (no transaction may be open). Used for a stair built outside RIR's transaction chain.</summary>
    public static void Pin(Document doc, ElementId id) => SetPinned(doc, id);

    private static void SetPinned(Document doc, ElementId id)
    {
        using var t = new Transaction(doc, "DID Stairs pin");
        var pre = new StairsFailuresPreprocessor();
        Guard(t, pre);
        t.Start();
        doc.GetElement(id).Pinned = true;
        RequireCommitted(t.Commit(), "pin", pre);
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + "; " + b;

    private static StairsResult Describe(Stairs s, string message) =>
        new(s.Id, s.GetStairsRuns().ToList(), s.GetStairsLandings().ToList(), s.ActualRisersNumber, message);

    private static void DeleteOld(Document doc, ElementId id)
    {
        if (doc.GetElement(id) is null) return;
        using var t = new Transaction(doc, "DID Stairs delete old");
        Guard(t, new StairsFailuresPreprocessor());
        t.Start();
        var e = doc.GetElement(id);
        if (e.Pinned) e.Pinned = false;
        doc.Delete(id);
        if (t.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("The old stairs could not be deleted.");
    }

    private static StairsResult UpdateInPlace(Document doc, Stairs existing, StairsSpec spec, Prepared prep)
    {
        var pre = new StairsFailuresPreprocessor();
        var stairsId = existing.Id;
        var runIds = new List<ElementId>();
        var landingIds = new List<ElementId>();
        var scope = new StairsEditScope(doc, "DID Stairs update");
        var commitStarted = false;
        string? commitNote = null;
        try
        {
            if (scope.Start(stairsId) != stairsId) throw new InvalidOperationException("Edit scope returned a different stairs id.");
            using (var t = new Transaction(doc, "DID Stairs update runs"))
            {
                Guard(t, pre);
                t.Start();
                try
                {
                    var stairs = (Stairs)doc.GetElement(stairsId);
                    var oldRuns = stairs.GetStairsRuns().ToList();
                    var oldLandings = stairs.GetStairsLandings().ToList();
                    // Keep base < top at every step: when the top moves up set it first, otherwise the base first.
                    var curTop = (doc.GetElement(stairs.get_Parameter(BuiltInParameter.STAIRS_TOP_LEVEL_PARAM).AsElementId()) as Level)?.ProjectElevation ?? double.MinValue;
                    if (prep.Top.ProjectElevation > curTop)
                    {
                        SetLevel(stairs, BuiltInParameter.STAIRS_TOP_LEVEL_PARAM, spec.TopLevelId);
                        SetLevel(stairs, BuiltInParameter.STAIRS_BASE_LEVEL_PARAM, spec.BaseLevelId);
                    }
                    else
                    {
                        SetLevel(stairs, BuiltInParameter.STAIRS_BASE_LEVEL_PARAM, spec.BaseLevelId);
                        SetLevel(stairs, BuiltInParameter.STAIRS_TOP_LEVEL_PARAM, spec.TopLevelId);
                    }
                    if (stairs.GetTypeId() != spec.TypeId) stairs.ChangeTypeId(spec.TypeId);
                    var runs = CreateRuns(doc, stairsId, spec, prep);
                    foreach (var r in runs) runIds.Add(r.Id);
                    AfterUpdateRunsHook?.Invoke(doc, runs);
                    foreach (var p in prep.Plan.LandingAfterPiece)
                        landingIds.AddRange(StairsLanding.CreateAutomaticLanding(doc, runs[p].Id, runs[p + 1].Id));
                    if (spec.TopLanding is { Count: >= 3 }) landingIds.Add(CreateTopLanding(doc, stairsId, spec, prep));
                    foreach (var id in oldLandings) if (doc.GetElement(id) is not null) doc.Delete(id);
                    foreach (var id in oldRuns) if (doc.GetElement(id) is not null) doc.Delete(id);
                    RequireCommitted(t.Commit(), "update runs", pre);
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded()) t.RollBack();
                    throw;
                }
            }
            commitStarted = true;
            commitNote = CommitScope(scope, pre);
        }
        catch (Exception ex)
        {
            if (!commitStarted) CancelScope(scope);
            var detail = pre.Warnings.Count > 0 ? " [" + string.Join("; ", pre.Warnings) + "]" : "";
            throw new InvalidOperationException("Stairs in-place update failed: " + ex.Message + detail, ex);
        }
        finally
        {
            if (!commitStarted) scope.Dispose();
        }
        if (commitNote is not null) pre.Warnings.Add(commitNote);

        if (doc.GetElement(stairsId) is not Stairs updated)
            throw new InvalidOperationException("Revit rolled the stairs update back" + (pre.Warnings.Count > 0 ? ": " + string.Join("; ", pre.Warnings) : "."));

        // StairsEditScope.Commit returns void, so verify the outcome: the new ids exist, the old ones are gone, the geometry matches the plan.
        // A mismatch throws, which sends Update to the rebuild path. The signature is written only after this check.
        var liveRuns = updated.GetStairsRuns();
        if (runIds.Any(id => doc.GetElement(id) is not StairsRun) || landingIds.Any(id => doc.GetElement(id) is not StairsLanding)
            || liveRuns.Count != runIds.Count || updated.GetStairsLandings().Count != landingIds.Count || !liveRuns.All(runIds.Contains))
            throw new InvalidOperationException("After the edit scope the stairs runs/landings do not match the plan (the scope probably rolled back).");
        var sumRisers = runIds.Sum(id => ((StairsRun)doc.GetElement(id)).ActualRisersNumber);
        if (sumRisers != prep.Risers)
            throw new InvalidOperationException($"After the edit scope the runs have {sumRisers} risers, expected {prep.Risers}.");

        // Geometry is correct now. If the signature cannot be stored, do NOT rebuild: warn; the stale signature makes the next Update redo it.
        string? sigWarning = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var t = new Transaction(doc, "DID Stairs source");
                Guard(t, pre);
                t.Start();
                StairsSource.Write(updated, spec.Signature);
                RequireCommitted(t.Commit(), "source", pre);
                sigWarning = null;
                break;
            }
            catch (Exception ex) { sigWarning = "The stairs was updated but its signature could not be stored (" + ex.Message + "); the next update will redo it."; }
        }
        var notes = new List<string>(pre.Warnings);
        if (sigWarning is not null) notes.Add(sigWarning);
        var tol = doc.Application.ShortCurveTolerance;
        if (spec.Runs.Any(r => Math.Abs(r.End.Z - r.Start.Z) > tol))
            notes.Add("Curves are not horizontal: they were projected onto the plan (Z ignored).");
        return new StairsResult(stairsId, runIds, landingIds, updated.ActualRisersNumber, string.Join("; ", notes));
    }

    private static void SetLevel(Stairs stairs, BuiltInParameter bip, ElementId levelId)
    {
        var p = stairs.get_Parameter(bip) ?? throw new InvalidOperationException($"Stairs has no parameter {bip}.");
        if (p.AsElementId() == levelId) return;
        if (p.IsReadOnly || !p.Set(levelId)) throw new InvalidOperationException($"Could not change {bip}.");
    }

    /// <summary>Failure handling for every transaction the factory opens: warnings are deleted, errors roll back, and no modal dialog may show
    /// (the journal showed an error dialog "Top elevation of the run should not be less than Extend Below Base" that froze Revit).</summary>
    internal static void Guard(Transaction t, IFailuresPreprocessor pre)
    {
        var opts = t.GetFailureHandlingOptions();
        opts.SetFailuresPreprocessor(pre);
        opts.SetForcedModalHandling(false);
        opts.SetClearAfterRollback(true);
        t.SetFailureHandlingOptions(opts);
    }

    /// <summary>Commits the edit scope. Revit raises DocumentChanged inside Commit; when a handler throws, the exception comes out of Commit although the
    /// transaction already succeeded (journal: "Transaction Successful: DID Stairs", then "Exception during DocumentChanged Event"). Cancelling or
    /// disposing the scope after that is an AccessViolation that kills Revit (seen 3 times), so the scope is left alone and the caller verifies the
    /// stairs instead. Returns a note for the user when Commit threw, else null.</summary>
    private static string? CommitScope(StairsEditScope scope, StairsFailuresPreprocessor pre)
    {
        try { scope.Commit(pre); return null; }
        catch (Exception ex)
        {
            return "Revit reported an error after the stairs was committed (" + ex.GetType().Name + ": " + ex.Message + "); the result was verified.";
        }
    }

    /// <summary>Cancels a scope that was never committed (safe only before Commit started).</summary>
    private static void CancelScope(StairsEditScope scope)
    {
        try { if (scope.IsActive) scope.Cancel(); } catch { /* the original failure is the one to report */ }
    }

    private static void RequireCommitted(TransactionStatus status, string what, StairsFailuresPreprocessor pre)
    {
        if (status != TransactionStatus.Committed)
            throw new InvalidOperationException($"Revit rolled back the stairs {what} transaction ({status})" + (pre.Warnings.Count > 0 ? ": " + string.Join("; ", pre.Warnings) : "."));
    }

    private static void RemoveQuietly(Document doc, ElementId? stairsId)
    {
        if (stairsId is null || doc.GetElement(stairsId) is null) return;
        try
        {
            using var t = new Transaction(doc, "DID Stairs cleanup");
            Guard(t, new StairsFailuresPreprocessor());
            t.Start();
            var e = doc.GetElement(stairsId);
            if (e.Pinned) e.Pinned = false;   // a pinned element cannot be deleted
            doc.Delete(stairsId);
            t.Commit();
        }
        catch { /* best effort */ }
    }

    /// <summary>The top landing: a sketched landing whose outline is the given polygon, at the top level (curves at its elevation).</summary>
    private static ElementId CreateTopLanding(Document doc, ElementId stairsId, StairsSpec spec, Prepared prep)
    {
        var z = prep.Top.ProjectElevation;
        var corners = spec.TopLanding!;
        var loop = new CurveLoop();
        for (var i = 0; i < corners.Count; i++)
        {
            var a = corners[i];
            var b = corners[(i + 1) % corners.Count];
            loop.Append(Line.CreateBound(new XYZ(a.X, a.Y, z), new XYZ(b.X, b.Y, z)));
        }
        var landing = StairsLanding.CreateSketchedLanding(doc, stairsId, loop, prep.Top.ProjectElevation - prep.Base.ProjectElevation);
        return landing.Id;
    }

    private static List<StairsRun> CreateRuns(Document doc, ElementId stairsId, StairsSpec spec, Prepared prep)
    {
        var runs = new List<StairsRun>();
        foreach (var piece in prep.Plan.Pieces)
        {
            // Measured at base levels 5000/3500/3750 mm: a run created with its path at base level + RiserOffset * riserHeight gets exactly the right
            // base/top elevation (relative to the base level) by itself. Setting Base/TopElevation afterwards is NOT needed and misbehaves (rounds to a
            // riser grid from project zero, and rejects values below the level elevation). Straight paths must lie at that Z (Z = 0 is rejected).
            var z = prep.Base.ProjectElevation + piece.RiserOffset * prep.RiserHeight;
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
}
