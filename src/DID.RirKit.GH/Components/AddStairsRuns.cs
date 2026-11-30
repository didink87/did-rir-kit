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
/// the next solve finds the finished stair in <see cref="pending"/> (matched by iteration) and tracks it.
/// Errors: invalid input deletes the tracked stair (RIR convention: no valid element for invalid input); a failed Revit operation keeps the old stair.
/// </summary>
public class AddStairsRuns : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("5E1A8C42-3B7D-4F90-A6C1-2D84E7B09F13");
    protected override System.Drawing.Bitmap Icon => Icons.Get("StairsRuns") ?? Icons.Get("SlopedRailing");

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
                Description = "Run curves in stair order, each a line or an arc (a polyline or polycurve of lines and arcs is exploded in order). The curve direction is the walking direction. Only the plan view counts: Z is ignored",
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

    sealed record Outcome(Stairs? Stairs, StairsResult? Result, bool Created, bool Deferred, Exception? Error);

    // Fallback C state. Keys are GH iteration indexes; only touched on the Revit thread.
    readonly Dictionary<int, (ARDB.Document Doc, ARDB.ElementId Id)> pending = new();
    readonly Dictionary<int, string> pendingErrors = new();
    readonly List<Action> deferredWork = new();
    bool idleQueued;

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;
        var document = doc.Value;

        // Exactly one read and one write per iteration, on every path (PRINSIP 4.9).
        Params.ReadTrackedElement(_Stairs_, document, out Stairs? old);

        Outcome outcome;
        try { outcome = Solve(DA, doc, document, old); }
        catch (Exception e) { outcome = Fail(e, old); }

        UpdateDocument(document, () =>
        {
            var stairs = outcome.Stairs;
            if (stairs is not null && stairs.IsValidObject && outcome.Created && !stairs.Pinned)
                stairs.Pinned = true;
            Params.WriteTrackedElement(_Stairs_, document, stairs is not null && stairs.IsValidObject ? stairs : null!);
        });

        if (outcome.Stairs is { IsValidObject: true } result && outcome.Error is null)
        {
            DA.SetData(_Stairs_, result);
            if (outcome.Result is { } r)
            {
                DA.SetDataList(_Runs_, r.RunIds.Select(id => document.GetElement(id)).Where(e => e is not null));
                DA.SetDataList(_Landings_, r.LandingIds.Select(id => document.GetElement(id)).Where(e => e is not null));
                Message = $"{r.RunIds.Count} runs · {r.LandingIds.Count} landings · {r.Risers} risers";
                if (r.Message.Length > 0) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, r.Message);
            }
            else if (outcome.Deferred)
            {
                Message = "waiting for Revit";
                AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, "Revit has an open transaction, so the stairs is made right after this solve.");
            }
        }

        if (outcome.Error is not null)
            ExceptionDispatchInfo.Capture(outcome.Error).Throw();
    }

    /// <summary>Turns an exception into the stair to keep: bad input removes the stair, a failed Revit operation keeps the old one.</summary>
    static Outcome Fail(Exception e, Stairs? old)
    {
        switch (e)
        {
            case RuntimeException:
                return new Outcome(null, null, false, false, e);
            case ArgumentException:
                return new Outcome(null, null, false, false, new RuntimeException(e.Message));
            case InvalidOperationException:
            {
                var keep = old is { IsValidObject: true } ? old : null;
                return new Outcome(keep, null, false, false, new RuntimeException(e.Message));
            }
            default:
                return new Outcome(old is { IsValidObject: true } ? old : null, null, false, false, e);
        }
    }

    Outcome Solve(IGH_DataAccess DA, RirTypes.Document doc, ARDB.Document document, Stairs? old)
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

        var runs = Conversions.ToStairRunInputs(curves, Tolerances.Vertex(document));

        // Level elevations and the type's riser/tread limits change the stairs without touching the curves, so they join the signature.
        var signature = StairSignature.Compute(runs, baseLevel.Value.Id.Value, topLevel.Value.Id.Value, type.Id.Value, width, steps, landingDepth,
            justification, new[] { baseLevel.Value.Elevation, topLevel.Value.Elevation, type.MaxRiserHeight, type.MinTreadDepth });

        var spec = new StairsSpec(baseLevel.Value.Id, topLevel.Value.Id, type.Id, width, runs, steps, landingDepth,
            justification switch { 0 => StairsRunJustification.Left, 2 => StairsRunJustification.Right, _ => StairsRunJustification.Center },
            signature);

        try { StairsFactory.Validate(document, spec); }
        catch (ArgumentException e) { throw new RuntimeException(e.Message); }

        // Consequence of an earlier deferred solve (fallback C): a failed one is reported (and the old stairs kept);
        // a finished one is adopted as the old stairs (it is pinned and not tracked yet), then the normal path decides what is left to do.
        var iteration = DA.Iteration;
        if (pendingErrors.Remove(iteration, out var failure))
            throw new InvalidOperationException(failure);
        var adopted = false;
        if (pending.Remove(iteration, out var done) && done.Doc.IsEquivalent(document) && document.GetElement(done.Id) is Stairs ready
            && !(old is { IsValidObject: true } && old.Id == ready.Id))
        {
            old = ready;
            adopted = !ready.Pinned;
        }

        var oldValid = old is { IsValidObject: true };
        var needsScope = !oldValid || (!StairsFactory.IsUpToDate(old!, spec) && old!.Pinned);
        if (!needsScope)
            return new Outcome(old, StairsFactory.Update(document, old!, spec), adopted, false, null);   // up to date, or unpinned: no scope

        if (document.IsModifiable || ForceDefer)
        {
            Defer(document, iteration, oldValid ? old!.Id : null, spec);
            return new Outcome(oldValid ? old : null, null, false, true, null);
        }

        // Strategy B: the chain is still closed, the edit scope may start.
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
        var enqueue = EnqueueIdlingAction.Value ??
            throw new RuntimeException("Revit has an open transaction and the stairs cannot be made now. Recompute the solution.");

        deferredWork.Add(() =>
        {
            try
            {
                var existing = oldId is null ? null : document.GetElement(oldId) as Stairs;
                var r = StairsScopeRunner.Run(document, () => existing is { IsValidObject: true } ? StairsFactory.Update(document, existing, spec) : StairsFactory.Build(document, spec));
                if (document.GetElement(r.StairsId) is { Pinned: false }) StairsFactory.Pin(document, r.StairsId);
                pending[iteration] = (document, r.StairsId);
            }
            catch (Exception e) { pendingErrors[iteration] = e.Message; }
        });

        if (idleQueued) return;
        idleQueued = true;
        enqueue.Invoke(null, new object[]
        {
            (Action) (() =>
            {
                idleQueued = false;
                var work = deferredWork.ToList();
                deferredWork.Clear();
                foreach (var item in work) item();
                try { ExpireSolution(true); } catch { /* the document may be gone */ }
            })
        });
    }
}
