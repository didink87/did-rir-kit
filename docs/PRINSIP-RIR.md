# How Revit, Rhino and Rhino.Inside.Revit Work

A guide for building new Grasshopper components on top of Rhino.Inside.Revit (RIR).
Every principle carries a tag saying where its evidence comes from:

- **[S]** read from the RIR source at commit `8d2191f5` (v1.35.9540, the installed build)
- **[U]** verified by a test: run directly in Revit 2026 + Rhino 8.24 (live tests or the Grasshopper end-to-end run, 2026-11-15 to 2026-11-17)
- **[P]** lesson from an earlier project on this machine
- **[A]** assumption: a general Revit API rule not yet verified here; check again when the result matters

Version 1 was written before implementation. The "Findings during development" section at the end lists every assumption that turned out wrong, with the evidence.

---

## 1. One process, three worlds

RIR loads Rhino and Grasshopper **into the Revit.exe process** [U]. Consequences:

1. **One UI thread.** The Revit API may only be called from the main Revit thread, inside a valid API context. Grasshopper solves on that thread too, so a component may call the Revit API directly from `SolveInstance`. Never call the Revit API from a `Task`, a background thread or a timer.
2. **One runtime.** Revit 2025+ uses .NET 8, so Rhino inside it is .NET 8 as well [U]. Plugins for Revit 2026 target `net8.0-windows`. Revit 2024 and older use .NET Framework 4.8.
3. **Assemblies are locked and cannot be unloaded.** A loaded `.gha` cannot be replaced without closing Revit [P]. A useful exception: an assembly loaded with `Assembly.Load(byte[])` does not lock its file and can be loaded again under a different assembly name. This is the basis of the fast live tests without restart.
4. **Two MCP tools fight over the same thread.** Calling Revit MCP and Rhino MCP at the same time makes one of them time out [U]. Call them one after the other.
5. **Opening order matters.** Do not open the Grasshopper editor before RIR has finished loading its components; the Revit components can go missing until Revit is restarted. Revit must be in front while solving [P].
6. **A plugin that references `RhinoInside.Revit.GH` must be installed in `%APPDATA%\Grasshopper\Libraries-Inside-Revit-<year>\`, not in `Libraries\`.** In `Libraries\`, Grasshopper inspects the `.gha` before `RhinoInside.Revit.GH` is loaded; `GH_ComponentServer.IsAssemblyCompatible` returns `false` and the plugin is skipped **without any error** (0 `LoadingExceptions`, the assembly is loaded but not registered) [U, 2026-11-16]. RIR itself loads every `.gha` in the `Libraries-Inside-Revit-<year>` folder (including subfolders and `.ghlink`) after its own components, and stand-alone Rhino does not read that folder [S, `RhinoInside.Revit/GH/Guest.cs` `GetAssembliesList`]. So no separate Loader is needed; `deploy.ps1` installs there.
7. A `.gha`/`.dll` that Revit has loaded cannot be overwritten, but it **can be renamed**; Grasshopper does not load files ending in `.old`. This allows a deploy without closing Revit (the new version becomes active after a restart) [U].

## 2. Units and tolerances

1. Revit stores all lengths in **feet** internally, whatever the project display unit [U]. (Confirmed through the end-to-end runs: a 50 mm pipe was written as `5` in a centimetre document and read back as 50 mm.)
2. RIR converts at the boundary: `GeometryEncoder` (Rhino to Revit) and `GeometryDecoder` (Revit to Rhino). `RhinoInside.Revit.Revit.ModelUnits` (Rhino model units per foot) is **internal** in 1.35 [S]; use the public `GeometryEncoder.ToInternalLength` and `GeometryDecoder.ToModelLength` instead [U].
3. **RIR convention: every length input on a component uses the Rhino model units.** On this machine Rhino and Revit are both cm [U], so a 50 mm diameter is written `5`. Follow the convention; never guess the unit from the size of the number.
4. Angles in Revit parameters are radians. Slope (`ROOF_SLOPE`) is stored as **rise/run**, not an angle [S].
5. Revit rejects curves shorter than `Application.ShortCurveTolerance` (about 0.8 mm) and treats points as equal within `VertexTolerance` [A]. Check before calling the API; do not rely on exceptions. The kit reads both from `doc.Application` and scales them with `GeometryDecoder.ToModelLength` when comparing Rhino geometry.
6. A number parameter in Rhino can carry a degrees flag (`Param_Number.UseDegrees`). The official components check it before using an angle value [S]; the kit's Add Floor (Sloped) does the same [U].

## 3. Transactions

1. Every change to a Revit document must be inside a `Transaction` [A].
2. `TransactionalChainComponent` opens **one transaction chain per component per solve** and commits it in `AfterSolveInstance` [S]. All iterations of `SolveInstance` (for example 51 pipes) share one transaction. Do not create your own `Transaction` inside a derived component.
3. Direct consequence: **a downstream component sees what the upstream component has committed.** An element created in an early iteration is not necessarily regenerated in a later iteration of the same component; call `doc.Regenerate()` when you need to read geometry or connectors of a newly created element [U].
4. `Skip`/`Continue` mode wraps each element in a `SubTransaction` so one failure does not cancel the others [S]. **Throw `RhinoInside.Revit.GH.Exceptions.RuntimeException` for invalid input**: the base class turns it into a message and a `null` output, and the other items continue. A plain `ArgumentException` aborts the whole solve [U].
5. Revit warnings and errors are forwarded to the component's message balloon by `TransactionalComponentFailuresPreprocessor` [S]. Override `FailureDefinitionIdsToFix` when a failure can safely be resolved automatically.
6. The `send_code_to_revit` template of the Revit MCP **is already inside a transaction** (`doc.IsModifiable == true`) [U]. For experiments that must leave no trace use a `SubTransaction` and `RollBack()`.

## 4. Element tracking

This is the part of RIR that surprises people most.

1. An output of Revit-element type is a **tracking param**. RIR records the elements each output produced (through Extensible Storage on the element) so the next solve can update the same elements instead of making duplicates [S].
2. **Tracking is positional** [S, `ElementStream.cs:239-252`; U, see Findings 5]. The n-th element an output writes is paired with the n-th element of the previous solve. If what is written differs from the old one at that position, **the old one is deleted**. Surplus elements at the end of the stream are deleted when the stream closes.
3. Consequence: if the input list shifts (one item inserted at the front), every element after it counts as "changed". A good component updates elements in place (`Reuse`) so the ElementId does not change. **Keep the output order stable**; sort by a deterministic key when the natural order is not fixed.
4. The standard pattern for one element per iteration [S]:

   ```
   ReconstructElement<T>(doc, "OutputName", old => {
       read inputs → validate → Reuse(old) or Create → ReplaceElement
       DA.SetData("OutputName", result);
       return result;
   });
   ```

   `ReconstructElement` reads the old element at the current position, runs the function inside `UpdateDocument`, then writes the result. It also handles unpinned elements (left alone, with a warning), elements in groups, design options, phases, and pins new elements.
5. `ReplaceElement(new, excludedParameters)` copies the parameters of the old element to the new one, then deletes the old one [S]. Use it when `Reuse` is not possible.
6. Returning an existing element from another position deletes the element at the current position. Never "borrow" elements between positions.
7. `TrackingMode` (Disabled / Replace / Update) is chosen by the user from a menu; its value is `internal` and cannot be set from an outside plugin [S].
8. Disconnecting a wire or emptying an input deletes the tracked elements. Always test the input toggle [P, U].
9. When a component does not use `ReconstructElement` and reads/writes positions by hand (`Params.ReadTrackedElement` / `WriteTrackedElement`), **each joint or item owns exactly one read followed by one write**, on every code path including exceptions. Components with several outputs per iteration read and write them in the same order every time [U].
10. RIR tracking deletes only the element it tracks. Companion elements (a reducer made next to a tee, a host strip) are left behind and must be released by the component itself [U, Findings 4].

## 5. Anatomy of an RIR component

Inheritance chain [S]:

```
Grasshopper.Kernel.GH_Component
└ RhinoInside.Revit.GH.Components.GH_Component     icon, version
  └ Component                                      TrySolveInstance, exception handling
    └ ZuiComponent                                 declarative Inputs/Outputs, show/hide parameters
      └ TransactionalComponent                     Error Mode, failure preprocessor
        └ TransactionalChainComponent              one transaction chain per solve
          └ ElementTrackerComponent                ReconstructElement, Tracking Mode
