# GH end-to-end test: stairs (Runs + Railing)

Date: 2026-11-30. Revit 2026.3 (Project1, reopened), Rhino 8 inside Revit (cm), RIR 1.35.9540.
Installed build: deploy 2026-11-30 22:18 from the worktree = commit 67a64a3. Both components were loaded natively from the deployed gha
(GUIDs 5E1A8C42-... and C93D5A7E-..., DID/Arsitektur, LoadingExceptions 0), no throwaway assembly.
Method: separate in-memory `GH_Document` (never the user's canvas), built from code (no file load), solved through RIR's `EnqueueIdlingAction`
(see `gh-e2e.md`); Revit MCP and Rhino MCP one call at a time; the Revit call between Rhino calls also served as the responsiveness check (n).
Graph (the video): Construct Point -> Construct Plane -> Arc (radius 100 cm = 1000 mm, sweep 355 degrees), Query Levels (elevation 0..300 cm) -> Dispatch
(pattern true,false) -> Base/Top Level, Query Types (Family `Assembled Stair`, Type `190mm max riser 250mm going`; railing `1100mm`) -> Type,
`DID Stairs (Runs) RIR` -> `DID Stairs Railing RIR`. The hidden inputs `Landing After Step` and `Landing Depth` were registered on the component
before it entered the document (no `ShowAllParameters`). Temporary levels `ET_Top` (3000 mm) and `ET_Top2` (3600 mm) were made and deleted.
Nothing saved.

## Regression (Step 2): file based run skipped, replaced

`regress-v1.gh` was NOT used: opening it with `GH_DocumentIO.Open` in the live Revit raised a modal "Grasshopper IO" dialog (Revit had to be restarted).
Controller ruling: replaced by
1. `git diff 0781bbe..HEAD --stat`: only new files plus tests; the one shared production file changed is `src/DID.RirKit.GH/Support/Conversions.cs` (+58 lines, 0 deleted: new `ToStairRunInputs` and helpers only); csproj, Icons, Inputs and every pipe/duct/floor/railing/steel source are unchanged. Test-only changes: `LiveRunner.cs`, `LiveTestAttribute.cs`, `Fixtures.cs` (opt-in `NoTransaction` mode).
2. Core tests: 164/164 passed.
3. Small in-memory graph for `Add Floor (Sloped)` (400 x 400 cm boundary, slope arrow along X, level `Level 1`, slope 10 degrees): Message `10.00° · 17.6%`, floor 3078412, bbox dZ 1009.94 mm = 705.31 + 304.6 (thickness 300/cos 10°), i.e. the recorded 705.31 mm; same id after the slope change 32.96° -> 10° (the Slope input is in radians: 10 was read as 10 rad); boundary emptied -> floor deleted (0 floors). Matches `gh-e2e.md` (2a/2e). Pipes, ducts, railing (sloped) and steel were not re-run live: their sources are untouched.

## Results

| Step | Result | Evidence |
| --- | --- | --- |
| (a) spiral stair + both railings | PASS | arc r 100 cm, 355 degrees: stair 3076597 (pinned, 16 risers, Level 1 > ET_Top, type `190mm max riser 250mm going`, 1 run 3076598), railings 3076651/3076655 (`1100mm`, host = the stair); Messages `1 runs · 0 landings · 16 risers`, `2 railings`. First graph had Query Types returning two types (a same-named type in another category): item 0 gave the warning `Type '...' is not a stairs type.` and item 1 built; adding the Family filter made it one item (stair then rebuilt as 3076811, railings 3076857/3076861 for all later rows) |
| (b) recompute, ids stable | PASS | 3076811, run 3076812, railings 3076857/3076861 identical after another `NewSolution` |
| (c) radius 1000 -> 1161 -> 1250 mm | PASS | stair 3076811 kept, run 3076812 -> 3076953 -> 3077087 (bbox X -1735..1750 mm at 1250), railings 3076857/3076861 unchanged, still 2 |
| (d) straight - landing - straight, two lines | PASS | collinear lines with a gap (0..200 cm, 275..475 cm): stair 3076811 kept, runs 3077238(8 risers)/3077242(8), landing 3077246, railings same. Two lines that meet at a 90 degree corner centre to centre (end of line 1 = start of line 2) FAILED in Revit: Warning `Stairs build failed: Cannot create automatic landing(s) between stairs runs of firstRunId and secondRunId. The existing stairs was kept.` (old stair kept; the gap or the turn geometry must match what Revit's automatic landing accepts) |
| (e) `Landing After Step` = 6 on one line (600 cm) | PASS | same stair 3076811, runs 3077287(6)/3077291(10), landing 3077295, railings same; message `2 runs · 1 landings · 16 risers`; became visible one idle round after the first Revit call |
| (f) polyline of line, arc, line (200 + quarter arc r150 + 200 cm) | PASS | 3 runs 3077305(5, Straight)/3077309(6, Spiral)/3077313(5), landings 3077317/3077321, stair 3076811, railings same; `3 runs · 2 landings · 16 risers` |
| (g) width 100 -> 120 cm | PASS | all runs 1200 mm wide (3077411/3077415/3077419), stair and railings unchanged ids |
| (h) top level ET_Top -> ET_Top2 (3000 -> 3600 mm) | PASS (rebuilt) | 19 risers, runs 6/7/6, landings 3077534/3077538. In-place edit failed (`Cannot create automatic landing(s)...`) so the component rebuilt it: Warning `Updated by rebuilding (in-place edit failed ...); the rebuilt stairs was pinned like the old one`, new stair 3077521, railings 3077622/3077626 recreated on it (2). The id is NOT stable for this change |
| (i1) width 0 (item 0) with a good item 1 (width 100) | PASS | Warning `Width must be greater than zero. The existing stairs was kept.`; stair 3077521 kept (W 1200), item 1 built as stair 3077770 (W 1000) with railings 3077868/3077872; 4 railings |
| (i2) `Landing After Step` = 99 | PASS | Warning `Step 99 is outside 1..18. The existing stairs was kept.`; both stairs kept, no change |
| (i3) full 360 degree arc | PASS | Warning `Run 1 is a full circle; an arc run must be less than 360 degrees. The existing stairs was kept.`; both stairs kept |
| (i4) item count 2 -> 1 (extra) | PASS | stair 3077770 and its railings swept, stair 3077521 updated in place (run 3078010), 2 railings left |
| (j) `Runs` emptied | PASS | stair, runs, landings and railings all deleted: Stairs/StairsRun/StairsLanding/Railing = 0/0/0/0 |
| (k) wire disconnect / reconnect | PASS | railing component `Stairs` wire cut: output empty (`Input parameter Stairs failed to collect data`), the 2 railings 3077622/3077626 stay on stair 3077521; wire restored: same ids, `2 railings` |
| (l) user unpins the stair, then recompute with a change (width 130 cm) | PASS | stair 3077521 unpinned through the API, Warning `The stairs is not pinned (the user moved or unpinned it), so it was left unchanged.`; width stayed 1000, same run 3078010, railings same |
| (m) stair deleted by hand (API `Delete`, 114 elements), then recompute | PASS | new stair 3078168 (pinned, width 1300), railings 3078224/3078228 |
| (n) Revit responsive | PASS | every Revit MCP call between steps returned (no hang, no dialog); the very first `say_hello` of the session timed out once, the next worked, no GH action was running then |

Result: 14 of 14 rows pass; two behaviours worth knowing: the corner-to-corner 90 degree two-line layout is refused by Revit (stair kept, warning shown), and a top level change that needs a different riser distribution over curves may rebuild the stair (new id, railings follow) instead of editing it in place.

## Cleanup

Runs emptied (stair, runs, landings, railings deleted by the component), both GH documents disposed, `ET_Top` and `ET_Top2` deleted. Project1: 23393 elements, Stairs 0, StairsRun 0, StairsLanding 0, Railing 0, 0 floors, only `Level 1` (same as before). Nothing saved.
