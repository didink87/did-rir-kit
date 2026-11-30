# DID Stairs spike (Task 1) - PARTIAL, BLOCKED

Date: 2026-11-30. Status: run stopped by a modal Revit dialog (see Incident 2). Steps 0, 2, 3 done; Steps 4-8 not done. No decision yet.

## Prior art
- Upstream RIR at commit 8d2191f5: `Types/Sketch.cs` `SetProfile` edits sketch curves directly and never opens a `SketchEditScope` (the kit's `SketchProfile.cs` calls it by reflection, PRINSIP 6.4). `SketchEditScope` appears only in extension helpers (`External/DB/Extensions/Sketch.cs`), `SlabEditScope.cs`, and a commented-out `TopographyEditScope` in `AddTopographyByMesh.cs`. No RIR component starts an EditScope from inside a solve, so there is no pattern to reuse. `TransactionalChainComponent.cs` was not found at the guessed path (404); its open/commit timing was not read.

## Versions
- Revit 2026.3, build 26.3.0.37; RevitAPI 26.3.0.0. RIR 1.35.9540 (commit 8d2191f5). Rhino 8.24.25281. Document `Project1` (never saved, empty path).
- `Project1` has only `Level 1` (0 mm). Decision: a temporary level `SpikeL2` at 3000 mm is created for tests and deleted at the end.
- Baseline element count (WhereElementIsNotElementType): 23393. Stairs 0, runs 0, railings 0.

## Types in Project1
StairsType: 141734 `190mm max riser 250mm going` (Assembled Stair, max riser 190, min tread 250, min run width 1000) = first by-component type, chosen for the spike; 141738 `Industrial and Assembly` (180/280/1000); 141741 `Part M (Disabled)` (170/250/1000); 141745 `Private` (220/220/1000); 141748 `Monolithic Stair` (Cast-In-Place, 177.8/304.8/914.4); 141749 `Precast Stair` (177.8/304.8/914.4); 2487182 `Steel Pan Stair` (177.8/279.4/914.4).
RailingType (21): 25223 `1100mm`, 25224 `900mm`, 25225 `900mm Pipe`, 139201 `Glass Panel - Bottom Fill`, 399640 `1000mm Exterior Railing`, 2485847 to 2499221 `RAILING ROUND/RECTANGULE/CUSTOM/KLASIK/SIMPLE/GLASS` variants.

## API signatures
Revit 2026.3 [U, reflection]:
- `Autodesk.Revit.DB.EditScope`: `Cancel()`, `Commit(IFailuresPreprocessor failurePreprocessor)`, `Dispose()`, props `IsValidObject`, `IsPermitted`, `IsActive`.
- `Autodesk.Revit.DB.StairsEditScope : EditScope` (namespace DB, not Architecture): ctor `(Document, string transactionName)`; `ElementId Start(ElementId stairsId)`; `ElementId Start(ElementId baseLevelId, ElementId topLevelId)`.
- `StairsRun`: static `CreateStraightRun(Document, ElementId stairsId, Line locationPath, StairsRunJustification)`; static `CreateSpiralRun(Document, ElementId stairsId, XYZ center, double radius, double startAngle, double includedAngle, bool clockwise, StairsRunJustification)`; static `CreateSketchedRun(Document, ElementId stairsId, double baseElevation, IList<Curve> boundaryCurves, IList<Curve> riserCurves, IList<Curve> stairsPath)`; `CreateSketchedRunWithSlopeData(..., IList<SketchedStairsCurveData> boundaryCurves, IList<Curve> riserCurves, IList<Curve> stairsPath)`; static `SetLocationPathForStraightRun(StairsRun, Line)`; static `SetLocationPathForSpiralRun(StairsRun, XYZ center, double radius, double startAngle, double includedAngle, bool clockwise, StairsRunJustification)`; props `LocationLineJustification`, `BeginsWithRiser`, `EndsWithRiser`, `ActualRunWidth`, `BaseElevation`, `TopElevation` (all get/set), `ActualRisersNumber`, `ActualTreadsNumber`, `Height`, `StairsRunStyle` (get); `GetStairsPath()`, `GetFootprintBoundary()`, `GetConnections()`.
- `StairsLanding`: static `CreateAutomaticLanding(Document, ElementId firstRunId, ElementId secondRunId) : IList<ElementId>`; static `CanCreateAutomaticLanding(Document, ElementId, ElementId) : bool`; static `CreateSketchedLanding(Document, ElementId stairsId, CurveLoop, double baseElevation)`; `CreateSketchedLandingWithSlopeData(Document, ElementId, IList<SketchedStairsCurveData>, double)`; props `IsAutomaticLanding`, `BaseElevation` (set), `Thickness`.
- `Stairs`: `GetStairsRuns/GetStairsLandings/GetStairsSupports/GetAssociatedRailings : ICollection<ElementId>`; `IsInEditMode()`; props `DesiredRisersNumber` (set), `ActualRisersNumber`, `ActualTreadsNumber`, `ActualTreadDepth` (get/set), `ActualRiserHeight`, `Height` (get/set), `BaseElevation`, `TopElevation`.
- `StairsType`: `MaxRiserHeight`, `MinTreadDepth`, `MinRunWidth` (get/set, feet).
- `Railing.Create(Document, ElementId stairsOrRampId, ElementId railingTypeId, RailingPlacementPosition) : ICollection<ElementId>` (the stair-hosted overload); `Railing.Create(Document, ElementId multistoryStairsId, ElementId levelId, ElementId railingTypeId, RailingPlacementPosition) : ISet<ElementId>`; `Railing.Create(Document, CurveLoop, ElementId railingTypeId, ElementId baseLevelId) : Railing`.
- Enums: `RailingPlacementPosition { Treads, Stringer, Undefined }`; `StairsRunJustification { Left, Center, Right, LeftExterior, RightExterior }`; `StairsRunStyle { Winder, Sketched, Straight, Spiral }`.
- Commit signature [U]: `scope.Commit(null)` throws `ArgumentNullException: failurePreprocessor`. A non-null `IFailuresPreprocessor` is required. Spike class `Fp` in `tests/DID.RirKit.Spike/Experiments.cs`.

## Edit scope strategy
Not measured. Facts so far:
- [U] From RIR's idle action (`EnqueueIdlingAction`, `doc.IsModifiable == false`) `new StairsEditScope(doc, name).Start(level1, level2)` succeeded and returned a stairs id.
- [U] A warning that the failures preprocessor only answers `Continue` to still opens a MODAL "Autodesk Revit" warning dialog (OK / Cancel) at `Commit`. The preprocessor must call `DeleteWarning` for stair warnings, or the live harness freezes.

## Run semantics, Arc runs, Railing.Create, Run length rule, Live runner
Not measured.

## Incidents
1. First experiment: `Commit(null)` threw and the scope was left undisposed. Afterwards the count was back at 23393 with no stair and no `SpikeL2`, so Revit discarded the dangling edit. Rule adopted: every scope in `using` + `try/finally { if (scope.IsActive) scope.Cancel(); }`.
2. Second batch (`plain` len 4000, 8000, 2000 on `SpikeL2`): at 16:57 the commit of the first stair (id 3076600) raised the modal warning "Stair top end exceeds or cannot reach the top elevation of the stair..." (4000 mm run in a 3000 mm level height). Two Revit MCP calls then timed out. The dialog (OK / Cancel) is still open, and stair 3076600 plus level `SpikeL2` may still be pending. Closing it from PowerShell was refused by the permission system, so the run STOPPED here as the brief requires. Someone must press Cancel in the dialog, then delete `SpikeL2` and any stair left in `Project1` and confirm the element count is 23393.

## Decision
Strategy: not decided
Go/No-go: not decided (BLOCKED)
