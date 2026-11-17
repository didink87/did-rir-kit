# DID RIR Kit

A Grasshopper plugin for [Rhino.Inside.Revit](https://github.com/mcneel/rhino.inside-revit) (RIR) that adds six components:

| Component | Grasshopper location | What it does |
| --- | --- | --- |
| Add Floor (Sloped) | RI Tools / Arsitektur | Sloped Revit floor from a boundary, with an optional slope arrow and slope angle |
| DID Sloped Railing RIR (`S-Rail`) | DID / Arsitektur | Railing that follows a 3D curve, hosted on a thin shaped floor strip |
| Split Pipe Curves | RI Tools / MEP | Breaks polylines into segments and splits them where other curves end on them |
| Add Pipe | RI Tools / MEP | One Revit pipe per straight curve |
| Add Pipe Connection | RI Tools / MEP | Elbow, tee, cross, transition or union wherever pipes meet |
| Add Cap Open Ends | RI Tools / MEP | Cap on each open pipe end |

The pipe components turn curves drawn in Rhino into a connected Revit pipe network, and **recomputing the definition does not change a single ElementId** when the input did not change. The behavior was modelled on two demo videos; the code is written from scratch (see `docs/superpowers/specs/2026-11-15-rir-kit-design.md`). Add Floor (Sloped) is a port of the MIT-licensed `AddSlopedFloor.cs` that ships with RIR 1.37 (see `THIRD-PARTY-NOTICES.md`).

Panel names `Arsitektur` and `MEP` are the literal names shown in Grasshopper.

## Requirements

- Revit 2026
- Rhino 8
- Rhino.Inside.Revit 1.35 or newer (built and tested against 1.35.9540)
- .NET SDK 8 (only to build from source)

## Install

1. Close Revit (it works with Revit open too, but the new version is only active after a restart).
2. In the repo folder run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File deploy.ps1
   ```

   This builds Release and copies `DID.RirKit.gha`, `DID.RirKit.Core.dll` and `DID.RirKit.Revit.dll` to
   `%APPDATA%\Grasshopper\Libraries-Inside-Revit-2026\DID-RirKit`. RIR loads that folder itself after its own components.
   **Do not** copy the plugin to the plain `Grasshopper\Libraries` folder: Grasshopper would silently skip it there
   (see `docs/PRINSIP-RIR.md`, section 1, item 6). `deploy.ps1` also removes an old copy from that folder.
3. Start Revit, start Rhino.Inside.Revit, open Grasshopper. The components appear in the tabs listed above.
   For another Revit year use `-RevitYear 2027`.

## Units

**All lengths follow the Rhino model units.** In a centimetre document a 50 mm pipe has `Diameter = 5`; in a millimetre document it is `50`. The same applies to `Host Width`, `Tolerance` and every curve coordinate. Slope angles follow the number parameter's degree/radian setting.

## Components

Inputs marked "hidden" appear after right-clicking the component and choosing *Show all parameters*.
Every component has the standard RIR menus: *Error Mode* (Skip, Continue, Cancel, Pause), *Tracking Mode*, *Show all parameters* and *Hide unused parameters*.

### Add Floor (Sloped) (`S-Floor`)

| Input | Description |
| --- | --- |
| Document (hidden) | Document to add the floor to. Empty uses the active Revit document |
| Boundary | Closed planar curves on one plane (outer loop first, then holes). The plane may be sloped but not vertical |
| Type | Floor type. Empty uses the document's default floor type |
| Level | Base level. Empty uses the level nearest to the lowest point of the boundary |
| Structural | Whether the floor is structural. Empty means true |
| Slope Arrow | Line pointing uphill in plan. Its start point sets the height the floor passes through |
| Slope | Slope angle along the slope arrow. Empty takes the slope from the arrow's rise over its run |

| Output | Description |
| --- | --- |
| Floor | Sloped floor element |

- With no Slope Arrow and no Slope, a **sloped boundary** gives a sloped floor.
- The component message shows the slope in use, for example `10.00° · 17.6%`.
- Changing the slope or moving the arrow updates the same floor (same ElementId). Changing the boundary topology, or a floor first made without an arrow, makes a new floor.
- The component hides itself (`hidden`) when the installed RIR already ships its own `Add Floor (Sloped)` (RIR 1.37+).

### DID Sloped Railing RIR (`S-Rail`)

| Input | Description |
| --- | --- |
| Document (hidden) | Document to add the railing to. Empty uses the active Revit document |
| Curve | Railing path. Its Z is kept, so sloped, curved and non-planar curves give sloped railings |
| Type | Railing type. Empty uses the document's default railing type |
| Level | Base level. Empty uses the level nearest to the lowest point of the curve |
| Host Width (hidden) | Total width of the floor strip the railing is hosted on. Empty means 100 mm |
| Host Type | Floor type of the host strip. Empty uses `DID Railing Host` (0.8 mm, transparent), created automatically |
| Flipped (hidden) | Flips the railing to the other side of its path. Empty means false |
| Tolerance (hidden) | Maximum deviation when the curve is converted to straight segments. Empty means 10 mm |

| Output | Description |
| --- | --- |
| Railing | Sloped railing element |
| Host | Floor strip hosting the railing |

Revit refuses a railing whose path is not horizontal, so the component builds a thin floor strip along the curve, shapes it with `SlabShapeEditor` and hosts a flat railing on it (see `docs/PRINSIP-RIR.md`, section 6, Railing). A curve that overlaps itself in plan view is rejected. Curves are converted to straight segments within `Tolerance`.

### Split Pipe Curves (`SplitPC`)

| Input | Description |
| --- | --- |
| Curves | Straight curves, polylines or polycurves made of straight segments |

| Output | Description |
| --- | --- |
| Curves | Pieces of each input curve. One branch `{iteration; index}` per input curve, in input order |

Polylines are split per segment, and every segment is split where the end of another curve touches it. A mere crossing (no end touching) is **not** split. Curved input is skipped with a warning. The message shows `N curves → M segments`.

### Add Pipe (`Pipe`)

| Input | Description |
| --- | --- |
| Document (hidden) | Document to add the pipe to. Empty uses the active Revit document |
| Curve | Straight line the pipe follows. Use *Split Pipe Curves* to break polylines into segments |
| System Type | Piping system type. Empty uses the first one by name (with a Remark) |
| Pipe Type | Pipe type. Empty uses the document's default pipe type |
| Diameter | Pipe diameter in Rhino model units. Empty keeps Revit's default for the pipe type |
| Level (hidden) | Reference level. Empty uses the highest level at or below the lowest point of the curve |

| Output | Description |
| --- | --- |
| Pipe | Pipe element |

The pipe stores its source curve in Revit (Extensible Storage). If the source, pipe type, system type and diameter are unchanged on the next solve, the pipe and its fittings are not touched. The message shows the pipe count (`10 pipes`).

### Add Pipe Connection (`PipeConn`)

| Input | Description |
| --- | --- |
| Document (hidden) | Document the pipes belong to. Empty uses the active Revit document |
| Pipes | Pipes to connect. **All branches form one network**, so no Flatten is needed after *Add Pipe* |

| Output | Description |
| --- | --- |
| Connections | Main fitting of each joint. Null at open ends and where no fitting could be made |
| Details | One line per joint, aligned with Connections |

| Pipe ends meeting | Condition | Result |
| --- | --- | --- |
| 1 | | Open end (no fitting) |
| 2 | collinear, same diameter | Union |
| 2 | collinear, different diameter | Transition |
| 2 | at an angle | Elbow |
| 3 | two collinear plus one branch | Tee |
| 4 | two collinear pairs | Cross |
| other | | Unsupported (explained in Details) |

Ends of different piping systems that coincide are not joined. The message summarizes the joints, for example `Elbow 2, Tee 2, Cross 1`. A joint that already has the right fitting is kept (`· kept` in Details). Reducers that Revit adds for different diameters are separate fittings and are not in `Connections`.

### Add Cap Open Ends (`PipeCap`)

| Input | Description |
| --- | --- |
| Pipes | Pipe to cap (item access, so wire one pipe per iteration) |

| Output | Description |
| --- | --- |
| Caps | Caps added at the open ends |

Ends connected to another element are left alone. The cap family comes from the pipe type's *Caps* routing rule.

## Workflow: from Rhino curves with User Text (as in the video)

1. In Rhino draw curves on layer `MEP::Pipes`. Give each curve User Text: `System Type` (for example `Domestic Cold Water`), `Pipe Type` (for example `Default`) and `Diameter` (in model units).
2. Query the objects (*Query Model Objects*, filter Layer), read the User Text keys (*User Text*) and take one item per key (*List Item*). That gives one data branch per curve.
3. Match the names to Revit types with *Query Types* (categories *Piping Systems* and *Pipes*).
4. *Split Pipe Curves* (Curves) splits at junctions. One output branch per input curve, so the attributes stay paired with their curve.
5. *Add Pipe*: Curve, System Type, Pipe Type, Diameter. Result: one pipe per segment.
6. *Add Pipe Connection*: Pipes from step 5. Result: fittings, plus the message `Elbow n, Tee n, ...`.
7. Optionally *Add Cap Open Ends* on the same pipes. Grasshopper solves components that hang off the same output in canvas order, so place *Add Cap Open Ends* after *Add Pipe Connection* on the canvas (or recompute once); otherwise the caps can be one solve behind the fittings.

`samples/make-sample-network.py` builds a ready test network (see `samples/README.md`).

## Component messages

| Message | Meaning and fix |
| --- | --- |
| `Boundary must be closed, planar and not vertical. All loops must lie on the same plane.` (Add Floor) | Fix the boundary curves; the component throws no exception, other items continue |
| `'Slope Arrow' is too short in plan, so it was computed from 'Boundary'.` | The arrow had no horizontal run; it was ignored |
| `... is a foundation slab type. Use 'Add Foundation (Slab)' instead.` | Pick a normal floor type |
| `Curve overlaps itself in plan. Split it into pieces ...` (Railing) | Split the curve so no piece overlaps itself in plan view |
| `Curve N is not straight and was skipped.` (Split Pipe Curves) | Only straight segments become pipes. Approximate the arc with a polyline |
| `Curve must be a straight line.` / `Curve is too short to become a pipe.` (Add Pipe) | Use Split Pipe Curves first; check the curve against Revit's short-curve tolerance |
| `Diameter N mm is not in the size table of pipe type 'X'. Nearest size: M mm.` | Warning only: the pipe is made with the exact diameter, but fittings may fail. Use a listed size |
| `Pipe type 'X' has no <Elbow/Junction/Cross/Transition/Union> rule in its Routing Preferences.` | Add the rule in Revit (Edit Type, Routing Preferences). See troubleshooting below. A missing Caps rule has no preflight message; it surfaces as Revit's own error from Add Cap Open Ends |
| `N joint(s) is/are not supported and got no fitting. See Details.` (Add Pipe Connection) | Five or more pipe ends at one point, or another shape the kit does not handle; read the matching Details line |
| `N item(s) is/are not a pipe and was/were ignored.` | Something other than a Revit pipe is wired to Pipes; remove it |
| `N pipe(s) belong(s) to another document and was/were ignored. Connect 'Document' to choose the target document.` | The pipes are from a different Revit document than the target |
| `N pipe(s) appear(s) more than once; each pipe is used once.` (Remark) | Duplicates in the Pipes input are used once; no action needed |
| `<joint> · failed: ...` | Revit refused that fitting (routing rule or geometry); other joints continue |
| RIR warning about an unpinned element (Add Pipe) | You unpinned a pipe in Revit; it is treated as "hands off" and the solve leaves it unchanged |

## Behavior to know

- **Positional tracking.** RIR pairs the n-th element a component writes with the n-th of the previous solve. If you insert, remove or reclassify a joint, all later fittings are recreated with new ElementIds (tags on them are lost). The kit orders joints spatially so unchanged input keeps its ids.
- **Fittings are created unpinned**, pipes and floors are pinned by RIR. A fitting you delete yourself is recreated on the next solve; one you unpin can still be replaced.
- Unpinned pipes are left unchanged with a warning.
- Emptying or disconnecting an input deletes the elements it produced (RIR tracking), including their reducers.
- Fittings trim pipes, so a pipe's Revit length is shorter than its source curve; the kit stores the source separately and restores free ends when a fitting disappears.

## Known limitations and troubleshooting

- **Routing Preferences.** Each Revit pipe type needs rules for Elbow, Junction, Cross, Transition and Cap. The RUCIKA pipe types in some projects have a single Junction rule and no Cross rule (PPR, AW), and U-PVC D uses a 45 degree Y-branch as junction, so a 90 degree tee fails. Add fallback rules (for example the generic `M_Tee` and a generic cross) to those pipe types.
- Vendor fittings may carry a **spare third connector** (RUCIKA `ELBOW AW`). Only true spare connectors (same origin and direction as a connected one) are ignored; other free connectors make the kit rebuild that fitting.
- Pipes are straight lines only. No duct, conduit, cable tray, flex pipe, no pipe slope for drainage.
- Add Floor (Sloped): no `SlabShapeEditor` shape points, no "Slope %" input. Boundaries that change topology between solves create a new floor.
- Add Cap Open Ends takes one pipe per iteration and tracks two cap positions per pipe.
- Add Pipe Connection keeps only fittings it created itself. On the first solve over pipes that already have fittings (made in Revit or by another component), those fittings are deleted and recreated from the pipe type's Routing Preferences families.
- Plugin errors on load: if the components do not appear, check the file is in `Libraries-Inside-Revit-2026\DID-RirKit` and not in `Libraries`.
- Deleting a floor strip deletes the railing hosted on it; the Railing component moves the railing to the new strip before removing the old one.
- Tested only on Revit 2026, RIR 1.35, Rhino 8.24.

## Tests

- **Core unit tests** (no Rhino or Revit needed, 68 tests):

  ```powershell
  dotnet test tests/DID.RirKit.Core.Tests
  ```

- **Live Revit tests** (the Revit layer, run inside a running Revit through the Revit MCP, every test rolled back):

  ```powershell
  powershell -ExecutionPolicy Bypass -File tools\live-test.ps1 -Filter Smoke
  ```

  Paste the printed snippet into `mcp__revit__send_code_to_revit`. Details in `tests/live/README.md`.
- **Grasshopper end-to-end**: procedure and results in `tests/live/gh-e2e.md`.

## Repository layout

```
src/DID.RirKit.Core    pure logic (slope math, segment splitter, joint classifier), no Rhino/Revit
src/DID.RirKit.Revit   Revit operations (floor, pipe, fittings, caps, railing)
src/DID.RirKit.GH      the Grasshopper components (.gha)
tests/                 Core xUnit tests, live Revit tests
docs/PRINSIP-RIR.md    how Revit, Rhino and RIR behave, with evidence and findings
samples/               sample pipe network script
```

## Licence

The repository has no licence file yet. `AddSlopedFloor.cs` is adapted from Rhino.Inside.Revit (MIT, Robert McNeel & Associates); see `THIRD-PARTY-NOTICES.md`.
