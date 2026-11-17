# DID RIR Kit — Design Document

Date: 2026-11-15 · Status: implemented (Task 13 update 2026-11-17: final values and test results filled in; Loader dropped, railing component added)

A Grasshopper plugin for Rhino.Inside.Revit (RIR) that adds components:
**Add Floor (Sloped)**, **Add Pipe**, **Split Pipe Curves**, **Add Pipe Connection**, **Add Cap Open Ends**, and later **DID Sloped Railing RIR** (designed separately, see `docs/superpowers/plans/` for its plan and `docs/PRINSIP-RIR.md` section 6 for its API findings).
The behavior follows two demo videos in `D:\Library\AI\Plugin Rhino\RHINO INSIDE UPDATE 2.1`, with fixes for the weak points that were proven.

---

## 1. What is in the videos

### Video 1 — "Pipe Networks from Rhino" (53 seconds)

Workflow shown:

1. Curves are drawn in Rhino on layer `MEP::Pipes`. Each curve carries **User Text**: `System Type = Domestic Cold Water`, `Pipe Type = Standard`, `Diameter = 50`.
2. `Query Model Objects` (filter Layer) → `User Text` (Keys: System Type, Pipe Type, Diameter) → `List Item` (i, +1, +2). One data branch per curve.
3. The names from User Text are matched to Revit types with `Query Types` (categories *Piping Systems* and *Pipes*).
4. `Split Pipe Curves` (Curves → Curves) splits curves at branch points.
5. **Add Pipe** — inputs `Curve`, `System Type`, `Pipe Type`, `Diameter`; output `Pipe`. Result: 51 pipes.
6. **Add Pipe Connection** — input `Pipes`; outputs `Connections`, `Details`; message under the component: `Elbow 8, Tee 19`. Result: tees, elbows, reducers.
7. Final summary: 5 systems, 51 pipes, 51 fittings. `Add Cap Open Ends` is also mentioned, plus duct, conduit and flexible connection (outside the scope of this document).

### Video 2 — "Add Floor (Sloped)" (82 seconds)

| Input | Description in the video |
| --- | --- |
| Boundary | Floor boundary profile; accepts closed curves only |
| Type | Floor type |
| Level | Base level of the floor |
| Structural | Structural floor or not |
| Slope Arrow | Slope direction in plan; starts at the floor's height point and points uphill |
| Slope | Slope angle along the slope arrow |
| Document (hidden) | Appears through right-click → *Show all parameters*; adds the floor to a specific Revit document |

Output: `Floor`. Extra behavior: without Slope Arrow and Slope, a **sloped boundary** still gives a sloped floor. The *Hide unused parameters* menu hides inputs that are not connected.

---

## 2. Reverse-engineering results

Evidence: the installed assembly (REA, evidence `ev_e23c49cb…658c`, SHA-256 `09f851ae…3caf`), the RIR source at the installed build commit, the latest upstream RIR source, and live tests in Revit 2026 through MCP (all rolled back).

### 2.1 Installed environment (observed)

- Revit 2026 (`26.3.0.37`), test document `Project1`, length unit cm.
- Rhino 8.24 running inside the Revit process, .NET 8.0.33, Rhino document unit cm.
- RIR `1.35.9540`, commit `8d2191f5`. No components named Add Floor (Sloped), Add Pipe, Add Pipe Connection, Split Pipe Curves or Add Cap Open Ends.
- `Project1` has 12 pipe types (all with elbow, junction, transition, cap rules; junction = Tee), 19 piping system types, 131 fitting symbols, 95 floor types, 1 level.

### 2.2 Add Floor (Sloped) is an official RIR 1.37 component

- GitHub issue #1129 "Add Slope Arrow option to Create Floor/Roof/Ceiling components" was closed on 2026-10-02 with the comment "Fixed on v1.37".
- Upstream `1.x` contains `src/RhinoInside.Revit.GH/Components/Element/Floor/AddSlopedFloor.cs` (added 2026-09-27, `[ComponentVersion(introduced: "1.37")]`, GUID `FD260BDC-9F29-4410-8783-EC68A0500495`), MIT licence. The input description texts in the video are identical to this source.
- The highest release tag seen is `v1.36`; 1.37 may not be available as a stable release yet.
- Outcome: the kit ports this file (`THIRD-PARTY-NOTICES.md`) and hides its own component when the installed RIR has the official one.

