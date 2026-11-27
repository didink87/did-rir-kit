# GH end-to-end test: Add Fixture Connection (Task 4)

Date: 2026-11-27. Revit 2026 (live doc `Project1`, cm), Rhino 8 inside Revit, Rhino.Inside.Revit 1.35.9540.
Installed build: HEAD 40f455d (`DID.RirKit.gha` 2026-11-27 08:52:18, commit 08:51:49, deployed with `deploy.ps1` while Revit was closed, Revit restarted).
Run method used: new in-memory GH document built by code (Param_Curve / Param_Plane persistent data, Rhino document empty) and solved through RIR's `EnqueueIdlingAction` (see `gh-e2e.md`), or by hand on the canvas.
Lengths are cm in Rhino (50 mm is typed as `5`).

Prerequisite: pipe type `Baja Sch 40 - Sprinkler (ulir)` has a tap rule (Branch Connection) under Junctions in
Routing Preferences. Without it every connector fails with "has no tap: add a Branch Connection/tap family ...".

## Checklist

- [x] **0 loaded**: `Add Fixture Connection` (`FixCon`) appears in RI Tools / MEP with its icon; `LoadingExceptions` = 0.
- [x] **1 branches**: 2 straight curves (horizontal, same Z, a few metres apart) → `Add Pipe`, System Type `Sprinkler`,
      Pipe Type `Baja Sch 40 - Sprinkler (ulir)`, Diameter `5`. 2 pipes made.
- [x] **2 heads**: 6 points below the branches (within 2 m) → RIR `Add Component (Location)` with a pendent sprinkler type
      (`Sprinkler - Pendent` / `M_Sprinkler - Pendent`). 6 heads made.
- [x] **3 connect**: heads → `Fixture`, both Add Pipe outputs → `Pipes` (flattened). Message `6 connected / 0 failed`;
      every Detail line `connector N (FireProtect...): connected to pipe <id> · ...`; no Warning other than size warnings.
      Record pipe / fitting ids (Pipes and Fittings outputs). Revit: each head connector `IsConnected`, branch ids and end points unchanged.
- [ ] **4 move one head** (FAIL, bug B1) in Rhino (move its point): only that head's drop/arm/elbow/tap update (same ids or rebuilt for that
      head only); the other 5 heads keep all their pipe and fitting ids. Message still `6 connected / 0 failed`.
- [ ] **5 re-solve unchanged** (FAIL, bug B1) (Recompute twice): no element changes, all ids identical, Details show `kept` joints.
- [x] **6 Tab-select** (connectivity walk by code, not a UI Tab) in Revit on one branch: the selection walks through both branches, all drops, taps and heads as one
      connected system.
- [x] **7 cleanup** (optional): disconnect `Fixture` → drops, arms, elbows, taps gone in one solve, no orphan fitting left on
      the heads (`FittingChain.DeleteAt(drop, 0)` release), branches and heads untouched. Nothing saved.

## Results

