# GH smoke test: DID Stairs (Runs) RIR

Date: 2026-11-30. Revit 2026.3 `Project1`, RIR 1.35.9540, Rhino 8 (cm). Route: restart-free (throwaway assembly `DIDGhSmoke_<ts>` built from the Core, Revit and GH sources, `Assembly.Load(byte[])`, in-memory `GH_Document`, solves driven with RIR `EnqueueIdlingAction`; Revit MCP and Rhino MCP one after the other). Fixture: Level 1 (0) to temporary `SmokeTop` (3000 mm), a 90 degree arc r = 250 cm (3927 mm) as `Runs`, empty `Type` (default `190mm max riser 250mm going`, Assembled), empty `Width`. Nothing saved; temporary levels and the GH document were deleted/disposed afterwards (Project1: 23393 elements, 0 stairs, only Level 1).

| Step | Result | Evidence |
| --- | --- | --- |
| (a) stair created | PASS | stairs 3088574, run 3088575, pinned, 16 risers, 2 default railings; `Message` `1 runs · 0 landings · 16 risers`, no GH warning. Message was not "waiting for Revit", so strategy B (pre-pass, chain closed) ran. Outputs: Stairs 1, Runs 1 (a `StairsRun` is accepted by `RirParams.GraphicalElement`), Landings 0 |
| (b) second solve | PASS | same stairs 3088574 and run 3088575, 1 stair, count unchanged |
| (d) Width = 0 while the stair exists (first round, superseded) | PASS then | GH Warning, stair deleted. Review round 1 changed this: errors now KEEP the old stair (see fix-round table); only missing/empty inputs delete |
| (d2) width restored | PASS | exactly 1 new stair 3088628, pinned, 16 risers, 1 run |
| (e) base and top level changed (SmokeTop to SmokeTop2) | PASS | same stairs id 3088628, now base SmokeTop top SmokeTop2, 16 risers, 2 railings (done in place; Task 5 expected a rebuild for a base change, here the riser count did not change so the post-commit check passed) |
| (f) fallback C (extra): `ForceDefer` set by reflection, radius 250 to 260 cm | PASS | Message after solve 1 `waiting for Revit`; idle action updated in place (same stairs 3088628, new run 3088680, new signature), `ExpireSolution(true)` re-solved, final Message `1 runs · 0 landings · 16 risers`, 1 stair |
| (c) `Runs` emptied | PASS | stair, run and railings deleted (count 23395 = baseline + the 2 temporary levels) |

Not tested live: landings through the component (covered by the Task 4/5 factory tests), the rebuild path through the component (no tracked-old deletion conflict seen because the base change stayed in place), a multi-iteration solve (B only runs for the first item; later items use fallback C and appear one solve later), a real upstream writer holding the chain open (C was exercised with `ForceDefer`).


## Fix round 1 (2026-11-30, new build `DIDGhSmoke_20261130212253`)

Same route and fixture. Two items (Base Level x2, Top Level x2), so item 0 runs in strategy B and item 1 hits fallback C.

| Step | Result | Evidence |
| --- | --- | --- |
| (g) fallback C creates a NEW stair for item index 1 | PASS | after the first solve plus the idle re-solve: stairs 3088792 (item 0, strategy B) and 3088838 (item 1, fallback C, pinned, 16 risers); both in the Stairs output; Message `1 runs · 0 landings · 16 risers`; no orphan (2 stairs total) |
| (g2) extra re-solve | PASS | same two ids, count unchanged (earlier run of the same smoke: 3088696 / 3088746 stayed put) |
| (h) `ForceDefer` plus `SimulateNoEnqueue` (idle queue "not found"), radius 250 to 260 | PASS | both old stairs kept (same ids, pinned, count unchanged), outputs still carry both stairs and runs, GH Warning `Revit has an open transaction and the stairs cannot be made now (RIR's idle queue was not found). Recompute the solution. The existing stairs was kept.` Before the fix the item output was null (RIR clears the outputs of an item that throws), so a kept stair is now reported as a warning, not thrown |
| (i) base level change with a different riser count (item 0: Level 1 to SmokeBase 500 mm, top 3000 mm) | PASS | rebuilt: new stair 3088911 (was 3088792), 14 risers, run elevations 0..2500 relative to the new base, item 1 untouched, 2 stairs total. Same riser count (earlier smoke e) stays in place, so the StairsFactory doc was corrected |

Note: the first 2-item attempt used top levels 3000 and 3600 mm; the 3600 item correctly failed validation (`19 risers need 14.76 but it is 12.88 long`) while item 0 was unaffected.
Cleanup: GH document disposed, stairs and all Smoke levels deleted, Project1 back to 23393 elements, 0 stairs, only Level 1. Nothing saved.


## Task 8: DID Stairs Railing RIR (2026-11-30, build `DIDGhSmoke_20261130214436`)

Same route (throwaway assembly, in-memory `GH_Document`, solves from RIR `EnqueueIdlingAction`; a small driver class in the throwaway assembly builds `AddStairsRuns` -> `AddStairsRailing`, Revit MCP and Rhino MCP one at a time). Fixture: Level 1 (0) to temporary `SmokeTop` (3000 mm) and `SmokeBase` (500 mm), 90 degree arc r = 2500 mm, empty Type/Width on the stairs; railing Type empty (default `1000mm Exterior Railing`, 399640), Position empty (Treads).

