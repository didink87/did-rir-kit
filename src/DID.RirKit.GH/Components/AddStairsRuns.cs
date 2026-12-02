using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.Core;
using DID.RirKit.GH.Support;
using DID.RirKit.Revit;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Rhino.Geometry;
using RhinoInside.Revit.Convert.Geometry;
using RhinoInside.Revit.External.DB.Extensions;
using RhinoInside.Revit.GH.Components;
using RhinoInside.Revit.GH.ElementTracking;
using RhinoInside.Revit.GH.Exceptions;
using ARDB = Autodesk.Revit.DB;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;
using RirTypes = RhinoInside.Revit.GH.Types;

namespace DID.RirKit.GH.Components;

/// <summary>
/// Native by-component Revit stairs from line and arc run curves.
///
/// Strategy (tests/live/stairs-spike.md): a StairsEditScope cannot start while a transaction is open, and RIR's transaction chain
/// opens lazily at the first <c>UpdateDocument</c>. So every iteration does
/// 1. ONE <c>ReadTrackedElement</c> (no document change),
/// 2. the scope work (Build / Update through <see cref="StairsScopeRunner"/>), strategy B, while <c>doc.IsModifiable == false</c>,
/// 3. ONE <c>WriteTrackedElement</c> (+ pin of a new stair) inside <c>UpdateDocument</c>, on every path including errors (PRINSIP 4.9).
/// Fallback C (MANDATORY): when a transaction is already open (an earlier iteration or another writer opened the chain) the scope work is queued with
/// RIR's <c>EnqueueIdlingAction</c>, the old stair (if any) is written back unchanged, and the idle action ends with <c>ExpireSolution(true)</c>;
/// the next solve finds the finished stair in <see cref="pending"/> (matched by GH iteration, checked right after the read) and tracks it; a finished
/// stair that this solve does not use is deleted, never left orphaned. Later work for the same iteration replaces earlier queued work, and a signature
/// that was already deferred once is not deferred again (no endless ExpireSolution loop).
/// Errors (decision, review round 1): MISSING or empty inputs write null (the tracked stair goes, as in RIR); every error (validation, geometry, a failed
/// Revit operation, fallback C unavailable) keeps the old stair, writes it back, still outputs it and shows the message, so a transient bad value
/// (a width typed half-way) never deletes the stair or the railings hosted on it.
/// </summary>
public class AddStairsRuns : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("5E1A8C42-3B7D-4F90-A6C1-2D84E7B09F13");
    protected override System.Drawing.Bitmap Icon => Icons.Get("Stairs");

    public override GH_Exposure Exposure => GH_Exposure.primary;

    public AddStairsRuns() : base
    (
        name: "DID Stairs (Runs) RIR",
        nickname: "Stairs",
        description: "Adds a native by-component Stairs from line and arc run curves, with automatic landings. Between two runs and after chosen steps a landing is made.",
        category: "DID",
        subCategory: "Arsitektur"
    )
    { }

    protected override ParamDefinition[] Inputs => inputs;
    static readonly ParamDefinition[] inputs =
    {
        new ParamDefinition
        (
            new RirParams.Document
            {
                Name = "Document",
                NickName = "DOC",
                Description = "Document to add the stairs to. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Curve
            {
                Name = "Runs",
                NickName = "R",
                Description = "Run curves in stair order, each a line or an arc (a polyline or polycurve of lines and arcs is exploded in order). The curve direction is the walking direction. Only the plan view counts: Z is ignored. An arc is recognised within the Revit vertex tolerance, so an arc that was rebuilt or approximated (a NURBS arc, a fitted curve) may be refused: use a true arc or a polyline of true lines",
                Access = GH_ParamAccess.list
            }
        ),
        new ParamDefinition
        (
            new RirParams.Level
            {
                Name = "Base Level",
                NickName = "BL",
                Description = "Level the stairs starts on"
            }
        ),
        new ParamDefinition
        (
            new RirParams.Level
            {
                Name = "Top Level",
                NickName = "TL",
                Description = "Level the stairs reaches. Must be above the base level"
            }
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "Type",
                NickName = "T",
                Description = "By-component stairs type. Empty uses the document's default stairs type (it must be by-component)",
                Optional = true,
                SelectedBuiltInCategory = ARDB.BuiltInCategory.OST_Stairs
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Width",
                NickName = "W",
                Description = "Run width in model units. Empty uses the type's minimum run width",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Integer
            {
                Name = "Landing After Step",
                NickName = "LS",
                Description = "Riser numbers (1 = first riser of the whole stairs) after which a landing is cut inside a run. A landing already sits between two run curves",
                Access = GH_ParamAccess.list,
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Landing Depth",
                NickName = "LD",
                Description = "Length of a landing cut inside a run, in model units. Empty uses the width",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            JustificationParam(), ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Curve
            {
                Name = "Top Landing",
                NickName = "TLd",
                Description = "Closed polyline (plan view) for a landing at the top level, joined to the last run, e.g. the gap between the last tread and the floor edge. The landing is a native part of the stairs. Empty: no top landing",
                Optional = true
            }, ParamRelevance.Occasional
        ),
    };

    static Param_Integer JustificationParam()
    {
        var param = new Param_Integer
        {
            Name = "Justification",
            NickName = "J",
            Description = "Where the curve lies in the run width. Empty means Center",
            Optional = true
        };
        param.AddNamedValue("Left", 0);
        param.AddNamedValue("Center", 1);
        param.AddNamedValue("Right", 2);
        return param;
    }

    protected override ParamDefinition[] Outputs => outputs;
    static readonly ParamDefinition[] outputs =
    {
        new ParamDefinition
        (
            new RirParams.GraphicalElement
            {
                Name = _Stairs_,
                NickName = "S",
                Description = "Stairs element"
            }
        ),
        new ParamDefinition
        (
            new RirParams.GraphicalElement
            {
                Name = _Runs_,
                NickName = "R",
                Description = "Stairs runs of the stairs",
                Access = GH_ParamAccess.list
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new RirParams.GraphicalElement
            {
                Name = _Landings_,
                NickName = "L",
                Description = "Landings of the stairs",
                Access = GH_ParamAccess.list
            }, ParamRelevance.Primary
        ),
    };

    const string _Stairs_ = "Stairs";
    const string _Runs_ = "Runs";
    const string _Landings_ = "Landings";

    /// <summary>Test-only (internal, off in production): queue the scope work as if a transaction were open, to exercise fallback C.</summary>
    internal static bool ForceDefer;

    /// <summary>Test-only (internal, off in production): pretend RIR's EnqueueIdlingAction cannot be found.</summary>
    internal static bool SimulateNoEnqueue;

    sealed record Outcome(Stairs? Stairs, StairsResult? Result, bool Created, bool Deferred, Exception? Error);

    // Fallback C state. Keys are GH iteration indexes; only touched on the Revit thread.
    readonly Dictionary<int, (ARDB.Document Doc, ARDB.ElementId Id, string Note)> pending = new();
    readonly Dictionary<int, string> pendingErrors = new();
    readonly Dictionary<int, Action> deferredWork = new();          // a later solve REPLACES earlier work of the same iteration
    readonly Dictionary<int, string> deferredSignatures = new();    // signature already deferred once and not yet seen up to date
    readonly HashSet<int> solved = new();                           // iteration indexes this solve reached
    bool idleQueued;

    protected override void BeforeSolveInstance()
    {
        solved.Clear();
        Message = string.Empty; // per solve; per-iteration messages below still accumulate within it
        base.BeforeSolveInstance();
    }

    protected override void AfterSolveInstance()
    {
        try { SweepUnsolved(); }
        catch (Exception e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "Leftover stairs could not be cleaned up: " + e.Message); }
        base.AfterSolveInstance();
    }

    /// <summary>The item count shrank: queued work and finished stairs of iterations this solve never reached must not stay behind (orphans).</summary>
    void SweepUnsolved()
    {
        foreach (var k in deferredWork.Keys.Where(k => !solved.Contains(k)).ToList()) deferredWork.Remove(k);
        foreach (var k in pendingErrors.Keys.Where(k => !solved.Contains(k)).ToList()) pendingErrors.Remove(k);
        foreach (var k in deferredSignatures.Keys.Where(k => !solved.Contains(k)).ToList()) deferredSignatures.Remove(k);

        var orphans = pending.Where(kv => !solved.Contains(kv.Key)).ToList();
        foreach (var kv in orphans) pending.Remove(kv.Key);
        foreach (var group in orphans.GroupBy(kv => kv.Value.Doc))
        {
            var document = group.Key;
            UpdateDocument(document, () =>
            {
                foreach (var kv in group)
                {
                    try
                    {
                        if (document.GetElement(kv.Value.Id) is not { IsValidObject: true } element) continue;
                        if (element.Pinned) element.Pinned = false;
                        document.Delete(element.Id);
                    }
                    catch (Exception e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "An unused stairs could not be deleted: " + e.Message); }
                }
            });
        }
    }

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        solved.Add(DA.Iteration);
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;
        var document = doc.Value;
        var iteration = DA.Iteration;

        // Exactly one read and one write per iteration, on every path (PRINSIP 4.9).
        Params.ReadTrackedElement(_Stairs_, document, out Stairs? tracked);

        // Fallback C leftovers are looked at first, before any input can end the solve early.
        deferredWork.Remove(iteration);   // this solve supersedes work queued by an earlier one
        if (pendingErrors.Remove(iteration, out var pendingFailure))
            deferredSignatures.Remove(iteration);   // the failure is reported once below; a manual recompute may retry (one deferral per recompute, no loop)
        Stairs? adopted = null;
        var adoptedNote = string.Empty;
        if (pending.Remove(iteration, out var done) && done.Doc.IsEquivalent(document) && document.GetElement(done.Id) is Stairs ready)
        {
            adoptedNote = done.Note;   // shown for an in-place idle update too
            if (!(tracked is { IsValidObject: true } && tracked.Id == ready.Id)) adopted = ready;
        }
        var old = adopted ?? tracked;

        Outcome outcome;
        try
        {
            if (pendingFailure is not null) throw new InvalidOperationException(pendingFailure);
            outcome = Solve(DA, doc, document, old, iteration, adopted is { Pinned: false });
        }
        catch (Exception e) { outcome = Fail(e, old); }

        UpdateDocument(document, () =>
        {
            var stairs = outcome.Stairs is { IsValidObject: true } ? outcome.Stairs : null;
            if (stairs is not null && outcome.Created && !stairs.Pinned)
                stairs.Pinned = true;
            Params.WriteTrackedElement(_Stairs_, document, stairs!);

            // A finished deferred stair that this solve does not use must not stay behind untracked.
            if (adopted is { IsValidObject: true } && (stairs is null || stairs.Id != adopted.Id))
            {
                try
                {
                    if (adopted.Pinned) adopted.Pinned = false;
                    document.Delete(adopted.Id);
                }
                catch (Exception e) { AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "The unused stairs could not be deleted: " + e.Message); }
            }
        });

        if (outcome.Stairs is { IsValidObject: true } result)
        {
            DA.SetData(_Stairs_, result);
            if (outcome.Result is { } r)
            {
                DA.SetDataList(_Runs_, r.RunIds.Select(id => document.GetElement(id)).Where(e => e is not null));
                DA.SetDataList(_Landings_, r.LandingIds.Select(id => document.GetElement(id)).Where(e => e is not null));
                Message = $"{r.RunIds.Count} runs · {r.LandingIds.Count} landings · {r.Risers} risers";
                if (r.Message.Length > 0) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, r.Message);
            }
            else
            {
                // A kept stair (error or waiting): hand its parts on too, so a downstream railing component never gets null.
                var runIds = result.GetStairsRuns();
                var landingIds = result.GetStairsLandings();
                DA.SetDataList(_Runs_, runIds.Select(id => document.GetElement(id)).Where(e => e is not null));
                DA.SetDataList(_Landings_, landingIds.Select(id => document.GetElement(id)).Where(e => e is not null));
                Message = $"{runIds.Count} runs · {landingIds.Count} landings · {result.ActualRisersNumber} risers";
            }
        }
        if (adoptedNote.Length > 0) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, adoptedNote);

        if (outcome.Deferred)
        {
            Message = "waiting for Revit...";
            AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, "Revit has an open transaction, so the stairs is made right after this solve.");
        }

        // RIR clears the outputs of an item that throws, so an error that KEEPS a stair is shown as a warning (outputs stay); an error with nothing to keep is thrown.
        if (outcome.Error is not null)
        {
            if (outcome.Stairs is { IsValidObject: true } && outcome.Error is RuntimeException)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, outcome.Error.Message + " The existing stairs was kept.");
            else
                ExceptionDispatchInfo.Capture(outcome.Error).Throw();
        }
    }

    /// <summary>Every error keeps the old stair (when it is still valid) and reports the message; see the class summary.</summary>
    static Outcome Fail(Exception e, Stairs? old)
    {
        var keep = old is { IsValidObject: true } ? old : null;
        Exception error = e switch
        {
            RuntimeException => e,
            ArgumentException or InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException => new RuntimeException(e.Message),
            _ => e,
        };
        return new Outcome(keep, null, false, false, error);
    }

    Outcome Solve(IGH_DataAccess DA, RirTypes.Document doc, ARDB.Document document, Stairs? old, int iteration, bool adoptedUnpinned)
    {
        var empty = new Outcome(null, null, false, false, null);

        if (!GhInputs.TryGetList<Curve>(this, DA, "Runs", out var curves)) return empty;
        if (!GhInputs.TryGet<RirTypes.Level>(this, DA, "Base Level", out var baseLevel)) return empty;
        if (!GhInputs.TryGet<RirTypes.Level>(this, DA, "Top Level", out var topLevel)) return empty;
        if (!baseLevel.Value.Document.IsEquivalent(document) || !topLevel.Value.Document.IsEquivalent(document))
            throw new RuntimeException("Base Level and Top Level must belong to the same document as the stairs.");

        // Type: given, or the document default (must be by-component).
        StairsType type;
        if (GhInputs.TryGet<RirTypes.ElementType>(this, DA, "Type", out var given))
        {
            type = given.Value as StairsType ?? throw new RuntimeException($"Type '{given.Nomen}' is not a stairs type.");
        }
        else
        {
            if (!RirParams.ElementType.GetDataOrDefault(this, DA, "Type", out RirTypes.ElementType dflt, doc, ARDB.ElementTypeGroup.StairsType))
                throw new RuntimeException("The document has no stairs type.");
            type = dflt.Value as StairsType ?? throw new RuntimeException("The document has no stairs type.");
            if (type.ConstructionMethod != StairsConstructionMethod.Assembled)
                throw new RuntimeException($"The document's default stairs type '{type.Name}' is not by-component. Set the Type input to a by-component stairs type.");
        }

        // Width, landing depth (Rhino model units -> feet), justification.
        var width = GhInputs.TryGet(this, DA, "Width", out double userWidth) ? GeometryEncoder.ToInternalLength(userWidth) : type.MinRunWidth;
        if (!(width > 0) || double.IsInfinity(width))
            throw new RuntimeException("Width must be greater than zero.");
        var landingDepth = GhInputs.TryGet(this, DA, "Landing Depth", out double userDepth) ? GeometryEncoder.ToInternalLength(userDepth) : width;
        if (!(landingDepth >= 0) || double.IsInfinity(landingDepth))
            throw new RuntimeException("Landing Depth cannot be negative.");
        var justification = GhInputs.TryGet(this, DA, "Justification", out int userJustification) ? userJustification : 1;
        if (justification is < 0 or > 2)
            throw new RuntimeException("Justification must be 0 (Left), 1 (Center) or 2 (Right).");

        var steps = GhInputs.TryGetList<int>(this, DA, "Landing After Step", out var userSteps) ? userSteps.OrderBy(s => s).ToList() : new List<int>();

        IReadOnlyList<Vec3>? topLanding = null;
        if (GhInputs.TryGet<Curve>(this, DA, "Top Landing", out var topLandingCurve)) topLanding = Conversions.ToTopLandingCorners(topLandingCurve);

        var drawn = Conversions.ToStairRunInputs(curves, Tolerances.Vertex(document));
        // Hand-drawn consecutive straight curves are rarely exactly collinear; Revit then refuses the landing between them (5 mm / 0.5 degrees).
        var runs = RunAligner.SnapCollinear(drawn, 5.0 / 304.8, 0.5 * Math.PI / 180);
        if (!runs.SequenceEqual(drawn))
            AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, "Nearly collinear run curves were aligned onto one axis (within 5 mm and 0.5 degrees) so Revit can place the landing between them.");

        // Level elevations and the type's riser/tread limits change the stairs without touching the curves, so they join the signature.
        var signature = StairSignature.Compute(runs, baseLevel.Value.Id.Value, topLevel.Value.Id.Value, type.Id.Value, width, steps, landingDepth,
            justification, new[] { baseLevel.Value.ProjectElevation, topLevel.Value.ProjectElevation, type.MaxRiserHeight, type.MinTreadDepth }
                .Concat(topLanding is null ? Array.Empty<double>() : new[] { -12345.678 }.Concat(topLanding.SelectMany(c => new[] { c.X, c.Y }))).ToArray());

        var spec = new StairsSpec(baseLevel.Value.Id, topLevel.Value.Id, type.Id, width, runs, steps, landingDepth,
            justification switch { 0 => StairsRunJustification.Left, 2 => StairsRunJustification.Right, _ => StairsRunJustification.Center },
            signature, topLanding);

        try { StairsFactory.Validate(document, spec); }
        catch (ArgumentException e) { throw new RuntimeException(e.Message); }

        var oldValid = old is { IsValidObject: true };
        var needsScope = !oldValid || (!StairsFactory.IsUpToDate(old!, spec) && old!.Pinned);
        if (!needsScope)
        {
            if (oldValid && StairsFactory.IsUpToDate(old!, spec)) deferredSignatures.Remove(iteration);
            return new Outcome(old, StairsFactory.Update(document, old!, spec), adoptedUnpinned, false, null);   // up to date, or unpinned: no scope
        }

        if (document.IsModifiable || ForceDefer)
        {
            // Already deferred once for this very input and still stale: do not loop, keep the old stair and say so.
            if (deferredSignatures.TryGetValue(iteration, out var last) && last == signature)
                throw new InvalidOperationException("The stairs could not be brought up to date after waiting for Revit. Recompute once Revit has no open transaction.");
            Defer(document, iteration, oldValid ? old!.Id : null, spec);
            deferredSignatures[iteration] = signature;
            return new Outcome(oldValid ? old : null, null, false, true, null);
        }

        // Strategy B: the chain is still closed, the edit scope may start.
        deferredSignatures.Remove(iteration);
        var result = StairsScopeRunner.Run(document, () => oldValid ? StairsFactory.Update(document, old!, spec) : StairsFactory.Build(document, spec));
        var stairs = document.GetElement(result.StairsId) as Stairs ?? throw new InvalidOperationException("The stairs was not found after it was built.");
        return new Outcome(stairs, result, !oldValid, false, null);
    }

    // ---- Fallback C ----

    static readonly Lazy<MethodInfo?> EnqueueIdlingAction = new(() =>
        AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "RhinoInside.Revit")?
            .GetType("RhinoInside.Revit.Revit")?
            .GetMethod("EnqueueIdlingAction", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Action) }, null));

    void Defer(ARDB.Document document, int iteration, ARDB.ElementId? oldId, StairsSpec spec)
    {
        // Not an input error: Fail maps this exception to a RuntimeException, which keeps the old stair and shows a warning.
        var enqueue = SimulateNoEnqueue ? null : EnqueueIdlingAction.Value;
        if (enqueue is null)
            throw new InvalidOperationException("Revit has an open transaction and the stairs cannot be made now (RIR's idle queue was not found). Recompute the solution.");

        deferredWork[iteration] = () =>
        {
            try
            {
                var existing = oldId is null ? null : document.GetElement(oldId) as Stairs;
                var r = StairsScopeRunner.Run(document, () => existing is { IsValidObject: true } ? StairsFactory.Update(document, existing, spec) : StairsFactory.Build(document, spec));
                if (document.GetElement(r.StairsId) is { Pinned: false }) StairsFactory.Pin(document, r.StairsId);
                pending[iteration] = (document, r.StairsId, r.Message);
            }
            catch (Exception e) { pendingErrors[iteration] = e.Message; }
        };

        if (idleQueued) return;
        idleQueued = true;
        try
        {
            enqueue.Invoke(null, new object[]
            {
                (Action) (() =>
                {
                    idleQueued = false;
                    var work = deferredWork.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
                    deferredWork.Clear();
                    foreach (var item in work) item();
                    try { ExpireSolution(true); } catch { /* the document may be gone */ }
                })
            });
        }
        catch (Exception e)
        {
            idleQueued = false;
            deferredWork.Remove(iteration);
            throw new InvalidOperationException("Revit has an open transaction and the stairs cannot be made now (" + e.Message + "). Recompute the solution.");
        }
    }
}
