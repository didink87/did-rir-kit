# DID Stairs spike (Task 1)

Date: 2026-11-30. Revit 2026.3 `Project1`, RIR 1.35.9540, Rhino 8.24. Evidence tags: [U] measured live, [S] read from source. Everything was run from RIR's idling action (`doc.IsModifiable == false`) or from a GH solve in an in-memory GH document; every test element was deleted and the element count went back to 23393 (one temporary level `SpikeL2` was used and deleted). Nothing was saved. The throwaway project `tests/DID.RirKit.Spike` that produced these numbers was deleted at the end of the task (its experiments are summarised below; git history of the previous commit still contains it).

## Prior art
- Upstream RIR 8d2191f5: `Types/Sketch.cs` `SetProfile` edits sketch curves directly and never opens a `SketchEditScope` (the kit's `SketchProfile.cs` calls it by reflection, PRINSIP 6.4). `SketchEditScope` only appears in extension helpers (`External/DB/Extensions/Sketch.cs`), `SlabEditScope.cs`, and a commented-out `TopographyEditScope` in `AddTopographyByMesh.cs` [S]. No RIR component starts an EditScope from inside a solve: there is no pattern to reuse, so the strategies below were measured.
- RIR exposes `TransactionalChainComponent.StartTransaction(Document)` (public) and protected `CommitTransaction()`, `RollBackTransaction()`, `UpdateDocument(doc, action)` [U, reflection]. The chain is **lazy** (see Edit scope strategy).

## Versions
- Revit 2026.3 build 26.3.0.37, RevitAPI 26.3.0.0; RIR 1.35.9540 (8d2191f5); Rhino 8.24.25281; document `Project1`, never saved.
- Baseline count (`WhereElementIsNotElementType`) 23393; 0 stairs, 0 runs, 0 railings; only `Level 1` (0 mm) exists. **Decision:** tests create a temporary top level at 3000 mm above Level 1 and the runner's rollback removes it.

## Types in Project1
StairsType: 141734 `190mm max riser 250mm going` (Assembled Stair, max riser 190, min tread 250, min run width 1000; used for the spike); 141738 `Industrial and Assembly` (180/280/1000); 141741 `Part M (Disabled)` (170/250/1000); 141745 `Private` (220/220/1000); 141748 `Monolithic Stair` (Cast-In-Place, 177.8/304.8/914.4); 141749 `Precast Stair` (177.8/304.8/914.4); 2487182 `Steel Pan Stair` (177.8/279.4/914.4). (mm: max riser / min tread / min run width.)
RailingType (21): 25223 `1100mm`, 25224 `900mm`, 25225 `900mm Pipe`, 139201 `Glass Panel - Bottom Fill`, 399640 `1000mm Exterior Railing`, 2485847..2499221 the `RAILING ...` variants.

## API signatures
Revit 2026.3 [U, reflection]:
- `Autodesk.Revit.DB.EditScope`: `Cancel()`, `Commit(IFailuresPreprocessor failurePreprocessor)`, `Dispose()`; props `IsValidObject`, `IsPermitted`, `IsActive`.
- `Autodesk.Revit.DB.StairsEditScope : EditScope` (namespace `DB`, not `Architecture`): ctor `(Document, string transactionName)`; `ElementId Start(ElementId stairsId)`; `ElementId Start(ElementId baseLevelId, ElementId topLevelId)`.
- `StairsRun`: static `CreateStraightRun(Document, ElementId stairsId, Line locationPath, StairsRunJustification)`; static `CreateSpiralRun(Document, ElementId stairsId, XYZ center, double radius, double startAngle, double includedAngle, bool clockwise, StairsRunJustification)`; static `CreateSketchedRun(Document, ElementId stairsId, double baseElevation, IList<Curve> boundaryCurves, IList<Curve> riserCurves, IList<Curve> stairsPath)`; `CreateSketchedRunWithSlopeData(..., IList<SketchedStairsCurveData> boundaryCurves, IList<Curve> riserCurves, IList<Curve> stairsPath)`; static `SetLocationPathForStraightRun(StairsRun, Line)`; static `SetLocationPathForSpiralRun(StairsRun, XYZ center, double radius, double startAngle, double includedAngle, bool clockwise, StairsRunJustification)`; props (get/set) `LocationLineJustification`, `BeginsWithRiser`, `EndsWithRiser`, `ActualRunWidth`, `BaseElevation`, `TopElevation`; (get) `ActualRisersNumber`, `ActualTreadsNumber`, `Height`, `StairsRunStyle`; methods `GetStairsPath()`, `GetFootprintBoundary()`, `GetConnections()`.
- `StairsLanding`: static `CreateAutomaticLanding(Document, ElementId firstRunId, ElementId secondRunId) : IList<ElementId>`; static `CanCreateAutomaticLanding(Document, ElementId, ElementId) : bool`; static `CreateSketchedLanding(Document, ElementId stairsId, CurveLoop, double baseElevation)`; `CreateSketchedLandingWithSlopeData(Document, ElementId, IList<SketchedStairsCurveData>, double)`; props `IsAutomaticLanding`, `BaseElevation` (set), `Thickness`.
- `Stairs`: `GetStairsRuns/GetStairsLandings/GetStairsSupports/GetAssociatedRailings : ICollection<ElementId>`; `IsInEditMode()`; props `DesiredRisersNumber` (set), `ActualRisersNumber`, `ActualTreadsNumber`, `ActualTreadDepth` (get/set), `ActualRiserHeight`, `Height` (get/set), `BaseElevation`, `TopElevation`.
- `StairsType`: `MaxRiserHeight`, `MinTreadDepth`, `MinRunWidth` (feet; get/set).
- `Railing.Create(Document, ElementId stairsOrRampId, ElementId railingTypeId, RailingPlacementPosition) : ICollection<ElementId>` (stair-hosted); `Railing.Create(Document, ElementId multistoryStairsId, ElementId levelId, ElementId railingTypeId, RailingPlacementPosition) : ISet<ElementId>`; `Railing.Create(Document, CurveLoop, ElementId railingTypeId, ElementId baseLevelId) : Railing`.
- Enums: `RailingPlacementPosition { Treads, Stringer, Undefined }`; `StairsRunJustification { Left, Center, Right, LeftExterior, RightExterior }`; `StairsRunStyle { Winder, Sketched, Straight, Spiral }`.
- **Commit signature [U]:** `scope.Commit(IFailuresPreprocessor)`; `Commit(null)` throws `ArgumentNullException (failurePreprocessor)`. A non-null preprocessor is required, and it **must `DeleteWarning` every warning**: a preprocessor that only returns `Continue` still opens a modal "Autodesk Revit" warning dialog at `Commit` (seen with "Stair top end exceeds or cannot reach the top elevation...") that freezes the Revit MCP. Kit class: `DeleteWarningsPreprocessor` (tests/DID.RirKit.LiveTests/NoTransactionTests.cs); errors give `ProceedWithRollBack`. Set the same preprocessor on the transactions inside the scope too.
- Every scope is used as `using var scope = ...; try { ... } finally { if (scope.IsActive) scope.Cancel(); }`. A leaked (never cancelled) scope was discarded by Revit and left no trace [U], but the pattern is mandatory.

## Edit scope strategy
All numbers [U], Revit 2026.3.

| Where the scope starts | Result |
| --- | --- |
| Idle action, no transaction | Works. `IsPermitted` true. Commit ok. |
| Inside an open `Transaction` (A while the chain is open) | `IsPermitted == false`; `Start` throws `InvalidOperationException: ... not permitted to start at this moment ... the document is currently modifiable, or there already is another edit mode active`. |
| Inside an open `TransactionGroup` (no transaction open) | Works, and `TransactionGroup.RollBack()` removes level, stair, run, railings: count back to start. (D works; it is used by the no-transaction runner.) |
| GH solve, first statement of `TrySolveInstance` | **Works** (strategy B). RIR's chain is lazy: `doc.IsModifiable == false` in `BeforeSolveInstance` (before and after the base call), at the top of `TrySolveInstance` and in `AfterSolveInstance` before the base call. The chain opens only when the component first modifies the document (`UpdateDocument`, `ReconstructElement`, `StartTransaction`). |
| GH solve, after the chain is open (`StartTransaction(doc)` then scope) | `IsPermitted == false` (A fails). `CommitTransaction()` called from inside `TrySolveInstance` throws `InvalidOperationException: Operation is not valid due to the current state of the object`, so the chain cannot be closed by hand mid-solve. |
| GH solve, deferred with RIR's `EnqueueIdlingAction` (strategy C) | Works: the action runs after the solve, `doc.IsModifiable == false`. |
| B then chain work in the same solve | Two stairs built back to back at the top (both ok), then `UpdateDocument` pinned them and set Mark: ok, committed by RIR in `AfterSolveInstance`. |
| Second solve with the same stair | `scope.Start(existingStairsId)` + `SetLocationPathForStraightRun` keeps the id (3078097 twice). |

Conclusion: **B**. Do all scope work (build, update, delete of stairs and landings) for every stair of the solve in a pre-pass at the very start of `TrySolveInstance`, before the first `ReconstructElement`/`UpdateDocument`; pin/tracking/signature work comes after, in the normal chain. If `doc.IsModifiable` is true at that point (another RIR object already opened the chain, only seen when the component is nested after something that modified the document in the same solve; not observed for a lone component), fall back to C (queue with `EnqueueIdlingAction`, then `ExpireSolution(true)`), which also works.

## Run semantics
Type 141734 (max riser 190, min tread 250), levels 0 to 3000 mm, width 1000, Center justification, straight run along +X [U]:
- `Stairs.DesiredRisersNumber` = 16 (3000/190 = 15.8, rounded up); riser height 187.5 mm; tread depth 250 mm (the type minimum).
- **Risers come from the run's path length, not from the stair height.** length 3750 mm: 16 risers, 15 treads, top 3000 (reaches the top level, no warning). 4000: 17 risers, top 3187.5 (warning "Stair top end exceeds ..."). 8000: 33 risers, top 6187.5. 2000: 9 risers, top 1687.5 (warning "cannot reach"). So riser count = treads + 1 and treads = length / treadDepth. A run that does not match the level height only gives a warning and a stair top that misses the level.
- A new stair comes with **2 automatic railings** of the stair type's default railing ("1000mm Exterior Railing") and 2 supports.
- Deleting the stair deletes runs, landings, supports and railings (count back to start).
- **Two runs + automatic landing** (second run created after the first, both on the same stair): `CreateAutomaticLanding(doc, run1, run2)` works for all three layouts [U]: collinear with a gap (runs 0..1750 and 2750..4500, gap 1000 = landing depth), 90 degree turn (run2 starts at x = r1 + w/2, y = w/2, going +Y; no gap), 180 degree U-turn (run2 starts beside the end of run1 at y = w, going back; no gap). `CanCreateAutomaticLanding` is false when both runs still have base 0 / top 1687.5 (the default for every new run is base 0, top = what its length gives).
- **Who sets the elevations:** the caller. New runs get `BaseElevation = 0`; for the second run set `run2.TopElevation`, then `run2.BaseElevation`, then `run1.TopElevation` (this order; the reverse throws `ArgumentOutOfRangeException: The baseElevation doesn't meet the minimal height restriction of the stairs run`). Example: run1 0..1500, run2 1500..3000 [U]. Revit then reports each run `risers 8, treads 7`, landing base 1500 thickness 50.
- **Sum of run risers = `Stairs.ActualRisersNumber`:** 8 + 8 = 16; the landing takes the place of one tread (so each of the two runs has risers = treads + 1, total treads 14, plus the landing). Both runs need length = (risers - 1) * treadDepth = 1750 here.
- A landing in the middle of a run ("landing after step n") is therefore two collinear runs with a gap equal to the landing depth, run1 with n risers and run2 with the rest.

## Arc runs
`StairsRun.CreateSpiralRun(doc, stairsId, center, radius, startAngle, includedAngle, clockwise, justification)` works [U], in both directions:
- 90 degrees, r = 2000, ccw and cw: path from (2000,0) to (-110.5, +/-1996.9), **path length 3252 mm for an arc of 3141.6 mm**: Revit rounds the sweep **up to a whole number of treads** (13 treads = 3250 mm), risers 14, top 2625 (warning "cannot reach top"). Not a clean arc end: the end angle moves by the rounding.
- 107.4 degrees, r = 2000 (arc 3749 mm): 16 risers, top 3000, path 3752. So for an exact arc pass `includedAngle = (risers - 1) * treadDepth / radius`.
- 355 degrees, r = 1000, ccw and cw: accepted, 26 risers (arc 6196 mm), top 4875; `GetStairsPath` reports a shorter path (5498 mm to 315 degrees), so read the real extent from `GetFootprintBoundary` instead. A 355 degree arc needs more than the 3 m level height of this test to be well formed (it overshoots: 25 treads).
- Z of the centre matters: centre Z = 700 mm raised the run (top 3375 instead of 2625). Always pass Z = 0 relative to the base level (the run's elevation comes from `BaseElevation`).
- `startAngle` is honoured (start 40 degrees: path starts at (1532, 1286)). Clockwise mirrors counter-clockwise.
- **Sketched-run fallback was not measured**: `CreateSpiralRun` works for every case asked, so the fallback is not needed for v1 (decision: the plan's Arc API is `StairsRun.CreateSpiralRun`).

## Railing.Create
[U] on a straight 4000 mm stair with the 900mm railing type:
- The stair comes with 2 default railings (type "1000mm Exterior Railing", ids 3077889, 3077893). **`Railing.Create(doc, stairsId, typeId, position)` throws while the stair has associated railings**: `InvalidOperationException: The stairsOrRampId already has associated railings or is in editing mode so association of railings is not permitted`. Delete the default railings first (`doc.Delete(stairs.GetAssociatedRailings())`, in a normal transaction after the scope has committed).
- After that `Railing.Create(Treads)` and `Railing.Create(Stringer)` each return an `ICollection<ElementId>` (a `List<ElementId>`) of **2 railings** (both sides); each has `HostId == stairs.Id`, `GetTypeId() == 25224`, `LevelId == -1`; `GetAssociatedRailings` returns the same 2 ids.
- **Railings survive an in-place stair edit** (`Start(stairsId)` + `SetLocationPathForStraightRun`; same railing ids, `valid=True`; the stair grew from 4000 to 4500 mm, 19 risers).
- **Railings survive replacing the run** (delete the run inside `Start(stairsId)`, create a new one): still 2 railings in the document, same stair id, same railing count.
- Deleting the stair deletes its railings. Placement positions available: `Treads`, `Stringer`.

## Run length rule
`risers = floor(length / treadDepth) + 1`, so for a wanted number of risers N: **`length = (N - 1) * treadDepth`**; N = ceil(levelHeight / maxRiserHeight) (16 here), treadDepth = `StairsType.MinTreadDepth` (250). Per run with a landing: runs of N1 and N2 risers (N1 + N2 = N total) have length (N1 - 1) * tread and (N2 - 1) * tread. For arcs the same arc length is used and `includedAngle = length / radius`; Revit rounds an inexact arc up to whole treads.

## Live runner
`LiveRunner.RunAllNoTransaction(Document doc, string filter) : string` is added (tests/DID.RirKit.LiveTests/LiveRunner.cs). Tests opt in with `[LiveTest(NoTransaction = true)]`; `RunAll` skips them. The runner refuses to run when `doc.IsModifiable` (returns a one-line FAIL), wraps each test in a `TransactionGroup` that is always rolled back (D proved to remove level, stair, runs and railings) and also fails a test whose element count differs after the rollback. Verified [U]: `NoTransaction_Smoke` and `NoTransaction_StairBuild_LeavesCountUnchanged` (builds a level and a 16-riser stair, count 23394 -> 23394), TOTAL 2 PASS 2; `RunAll` with filter `NoTransaction` returns TOTAL 0; `RunAll` filter `Smoke` still passes. The `Fixtures.Track` fallback was not needed. Invocation snippet is in tests/live/README.md.

## Decision
Strategy: B (all scope work in a pre-pass at the very start of TrySolveInstance, while RIR's lazy chain is still closed; fallback C = EnqueueIdlingAction + ExpireSolution if `doc.IsModifiable`); A fails by design (IsPermitted false inside a transaction); D works but is not needed; the chain cannot be committed by hand mid-solve
Arc API: StairsRun.CreateSpiralRun(doc, stairsId, center (Z = 0), radius, startAngle, includedAngle, clockwise, justification); sweep = (risers - 1) * treadDepth / radius
Risers set by: path length (risers = floor(length / treadDepth) + 1; a mismatch with the level height only gives a warning)
Run length rule: length = (risers - 1) * treadDepth; risers = ceil(levelHeight / MaxRiserHeight); with a landing the runs share the total (N1 + N2 = N), landing base = run1 top, set run2.Top, run2.Base, run1.Top in that order
Railing API: Railing.Create(Document doc, ElementId stairsId, ElementId railingTypeId, RailingPlacementPosition position) : ICollection<ElementId>, after deleting the stair's default associated railings; Commit signature: StairsEditScope.Commit(IFailuresPreprocessor) with a non-null preprocessor that calls DeleteWarning
Go/No-go: GO
