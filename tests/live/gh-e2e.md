# GH end-to-end test (Task 12)

Date: 2026-11-17. Revit 2026 (Project1), Rhino 8 inside Revit, Rhino.Inside.Revit 1.35 (build 1.35.9540).
Installed build: DLL 2026-11-17 07:57 = commit d2b808c. Rhino document in cm (tolerance 0.016 cm).
Fixes from this test: 2d4b5d7 (not yet installed; needed a deploy gate, see below).

## How to run GH in the Revit API context

All definitions are made in a new in-memory `GH_Document` (not the user's canvas), `Enabled = true`.
`NewSolution` must not be called directly from `mcp__rhino__run_csharp` (not a Revit API context),
nor from `send_code_to_revit` (the MCP transaction is already open), nor from an ExternalEvent of the MCP add-in
(RIR's tracking schema refuses: "Writing of Entities of this Schema is not allowed to the current add-in").
What worked: RIR's internal method `RhinoInside.Revit.Revit.EnqueueIdlingAction(Action)` through reflection.
The action runs in RIR's own Idling handler. Pattern: Rhino call 1 queues the solve and writes a log to
`AppDomain` data; one Revit MCP call (gives Revit idle time and checks the result at the same time); Rhino call 2
reads the log.

```csharp
var t = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "RhinoInside.Revit").GetType("RhinoInside.Revit.Revit");
var enq = t.GetMethod("EnqueueIdlingAction", BindingFlags.NonPublic | BindingFlags.Static);
enq.Invoke(null, new object[] { (Action)(() => ghDoc.NewSolution(true)) });
```

For Revit types in a Rhino C# script: the line `// r "C:\Program Files\Autodesk\Revit 2026\RevitAPI.dll"`.

## Results

| Step | Result | Evidence |
| --- | --- | --- |
| 1 loaded | PASS | 5 GUIDs in ObjectProxies, RI Tools/Arsitektur and RI Tools/MEP; DID Sloped Railing RIR (DID/Arsitektur) also loaded; LoadingExceptions empty |
| 2a sloped floor | PASS | floor 3076607, Message `10.00° · 17.6%`, dZ 705.31 mm (= 4000·tan10°) |
| 2b sloped boundary | PASS | without arrow/slope: slope 10.00°, dZ 705.31 |
| 2c recompute | PASS | id stays 3076607 |
| 2d slope 5° | PASS | id stays, `5.00° · 8.7%`, dZ 349.95 |
| 2e empty boundary | PASS | floor deleted |
| 2f open boundary | PASS | Warning "Boundary must be closed, planar and not vertical…", no exception |
| 3 pipe network | PASS | 10 segments → 10 pipes D 50 mm, Domestic Cold Water, Message `Elbow 2, Tee 2, Cross 1`. Repeated after deploying f8b2d36: pipes 3076634…3076661, Cross fitting 3076674, Tee 3076677/3076685, Bend 3076680/3076687; every pipe end at a joint `IsConnected` to the right fitting (20 ends checked); the only new Revit warnings were 2 system flow analysis warnings ("flow direction mismatch", "flow configuration … Preset"), not from the component; no component Warning |
| 4 idempotent | PASS | 10 pipes + 5 fittings, identical ElementIds after 2× NewSolution(true), Details `· kept` |
| 5a move branch | PASS | only fittings on pipes whose geometry changed were recreated; 5 fittings = 5 joints |
| 5b delete curve | PASS | tee gone (main merges), 4 fittings = 4 joints |
| 5b stale fitting at an open end (Task 7) | PASS after deploy f8b2d36 | B deleted: elbow 3076629 + transition 3076631 released in the same solve, end of pipe A back to 3000 mm and free; recompute without churn |
| 5c delete fitting by hand | PASS | tee made again |
| 5d unpin pipe | PASS after deploy f8b2d36 | riser 3076646 unpinned + main moved: Add Pipe "9 pipes" + unpinned warning, output 10 valid pipes, Add Pipe Connection without warning, all joints `kept`, elbow 3076687 stays |
| (a) input emptied with a reducing elbow | FAIL after deploy f8b2d36 → fixed, waiting for deploy | 2 transitions (3076614/619) left behind: a wired Binding input is never optional in RIR, the component does not solve |
| 6 no Elbow rule | PASS | Warning "…has no Elbow rule in its Routing Preferences.", the other joints were made |
| 6 diameter outside table | PASS | "Diameter 55 mm is not in the size table… Nearest size: 50 mm." |
| 7 cap | PASS | full 10-pipe network: 6 OpenEnd → 6 caps (3076689, 692, 694, 696, 698, 700), ids stay after 2× recompute |
| 8 menu | PASS | Document hidden; Show all → shown; Hide unused → only Boundary |

Extra checks from Task 8: height follows the arrow start Z (100 cm → 1000 mm); degree/radian flag; changing type
keeps the id; foundation slab type → warning; flat boundary + Slope without arrow points into the loop
for CW and CCW loops (3e53af7 verified); SetProfile keeps the id when the sketch topology is the same
(including arc sides + holes); a topology change makes a new floor without a Revit dialog; a circle
is not recreated at every solve.
Extra check from Task 10: a 0.5 mm sliver gap → one Cross; "not verified" does not appear.

## Findings

- **F1 orphan reducer.** RIR tracking deletes only the tracked main fitting. The reducer next to it
  stays behind (unconnected, or hanging on a pipe end that stays trimmed). Seen 3 times:
  input emptied (2 transitions), neighbour elbow deleted (1 transition), final cleanup (1 transition).
- **F2 (Task 7 minor) stale fitting at an open end:** the F1 case at the end of a pipe that still exists.
- **F3 unpinned pipe:** Add Pipe output null for a pipe that was unpinned, so its connections were
  deleted too.
- Fittings are created unpinned (pipes are pinned). A fitting the user unpins can still be replaced. Noted in the documentation.
- AddCapOpenEnds reads two positions and then writes two: the RIR stream cursor makes `previous` misaligned,
  but the cap id is stable because PipeCaps does not use `previous`. Latent, not changed.

## Fix 2d4b5d7 (needed a deploy gate)

`FittingChain.Of/DeleteChainOf`, `PipeJoiner.ReleasePrevious` (Join releases a previous fitting that is not used,
also for Unsupported), Add Pipe Connection releases tracked fittings that were not written back in the last
iteration and then restores the pipe ends (the Pipes input is now optional), Add Pipe outputs unpinned pipes.
New live tests: `FittingChain_DeleteChainOf_RemovesReducers`,
`Joiner_NeighbourRemoved_ReleasePrevious_FreesAndRestoresEnd`, `Join_PreviousOfOtherJoint_IsReleasedWithReducer`,
`Join_Unsupported_ReleasesPrevious`. The whole live suite passes, Core 68/68.

## Cleanup

The inputs of all temporary GH documents were emptied and then solved; documents disposed. Orphan transition 3076930
(F1, old build) and the test pipe type "RirKit Test NoElbow" were deleted through the Revit MCP. Sample curves, layer
`MEP::Pipes` and `MEP` were deleted from the Rhino document. Project1: 0 pipes, 0 fittings, 0 floors, 12 pipe types.
Nothing was saved.

## Final run 2026-11-17

Installed build fe3c42d (including c3d0d44), DLL 09:36. Project1 at start: 0 pipes, 0 fittings, 0 floors, 12 pipe types, 3 warnings (duplicate "Type Mark", already present before).

| Step | Result | Evidence (id / count) |
| --- | --- | --- |
| 1 loaded | PASS | 6 components (5 RI Tools + DID Sloped Railing RIR), LoadingExceptions 0 |
| 2a floor 10° | PASS | floor 3076597, `10.00° · 17.6%`, dZ 705.31 mm |
| 2c recompute | PASS | id stays 3076597 |
| 2d slope 5° | PASS | id stays 3076597, `5.00° · 8.7%`, dZ 349.95 mm |
| 2e empty boundary | PASS | floor deleted (0) |
| 3 sample network | PASS | 10 pipes 3076606…3076633; Cross 3076646, Tee 3076649/3076657, Bend 3076652/3076659; `Elbow 2, Tee 2, Cross 1`; 20/20 pipe ends IsConnected; component without warning; Revit added only 1 system-flow analysis note ("…flow configuration set to Preset or System") |
| 4 idempotent | PASS | 21 ids (10 pipes + 5 fittings + 6 caps) identical after 2× NewSolution(true) |
| (a) input emptied, reducing elbow | PASS | 2 bends + 2 transitions (3076694, 3076699) gone in ONE solve; recompute without churn |
| 5b neighbour deleted | PASS | bend 3076709 + transition 3076711 gone in the same solve; end of pipe A 3076701 back to 3000 mm and free; recompute the same |
| 5c fitting deleted by hand | PASS | tee 3076657 deleted → made again 3076714, other joints kept; recompute the same |
| 5d unpinned pipe | PASS | riser 3076618: Add Pipe `9 pipes` + unpinned warning, output 10 valid pipes, Add Pipe Connection without warning, all joints kept, riser end stays 6000 mm |
| 6 no Elbow rule | PASS | Warning "…'RirKit Test NoElbow' has no Elbow rule in its Routing Preferences."; other joints still made |
| 6 diameter outside table | PASS | "Diameter 55 mm is not in the size table of pipe type 'Default'. Nearest size: 50 mm." |
| 7 cap | PASS | 6 OpenEnd → 6 caps (3076774, 3076776, 3076666, 3076668, 3076670, 3076672), ids stay after recompute |
| 8 menu | PASS | Document hidden; Show all → 7 inputs; Hide unused → only Boundary |
| 10 cleanup | PASS | inputs emptied → tracking deleted everything; NO manual orphan delete; test type deleted; Project1 0/0/0, 12 pipe types, 3 warnings; layer MEP deleted; GH document disposed |

## Multi-branch Add Pipe Connection (8c45553), 2026-11-17

Build 8c45553 (DLL 13:39). Split Pipe Curves (3 curves, one branch per curve) → Add Pipe (CHILLED WATER, D 50 mm)
→ Add Pipe Connection without Flatten, in Project1 via the `Document` input. Driven from the Revit MCP (no Rhino MCP
slot) with reflection/`dynamic` + `EnqueueIdlingAction`.

| Step | Result | Evidence |
| --- | --- | --- |
| tree input, 3 branches | PASS | `Elbow 2, Tee 2` (before the fix: `Elbow 2, Union 2`); Tee 3076623/3076626, Elbow 3076628/3076631; 10/10 joint pipe ends IsConnected |
| recompute ×2 | PASS | 11 ids identical, all `· kept` |
| input Flatten | PASS | same result and ids |
| old file (Pipes list) | PASS | reopened → Pipes `tree`, same result and ids |
| cleanup | PASS | Project1 0 pipes / 0 fittings, GH document disposed, file deleted, nothing saved |