How the official component works (read from source):

1. Every boundary loop must be closed, planar, not vertical, and all loops coplanar. Otherwise the error "Boundary loop curves should be a set of valid non-vertical coplanar and closed curves."
2. A given Slope Arrow is used as is; if empty, the arrow is computed from the boundary (`Across`): from the lowest boundary point toward the uphill direction of its plane.
3. Slope (rise/run) = `tan(angle)` when Slope is given; otherwise computed from the Z difference of the arrow ends divided by its horizontal length.
4. The boundary is projected onto a horizontal plane, then `Floor.Create(doc, loops, typeId, levelId, structural, slopeArrow, slope)`.
5. Offset from level = Z of the arrow start (or lowest boundary Z) minus the level elevation.
6. Updating (reuse) is possible only when the floor sketch already has a slope arrow; the arrow is moved with `SetGeometryCurve`, then parameter `SPECIFY_SLOPE_OR_OFFSET = 1` and `ROOF_SLOPE = slope`. A floor made without an arrow must be recreated.
7. After creation: `Regenerate`, then `SpanDirectionAngle` set along the arrow.

### 2.3 The pipe components are closed community components

RIR 1.35 and upstream have no pipe components; only the data types `MEPCurve` and `MEPSystem`. The components in the video are shared through a Skool community. We build them **clean-room**: only from the behavior visible in the video and the public Revit API. Description texts, icons and code are written by us.

### 2.4 Revit API needed (tested live in Revit 2026)

| Need | API | Test result |
| --- | --- | --- |
| Create pipe | `Pipe.Create(doc, systemTypeId, pipeTypeId, levelId, start, end)` + `RBS_PIPE_DIAMETER_PARAM` | OK. The diameter is stored exactly as set, including off-table sizes (55 mm reads back 55 mm); the final comparison tolerance is 1e-6 ft. The system type is changed with `Pipe.SetSystemType` (the parameter `Set` silently does nothing) |
| Elbow | `doc.Create.NewElbowFitting(c1, c2)` | OK; both 3048 mm pipes trimmed to 2966 mm |
| Tee | `doc.Create.NewTeeFitting(main1, main2, branch)` | OK; the main must already be split at the branch point |
| Reducer | automatic for tee/elbow with different diameters | OK; 2 fittings created, the reducer has PartType `Transition` and is not returned |
| Transition | `doc.Create.NewTransitionFitting(c1, c2)` | OK |
| Cross | `NewCrossFitting(c1, c2, c3, c4)` | OK on pipe type `Default`; the 10-pipe sample network gives 1 cross (`Cross - PVC`) |
| Union | `NewUnionFitting(c1, c2)` | OK on pipe type `Default` (`Coupling - PVC`, PartType `Union`); trims pipes 2000 → 1977.2 mm |
| Cap | `PlumbingUtils.PlaceCapOnOpenEnds(doc, id, typeId)` | OK; returns `void`, caps all open ends in one call, does not trim the pipe; throws `ArgumentException` if there is no open connector (check `HasOpenConnector` first). 6 open ends gave 6 caps in the sample network |
| Sloped floor | `Floor.Create(doc, profile, typeId, levelId, isStructural, slopeArrow, slope)` | OK; slope 0 with arrow gives a flat floor; moving the arrow / changing `ROOF_SLOPE` updates in place (same ElementId) |

Derived fact that shapes the design: **fittings trim pipes**. After connecting, the pipe curve in Revit no longer equals the input curve from Rhino.

### 2.5 RIR architecture that third-party plugins can and cannot use

Can (public/protected): `ElementTrackerComponent`, `ZuiComponent`, `ParamDefinition`, `ParamRelevance`, `ReconstructElement<T>`, `Params.ReadTrackedElement/WriteTrackedElement/TrackedElements<T>`, `Parameters.Document/Floor/Level/HostObjectType/ElementType/FamilyInstance/HostObject`, `Parameters.Document.TryGetDocumentOrCurrent`, `Parameters.ElementType.GetDataOrDefault`, `Parameters.Level.GetDataOrDefault`, `GeometryEncoder` (`ToXYZ`, `ToLine`, `ToCurveLoop`, `ToInternalLength`), `GeometryDecoder.ToModelLength`, `ReplaceElement`, `Level.GetElevation`, `Types.Sketch.SlopeArrow`, `RhinoInside.Revit.GH.Exceptions.RuntimeException`.