```

1. Inputs and outputs are declared as a static `ParamDefinition[]`. `ParamRelevance` decides visibility: `Binding` always shown; `Primary` shown from the start and can be hidden; `Occasional` hidden until *Show all parameters* [S].
2. Because an input may be absent from the component, **always access inputs by name**, and treat a missing input like an empty one.
3. Override `TrySolveInstance`, not `SolveInstance` (the latter is sealed in the base class) [S].
4. `Parameters.Document.TryGetDocumentOrCurrent(this, DA, "Document", out doc)` gives the active document when the Document input is unused [S].
5. `Parameters.ElementType.GetDataOrDefault` and `Parameters.Level.GetDataOrDefault` give the default type or level when the input is empty [S].
6. Inheriting from these base classes in an outside assembly is **allowed**: the classes are public, the members protected [S]. What is not available from outside is in section 7.
7. **A wired `Binding` input is never optional.** RIR's ZUI (`ParameterSourcesChanged`) turns a wired Binding input back into non-optional, so setting `Optional = true` has no effect and the component does not solve when that input is empty [U, Findings 6]. Work that must run when the input becomes empty goes into `AfterSolveInstance`.
8. `DA.GetDataTree<T>` requires the exact goo type (here `IGH_HostObject`) and, when the type does not match, shows a breakpoint dialog instead of throwing. Read the parameter's `VolatileData` and cast each item yourself [U, Findings 7].

## 6. Revit element behavior that shapes the design

### Floors and other sketch-based elements

1. A floor is made from a **horizontal** `CurveLoop`; the slope is given separately through a slope arrow + slope [U, S].
2. The slope arrow is a line in the sketch plane. Its start point sets the reference height; its direction points up [S].
3. A floor made without a slope arrow **cannot get an arrow later** through the API; it must be recreated [S, U].
4. Changing the profile of an existing floor means editing the sketch. RIR has `Types.Sketch.SetProfile`, but it is `internal` [S]. The kit calls it by reflection with a fallback that recreates the floor; the profile is kept (same ElementId) when the sketch topology is the same, including arc sides and holes [U].
5. Multi-direction slope (toward a floor drain) is not a slope arrow but the `SlabShapeEditor`: a different feature with different rules.
6. `FLOOR_HEIGHTABOVELEVEL_PARAM` is the offset from the level; set it after the floor is created [S]. A 300 mm offset raises the minimum Z of a sloped floor by exactly 300 mm [U].
7. Updating the slope through the sketch arrow element (`SetGeometryCurve` + `SPECIFY_SLOPE_OR_OFFSET = 1` + `ROOF_SLOPE`) works **without** opening a `SketchEditScope`; the Z difference of the top face changed from 5° to 10° after `Regenerate` [U]. Through the component: slope 10° to 5° kept the same ElementId (dZ 705.31 mm to 349.95 mm over 4000 mm) [U].
8. In Revit 2026 floors **do not have** the `STRUCTURAL_ANALYTICAL_MODEL` parameter (`get_Parameter` returns `null`; the analytical model has been separate since 2023). Always check for `null` before setting it [U].
9. `Floor.SpanDirectionAngle` can be set on non-structural floors (tested with a metal deck type) [U]. `Floor.Create` with slope `0` and an arrow gives a flat floor (top-face Z span < 0.01 mm) [U].
10. A flat boundary with a Slope but no arrow: the arrow must point into the loop, for clockwise and counter-clockwise loops alike (commit 3e53af7, verified live) [U].

### Pipes and fittings

1. A pipe is always a **straight line** with two connectors at its ends [U].
2. Fittings are made from connectors, not from points: `NewElbowFitting`, `NewTeeFitting`, `NewTransitionFitting`, `NewCrossFitting`, `NewUnionFitting` [U]. The fitting family comes from the **routing preferences** of the pipe type; without a matching rule creation fails.
3. **A fitting trims the pipe.** A 3048 mm pipe becomes 2966 mm after an elbow [U]. The pipe curve in Revit is therefore not the source of truth; store the source curve separately.
4. A tee needs **three pipe ends** at one point: the main pipe must already be split at the branch point [U].
5. Different diameters at a tee or elbow add a reducer automatically; one joint can produce two fittings [U].
6. A connector that is already connected cannot be connected again. Check `Connector.IsConnected` and `AllRefs` before creating a fitting. In the end-to-end run all 20 pipe ends of the sample network were `IsConnected` to the right fitting [U].
7. The pipe system type is read/written through `RBS_PIPING_SYSTEM_TYPE_PARAM`, the diameter through `RBS_PIPE_DIAMETER_PARAM` [U]. **To change the system type use `Pipe.SetSystemType`**: `Parameter.Set` returns `true` but changes nothing, and after its fittings are deleted a pipe reads system type `-1` (commit d2b808c) [U].
8. Extensible Storage for the pipe source (`DID_RirKit_PipeSource`) [U, Revit 2026]:
   - The `XYZ` field **must** get a spec: `AddSimpleField(name, typeof(XYZ)).SetSpec(SpecTypeId.Length)`. Without it `SchemaBuilder.Finish()` throws `InvalidOperationException: Units are required for field ...`.
   - `Entity.Set`/`Get<XYZ>` **must** be given a matching unit (`UnitTypeId.Feet`); without one it throws `ArgumentException: The unit unitTypeId is not compatible with the field description`.
   - A `Schema` is not part of the transaction: created inside a `SubTransaction` that is then rolled back, `Schema.Lookup(guid)` still finds it in that Revit session. Always call `Schema.Lookup` before `SchemaBuilder`. (Whether entity data on elements also rolls back was not separately tested.)
9. The fitting chain at a pipe end is found through `Connector.AllRefs` of the end connector, physical connectors only, whose owner is `OST_PipeFitting`, stopping at pipes. A tee 100/100/50 mm gives a chain of 2 fittings (reducer + tee); deleting both returns the fitting count to the original [U].
10. `RBS_PIPE_DIAMETER_PARAM` stores the value **exactly as set**, also for sizes outside the segment size table: 55, 52, 70 and 50.3 mm on pipe type `Default` read back identical (before and after `Regenerate`); Revit does not round to the table. The outer diameter of an off-table pipe equals the nominal diameter [U]. Comparing diameters for idempotency needs only a round-off tolerance (1e-6 ft).
11. A pipe trimmed by an elbow does not change at all when the update is skipped because its source is the same: the elbow Id stays valid and the trimmed length stays [U].
12. `NewTeeFitting`, `NewElbowFitting`, `NewCrossFitting` with different diameters return the **main fitting** (PartType `Tee`/`Elbow`/`Cross`); the reducer created along with it is a separate fitting with PartType `Transition` (`M_Transition - Generic`) and is not returned. The main fitting is recognised by `((MechanicalFitting)fi.MEPModel).PartType` (namespace `Autodesk.Revit.DB.Mechanical`) [U, Revit 2026].
13. `NewCrossFitting(c1, c2, c3, c4)` (c1-c2 collinear, c3-c4 collinear) and `NewUnionFitting(c1, c2)` work with pipe type `Default` (Cross - PVC; Coupling - PVC with PartType `Union`). A union trims the pipes (2000 to 1977.2 mm) [U]. The full 10-pipe sample network produced `Elbow 2, Tee 2, Cross 1` [U].
14. `PlumbingUtils.PlaceCapOnOpenEnds(Document document, ElementId elemId, ElementId typeId)` returns `void`. `typeId = ElementId.InvalidElementId` uses the Caps rule of the pipe type. One call puts a cap on **all** open ends of the element; a cap does **not** trim the pipe. Calling it on an element without open connectors throws `ArgumentException` ("has no opened piping connector"): check `PlumbingUtils.HasOpenConnector(doc, id)` first. The cap is found afterwards through the fitting chain at that end (one fitting with PartType `Cap`) [U]. In the end-to-end run 6 open ends gave 6 caps whose ids stayed the same after recomputing [U].
15. Setting `LocationCurve.Curve` of a pipe that is still connected at one end, keeping that end point exactly at the connector origin, does not move the fitting at that end and its connection stays intact [U]. `PipeJoiner.RestoreTrimmedFreeEnds` uses this to put a trimmed free end back to its source point (order of use: Restore → `Regenerate` → CollectEnds → Classify → Join).
16. Routing preference rules can be removed from a duplicated type (`RoutingPreferenceManager.RemoveRule(group, index)`) inside a `SubTransaction` that is rolled back; the type and its rules disappear with it [U]. In `Project1` all 12 pipe types have PreferredJunctionType `Tee`; five RUCIKA types (KELEN GREEN PPR PN 10/16/20, U-PVC STANDARD AW, JIS VP/AW) have no Crosses rule.
17. Vendor content can have **spare connectors** that are not connected: the RUCIKA `ELBOW AW` elbow has 3 End connectors (Round, DomainPiping); two of them have identical origin **and** `CoordinateSystem.BasisZ` direction, and Revit connects only one of them (sometimes the lower Id, sometimes the higher), so one is always free. `TEE AW` has no spare. When judging "the connection is already right", a free connector may be ignored only if it is a true spare (same origin and direction as another connected connector on the same fitting, tolerance 1e-6 ft); any other free connector (a tee branch whose pipe was deleted, a loose reducer side, a cross arm) means the fitting belongs to another joint shape and must be recreated [U]. The PartType of every family in the routing rules of the 12 `Project1` pipe types matches its kind (including `Y-BRANCH D` = Tee, `Bend Double` = Tee), but the main fitting is still chosen structurally (PartType matches → most connected connectors → not a straight two-way adaptor such as a reducer → smallest ElementId) so families with another PartType are still recognised.
18. **Each Revit pipe type needs routing rules for Elbow, Junction, Cross, Transition and Cap.** The user's RUCIKA types have a single Junction rule and no Cross rule for PPR and AW; U-PVC D uses Y-BRANCH (45°) as its junction, so a 90° tee made on it fails. Add fallback rules (for example generic `M_Tee`) to such types. The kit checks the rules before it creates a fitting and reports `Pipe type 'X' has no <kind> rule in its Routing Preferences.` [U].
19. Fittings made by the kit are created **unpinned**; pipes made by RIR tracking are pinned. A pipe that the user unpins is "hands off": Add Pipe leaves it unchanged with a warning and still outputs it so its joints are kept [U].

### Ducts

Findings from `tests/live/duct-spike.md` (Revit 2026, `Project1`, all rolled back), the live tests and the Grasshopper end-to-end run `tests/live/gh-e2e-duct.md` (2026-11-18/19).

1. `Duct.Create` makes flat and sloped ducts of Rectangular, Round and Oval types; Z reads back exact and the start/end offsets equal Z [U]. Fittings are made through the same connector-based calls as for pipes (`NewElbowFitting`, `NewTransitionFitting`, `NewCrossFitting`, `NewTeeFitting`, `NewTakeoffFitting`); an elbow trims the duct (3000 to 2400 mm Rect, to 2100 mm Round) [U].
2. **The duct size table is imperial.** A metric size such as 600, 400 or 300 mm is not in it, and Revit offers the nearest size (609.6, 406.4, 304.8 mm). The duct is still made with the exact size; the kit shows `... is not in the duct size table ... Nearest size: ...` as a Warning, never as a failure [U].
3. **The default duct type of a project may have no routing rules.** In `Project1` `GetDefaultElementTypeId(DuctType)` is `Default` **Oval**, which has no rules at all, so an empty `Duct Type` input gives oval ducts that cannot get an elbow. The two other types (`Default` Rectangular, `Default` Round) have Elbow, Junction, Cross, Transition and Cap rules; Round also has Union, Rectangular has none [U].
4. **The Junction rule of the default duct types is a tap family** (`M_Rectangular Duct Takeoff1`, `Rectangular to Round Takeoff with Damper - High Efficiency1`). `NewTeeFitting` therefore fails with "failed to insert tee" on `Default` Rect and Round. A tee needs a duct type whose Junction rule is a real tee family (for example `Round Tee`) [U].
5. **`NewTeeFitting` only makes 90 degree tees.** It uses the first Junction rule and ignores the branch angle. With `Round Tee - Lateral` or `Round Tee with Transition - Lateral` as the only rule it fails for every branch angle from 30 to 135 degrees [U]. A lateral or wye must be placed by hand (see Manual fitting placement).
6. **A Wye family cannot be a Junction rule** (`RoutingPreferenceManager.AddRule` answers "The rule cannot be added to the groupType"). Wye and lateral families are therefore found by the kit, not by the routing preferences [U].
7. **Taps depend on the family.** `NewTakeoffFitting(branchEndConnector, main)` works on an unsplit main: the branch is trimmed (500 to about 405 mm), the main stays one duct and gains a `Curve` connector that the fitting connects to [U]. For ducts the default takeoffs work: `M_Rectangular Duct Takeoff` (TapAdjustable) at 90 and 45 degrees on rectangular and round hosts; the default round takeoff only at 90 (45 fails in the family); `Round Takeoff` and `Round Takeoff - Conical` work at 45 but fail at 90; `Round Takeoff - Shoe` fails at both [U].
8. **Pipe taps exist only as `Branch Connection - Threaded|Welded - Generic`** (PartType `Spud - Perpendicular`, family names with `M_` file prefix). They work at **90 degrees only**; at 45 degrees `NewTakeoffFitting` fails with "Failed to insert takeoff". No `TapPerpendicular`, `TapAdjustable` or `SpudAdjustable` pipe family exists in the project or in the Revit library, and `Default` pipe type has no tap rule, so the kit's pipe tap needs a pipe type whose Junction rule is a branch connection family [U].
9. **`PlumbingUtils.PlaceCapOnOpenEnds` works for pipes only.** On a duct it fails with "neither pipe curve, pipe fitting nor pipe accessory" [U]. Duct caps are placed manually (see below) with the family of the type's Caps rule: `Round Endcap - DTL1` takes the exact size; `Rectangular Endcap - DTL1` cannot be sized to 600 x 300 (the height came out 457.2 mm), so it is placed with the `size not matched` warning [U].
10. **`RoutingPreferenceManager.AddRule` needs the overload with an index** (`AddRule(group, rule, index)`); the overload without an index threw [U].
11. `Duct.ChangeTypeId` from Round to Rectangular keeps the ElementId [U]; Add Duct nevertheless makes a new duct when the type changes (5e in the end-to-end run, new Id, fittings around it recreated, no exception).
12. A duct has a **system type that `Parameter.Set` cannot change**; use `Duct.SetSystemType`, as for pipes [U]. **`Duct.SetSystemType` is silently ignored while the duct is still connected to a neighbour that has no system** (system reads `Undefined`, -1). When two rect ducts become the same size, the transition between them is replaced by a direct union (`ConnectTo`, see below); if that direct link stays when the sizes diverge again, the pair can end up with no system and cannot be repaired. The kit therefore releases direct links (`FittingChain.DisconnectDirect`) whenever a duct is updated or its joint is rebuilt, before `SetSystemType` runs [U].
13. **Two ducts with one size, collinear, can be joined without a fitting**: `Connector.ConnectTo` between the two end connectors gives `IsConnected` on both ends and no fitting (also for pipes). The kit uses it as the Union fallback when the type has no Union rule (`Default` Rect has none, a pipe type without Union rule likewise); the Details line says `· direct` [U].
14. Mixed shapes work: a Round 300 to Rectangular 400 x 300 transition makes `Round to Rectangular Transition - Length`; a Round tap on a Rect main works [U]. `Duct.Create` elbows between a flat and a sloped duct work for Rect and Round (14 degrees tested) but fail for Oval (no rules) [U].
15. **Flex ducts are not supported**: `FlexDuct` is a different class from `Duct`, and the kit's size/system helpers have no guard for it. Add Duct only makes straight `Duct` elements [A].

### Manual fitting placement

Revit cannot make a lateral or wye through the connector-based API, and a rectangular family may be missing, so the kit places the family itself (`ManualFitting`, `FittingPicker` in `DID.RirKit.Revit`). All of it was verified with live tests and the end-to-end run.

1. `NewFamilyInstance(point, symbol, StructuralType.NonStructural)` followed by `Pipe.Create`/`Duct.Create` at the connector origins and `Connector.ConnectTo` gives a connected wye or lateral: `Round Wye` (Y 45/45), `Round Tee - Lateral` (60 degree branch), `Wye 45 Deg - PVC - Sch 40 - DWV` and `Lateral 45 Deg - Flanged - CS - Class 150` (pipes, 100 mm and 100/50 mm) all gave 3 of 3 connected connectors [U].
2. **`Connector.Radius`, `Width` and `Height` are not writable** (setting them throws). The connector size is driven by **instance parameters** of the family, which differ per family: `Duct Radius 1` (Round Wye: one radius for main and both branches), `Duct Radius 1` + `Duct Radius 3` (Round Tee - Lateral: run and branch independent), `Duct Radius` (Round Endcap), `Duct Width`/`Duct Height` (Rectangular Endcap), `Nominal Radius` (pipe wye and lateral: all three connectors together, so a smaller branch cannot be sized and a reducing branch is connected as is), and angle parameters `Angle 3`, `Angle 1`, `Angle` for the branch direction (Double, radians internally) [U].
3. **The kit does not know parameter names; it probes them.** For each instance parameter of type Double whose name matches Radius, Diameter, Width, Height, Size or Angle, it changes the value (+10 mm or +5 degrees), regenerates, measures how connector size or direction moved, and restores it. A parameter that changes nothing is ignored [U].
4. **Algorithm** [U]: (a) probe; (b) match the sorted pairwise angles between all connector directions of the fitting to those of the joint (candidates from each probed pair slope aimed at each target pair, then up to 3 secant refinements), which needs no knowledge of which connector is run or branch; (c) size each connector through the linear model from the probe (2 passes); (d) rotate the instance with a **quaternion** (Horn method) so that the fitting's connector directions fit the joint's outward directions; the direction is re-measured and the rotation reversed once if the sense was wrong; when all targets are collinear (cap, union) rectangular connectors also align their width axis; (e) move so the connector origin sits at the joint point (several targets: least-squares point nearest to all connector axes); (f) **hook the curve ends**: move each duct/pipe end to its connector origin, then `ConnectTo`. Moving a curve end needs a free end connector, so existing fitting chains at those ends are deleted first.
5. The whole placement runs in a **`SubTransaction`**: success commits it, any failure rolls it back (instance deleted, curves restored) and throws an error that names the family [U].
6. A parameter that drives connectors of different sizes (Round Wye, the pipe wye/lateral `Nominal Radius`) takes the largest wanted size and the result carries `size not matched`, shown as `· size not matched` in Details. The fitting is connected anyway [U].
7. **`FittingPicker` tries each candidate.** The candidates are the loaded symbols of the right PartType (Wye, Tee, LateralTee, cap); each is tested with a temporary instance in a rolled-back SubTransaction and the answer is cached per symbol and requirement (only when definitive: an exception is not cached). The first Wye family of the pipe library, `Wye 45 Deg`, has a collinear pair of connectors and cannot make a true Y, so `PlaceManual` goes on to the next family (`Wye True - Flanged - CS - Class 150` works) [U].
8. **A lateral first tries the classic Tee path.** When Tee preflight passes, `NewTeeFitting` is tried in a SubTransaction and its result is kept only if all three connectors are connected and the branch angle equals the joint's angle within 0.5 degree (a 90 degree tee on an oblique branch is rolled back and the family is placed manually). A joint 0.1 degree off perpendicular still counts as a tee, because the joint angle tolerance is 1e-3 rad (0.057 degree) [U].
9. **A joint is classified as Wye only for a coplanar three-way** (the three outward directions in one plane); a non-planar three-way stays Unsupported [U].
10. **A rectangular lateral or wye needs a loaded family.** `Project1` and the Revit library have no rectangular-to-rectangular tee, lateral or wye (rect junctions are takeoffs). Without a loaded family the Detail says `failed: No loaded duct fitting family for a Rectangular lateral. Load one or connect 'Lateral Fitting'. For rectangular branches use 'Taps'.`, and the other joints are still made [U]. Only round wye/lateral and pipe wye/lateral geometries were proven live; rectangular lateral placement is not.
11. **Pipe wye, lateral and tap on pipes work the same way as on ducts**: pipe Lateral `Lateral 45 Deg - Flanged - CS - Class 150` (`· size not matched` for a 50 mm branch on a 100 mm main), Wye `Wye True - Flanged - CS - Class 150`, Tap `Branch Connection - Welded - Generic` (90 degrees), Union `· direct` for a type without a Union rule [U].
12. Direct union, hook and probe each need an **open transaction**; `Place` and `Pick` do not open their own.

### Railing

1. `Railing.Create(doc, CurveLoop, railingTypeId, baseLevelId)` **rejects 3D paths**: a curve with a Z difference >= 1 mm (sloped line, sloped arc, helix polyline, mixed path, path below a sloped level) throws `ArgumentException` "The curveLoop must be a single connected path, located on the same horizontal plane and defined using lines or arcs only..." A Z difference of 0.1 mm is still accepted [U, Revit 2026].
2. `Railing.SetPath` with a sloped path throws the same `ArgumentException` [U].
3. A flat path at any constant Z (+500, -500, 2000 mm) is accepted, but **the curve Z is ignored**: `GetPath()` always reads at the base-level elevation (0 relative to the level) and the railing stands at the level elevation. `SetPath` with a flat path at another Z does not move the railing [U]. Railing height is set only by the base level and `STAIRS_RAILING_HEIGHT_OFFSET`.
4. `STAIRS_RAILING_HEIGHT_OFFSET` moves the whole railing up by its value (300 mm offset: bbox 0..1100 becomes 300..1400; `GetPath()` still reads 0). `STAIRS_RAILING_BASE_LEVEL_PARAM` holds the base level Id [U]. The railing bbox already includes the rail height (type "1100mm": Max.Z = 1100 mm above the path), so do not use it as the path Z.
5. A sloped arc is rejected; a horizontal arc is accepted [U]. A flat closed path (3000x3000 square, 4 curves) is accepted [U].
6. A sloped railing can be made through a **host**: make a flat railing on a level, then set `railing.HostId = floor.Id` on a sloped floor; the railing follows that floor surface (rise 1000 mm + type "1100mm": bbox 0..2100 mm). For a free path, make a thin floor (a strip of 100 mm total width by default; the live tests cover widths 100 and 200 mm) along the plan projection of the path, with polyline-of-lines boundary, then move its vertices with `SlabShapeEditor.ModifySubElement(v, offset)` to the Z of the path. A strip polygon of 8 or 2 segments on a quarter circle of radius 3000 (Z rising 0..1200 or up-and-down) gives a polyline railing with bbox 0..2300. Arc boundaries/paths are not reliable; use lines only [U, Revit 2026].
6a. `SlabShapeEditor` (Revit 2026): `floor.GetSlabShapeEditor().Enable()`, `doc.Regenerate()`, then **get the editor again** (`floor.GetSlabShapeEditor()`) before reading `SlabShapeVertices`; the old editor object returns 0 vertices. `ModifySubElement(SlabShapeVertex, offset)` = offset (feet) above the floor top face; `AddPoint`/`AddPoints` use absolute Z; there is no `DrawPoint` [U].
6b. **Deleting the host floor also deletes the railing hosted on it.** Move the railing to the new host first (`HostId`), then delete the old host [U]. `STAIRS_RAILING_BASE_LEVEL_PARAM` is read-only while the railing has a host (change it only when the level differs, after detaching the host); the parameter reads -1 while the railing is hosted, the real level is in `Railing.LevelId` [U]; changing level is covered by the `Rehost_ChangesLevel` test.
7. Default railing type: `GetDefaultElementTypeId(ElementTypeGroup.StairsRailingType)`; in `Project1` = 399640 "1000mm Exterior Railing". All `RailingType`s have `FamilyName` "Railing" (21 types) [U].
8. RIR 1.35's `Add Railing` (`RailingByCurve`) calls `curve.ProjectToPlane(levelPlane)`, so its railing is always flat; the upstream `AddRailing.cs` does the same [S].
9. A floor cannot be "empty" (system family, no geometry is impossible), so the built-in host type "DID Railing Host" is a single layer of the Revit minimum thickness. `CompoundStructure.CreateSingleLayerCompoundStructure` is **rejected** ("wrong EndCap condition"). What works: `ft = (FloorType)baseType.Duplicate(name)`; `cs = ft.GetCompoundStructure()`; `cs.SetLayers([new CompoundStructureLayer(CompoundStructure.GetMinimumLayerThickness(), MaterialFunctionAssignment.Structure, materialId)])`; `cs.StructuralMaterialIndex = 0`; `ft.SetCompoundStructure(cs)`; the thickness becomes 0.794 mm. Material: `Material.Create(doc, name)` then `Transparency = 100`. A host strip of this type has volume 0.00 m3 and the railing still follows the slope [U, Revit 2026].

### Steel as DirectShape

1. **Advance Steel is not used.** Calling the Advance Steel API inside Revit hung or crashed Revit in 3 of 4 GH solves when the AS assemblies were not yet loaded (2026-11-18), and changing an AS object that was already committed hung Revit. The kit therefore builds steel as `DirectShape` [U].
2. `DirectShape.IsValidCategoryId` is true for `OST_StructConnectionPlates`, `OST_StructConnectionBolts` and `OST_StructConnectionAnchors` (also `OST_StructConnections` and `OST_GenericModel`) in Revit 2026.3 [U].
3. A DirectShape can be **pinned**, so the standard `ReconstructElement` tracking applies (pinned = "hands off" when the user unpins) [U].
4. `SetShape` on an existing DirectShape keeps the ElementId, so a changed thickness or hole pattern updates the element in place [U].
5. The geometry and bounding box of a new or updated DirectShape are readable **only after `doc.Regenerate()`** [U].
6. `DirectShapeType.Create` + `SetTypeId` works and the geometry is kept. However, Structural Connection schedules have no Family and Type / Type Name field, and the `STEEL_ELEM_PLATE_*` parameters are null on a DirectShape. The size (`DID PL 10`, `DID Bolt M16`, `DID Anchor M20 L400`) is therefore also written to **Comments**, the only schedulable carrier, and only when Comments is empty or already starts with `DID `, so a user note is never overwritten [U].

### General

1. A pinned element cannot be changed accidentally by the user; RIR pins the elements it makes and respects unpin as a "do not touch" sign [S].
2. `ChangeTypeId` can return a new ElementId; fetch the element again [S].
3. After a transaction is rolled back, element objects become invalid. Check `IsValidObject` before using an element from the previous solve [A]. (The kit does this on every tracked element before reuse.)

## 7. Limits of the RIR API for outside plugins

| Need | Status in 1.35 | Way out |
| --- | --- | --- |
| `Params.GetDataList`, `Params.TryGetData` | internal | `DA.GetData` / `DA.GetDataList` |
| `Types.Sketch.SetProfile` | internal | reflection with a recreate fallback |
| `GeometryTolerance` | internal | `doc.Application.ShortCurveTolerance`, `VertexTolerance`, converted with `GeometryDecoder.ToModelLength` |
| `Revit.ModelUnits` | internal | `GeometryEncoder.ToInternalLength` / `GeometryDecoder.ToModelLength` (public) |
| `Parameter.Update` extension | internal | set the parameter directly and check the result (`Set` returns `true` even when nothing changed for some parameters, see 6.7) |
| `RuntimeArgumentException` | internal | **`RhinoInside.Revit.GH.Exceptions.RuntimeException` is public**: throw it for input errors (the item fails, others continue). Plain `ArgumentException` aborts the whole solve |
| `TrackingMode`, `IGH_TrackingParam` | internal | use `Params.ReadTrackedElement` / `WriteTrackedElement` / `TrackedElements<T>` (public) |
| `EnqueueIdlingAction` (needed to drive a solve from tests) | internal | reflection, see `tests/live/gh-e2e.md` |
| Component icon | taken from RIR resources | override `Icon` with your own resource (detach the bitmap from the resource stream, commit 2b0828d) |

Rule for reflection: look the member up once, cache the result, and **always provide a fallback** when the member is not found. A later RIR version may change internal members without notice.

RIR's API changes between versions (example: 1.37 uses `Parameters.Document.AddTarget()` and `GetDocumentOrCurrent`, which do not exist in 1.35). Always compile against the installed DLL and note its version.

## 8. Ways of working that proved themselves

1. **Test API assumptions in a live Revit before designing.** Five minutes of experiments with rollback replace hours of guessing from documentation.
2. **Separate three layers**: pure logic (unit tests), Revit operations (live tests, reloaded from bytes), Grasshopper components (thin).
3. **Test Grasshopper components in a separate GH document**, never on the user's canvas [P].
4. **Mandatory criterion for every element-making component**: recomputing without input changes does not change any ElementId.
5. **Read the RIR source at the commit of the installed build** (the DLL `ProductVersion` contains the commit hash). Documentation lags behind the code.
6. **Before building a component, check upstream.** Add Floor (Sloped) already exists in RIR 1.37.
7. Deploy the `.gha`: run `deploy.ps1` (installs to `Libraries-Inside-Revit-2026`); it works while Revit is open, the new version becomes active after Revit is reopened (see section 1).
8. **A Grasshopper solve cannot be started from the Rhino MCP, the Revit MCP transaction or an ExternalEvent.** What works is RIR's internal `Revit.EnqueueIdlingAction(Action)` called by reflection; the action runs in RIR's own Idling handler, which RIR's tracking schema accepts (`tests/live/gh-e2e.md`).

## 9. Checklist for a new component

- [ ] Checked: not already in the installed RIR or upstream
- [ ] Core Revit API calls tried directly with rollback
- [ ] Inherits `ElementTrackerComponent`; declarative inputs/outputs; new GUID
- [ ] All lengths in Rhino model units; conversion only through `GeometryEncoder` / `GeometryDecoder`
- [ ] Inputs validated before calling Revit with `RuntimeException`; the message says what is wrong and how to fix it
- [ ] `Reuse` updates in place; `Create` + `ReplaceElement` as fallback
- [ ] Deterministic output order
- [ ] Recompute without change: no ElementId changes
- [ ] Input toggle, wire disconnect, unpin an element, delete an element by hand in Revit: all tested
- [ ] Error Mode Skip: one failing item does not cancel the others
- [ ] Companion elements (reducers, host strips) released when their main element goes away
- [ ] Fallback paths never replace a path that already works: keep a regression file (`tests/live/regress-v1.gh` + `.md`) and re-run it first after every change that touches shared code

## 10. Findings during development

Every assumption in version 1 (or in the design) that turned out wrong, with the evidence. Sources: commit messages, `.superpowers/sdd/2026-11-15-rir-kit/progress.md`, `tests/live/gh-e2e.md`.

1. **A separate Loader project is not needed (and a Loader does not fix load order).** Assumption: a small Loader `.gha` in the plain `Libraries` folder would load `DID.RirKit.gha` only inside Revit+RIR. Evidence: Grasshopper checks `.gha` files in `Libraries` before RIR is loaded; `IsAssemblyCompatible` returns `false` and the plugin is skipped silently (0 `LoadingExceptions`). Fix: install to `Libraries-Inside-Revit-<year>` (commit 1cba247).
2. **`ModelUnits` and `Parameter.Update` are internal** in RIR 1.35, although version 1 listed them as usable. Fix: `GeometryEncoder.ToInternalLength` / `GeometryDecoder.ToModelLength`, set parameters directly.
3. **Validation errors must be `RuntimeException`, not `ArgumentException`.** Version 1 assumed `RuntimeArgumentException` was internal and `ArgumentException` a fine replacement. Evidence: an `ArgumentException` aborts the entire solve; the public `RhinoInside.Revit.GH.Exceptions.RuntimeException` fails only the item (commits 611350b, 35fce49).
4. **RIR tracking leaves companion elements behind.** Evidence (`gh-e2e.md`, F1/F2): when a joint disappears, RIR deletes the tracked main fitting only; reducers next to it stay (seen 3 times: input emptied, neighbour elbow deleted, final cleanup). Fix 2d4b5d7/f8b2d36: release the whole fitting chain and restore trimmed pipe ends.
5. **Position tracking: inserting, removing or reclassifying a joint recreates every later fitting** (new ElementIds, tags lost), since each joint owns one position. Documented as a known limitation; the spatial joint order keeps it stable for unchanged input.
6. **An emptied input never solves.** Assumption: `Optional = true` on a Binding input makes the component solve with empty input. Evidence (`gh-e2e.md`, step (a), failed at f8b2d36): RIR's ZUI turns a wired Binding input back to non-optional, so the 2 transition reducers (3076614/3076619) stayed. Fix c3d0d44: the release of dropped fittings moved to `AfterSolveInstance`, which runs on every solve; verified in the final run (2 bends + 2 transitions gone in one solve).
7. **`DA.GetDataTree<T>` is not usable with `RirTypes.Element`.** It needs the exact goo type (`IGH_HostObject`) and shows a breakpoint dialog instead of throwing. Fix 8c45553: read the parameter's `VolatileData`. Add Pipe Connection now treats every input branch as one network (260a01e), tested with 3 branches without Flatten: `Elbow 2, Tee 2` (before the fix `Elbow 2, Union 2`).
8. **`Parameter.Set` on the pipe system type silently does nothing.** Evidence (d2b808c): after the fittings were deleted a pipe read system type `-1`; `Set` returned `true` but changed nothing, so the pipe was re-updated each solve and its tees became "mixed piping systems". Fix: `Pipe.SetSystemType`.
9. **Vendor elbows can have a spare connector** (RUCIKA `ELBOW AW`, 3 connectors). Version 1 treated any free connector as "wrong joint" and rebuilt such elbows every solve. Fix 39906b1/98d26bf: ignore only true spare connectors (same origin and direction as a connected one).
10. **Unpinned pipes.** Add Pipe first returned `null` for a pipe the user had unpinned, so its connections were deleted (F3). Fix 2d4b5d7: output the pipe anyway; the solve leaves it unchanged with a warning (verified: riser 3076618 kept 6000 mm and all joints `kept`).
11. **Flat boundary + Slope + no arrow** pointed outward for clockwise loops. Fix 3e53af7: the arrow points into the loop for both orientations (verified live).
12. **Railing: Z of the path is ignored by the Revit API**, so the kit hosts the railing on a shaped strip (see 6, Railing) instead of passing a 3D path. A single-layer compound structure is rejected; use `SetLayers` with the minimum thickness.
13. **A GH solve cannot be driven from the Rhino MCP.** `NewSolution` fails outside the Revit API context and an ExternalEvent of the MCP add-in is refused by RIR's tracking schema ("Writing of Entities of this Schema is not allowed to the current add-in"). It worked through RIR's internal `Revit.EnqueueIdlingAction` by reflection (`tests/live/gh-e2e.md`).
14. **Fittings are created unpinned**, while RIR pins what it tracks. A fitting the user unpins can still be replaced.
15. **Items that were [A] in version 1 and are now [U]**: units are feet internally (2.1); `IsConnected` on pipe ends (6.6); the flat-boundary arrow direction (6.10). New in this round (not in version 1): the routing-rule requirement (6.18) and unpinned-pipe behavior (6.19). The transaction rule (3.1) stays [A]: only the MCP template being inside a transaction was observed (3.6).
16. **Item that stays [A]**: short-curve and vertex tolerance values (2.5), `IsValidObject` after rollback (General 3). The old statement "entity data rolls back with the SubTransaction" overstated the evidence; only the Schema's survival was tested.
17. **Plan assumptions for the duct work that proved wrong** (Add Duct plan, 2026-11-18/19; evidence in `.superpowers/sdd/2026-11-18-add-duct/progress.md`, `tests/live/duct-spike.md`, `tests/live/gh-e2e-duct.md`):
    - **Near-perpendicular test angle.** The plan used 89.95 degrees to exercise the lateral-to-tee path, but the joint angle tolerance is 1e-3 rad (0.057 degree), so 0.05 degree off perpendicular is already a Tee. The test uses 89.9 degrees.
    - **Brief size example 610 to 600 mm.** The duct size table is imperial (see Ducts 2): 600 mm is not in it either. The size-check test uses 700 mm and 609.6 x 304.8 mm; every metric size gives a `Nearest size` Warning.
    - **Invalid count arithmetic.** The brief's `MepCurves_FilterByKind` expected Invalid 2 for `[pipe, duct, duct, null]` with T = Pipe, which sums to 3 of 4 items. The pipe-compatible order (type, document, repeat) gives Invalid 3.
    - **Default duct type.** The plan assumed an empty `Duct Type` gives a usable duct. `Project1`'s default is `Default` Oval, which has no routing rules (Ducts 3).
    - **Short pieces with Split At Touch = false.** Assumed to filter short segments like `true`. A polyline with a 0.5 mm middle segment (Revit's short-curve tolerance is 0.78 mm) gives `1 curves -> 2 segments` with `true` (the short piece is dropped) and `1 curves -> 3 segments` with `false` (kept; only the Rhino document tolerance filters). Add Duct then rejects that piece with `Curve is too short to become a duct.`
    - **`NewTeeFitting` for a lateral, `Wye` as a Junction rule, `PlaceCapOnOpenEnds` for ducts, a pipe tap family for 45 degrees.** All assumed possible; see Ducts 5, 6, 9, 8 and the `duct-spike.md` tables.
    - **`AddRule(group, rule)` without index** threw (Ducts 10).
    - **The first Wye family is the right one.** `Wye 45 Deg` (pipe) cannot make a true Y; `FittingPicker` now tries every candidate (Manual fitting placement 7).
    - **A rectangular cap can be sized like a round one.** `Rectangular Endcap - DTL1` cannot be sized to 600 x 300; it is placed with a warning.
    - **A direct union is harmless.** It left a duct without a system type and made later solves unrecoverable (Ducts 12); the kit now releases direct links on update.
18. **Modal "Unresolved References" dialog freezes the Revit MCP.** Opening a file with a missing CAD link (the regression copy) raises a TaskDialog that blocks Revit's idle loop; every MCP call times out until "Ignore and continue opening the project" is chosen by hand [U]. A test harness problem, not a plugin one.
19. **`SaveAs` only works from an idle action.** Inside the Revit MCP transaction `SaveAs` is refused ("open transaction phase"); it worked through RIR's `EnqueueIdlingAction` by reflection. Saving a never-saved document with `SaveAs` renames the live document (here to `Project1-regress`) [U].
20. **Two live-test DLL builds within the same minute may not load.** In one run the first two builds made within a minute failed to invoke and the last DLL was reused [U]. Build once per minute or reuse the last DLL.
21. **Known limitation: first solve after equalizing two originally created rect ducts.** When the sizes of two joined rectangular ducts made by Add Duct are first changed to the same value (end-to-end step 5b, 600 and 400 mm both set to 800), the very first solve can show `Unsupported ... mixed piping systems` on the joints around them and a Warning "3 joints are not supported" (one duct reads system `Undefined`). The **next solve heals it** (rect union `· direct`, no Unsupported, stable). The root cause is not isolated: it did not reproduce on later widen/revert cycles, a 600 to 610 change, or a joint that stays a Transition, and it is not pipe-related. The stuck state after an emptied input and reconnect, and the stale direct link, were fixed in 1346ac8 (Ducts 12). Workaround: recompute once.
22. **Advance Steel for steel plates, bolts and anchors was dropped for DirectShape** (design 2026-11-21; evidence in `tests/live/gh-e2e-steel-ds.md`). Assumption: the Advance Steel API inside Revit (plates, bolts, anchors with real steel parameters) is a safe way to build connection steel from a GH component. Evidence: in 3 of 4 GH solves with the AS assemblies not yet loaded Revit hung or crashed (2026-11-18), and changing an AS object that was already committed hung Revit. Fix: `DirectShape` in the Structural Connection categories (Plates, Bolts, Anchors), pinned and tracked with `ReconstructElement`, geometry rebuilt with `SetShape` (Steel as DirectShape 1-6). Live end-to-end run: 11 elements, ids stable across recompute, no hang or crash.
23. **Schedules of DirectShape steel have no type name or steel size.** Assumption: a `DirectShapeType` named `DID PL 10` would show in a schedule as Family and Type. Evidence (end-to-end step 10): Structural Connection schedules have no Family and Type / Type Name field and the `STEEL_ELEM_PLATE_*` parameters are null, so the first schedule showed counts per category but no size. Fix: the type name is written to Comments (only when empty or starting with `DID `). Other fields that stay writable and schedulable are Comments and Mark.
24. **Tracked-element streams use ONE cursor per output for Read and Write** (Add Fixture Connection, bug B1, 2026-11-27; evidence in `tests/live/gh-e2e-fixture.md`). Assumption: reading all previous positions first and then writing all new ones keeps each element at its own position. Evidence: the first version read 16 positions and then wrote 16; the written tracking entities showed Index 7 and 8 for the first iteration and +15 for each next one, so the next solve read slot 0 at positions 0/1, found nothing and RIR deleted every drop, arm, elbow and tap (pipes 14 to 2, fittings 12 to 0, every second solve). Decompiled `ElementStream<T>` (RhinoInside.Revit.dll, installed build): `Read` calls `MoveNext()` on one enumerator; `Write` sets `Enumerator.Current`, whose setter steps first only after a previous Write (`stepOnSet`), **deletes the old element at that position if the Id differs**, and records the entity at the cursor position. So a Write right after a Read overwrites the position just read, and a Write of a different element deletes the old one immediately [S + U, fix verified live 2026-11-27: 9 solves with stable ids]. Fix: strict Read-then-Write pairs, one position at a time, in position order, with a fixed number of positions reserved per iteration (8 per output in FixCon). `Params.ReadTrackedElement`/`WriteTrackedElement` look up by **output** name only, so an input and an output may share a name ("Pipes").
25. **`TrackedElementsDictionary.TryGetValue` is internal.** The stored position of a tracked element (needed because `TrackedElements` returns a sorted list without the null positions) is read through it by cached reflection (`Support/TrackedIndex.cs`). Fail-safe: when the method is missing (another RIR build) `IsAvailable` is false, and the component throws and writes every position back as Read returned it, so nothing is changed or deleted [S + U].
26. **`NewTakeoffFitting` needs a tap rule in the pipe type's Junctions, and `doc.Regenerate()` after `AddRule`.** Without a tap rule it throws "No routing preference for takeoff set for this PipeType". With the rule appended but without a `Regenerate()` it throws "Failed to insert takeoff." at every size. `PreferredJunctionType` can stay `Tee`. The branch keeps its ElementId and endpoints and the pipe count only grows by the drop [U, `tests/live/fixture-spike.md` items 1 and 3]. The kit checks the rule first (`RoutingPreflight`) and reports a Detail line instead of editing the user's type.
27. **`Connector.ConnectTo` between connectors of different sizes succeeds silently, with no fitting.** Both sides read `IsConnected` and the sizes simply mismatch. Use `doc.Create.NewTransitionFitting(pipeConnector, fixtureConnector)` when the radii differ by more than 1e-6 ft; Revit inserts the Transition rule's family and trims the pipe (about 7 mm for 25 to 12.7 mm). Fetch connectors again afterwards; a cached `Connector` is invalid [U, spike item 2].
28. **Fixture connector directions are not always vertical.** `M_Water Closet - Flush Valve - Floor Mounted`: cold water connector +Y, sanitary -Z. `M_Lavatory - Rectangular`: cold and hot water -Z, sanitary -Y; the loaded OOTB `M_Lavatory - Oval` stubs point -Y (horizontal). Sprinklers: +Z. The route runs along each connector's own `CoordinateSystem.BasisZ` and never assumes -Z; a branch behind the connector fails with `no route: Branch 0 is behind the connector`. `Connector.PipeSystemType` and `PipingSystemType.SystemClassification` have the same integer values (FireProtectWet 23, DomesticColdWater 20, DomesticHotWater 19, Sanitary 16), so a connector is matched to a branch by classification, not by system name [U, spike item 4 and Task 3 live tests].
29. **A drop or arm pipe joins the branch's piping system only after commit.** Inside the transaction each new pipe gets its own system ("Sprinkler 1", "Sprinkler 2") and `PipingNetwork` stays empty; after commit the drops and arms have the MEPSystem of their branch (verified for 6 heads on 2 branches, `gh-e2e-fixture.md`). Never assert the merge inside the component [U].
30. **RIR's `HostObject` parameter rejects sprinklers and plumbing fixtures.** `Parameters.HostObject` is `GraphicalElement<IGH_HostObject, ARDB.HostObject>` (checked by reflection) and only accepts walls, pipes and similar; fixtures are family instances. Use `RirParams.FamilyInstance` for the Fixture input and read the value as `RirTypes.Element` [S + U].
31. **Known issue (not fixed): `AddCapOpenEnds` has the same read-2-then-write-2 pattern as finding 24.** By the same cursor logic its start cap is written at position 1 and its end cap at position 2, so each iteration uses 3 positions. It has been stable in the end-to-end runs only because `PipeCaps` finds and reuses the existing caps itself, so positions and elements never disagree. Fix when it is next touched: strict Read/Write pairs as in Add Fixture Connection [S, decompiled; not reproduced as a fault].