| Step | Result | Evidence |
| --- | --- | --- |
| 0 loaded | PASS | `Add Fixture Connection` / `FixCon`, RI Tools / MEP, GUID 228c50f4-…a548, icon present, loaded from `Libraries-Inside-Revit-2026\DID-RirKit\DID.RirKit.gha`; `LoadingExceptions` = 0. |
| 1 branches | PASS | Lines (0,0,300)-(600,0,300) and (0,300,300)-(600,300,300) cm → one Add Pipe (2 iterations). System Type `Sprinkler` (3076595, duplicate of Fire Protection Wet), Pipe Type `Baja Sch 40 - Sprinkler (ulir)` (3076596), Diameter 5. Message `2 pipes`: pipes 3076610 and 3076613, D 50 mm. Only Warning: "Diameter 50 mm is not in the size table … Nearest size: 50.8 mm" (expected). |
| 2 heads | PASS | 6 planes at Z 270 cm: x 100/300/500 at y 50 (near branch 1) and at y 250 (near branch 2) → Add Component (Location) with type `Sprinkler - Pendent : 1/2" Pendent` (2188818, OneLevelBased, not hosted). 6 heads: 3076616…3076621. |
| 3 connect | PASS | Fixture ← heads, Pipes ← Add Pipe output (Flatten). Message `6 connected / 0 failed`, no Warning or Remark on FixCon. Details: 3× `connector 1 (FireProtectWet): connected to pipe 3076610 · Tap, Elbow` and 3× `… pipe 3076613 · Elbow, Tap`. Pipes: 3076622, 625, 636, 639, 648, 651, 660, 663, 673, 676, 685, 688 (drop D12.7 from Z 2700 to 2985.7 mm; arm D12.7 at Z 3000, ending 50.4 mm from the branch axis). Fittings: 3076631, 628, 644, 642, 656, 654, 666, 670, 679, 683, 691, 695 (6 `M_Elbow - Generic`, 6 `Branch Connection - Threaded - Generic`). Every connector of the drops, arms and fittings `IsConnected` to the expected neighbour. No transition (connector 12.7 = drop 12.7). Every head connector `IsConnected` (ref = its drop). The branches keep their ids and end points (0,0,3000)-(6000,0,3000) and (0,3000,3000)-(6000,3000,3000) mm. Revit warnings: only the 3 duplicate "Type Mark" warnings that were already there. **Spike question:** after commit every drop and arm has `MEPSystem` = its branch's system (`Sprinkler 1` #3076612 for branch 3076610, `Sprinkler 2` #3076615 for branch 3076613), and only these 2 systems exist. |
| 4 move one head | **FAIL** (bug B1) | Head 2 moved from (300,50,270) to (350,80,270) cm; the head kept id 3076617 and moved to (3500,800,2700) mm. FixCon: `0 connected / 0 failed`, 6 Remarks `Fixture 3076616…621 · connector 1 (FireProtectWet): already connected`, Pipes and Fittings outputs empty. RIR tracking deleted **all** 12 drops/arms and all 12 fittings of the 6 heads (Revit: pipes 14 → 2, fittings 12 → 0; every head connector then `IsConnected=False`). The next solve rebuilt all 6 with new ids 3076697…3076767, and the moved head connected correctly. The solve after that deleted them all again. |
| 5 re-solve unchanged | **FAIL** (bug B1) | Nothing changed between solves. Solve A: `6 connected / 0 failed` (all new ids). Solve B: `0 connected / 0 failed`, 6 `already connected` Remarks, everything deleted. Solve C: rebuilt (ids 3076769…3076839). The result alternates on every solve, and no `kept` joint ever appears. |
| 6 Tab-select | PASS (by code) | Not done with the Tab key in the Revit UI. Instead, after a connected solve, a walk over the physical connectors from each branch: branch 3076610 reaches 16 elements (7 pipes, 6 fittings, 3 heads), all pipes `Sprinkler 1`; branch 3076613 the same with `Sprinkler 2`. Each `PipingSystem.PipingNetwork` has 16 elements and 3 terminals. The two branches are separate systems because the test has no main pipe joining them (expected). Within each branch, the drops, arms, taps and heads form one connected system. |
| 7 cleanup | PASS | `Fixture` disconnected, one solve: Warning "Input parameter Fixture failed to collect data". Revit pipes 14 → 2 (branches only, end points unchanged), fittings 12 → 0, no orphan fitting. The 6 heads are untouched (same positions, connectors free, `IsConnected=False`). Then the Curve and Location inputs were emptied: 0 pipes, 0 fittings, 0 sprinklers, 0 piping systems. GH document disposed, Rhino document has 0 objects. Nothing saved. |

## Findings

**B1 (blocks steps 4 and 5): every second solve deletes all fixture connections.**
`AddFixtureConnection.TrySolveInstance` reads all 16 tracked positions of an iteration first (4 slots × drop and arm
under Pipes, × elbow and tap under Fittings), and only then writes 16. RIR's element stream does not keep separate
read and write positions. The tracking entities written in one solve show this. In iteration 0 the drop got `Index=7`
and the arm `Index=8` (Pipes); the elbow got 7 and the tap 8 (Fittings). Iteration 1 got 22/23, iteration 2 got 37/38,
and so on (+15 per iteration). So each write lands after the reads already made, not at the slot's own position.

On the next solve the reads of slot 0 (positions 0, 1, …) find nothing, so `previous[0].Drop` is null and
`ConnectedToDrop(fc, null)` is false. The connector is connected (to its own drop), so `ConnectOne` returns
`already connected` with the empty `prev`. The slot is written empty, and RIR deletes every drop, arm, elbow and tap
that was not written back. The solve after that finds free connectors and builds everything again with new ids.

- Input: the step 3 network (6 pendent heads, 2 branches), then NewSolution(true) with nothing changed (or with one head moved).
- Expected: `6 connected / 0 failed`, same ids, `kept`.
- Actual: `0 connected / 0 failed`, 6 Remarks `Fixture <id> · connector 1 (FireProtectWet): already connected`, empty
  outputs, all 12 pipes and 12 fittings deleted. No Revit warning (only the 3 duplicate Type Mark warnings that were already there).