| Step | Result | Evidence |
| --- | --- | --- |
| (a) two railings appear | PASS | stairs 3095924 (strategy B), railings 3095970 + 3095974, both marked `Treads/2`, hosted on the stair; Revit's 2 default railings replaced; Message `2 railings`; document total 2 railings |
| (b) second solve keeps ids | PASS | same stairs and same railing ids, counts unchanged (read-only fast path) |
| (b2) Type = `1100mm` (extra) | PASS | same ids 3095970/3095974, type 25223, still 2 railings |
| (d) arc radius 2500 -> 2600 | PASS | stairs 3095924 updated in place (new run 3096138), railings same ids, 2 valid |
| (d2) base level SmokeBase (extra, true rebuild, riser count 16 -> 14) | PASS | new stairs 3096402 (Stairs component warns "Updated by rebuilding"), railings 3096454/3096458 marked `Treads/2`, type kept 25223; no orphan (2 railings in document, 1 stairs) |
| (c) `Runs` emptied | PASS | stairs and railings deleted (0/0), railings output empty, no exception (GH marks the missing `Stairs` input; Message empty), element count 23395 = baseline + 2 temporary levels |
| (e) stair deferred by fallback C (`ForceDefer`, runs restored) | PASS | solve 1: Stairs `waiting for Revit...`, Railings Message `no stairs`, empty output, no exception, 0 railings; idle action built the stairs 3096598 and re-solved: 2 railings 3096650/3096654, marked, Message `2 railings`, total 1 stairs / 2 railings |

Not tested live: Position = Stringer through the component (factory test `Rail_Update_PositionChange_Recreates`), a multi-iteration solve, an error path (railing type invalid). Element count rose by ~56 after the retype (railing sub-elements of the 1100mm type), not a leak: railings stay 2.
Cleanup: GH document disposed, stairs deleted by emptying `Runs`, the two Smoke levels deleted; Project1 back to 23393 elements, 0 stairs, 0 railings, only Level 1. Nothing saved. Factory live tests (`Rail_`, 12) also pass after the changes (fast path `IsUpToDate` asserted).


## Task 8 fix round 1 (2026-11-30, build `DIDGhSmoke_20261130220431`; Revit and Rhino were restarted after a crash, see below)

Same route and fixture (SmokeTop 3000 mm; the stairs `Type` is now set to `190mm max riser 250mm going` because the reopened Project1's default stairs type is `Monolithic Stair`, not by-component).

| Step | Result | Evidence |
| --- | --- | --- |
| (a) re-run | PASS | stairs 3076596, railings 3076650/3076654 marked `Treads/2`, Message `2 railings` |
| (f) Stairs item errors (arc radius 100 mm: `Curve 0 is too short ...`) | PASS | stair kept (Stairs component warns "existing stairs was kept"), railings same ids, Message `2 railings`, no exception |
| (g) Stairs input of the railing component becomes null while the stair is alive (source unwired) | PASS | railings output empty (GH "failed to collect data"), the 2 railings stay on the stair (ids unchanged, marked), nothing deleted |
| (g2) wired again, radius restored | PASS | same stairs and same 2 railing ids, `2 railings` |

Cleanup: stairs deleted by emptying `Runs`, GH document disposed, SmokeTop deleted; Project1 back to 23393 elements, 0 stairs, 0 railings, only Level 1. Nothing saved.

Crash note: in the first attempt of this round, Revit crashed (journal.0840, "DID Stairs" transaction successful at 21:54:13, then `DBG_ERROR: Exception during DocumentChanged Event; Re-throwing!` in UndoMgr.cpp) right after the driver called the RIR ZUI method `ShowAllParameters` (to show the hidden Position input) on the railing component and queued a solve. The same solves without that call (this table) did not crash, so the suspect is that driver call (changing the parameters of a component inside a document that has no canvas), not the component. Position = Stringer through the component was therefore NOT tested live (factory test `Rail_Update_PositionChange_Recreates` covers the logic).


## Polish round (2026-11-30, build `DIDGhSmoke_20261130221433` and earlier same-day builds)

Same route and fixture (Type set to `190mm max riser 250mm going`). Re-run rows: (a) PASS, (b) PASS (same ids), (d) radius 2500 -> 2600 PASS (in place, same stairs, railings same ids), (c) Runs emptied PASS (0 stairs/railings), (g) two items, fallback C creates item 1 PASS (2 stairs, 4 railings), (h) ForceDefer + SimulateNoEnqueue PASS (stairs kept, warning shown), (i) base level change rebuilds PASS (14 risers, base 500).

New rows:

| Step | Result | Evidence |
| --- | --- | --- |
| (j) delete an unused finished stair: `ForceDefer`, solve, then Runs emptied (source and the component input cleared) before the idle action runs | PASS | solve 1 `waiting for Revit...`; idle built the stair, re-solve had no Runs; final 0 stairs / 0 runs / 0 railings, no orphan (swept in AfterSolveInstance) |
| (k) item count shrinks 2 -> 1 before the idle action runs (`ForceDefer`) | PASS | final 1 stair, 2 railings, Stairs output only the item 0 stair; the finished stair of item 1 was swept |

Driver note: a component-only `ExpireSolution(true)` does not re-collect an upstream persistent change, so the driver clears the component's own input (`Params.Input[i].ClearData()`) together with the source to emulate an edit. Cleanup: Project1 back to 23393 elements, 0 stairs, 0 railings, only Level 1. Nothing saved.