Cannot (internal): `Params.GetDataList/TryGetData` (use plain `DA.GetData`), `Types.Sketch.SetProfile` (only through reflection), `GeometryTolerance`, `Revit.ModelUnits`, the `Parameter.Update` extension, `RuntimeArgumentException`, `IGH_TrackingParam`, `TrackingMode` (cannot be changed from outside).

Inheriting from `ElementTrackerComponent` automatically gives: chained transactions, the *Error Mode* menu (Skip, Continue, Cancel, Pause), *Tracking Mode*, and *Show all parameters* / *Hide unused parameters* as in the video.

**Tracking is positional** (`ElementStream.cs:239-252`): every written output takes the next position; if the element written differs from the previous element at that position, the old element is **deleted**. Elements left at the end of the stream are also deleted when the stream closes. RIR deletes only the tracked element itself, so companion elements (reducers, host strips) must be released by the component (see `docs/PRINSIP-RIR.md`, Findings 4).

---

## 3. Weak points found and the fixes

### 3.1 Evidence from users

The sample is small and stated as it is: **6 McNeel forum threads and 4 GitHub issues**. The community components were only released in September–October 2026 and have no public reviews that could be quoted; the evidence below is therefore about unmet needs, not complaints about the community components themselves.

| Theme | Quote (verbatim) | Source |
| --- | --- | --- |
| No built-in MEP components | "I don’t see any component for MEP." | [forum 158687/1](https://discourse.mcneel.com/t/duct-from-polylines-pts/158687/1) |
| Users are not programmers | "I have not found any MEP components for placing ducts." … "I am not familiar with Python or C#." | [forum 197799/1](https://discourse.mcneel.com/t/placing-revit-ducts-along-a-curve-using-rhino-inside-revit-rir/197799/1) |
| Pipes are made but not connected | "I see that those are not connected pieces. Could you help me with the fittings in between?" | [forum 158687/3](https://discourse.mcneel.com/t/duct-from-polylines-pts/158687/3) |
| Fittings cannot be triggered from a script | "Did you maybe figure out how to active the fitting for the pipes?" | [forum 142370/6](https://discourse.mcneel.com/t/create-pipe-in-revit-from-two-points-problem/142370/6) |
| Sloped floors are hard | "A sloped floor in revit is so painful to model" | [forum 135373/4](https://discourse.mcneel.com/t/revit-sloping-floor/135373/4) |
| Revit hangs with MEP + RIR | "It will just stop response, then crasked." | [GitHub #743](https://github.com/mcneel/rhino.inside-revit/issues/743) |
| Revit hangs when dragging a duct | issue title: "Drag Edit on Duct work locks up Revit" | [GitHub #1363](https://github.com/mcneel/rhino.inside-revit/issues/1363) |
| Curves preferred over points | "Using a single curve as input is way simpler than feeding in a bunch of points" | [forum 197799/7](https://discourse.mcneel.com/t/placing-revit-ducts-along-a-curve-using-rhino-inside-revit-rir/197799/7) |

### 3.2 Technical weak points (our own analysis, not user quotes)

1. **Re-solve breaks connections.** Because fittings trim pipes, resetting the pipe curve on every solve drags or disconnects fittings. Positional tracking makes it worse: an order shift deletes elements.
2. **Revit failure messages do not explain the cause.** A pipe type without routing rules throws a generic exception.
3. **A diameter outside the size table** of the pipe type's segment makes a fitting fail without a hint.
4. **Official Add Floor (Sloped)**: Slope only accepts an angle, and does not show the slope actually used. The arrow start sets the floor height — an arrow drawn at Z=0 puts the floor at Z=0; this is not clear to users.
5. **Plugins that depend on RIR produce load errors** when Grasshopper is opened from plain Rhino.
6. **Access**: the community components are available only through a membership, without source.

### 3.3 Fix plan and final status

| # | Fix | Size | Evidence | Status |
| --- | --- | --- | --- | --- |
| P1 | Idempotent re-solve: a pipe stores its source curve (Extensible Storage); if the source is unchanged, the pipe and its fittings are not touched | L | 3.2 no. 1 | Done; 21 ids identical after 2 recomputes (`gh-e2e.md` step 4) |
| P2 | Routing preference preflight; the message names which rule is missing on which pipe type | S | 3.2 no. 2, forum 142370/6 | Done (`Pipe type 'X' has no Elbow rule…`) |
| P3 | `Details` output per joint, including the reason a joint was skipped (gap, more than 4 pipes, different system) | M | forum 158687/3 | Done |
| P4 | Warning when the diameter is not in the size table, with the nearest size | S | 3.2 no. 3 | Done (`Diameter 55 mm is not in the size table… Nearest size: 50 mm.`) |
| P5 | Stable joint order (sorted by coordinate) so positional tracking does not delete fittings | M | 2.5 | Done; a joint inserted/removed/reclassified still recreates later fittings (known limitation) |
| P6 | Small Loader: plugin loads only inside Revit with RIR | M | 3.2 no. 5 | **Dropped.** Installing to `Libraries-Inside-Revit-<year>` makes RIR itself load the plugin; plain Rhino never reads that folder (1cba247) |
| P7 | Add Floor (Sloped): the message shows the slope in use in degrees and percent; the component hides itself when RIR ≥ 1.37 provides the official version | S | 3.2 no. 4 | Done (`10.00° · 17.6%`) |
| P8 | Open source in the user's repo + RIR principles document | S | 3.2 no. 6 | Done (private repo `didink87/did-rir-kit`) |

Not done now (backlog): duct, conduit, cable tray, flex pipe; slope on drainage pipes; floor shape points (SlabShapeEditor); "Slope %" input.

### 3.4 Position

For RIR users who are not programmers and need a connected pipe network without scripting, DID RIR Kit makes pipes and fittings from Rhino curves and **stays stable when the definition is recomputed**. Evidence: the themes "pipes are not connected" and "no MEP components", 4 forum threads and 1 issue.

---

## 4. Design

### 4.1 Three layers

```
DID.RirKit.Core   (net8.0, no Rhino/Revit)      slope math, segment splitter, joint classifier, railing path math
DID.RirKit.Revit  (net8.0-windows, RevitAPI)    makes/updates floors, pipes, fittings, caps, railings
DID.RirKit.GH     (net8.0-windows, .gha)        thin components on top of ElementTrackerComponent
```

The planned fourth project, `DID.RirKit.Loader`, does not exist (see P6): `deploy.ps1` installs the `.gha` and its two DLLs into `%APPDATA%\Grasshopper\Libraries-Inside-Revit-2026\DID-RirKit`, where RIR loads them.

Reason for the separation: Core is tested with xUnit without any application. The Revit layer does not depend on Grasshopper, so it can be loaded again into a running Revit through `Assembly.Load(byte[])` and tested directly through the Revit MCP **without restarting Revit**. The GH layer only reads inputs and calls the Revit layer.

### 4.2 Components

Components are in the `RI Tools` tab (the user's existing tab): floor in panel `Arsitektur`, pipes in panel `MEP`. The railing component `DID Sloped Railing RIR` is in tab `DID`, panel `Arsitektur`. Decided by the user on 2026-11-15, together with two other decisions: Add Floor (Sloped) is ported now without waiting for RIR 1.37, and all length numbers follow the Rhino model units.

**Add Floor (Sloped)** — nickname `S-Floor`. Inputs and behavior as in section 2.2. `Document` is Occasional (hidden), the others Primary. Plus P7.

**Add Pipe** — nickname `Pipe`.

| Input | Type | Notes |
| --- | --- | --- |
| Document | Document | hidden |
| Curve | Curve, item | must be a straight line; length ≥ Revit's short-curve tolerance |
| System Type | ElementType | must be a `PipingSystemType`; empty → the first system in the document (first by name), with a Remark |
| Pipe Type | ElementType | must be a `PipeType`; empty → the document's default pipe type |
| Diameter | Number | in Rhino model units (RIR convention); empty → Revit's default diameter |
| Level | Level | hidden; empty → the highest level at or below the lowest point of the curve |

Output: `Pipe` (a `HostObject` parameter, so it is wired directly to `Pipes` of the other components). Updating follows P1. The output parameter type used is `RirParams.HostObject` for Add Pipe and Add Pipe Connection's input; `RirParams.FamilyInstance` for fittings and caps.

**Split Pipe Curves** — nickname `SplitPC`. Input `Curves` (list). Output `Curves` as a tree: one branch per input curve, so per-curve attributes (system, type, diameter) stay paired. A polyline is split per segment; a segment is split at every point where the end of another curve touches its middle. A crossing without a touching end is **not** split. Curved input is skipped with a warning. The message is `N curves → M segments`.

**Add Pipe Connection** — nickname `PipeConn`. Input `Pipes` (**tree**: all branches are one network, no Flatten needed). Outputs `Connections` (fittings) and `Details` (one text per joint). Component message: a summary such as `Elbow 8, Tee 19`.

| Ends meeting | Condition | Result | Live result |
| --- | --- | --- | --- |
| 1 | — | OpenEnd (no fitting) | 6 open ends in the sample network |
| 2 | collinear, same diameter | Union | OK (trims pipes) |
| 2 | collinear, different diameter | Transition | OK |
| 2 | at an angle | Elbow | 2 in the sample network |
| 3 | two collinear + one branch | Tee (the collinear pair becomes main) | 2 in the sample network |
| 4 | two collinear pairs | Cross | 1 in the sample network; a sliver gap of 0.5 mm still gives one Cross |
| other | — | Unsupported, explained in Details | warning `N joint(s) is/are not supported and got no fitting. See Details.`; other input warnings: items that are not pipes, pipes of another document, pipes appearing more than once (see README) |

Ends from different piping systems that coincide are not joined. The joint order follows P5. **Final tolerances**: ends are compared with `Application.VertexTolerance × 10` (feet) and an angle tolerance of `1e-3` rad; diameter idempotency uses `1e-6` ft; transition/diameter equality in the classifier uses `1e-9`.

**Add Cap Open Ends** — nickname `PipeCap`. Input `Pipes` (item access). Output `Caps`. Uses `PlumbingUtils.PlaceCapOnOpenEnds` per pipe. Each iteration owns two tracked positions (start end, end end).

**DID Sloped Railing RIR** — nickname `S-Rail`. Inputs: Document (hidden), Curve, Type, Level, Host Width (hidden), Host Type, Flipped (hidden), Tolerance (hidden). Outputs: Railing, Host. See the README and `docs/PRINSIP-RIR.md` section 6 (Railing).

### 4.3 Lifecycle rules (P1 + P5)

- Add Pipe stores the start and end points of the source curve on the pipe (Extensible Storage schema `DID_RirKit_PipeSource`).
- On re-solve: if the source, pipe type, system type and diameter are the same → the pipe is not touched at all.
- If changed: all fittings connected directly to that pipe are deleted first, then the curve is set and the new source stored. Add Pipe Connection downstream recreates the missing fittings.
- Add Pipe Connection, at position i: if the previous element is still valid and connects exactly the ends of joint i → it is kept. If those ends are already connected to another fitting → that fitting is deleted first, then the new one is made.
- Fittings tracked by the previous solve but not written back (their joint is gone, or the input is empty) are released **together with their reducers**, and the pipe ends they trimmed are restored. This runs in `AfterSolveInstance` so it also runs when no iteration did (commit c3d0d44).
- Fittings are created unpinned. An unpinned pipe is left unchanged, with a warning.

### 4.4 Testing

1. **Core**: xUnit, 68 tests (`dotnet test tests/DID.RirKit.Core.Tests`).
2. **Revit layer**: live tests through the Revit MCP; the assembly is loaded from bytes, every test runs inside a `SubTransaction` that is rolled back (the MCP template has already opened a transaction). See `tests/live/README.md`.
3. **GH layer**: after deploy and a Revit restart by the user, components are placed in a **separate GH document** (not on the user's canvas), solves are driven through RIR's `EnqueueIdlingAction`, and results are checked in Revit. Results and ElementIds: `tests/live/gh-e2e.md`.

Final criteria (repeating the video): the test network gives connected pipes and fittings; recomputing without input changes **does not change any ElementId** (verified: 21 ids identical after 2 recomputes); a sloped floor made from arrow+angle and from a sloped boundary gives the same slope as the input (verified: 10.00°, dZ 705.31 mm over 4000 mm in both cases).