- `gh-e2e.md` already noted the same cursor behaviour for AddCapOpenEnds ("reads two positions and then writes two:
  the RIR stream cursor makes `previous` misaligned"). It was harmless there because caps do not use `previous`.
- The fix is for the controller. Possible fixes: read and write each position as a pair (the RIR pattern), or recover
  the previous slots from `Params.TrackedElements` (or from the fixture connector's own drop chain) instead of
  positional reads. Also, in the "already connected" branch, do not treat a connector as foreign when the pipe it is
  joined to is one of this component's own tracked elements.
- The Revit-layer live tests (`dcbac07`, rerun after head move) pass `previous` directly, so they cannot catch this.
  Only the GH tracking layer is wrong.

**N1.** Detail lists the joints in creation order (`Tap, Elbow` for branch 1, `Elbow, Tap` for branch 2). This is cosmetic.

**N2.** The setup made through the Revit MCP is left in the unsaved `Project1` for a re-run: piping system type `Sprinkler`
3076595 and pipe type `Baja Sch 40 - Sprinkler (ulir)` 3076596. The pipe type has Segment `Carbon Steel - Schedule 40`;
Elbow `M_Elbow - Generic`; Junctions `M_Tee - Generic` plus the tap `Branch Connection - Threaded - Generic` (771141),
added with Regenerate after AddRule; Cross `M_Cross - Generic`; Transition `M_Transition - Generic`; Union
`M_Coupling - Generic`; Cap `M_Cap - Generic`; PreferredJunctionType `Tee`.

## Re-run on c70faab (2026-11-27)

Build: HEAD c70faab: the B1 fix (712bb02, read and write tracked positions in pairs; previous slots looked up by their stored
index through `TrackedIndex`) plus c70faab (the index map is built once per solve). `DID.RirKit.gha` 2026-11-27 09:22:18
(commit 09:21:49); Revit restarted. On load, `TrackedIndex.IsAvailable` = True.
Fresh empty `Project1` (unsaved). The setup was made again through the Revit MCP with the same recipe as N2 and got the
same ids: system type `Sprinkler` 3076595, pipe type `Baja Sch 40 - Sprinkler (ulir)` 3076596 (tap rule 771141 plus
Regenerate), head type 2188818. A new in-memory GH document was built with the same graph and geometry as the first run.

| Step | Result | Evidence |
| --- | --- | --- |
| 0 loaded | PASS | `FixCon`, RI Tools / MEP, icon present, `LoadingExceptions` = 0. |
| 1 branches | PASS | `2 pipes`, 3076610 / 3076613, D 50 mm. The only Warning is the size table one (50.8 mm). |
| 2 heads | PASS | 6 heads, 3076616…3076621. |
| 3 connect | PASS | `6 connected / 0 failed`, no Warning or Remark on FixCon. Pipes 3076622, 625, 636, 639, 648, 651, 660, 663, 673, 676, 685, 688. Fittings 3076631, 628, 644, 642, 656, 654, 666, 670, 679, 683, 691, 695 (6 `M_Elbow - Generic`, 6 `Branch Connection - Threaded - Generic`). 0 open ends on the drops, arms and fittings; every head connector `IsConnected`. Branches unchanged. Drops and arms are in their branch's system (`Sprinkler 1` / `Sprinkler 2`, the only 2 systems). Revit warnings: only the 3 duplicate Type Mark warnings that were already there. |
| 5 re-solve unchanged | PASS | 3 unchanged solves in a row (solves #2, #3, #4): each time `6 connected / 0 failed`. Revit pipes = the 14 ids above, fittings = the 12 ids above, identical in all 3. FixCon outputs identical. Every Detail line `· Tap kept, Elbow kept` / `· Elbow kept, Tap kept`. No Warning on FixCon. |
| 4 move one head | PASS | Head 2 (3076617) moved to (350,80,270) cm. Solve #5: `6 connected / 0 failed`. Head 2 keeps its drop 3076636 (now (3500,800,2700)-(3500,800,2985.7) mm) and its arm 3076639 (now (3500,785.7,3000)-(3500,50.4,3000)). Only its elbow and tap were rebuilt (3076644 → 3076699, 3076642 → 3076697; the old ones deleted). Detail for head 2 is `Tap, Elbow`; the other 5 heads are `kept`, with all their pipe and fitting ids unchanged. Head 2 is connected to drop 3076636. Then 2 more unchanged solves (#6, #7): same 14 pipe ids and same 12 fitting ids (3076628, 631, 654, 656, 666, 670, 679, 683, 691, 695, 697, 699), 6/6 `kept`, no Warning. |
| tracked mismatch | PASS | The Warning "Tracked … position does not match its stored index" never appeared on FixCon, in any of the 9 solves. |
| 6 Tab-select | PASS (by code) | Connector walk after the move: each branch reaches 16 elements (7 pipes, 6 fittings, 3 heads) in one system (`Sprinkler 1` / `Sprinkler 2`). `PipingNetwork` = 16, terminals = 3 each. |
| 7 cleanup | PASS | `Fixture` disconnected, one solve: Warning "Input parameter Fixture failed to collect data", `0 connected / 0 failed`. Pipes 14 → 2 (branches unchanged), fittings 12 → 0, no orphan fitting. The 6 heads stay at their positions with free connectors. Curve and Location inputs then emptied: 0 pipes, 0 fittings, 0 sprinklers, 0 systems. GH document disposed, Rhino document has 0 objects. Nothing saved (`PathName` empty). |

AddCapOpenEnds: not used in this graph. Neither `AddFixtureConnection`, `TrackedIndex` nor `FixtureConnector` refers to it.
The read-then-write cursor note from `gh-e2e.md` therefore does not apply here. The fixed FixCon does its own paired
Read/Write, and the result above shows it working.

Verdict of the re-run: B1 is fixed. Items 0 to 7 all pass. N1 (joint order in Detail) is unchanged and cosmetic.
The setup types remain in the unsaved `Project1`.
