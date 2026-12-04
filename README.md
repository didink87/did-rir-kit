# DID RIR Kit

A Grasshopper plugin for [Rhino.Inside.Revit](https://github.com/mcneel/rhino.inside-revit) (RIR). Draw curves in Rhino and get a connected Revit **pipe and duct network** with fittings, caps and sprinkler / plumbing fixture connections. It also includes components for sloped floors, railings, stairs and steel connection parts.

**[Download the installer (latest release)](https://github.com/didink87/did-rir-kit/releases/latest)** · Revit 2026 · Rhino 8 · [MIT licence](LICENSE)

**Quick start for piping:** `Split Pipe Curves` → `Add Pipe` → `Add Pipe Connection` → `Add Cap Open Ends`, plus `Add Fixture Connection` for sprinkler heads and plumbing fixtures.

The plugin adds fifteen components:

| Component | Grasshopper location | What it does |
| --- | --- | --- |
| Add Floor (Sloped) | RI Tools / Arsitektur | Sloped Revit floor from a boundary, with an optional slope arrow and slope angle |
| DID Sloped Railing RIR (`S-Rail`) | DID / Arsitektur | Railing that follows a 3D curve, hosted on a thin shaped floor strip |
| DID Stairs (Runs) RIR (`Stairs`) | DID / Arsitektur | Native by-component Revit stairs from line and arc run curves, with automatic landings |
| DID Stairs Railing RIR (`S-Rail`) | DID / Arsitektur | Native railings on both sides of a stairs made by the component above |
| Split Pipe Curves | RI Tools / MEP | Breaks polylines into segments and, optionally, splits them where other curves end on them |
| Add Pipe | RI Tools / MEP | One Revit pipe per straight curve |
| Add Pipe Connection | RI Tools / MEP | Elbow, tee, lateral, wye, tap, cross, transition or union wherever pipes meet |
| Add Duct | RI Tools / MEP | One Revit duct (rectangular, round or oval) per straight curve |
| Add Duct Connection | RI Tools / MEP | Elbow, tee, lateral, wye, tap, cross, transition or union wherever ducts meet |
| Add Cap Open Ends | RI Tools / MEP | Cap on each open pipe or duct end |
| Add Fixture Connection (`FixCon`) | RI Tools / MEP | Connects each piping connector of a fixture (sprinkler head, plumbing fixture, equipment) to the nearest pipe: drop, armover and tap |
| DID Steel Plate RIR (`S-Plate`) | DID / Struktur | Steel plate (DirectShape) from a closed boundary, with optional round holes |
| DID Curved Steel Plate RIR (`S-CPlate`) | DID / Struktur | Curved steel plate (DirectShape) from a surface, with optional round holes directed by planes |
| DID Steel Bolts RIR (`S-Bolt`) | DID / Struktur | Bolt with hex head and nut through one or more steel plates |
| DID Steel Anchors RIR (`S-Anchor`) | DID / Struktur | Anchor rod with washer and nut under a steel base plate |

The pipe and duct components turn curves drawn in Rhino into a connected Revit pipe or duct network, and **recomputing the definition does not change a single ElementId** when the input did not change. The behavior was modelled on two demo videos; the code is written from scratch (see `docs/superpowers/specs/2026-11-15-rir-kit-design.md`). The two stairs components were written clean-room from watching a community video and the public Revit API (see `THIRD-PARTY-NOTICES.md`). Add Floor (Sloped) is a port of the MIT-licensed `AddSlopedFloor.cs` that ships with RIR 1.37 (see `THIRD-PARTY-NOTICES.md`).

Panel names `Arsitektur` and `MEP` are the literal names shown in Grasshopper.

## Requirements

- Revit 2026
- Rhino 8
- Rhino.Inside.Revit 1.35 or newer (built and tested against 1.35.9540)
- .NET SDK 8 (only to build from source)

## Install

### Installer (recommended, no build tools needed)

1. Download `DID-RirKit-<version>-Revit2026.zip` from the [latest release](https://github.com/didink87/did-rir-kit/releases/latest) and extract the whole ZIP.
2. Close Revit (it works with Revit open too, but the new version is only active after a restart).
3. Double-click `install.cmd`. No administrator rights are needed. The scripts are unsigned: if Windows SmartScreen appears, choose *More info* → *Run anyway*.
4. Start Revit, start Rhino.Inside.Revit, open Grasshopper.

To remove the plugin, double-click `uninstall.cmd`.

### Build from source

1. Clone the repository. Rhino 8, Revit 2026 and Rhino.Inside.Revit must be installed in their default folders.
2. In the repo folder run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File deploy.ps1
   ```

   This builds Release and copies `DID.RirKit.gha`, `DID.RirKit.Core.dll` and `DID.RirKit.Revit.dll` to
   `%APPDATA%\Grasshopper\Libraries-Inside-Revit-2026\DID-RirKit`. RIR loads that folder itself after its own components.
   **Do not** copy the plugin to the plain `Grasshopper\Libraries` folder: Grasshopper would silently skip it there
   (see `docs/PRINSIP-RIR.md`, section 1, item 6). `deploy.ps1` also removes an old copy from that folder.
3. Start Revit, start Rhino.Inside.Revit, open Grasshopper. The components appear in the tabs listed above.
   `-RevitYear` changes only the install folder; the build references the Revit 2026 API.

To build the release ZIP: `powershell -ExecutionPolicy Bypass -File tools\package.ps1 -Version 1.0.0`.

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

### DID Stairs (Runs) RIR (`Stairs`)

Native Revit stairs by component (`Stairs`, `StairsRun`, `StairsLanding`, no DirectShape) from Rhino lines and arcs.

| Input | Description |
| --- | --- |
| Document (hidden) | Document to add the stairs to. Empty uses the active Revit document |
| Runs | Run curves in stair order, each a line or an arc (a polyline or polycurve of lines and arcs is exploded in order). The curve direction is the walking direction. Only the plan view counts: Z is ignored. An arc must be a true arc (a NURBS or fitted approximation may be refused) |
| Base Level | Level the stairs starts on |
| Top Level | Level the stairs reaches. Must be above the base level |
| Type | By-component stairs type. Empty uses the document's default stairs type, which must be by-component (set it explicitly: a default `Monolithic Stair` is refused) |
| Width | Run width in model units. Empty uses the type's minimum run width |
| Landing After Step (hidden) | Riser numbers (1 = first riser of the whole stairs) after which a landing is cut inside a run |
| Landing Depth (hidden) | Length of a landing cut inside a run, in model units. Empty uses the width |
| Justification (hidden) | Left, Center or Right: where the curve lies in the run width. Empty means Center |

| Output | Description |
| --- | --- |
| Stairs | Stairs element (tracked, pinned) |
| Runs | Stairs runs of the stairs |
| Landings | Landings of the stairs |

- **Risers and tread.** The riser count is `ceil(level height / type max riser)` and the tread depth is the type's minimum tread. The component computes the distribution over the curves and cuts the runs so that Revit gets run lengths of exactly `(risers - 1) * tread`. A curve that is too short for its risers is refused with a message that says how long it must be.
- **Landings by step.** A landing sits between two consecutive input curves (the stairs makes it with Revit's automatic landing) and after every riser number in `Landing After Step`: the run is cut in two collinear runs with a gap of one landing depth, and a landing fills the gap. Leave a gap between two curves that meet at a corner: two lines that touch corner to corner at 90 degrees are refused by Revit (`Cannot create automatic landing(s) ...`) and the old stairs is kept. An exploded L-shape polyline (two lines meeting corner to corner at 90 degrees) hits this: leave a gap, or use a polyline with an arc or a gap in it.
- **Arcs.** An arc becomes a curved (spiral) run, up to 355 degrees (a longer arc is refused with a message; use two arcs). The arc must be long enough for the planned risers.
- **Updates.** Recomputing keeps every ElementId. A changed radius, width, landing, type or level normally updates the same stairs in place. A base level change that changes the riser count, or a top level change that needs a new riser distribution over curves with landings, rebuilds the stairs (new stairs id, railings recreated on it); the Warning says `Updated by rebuilding`.
- **Errors keep the old stairs.** Bad input (width 0, a step outside the stair, an arc over 355 degrees, a failed Revit operation) shows a Warning ending `The existing stairs was kept.` Only a missing or empty input deletes the stairs, its runs, landings and railings. A stairs you unpinned is left unchanged with a Warning.
- **Message** `<n> runs · <n> landings · <n> risers`. `waiting for Revit...` means another RIR component had the transaction open, so the stairs is made right after the solve and appears on the next one (this happens for every item after the first in one solve).
- **Not in v1:** sketched free-form runs, monolithic or precast stair types, ramps, supports and stringer editing, multistory stairs, spline or free curves (a polyline is accepted only when it consists of lines and arcs).

### DID Stairs Railing RIR (`S-Rail`)

Native railings on both sides of a stairs from `DID Stairs (Runs) RIR` (or any by-component stairs).

| Input | Description |
| --- | --- |
| Document (hidden) | Document of the stairs. Empty uses the active Revit document |
| Stairs | Stairs to put the railings on. Empty or deleted gives no railings and changes nothing |
| Type | Railing type. Empty uses the document's default railing type |
| Position | `Treads` or `Stringer`. Empty means Treads |

| Output | Description |
| --- | --- |
| Railings | Railings of the stairs |

- Revit's two default railings on a new stairs are replaced. Each railing the component makes carries a marker with its position and the size of the set, which is how a recompute knows nothing changed (the position cannot be read from a Revit railing). A type change keeps the ids; a position change or a changed set recreates the railings.
- The output is **not tracked**: the railings belong to the stairs and are deleted with it. Removing the component or switching its `Stairs` input leaves the railings on the old stairs.
- Railings you edit by hand (offset from path, retype) are overwritten when the set is recreated. Message `<n> railings`; `no stairs` when the input is empty.

### Split Pipe Curves (`SplitPC`)

| Input | Description |
| --- | --- |
| Curves | Straight curves, polylines or polycurves made of straight segments |
| Split At Touch | True (default) also splits every segment where another curve's end touches it. False only breaks polylines and polycurves into segments. A definition saved before this input existed loads with the default |

| Output | Description |
| --- | --- |
| Curves | Pieces of each input curve. One branch `{iteration; index}` per input curve, in input order |

Polylines are split per segment, and (with `Split At Touch` true) every segment is split where the end of another curve touches it. Use `false` for ducts that should get a tap on an unsplit main (see Add Duct Connection). With `false` a polyline segment shorter than Revit's short-curve tolerance is kept (with `true` it is dropped); Add Duct then rejects it. A mere crossing (no end touching) is **not** split. Curved input is skipped with a warning. The message shows `N curves → M segments`.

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
| Taps (hidden) | True lets a pipe that ends on the side of another pipe join it with a tap. Default false |
| Lateral Fitting (hidden) | Fitting family for lateral joints. Empty picks one automatically |
| Wye Fitting (hidden) | Fitting family for wye joints. Empty picks one automatically |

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
| 3 | two collinear plus one branch at 90 degrees | Tee |
| 3 | two collinear plus one branch at another angle | Lateral |
| 3 | no collinear pair, coplanar | Wye |
| 3 | branch ends on the side of an unsplit pipe, `Taps` true | Tap |
| 4 | two collinear pairs | Cross |
| 4 | one straight run, a second run crossing it at another angle (may bend up to 3° at the joint) | Angled cross (`· angled`) |
| other | | Unsupported (explained in Details) |

How each kind is formed is in the table under *Add Duct Connection*. Ends of different piping systems that coincide are not joined. The message summarizes the joints, for example `Elbow 2, Tee 2, Cross 1`. A joint that already has the right fitting is kept (`· kept` in Details). Reducers that Revit adds for different diameters are separate fittings and are not in `Connections`.

### Add Duct (`Duct`)

| Input | Description |
| --- | --- |
| Document (hidden) | Document to add the duct to. Empty uses the active Revit document |
| Curve | Straight line the duct follows. Use *Split Pipe Curves* to break polylines into segments |
| System Type | Duct system type. Empty uses the first one by name (with a Remark) |
| Duct Type | Duct type. Empty uses the document's default duct type. **Check that type has routing rules**: the default of a project can be an Oval type without any |
| Diameter | Duct diameter in Rhino model units, for a Round duct type. Empty leaves it unchanged (new ducts get the type's default) |
| Width | Width in Rhino model units, for a Rectangular or Oval duct type |
| Height | Height in Rhino model units, for a Rectangular or Oval duct type |
| Level (hidden) | Reference level. Empty uses the highest level at or below the lowest point of the curve |

| Output | Description |
| --- | --- |
| Duct | Duct element |

Behaves like *Add Pipe*: the source curve is stored in Revit, unchanged input leaves the duct and its fittings alone, the message shows the duct count (`23 ducts`). Sloped ducts keep their Z. A Round type ignores Width/Height and a Rectangular type ignores Diameter, each with a Remark. The duct size table of Revit is imperial, so a metric size such as 600 mm gives the Warning `... is not in the duct size table ... Nearest size: ...`; the duct is still made with the exact size.

### Add Duct Connection (`DuctConn`)

| Input | Description |
| --- | --- |
| Document (hidden) | Document the ducts belong to. Empty uses the active Revit document |
| Ducts | Ducts to connect. All branches form one network |
| Taps (hidden) | True lets a duct that ends on the side of another duct join it with a tap (takeoff). Default false |
| Lateral Fitting (hidden) | Fitting family for lateral joints. Empty picks one automatically |
| Wye Fitting (hidden) | Fitting family for wye joints. Empty picks one automatically |

| Output | Description |
| --- | --- |
| Connections | Main fitting of each joint. Null at open ends and where no fitting could be made |
| Details | One line per joint, aligned with Connections |

Add Pipe Connection has the same `Taps`, `Lateral Fitting` and `Wye Fitting` inputs. The message summarizes the joints, for example `Elbow 3, Tee 1, Lateral 1, Wye 1, Tap 2, Cross 1, Transition 2, Union 1`.

**Joint kinds and how each one is formed**

| Joint | Shape | How it is formed |
| --- | --- | --- |
| Elbow | two ends at an angle | Revit API (`NewElbowFitting`), family from the Elbow rule |
| Tee | 3 ends, two collinear plus a 90 degree branch | Revit API (`NewTeeFitting`, only makes 90 degree tees), family from the Junction rule |
| Lateral | 3 ends, collinear pair plus a branch at another angle | Tee path first (kept only if the branch angle matches), otherwise the family is placed manually |
| Wye | 3 ends, coplanar, no 90 degree branch | Family placed manually (a Wye family cannot be a routing rule) |
| Tap | branch ends on the body of an unsplit main, `Taps` true | Revit API (`NewTakeoffFitting`), family from the Junction rule; the branch is trimmed, the main is not split |
| Cross | 4 ends, two collinear pairs | Revit API (`NewCrossFitting`) |
| Angled cross | 4 ends, not at right angles | The cross family of the routing preferences is placed manually; it needs an angle parameter per branch (`Angle 1`, `Angle 2`, as in `M_Cross - Generic`) |
| Transition | two collinear ends of different size or shape | Revit API (`NewTransitionFitting`) |
| Union | two collinear ends, same size | Revit API (`NewUnionFitting`); if the type has no Union rule, the two ends are connected directly (`· direct`, no fitting) |
| Cap | open end | Pipes: `PlaceCapOnOpenEnds`. Ducts: family of the Caps rule placed manually |

"Placed manually" means the kit places the family itself: it probes the family's size and angle parameters, rotates the instance onto the joint, moves the curve ends to the connectors and connects them, all inside a sub-transaction that is rolled back on failure (see `docs/PRINSIP-RIR.md`, Manual fitting placement).

### Add Cap Open Ends (`PipeCap`)

| Input | Description |
| --- | --- |
| Pipes | Pipe or duct to cap (item access, so wire one per iteration) |

| Output | Description |
| --- | --- |
| Caps | Caps added at the open ends |

Ends connected to another element are left alone. The cap family comes from the *Caps* routing rule of the pipe or duct type. A rectangular duct cap family that cannot take the duct's size is placed with the Warning `Cap · size not matched`.

### Add Fixture Connection (`FixCon`)

| Input | Description |
| --- | --- |
| Document (hidden) | Document of the fixture and pipes. Empty uses the active Revit document |
| Fixture | Family instance with pipe connectors (sprinkler head, plumbing fixture, equipment, pipe accessory) |
| Pipes | Branch pipes the fixture may connect to. Each connector picks the nearest pipe of its own system classification |
| Pipe Type | Pipe type of the drop and armover. Empty uses the type of the branch pipe |
| Diameter | Armover diameter in Rhino model units. Empty uses the fixture connector size. The drop always takes the connector size |
| Max Distance | Longest armover in Rhino model units. Pipes farther away are ignored. Empty means 2 m |

| Output | Description |
| --- | --- |
| Pipes | Drops and armovers of the fixture |
| Fittings | Elbows and taps of the fixture |
| Detail | One line per fixture connector: what connected, what failed and why |

**Sprinklers.** `Split Pipe Curves` -> `Add Pipe` (system type `Sprinkler`) -> place the heads with RIR *Add Component (Location)* -> `Add Fixture Connection` (`Fixture` = the heads, `Pipes` = the branches). The branch pipes are never split or moved: the tap joins the unsplit branch.

- **Prerequisite:** the pipe type of the branch needs a tap rule. Add a *Branch Connection* (tap) family to *Junctions* in the type's Routing Preferences (for example `Branch Connection - Threaded - Generic`). Without it the Detail line says `pipe type '...' has no tap: add a Branch Connection/tap family to Junctions in Routing Preferences`. The kit never edits the user's pipe type.
- Each piping connector (at most 4 per fixture, ordered by connector id) gets a drop along its own direction, an armover and a 90 degree tap on the nearest branch of the same system classification (a sprinkler goes to a `Sprinkler` pipe, a cold water connector to a cold water pipe). A drop straight under the branch gets no armover and no elbow.
- The drop takes the connector size. When the pipe type has no segment size equal to it, the drop takes the next larger size of the type and a transition fitting joins it to the fixture. A `Diameter` different from the connector size is handled at the knee elbow (drop and armover of different sizes).
- A head that is neither on the branch axis (within about 1.5 mm) nor at least one branch diameter off it has no room for an elbow and a tap. That branch is skipped with the reason `armover is shorter than the branch diameter, too short for an elbow and a tap`; move the head onto the axis or further off.
- `Max Distance` limits the armover only. The drop along the connector direction is not limited, so when nothing nearer qualifies a branch far along that direction (for example on the floor above an upright head) can be chosen.
- Reordering the `Fixture` list or removing a head from the middle is handled in one solve: a connector joined to a run this component made for another list position is not "already connected"; that run is deleted and the connector is routed again. A head removed from the list ends up disconnected and its pipes are reused or deleted.
- The new pipes join the branch's piping system after the transaction commits.
- Recomputing keeps ElementIds. Moving a head moves its own drop and arm and rebuilds only its elbow and tap.
- **Skewed branches.** Revit cannot insert a tap from above or below into a horizontal pipe that is not along X or Y in plan. The kit then taps a temporary stub from the side and rolls it into place.

v1 limits: flat armover (a sanitary connector gets the Detail note `flat armover, check slope`, no pipe slope), 90 degree tap only, at most 4 piping connectors per fixture, `Max Distance` default 2 m, the fixture is never moved or rotated. Connector directions are not always vertical (the loaded water closet cold water connector points +Y, the lavatory sanitary connector -Y); the drop follows the real connector direction.

### DID Steel Plate RIR (`S-Plate`), DID Steel Bolts RIR (`S-Bolt`), DID Steel Anchors RIR (`S-Anchor`)

Steel connection parts as pinned DirectShapes in the Structural Connection categories (Plates, Bolts, Anchors). Advance Steel is not used (it hung Revit); see `docs/PRINSIP-RIR.md`, Steel as DirectShape. All lengths are model units; empty optional inputs use the defaults below.

| Component | Main inputs (default) | Output |
| --- | --- | --- |
| Steel Plate | Boundary (closed polyline), Thickness (10 mm), Justification (0 Bottom, 1 Center, 2 Top; 0), Flip (false), Holes (centres), Hole Diameter (18 mm), Material | Plate |
| Steel Bolts | Connect (plates; the first sets the default Direction and, if flat, must contain the point; curved plates see below; the head sits on the outermost face along Direction, the nut beyond the opposite one), Point, Direction (normal of the first plate; curved: surface normal nearest Point), Diameter (16 mm), Material | Bolt |
| Steel Anchors | Host (base plate), Point, Direction (plate normal), Diameter (20 mm), Length below the plate (400 mm), Material | Anchor |

- Bolts need plates made by *DID Steel Plate RIR* or *DID Curved Steel Plate RIR* (both can be mixed in one `Connect`); anchors need a flat plate from *DID Steel Plate RIR*. The fastener axis must cross every flat plate inside its boundary and pass through every curved plate (otherwise that item fails and the others continue).
- Holes are cut by the plate's `Holes` input. Bolts and anchors do **not** cut holes.
- Sizes appear in schedules through **Comments** (`DID PL 10`, `DID Bolt M16`, `DID Anchor M20 L400`), because Structural Connection schedules have no Family and Type field. Comments is only written when it is empty or already matches `DID PL `, `DID Bolt ` or `DID Anchor `.
- A plate in `Connect` that is empty or deleted is skipped; the bolt is rebuilt through the remaining plates. A plate recreated with the same geometry keeps its bolts.
- Recomputing keeps ElementIds; an element you unpin is left alone with a RIR warning.

### DID Curved Steel Plate RIR (`S-CPlate`)

Thickens a surface into a steel plate, drills it in Rhino and sends it to Revit as a pinned DirectShape in the Plates category. All lengths are model units.

| Input | Description (default) |
| --- | --- |
| Document | Target document (the active Revit document) |
| Surface | Surface or face of the plate, flat or curved; trimmed openings are kept. A joined polysurface works when it can be thickened into one solid. Closed solids are refused |
| Thickness | Plate thickness (10 mm). Where it grows towards the concave side it must be smaller than the curvature radius |
| Justification | Where the surface lies in the thickness: 0 Bottom (thickness towards the normal), 1 Center, 2 Top (0) |
| Flip | Flips the plate normal. The normal points up on average; an upright surface keeps its own (false) |
| Holes | Hole planes. Each hole runs along the plane Z axis and is centred where that axis meets the surface, at the meeting point nearest the plane origin |
| Hole Diameter | One value for all holes or one per hole (18 mm) |
| Material | Material of the plate (none) |

| Output | Description |
| --- | --- |
| Plate | The Revit element |
| Geometry | The finished plate solid, in model units |

- **Holes** are driven by planes. A hole is refused (`Hole N: ...`) when its axis misses the surface, is more than 75 degrees from the surface normal, cuts the plate edge, or reaches another part of the plate. Put the origin of each hole plane **on the surface**, especially on folded plates: the origin decides which pass of the plate is drilled.
- **Bolts.** Wire the plate into `Connect` of *DID Steel Bolts RIR*. To put a bolt in each hole, run the same planes through *Deconstruct Plane*: `Origin` to `Point`, `Z-Axis` to `Direction`. Without `Direction`, and with the curved plate first in `Connect`, the bolt follows the surface normal nearest `Point`. **Anchors do not support curved plates.**
- **Delete or keep.** Only an empty `Surface` input deletes the plate, including when an upstream component fails and delivers nothing; the bolts that go only through that plate are deleted with it. Any other failure (a surface that cannot be thickened, a refused hole) keeps the existing plate with a warning that ends in `The existing plate was kept.`
- **Do not Move, Copy or Mirror a curved plate in Revit.** Bolts read the geometry stored on the element when it was made. Revit does not update it, so it goes stale. Change the inputs in Grasshopper instead.
- `Sent as mesh.` means the element holds a mesh of the plate, because the solid could not be made or the DirectShape rejected it.

## Workflow: from Rhino curves with User Text (as in the video)

1. In Rhino draw curves on layer `MEP::Pipes`. Give each curve User Text: `System Type` (for example `Domestic Cold Water`), `Pipe Type` (for example `Default`) and `Diameter` (in model units).
2. Query the objects (*Query Model Objects*, filter Layer), read the User Text keys (*User Text*) and take one item per key (*List Item*). That gives one data branch per curve.
3. Match the names to Revit types with *Query Types* (categories *Piping Systems* and *Pipes*).
4. *Split Pipe Curves* (Curves) splits at junctions. One output branch per input curve, so the attributes stay paired with their curve.
5. *Add Pipe*: Curve, System Type, Pipe Type, Diameter. Result: one pipe per segment.
6. *Add Pipe Connection*: Pipes from step 5. Result: fittings, plus the message `Elbow n, Tee n, ...`.
7. Optionally *Add Cap Open Ends* on the same pipes. Grasshopper solves components that hang off the same output in canvas order, so place *Add Cap Open Ends* after *Add Pipe Connection* on the canvas (or recompute once); otherwise the caps can be one solve behind the fittings.

## Workflow: ducts

`Split Pipe Curves` (`Split At Touch` false) → `Add Duct` (System Type, Duct Type, Width/Height or Diameter) → `Add Duct Connection` (`Taps` true to join side branches with taps) → optionally `Add Cap Open Ends`.

- Turn `Split At Touch` **off** for ducts: a branch that ends on the side of a main then stays an unsplit main and `Taps` makes a tap. With it on, the main is split and the joint becomes a tee, lateral or wye instead.
- Rectangular and round ducts can go through separate *Add Duct* components into one *Add Duct Connection* (two branches of the tree; shape changes give transitions).
- Round and rectangular ducts need a duct type whose routing rules have Elbow, Junction, Cross, Transition and Cap (Union is optional). The Junction rule of the default types is a tap family, so for real tees use a type whose Junction rule is a tee (for example duplicate `Default` Round and use `Round Tee`).

`samples/make-sample-network.py` builds a ready test pipe network and `samples/README.md` lists a duct network with every joint kind.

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
- Pipes and ducts are straight lines only. No conduit, cable tray, flex pipe or flex duct, no pipe slope for drainage.
- **Rectangular laterals and wyes need a loaded family.** Revit's library has no rectangular-to-rectangular tee, lateral or wye (rectangular junctions are takeoffs). Without one the Details line says `failed: No loaded duct fitting family for a Rectangular lateral. Load one or connect 'Lateral Fitting'. For rectangular branches use 'Taps'.` and the other joints are still made.
- **Taps depend on the family.** Pipe taps exist only as `Branch Connection - Threaded|Welded - Generic` and only at 90 degrees; the pipe type's Junction rule must be one of those families. Ducts: the default takeoffs work at 90 degrees (rectangular ones also at 45).
- **Manual fittings (laterals, wyes, caps) are rotated by the kit.** Only round wye/lateral and pipe wye/lateral geometries are proven; a family with a single size parameter (pipe wye, lateral) cannot size a smaller branch, and the Details line says `· size not matched`.
- **Imperial size table.** Metric duct sizes always show a `Nearest size` Warning; the duct is made with the exact size.
- **Default duct type.** If the project's default duct type is Oval (no routing rules), an empty `Duct Type` gives ducts that cannot get fittings. Set `Duct Type`.
- **Transient `Unsupported` after equalizing sizes.** The very first solve after the sizes of two originally created, joined rectangular ducts are first made equal can show `Unsupported ... mixed piping systems` once; the next solve heals it (root cause not isolated). Recompute once.
- A rectangular union does not exist as a family: two collinear rectangular ducts of the same size are connected directly (`· direct`).
- Opening a file that has a missing link raises a modal "Unresolved References" dialog that blocks Revit (and the Revit MCP) until it is dismissed.
- Add Floor (Sloped): no `SlabShapeEditor` shape points, no "Slope %" input. Boundaries that change topology between solves create a new floor.
- Add Cap Open Ends takes one pipe per iteration and tracks two cap positions per pipe. It reads two positions and then writes two, which RIR's single cursor turns into three positions per iteration; it is stable only because the kit matches the existing caps again (see `docs/PRINSIP-RIR.md`, Findings 31).
- Add Pipe Connection keeps only fittings it created itself. On the first solve over pipes that already have fittings (made in Revit or by another component), those fittings are deleted and recreated from the pipe type's Routing Preferences families.
- Plugin errors on load: if the components do not appear, check the file is in `Libraries-Inside-Revit-2026\DID-RirKit` and not in `Libraries`.
- Deleting a floor strip deletes the railing hosted on it; the Railing component moves the railing to the new strip before removing the old one.
- Stairs: Revit refuses the automatic landing between two lines that meet corner to corner at 90 degrees (leave a gap); `StairsEditScope` cannot start inside an open RIR transaction, so after the first item of a solve (or after an upstream RIR writer) the stairs is made one solve later, with the message `waiting for Revit...`; Position `Stringer` was verified on the factory only, not through the component; the `S-Rail` nickname is shared with Sloped Railing; deleting the component right after a deferred solve can leave an untracked pending stair (sub-second window).
- The tap into a skewed pipe from above or below passed the live fixture tests (12 of 12) before a final 90 degree guard was added; that guard and the live joint tests have not been re-run in Revit since.
- Tested only on Revit 2026, RIR 1.35, Rhino 8.24.

## Tests

- **Core unit tests** (no Rhino or Revit needed, 191 tests):

  ```powershell
  dotnet test tests/DID.RirKit.Core.Tests
  ```

- **Live Revit tests** (the Revit layer, run inside a running Revit through the Revit MCP, every test rolled back):

  ```powershell
  powershell -ExecutionPolicy Bypass -File tools\live-test.ps1 -Filter Smoke
  ```

  Paste the printed snippet into `mcp__revit__send_code_to_revit`. Details in `tests/live/README.md`.
- **Grasshopper end-to-end**: procedure and results in `tests/live/gh-e2e.md` (pipes) and `tests/live/gh-e2e-duct.md` (ducts, all joint kinds, pipe regression). Duct spike findings: `tests/live/duct-spike.md`. Fixture connection: `tests/live/gh-e2e-fixture.md` (end-to-end) and `tests/live/fixture-spike.md` (API spike).
- **Stairs**: spike `tests/live/stairs-spike.md`, component smoke tests `tests/live/gh-smoke-stairs.md`, end-to-end `tests/live/gh-e2e-stairs.md`. Stair factory tests cannot run inside a transaction and use the no-transaction runner described in `tests/live/README.md`.

## Repository layout

```
src/DID.RirKit.Core    pure logic (slope math, segment splitter, joint classifier), no Rhino/Revit
src/DID.RirKit.Revit   Revit operations (floor, pipe, duct, fittings, manual fitting placement, caps, railing, stairs)
src/DID.RirKit.GH      the Grasshopper components (.gha)
tests/                 Core xUnit tests, live Revit tests
docs/PRINSIP-RIR.md    how Revit, Rhino and RIR behave, with evidence and findings
samples/               sample pipe network script, duct network description
```

## Licence

MIT, see [LICENSE](LICENSE). `AddSlopedFloor.cs` is adapted from Rhino.Inside.Revit (MIT, Robert McNeel & Associates); see `THIRD-PARTY-NOTICES.md`.
