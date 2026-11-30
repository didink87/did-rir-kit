# GH smoke test: DID Stairs (Runs) RIR

Date: 2026-11-30. Revit 2026.3 `Project1`, RIR 1.35.9540, Rhino 8 (cm). Route: restart-free (throwaway assembly `DIDGhSmoke_<ts>` built from the Core, Revit and GH sources, `Assembly.Load(byte[])`, in-memory `GH_Document`, solves driven with RIR `EnqueueIdlingAction`; Revit MCP and Rhino MCP one after the other). Fixture: Level 1 (0) to temporary `SmokeTop` (3000 mm), a 90 degree arc r = 250 cm (3927 mm) as `Runs`, empty `Type` (default `190mm max riser 250mm going`, Assembled), empty `Width`. Nothing saved; temporary levels and the GH document were deleted/disposed afterwards (Project1: 23393 elements, 0 stairs, only Level 1).

| Step | Result | Evidence |
| --- | --- | --- |
| (a) stair created | PASS | stairs 3088574, run 3088575, pinned, 16 risers, 2 default railings; `Message` `1 runs · 0 landings · 16 risers`, no GH warning. Message was not "waiting for Revit", so strategy B (pre-pass, chain closed) ran. Outputs: Stairs 1, Runs 1 (a `StairsRun` is accepted by `RirParams.GraphicalElement`), Landings 0 |
| (b) second solve | PASS | same stairs 3088574 and run 3088575, 1 stair, count unchanged |
| (d) Width = 0 while the stair exists | PASS | GH Warning `Width must be greater than zero.`, no exception, stair deleted (RIR convention: invalid input gives no element), count back to baseline + 2 levels |
| (d2) width restored | PASS | exactly 1 new stair 3088628, pinned, 16 risers, 1 run |
| (e) base and top level changed (SmokeTop to SmokeTop2) | PASS | same stairs id 3088628, now base SmokeTop top SmokeTop2, 16 risers, 2 railings (done in place; Task 5 expected a rebuild for a base change, here the riser count did not change so the post-commit check passed) |
| (f) fallback C (extra): `ForceDefer` set by reflection, radius 250 to 260 cm | PASS | Message after solve 1 `waiting for Revit`; idle action updated in place (same stairs 3088628, new run 3088680, new signature), `ExpireSolution(true)` re-solved, final Message `1 runs · 0 landings · 16 risers`, 1 stair |
| (c) `Runs` emptied | PASS | stair, run and railings deleted (count 23395 = baseline + the 2 temporary levels) |

Not tested live: landings through the component (covered by the Task 4/5 factory tests), the rebuild path through the component (no tracked-old deletion conflict seen because the base change stayed in place), a multi-iteration solve (B only runs for the first item; later items use fallback C and appear one solve later), a real upstream writer holding the chain open (C was exercised with `ForceDefer`).
