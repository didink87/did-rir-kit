# Fixture connection spike (Task 1)

Date 2026-11-27. Revit 2026, document **repit.rvt** (user's project, with unsaved changes). I ran every snippet through
`mcp__revit__send_code_to_revit` inside `SubTransaction` → `RollBack()`, so nothing was saved.

**No trace left.** Baseline before the spike: pipes=0, pipe fittings=0, sprinklers=0, plumbing fixtures=0,
piping systems=0, families=1670. Every snippet ended with the same counts. The pipe type
`Baja Sch 40 - Sprinkler (ulir)` still has one Junction rule and `PreferredJunctionType=Tee`.

Ids used (repit): Level 1 `2695611` (elev 0), Piping System Type `Sprinkler` `3591268` (FireProtectWet),
pipe type `Baja Sch 40 - Sprinkler (ulir)` `3591264`, sprinkler symbol `Sprinkler - Pendent : 1/2" Pendent`
`2188818` (OneLevelBased; repit has no `M_Sprinkler - Pendent`, so I used this family as the equivalent).
Tap families in repit (PartType SpudPerpendicular): `Branch Connection - Threaded - Generic : Standard` `771141`,
`Branch Connection - Welded - Generic : Standard` `772026`. No TapPerpendicular or TapAdjustable family exists.

Test geometry: the sprinkler sits at (0,0,10 ft) and its connector points +Z. The branch runs (-5,0,12)→(5,0,12) ft,
Ø25 mm. The drop runs from the connector origin straight up to the branch centreline (0,0,12).

## Item 1: ConnectTo at the same size, plus the tap

Snippets S1 and S6: a drop pipe with `Diameter = connector.Radius*2` (12.7 mm), then
`dropLow.ConnectTo(sprinklerConnector)`, then `NewTakeoffFitting(dropHigh, branch)`.

Raw (S1):
```
fc org=(0,0,10) r_mm=6.35 MEPSystem=none
drop dia set=12.7mm read=12.7 branch dia=25
branch before id=3593371 (-5,0,12)-(5,0,12) sys=3593373:Sprinkler 1 dropsys=3593376:Sprinkler 2
dLow r_mm=6.35 dirZ=(0,0,-1)
ConnectTo ok; dLow.IsConnected=True fc.IsConnected=True fc.MEPSystem=none
Takeoff(orig type) EX InvalidOperationException: No routing preference for takeoff set for this PipeType
Takeoff(pref=Tap + threaded tap rule) ok id=3593389 Branch Connection - Threaded - Generic
branch after exists=True (-5,0,12)-(5,0,12) pipes=2
tapC2 r_mm=6.35 conn=True ; tapC1 r_mm=6.35 conn=True refs=3593371 (branch)
```
Raw (S6, system check after a fresh element fetch):
```
before:         [Sprinkler 1 net=] [Sprinkler 2 net=]
afterConnectTo: [Sprinkler 1 net=] [Sprinkler 2 net=]
tap ok  branchSys=none dropSys=Sprinkler 2  RBS_SYSTEM_NAME: branch=Sprinkler 1 drop=Sprinkler 2
afterTap:       [Sprinkler 1 net=] [Sprinkler 2 net=]
fc2.MEPSystem=none fc2.refs=<drop>(End)
```
**GO** for ConnectTo at the same size: both sides report `IsConnected=True`.
**Adjust:** the claim "drop system becomes the branch's system after the tap" **cannot be observed inside an
uncommitted transaction**. Each new pipe gets its own `PipingSystem` ("Sprinkler 1", "Sprinkler 2"). Their
`PipingNetwork` stays empty, and the systems do not merge until the transaction commits (Revit recomputes
systems on commit). Task 3 must not assert this inside the component. Verify it in the GH end-to-end run
after commit (Task 3/4 live check). The tap needs a takeoff routing rule (see item 3).

## Item 2: mismatched size (25 mm drop vs 12.7 mm connector)

Snippet S2b: each variant ran in its own nested SubTransaction. Connectors have to be fetched again after
every nested rollback; a cached `Connector` throws `InvalidObjectException`.

Raw:
```
2a ConnectTo(25 vs 12.7) ok IsConnected=True/True dropDia=25
2b Transition ok M_Transition - Generic:Standard drop now (0,0,10.0234375)-(0,0,12) fc.conn=True
   trC1 r_mm=6.35 org=(0,0,10)        conn=True refs=<sprinkler>
   trC2 r_mm=12.5 org=(0,0,10.0234)   conn=True refs=<drop>
2c Takeoff(rule appended, pref=Tee) ok Branch Connection - Threaded - Generic branch (-5,0,12)-(5,0,12) pipes=2
   tapC1/tapC2 r_mm=12.5
```
**Adjust (use the transition):** `ConnectTo` **succeeds silently even when the sizes differ**. It makes a
logical connection with a size mismatch and adds no fitting, so it is wrong for our purpose.
`doc.Create.NewTransitionFitting(dropEndConnector, fixtureConnector)` works: Revit inserts
`M_Transition - Generic` (from the pipe type's Transition rule) and **trims the drop** by the transition
length (about 7.1 mm here). Rule for Task 3: if `|pipeConn.Radius - fixtureConn.Radius| < tol`, call `ConnectTo`;
otherwise call `NewTransitionFitting`.

## Item 3: the tap leaves the branch un-split

Snippet S5: a matrix over drop Ø {12.7, 15, 25} × rule mode × whether the sprinkler was connected first.
The branch was a plain `Pipe.Create` pipe, which is the same element RirKit `Add Pipe` creates at API level.

Raw (abridged; every OK row shows the same thing):
```
dia=12.7 appendTee          : EX InvalidOperationException: Failed to insert takeoff.   (also 15, 25; with/without sprinkler)
dia=12.7 appendTee+regen    : OK Branch Connection - Threaded - Generic branchUnsplit=True pipes=2
dia=12.7 insert0Tap(+regen) : OK ... branchUnsplit=True pipes=2
dia=15   appendTee+regen / insert0Tap : OK branchUnsplit=True pipes=2
dia=25   appendTee+regen / insert0Tap : OK branchUnsplit=True pipes=2
(all OK rows identical with connectSpr=True, i.e. after ConnectTo/NewTransitionFitting to the sprinkler)
```
**GO:** `NewTakeoffFitting` keeps the branch's ElementId and endpoints, and the pipe count stays 2 (branch + drop).
**Adjust:**
1. `Baja Sch 40 - Sprinkler (ulir)` has **no tap rule**. Its only Junction rule is `M_Tee - Generic`, so
   `NewTakeoffFitting` throws `"No routing preference for takeoff set for this PipeType"`.
2. Adding a Junction rule with the tap family (`Branch Connection - Threaded - Generic`, SpudPerpendicular) is
   enough. `PreferredJunctionType` can stay `Tee`, so the Tee behaviour of Add Pipe is unchanged.
3. **`doc.Regenerate()` after `AddRule` is mandatory.** Without it the call fails with `"Failed to insert takeoff."`
   at every size.

## Item 4: connector classification vs system classification

Snippet S4: the sprinkler, plus `M_Lavatory - Rectangular` and `M_Water Closet - Flush Valve - Floor Mounted`,
loaded with `LoadFamily` inside the SubTransaction from
`D:\Library\Revit\Families\MEP Plumbing Kebakaran\OOTB Revit 2026\Plumbing\MEP\Fixtures\` and rolled back
(families stay 1670). Snippet S3b dumps the enum ints.

Raw:
```
Sprinkler - Pendent:1/2" Pendent
  C1 Piping Round pst=FireProtectWet(23) Ø12.7  org=(0,0,10) dirZ=(0,0,1) flow=In
M_Lavatory - Rectangular:380x380 Public   (WorkPlaneBased; placed on level, point Z ignored)
  C3 Piping pst=Sanitary(16)          Ø32  dirZ=(0,-1,0) flow=Out
  C2 Piping pst=DomesticHotWater(19)  Ø25  dirZ=(0,0,-1) flow=In
  C1 Piping pst=DomesticColdWater(20) Ø25  dirZ=(0,0,-1) flow=In
M_Water Closet - Flush Valve - Floor Mounted:Private >6.1 Lpf
  C2 Piping pst=Sanitary(16)          Ø100 dirZ=(0,0,-1) flow=Out
  C1 Piping pst=DomesticColdWater(20) Ø25  dirZ=(0,1,0)  flow=In
repit systems: Sprinkler=FireProtectWet, Clean Water=DomesticColdWater, Domestic Cold Water=DomesticColdWater,
  Sanitary Limbah Cair=Sanitary, Domestic Hot Water=DomesticHotWater (also Rain/Dirty Water=DomesticColdWater,
  Water Tank Pipe/Hidran=FireProtectWet, Gas Pipe=OtherPipe)
enum ints (PipeSystemType == MEPSystemClassification): FireProtectWet 23, FireProtectDry 24, FireProtectPreaction 25,
  FireProtectOther 26, DomesticColdWater 20, DomesticHotWater 19, Sanitary 16, Vent 17, OtherPipe 22,
  SupplyHydronic 7, ReturnHydronic 8
```
**GO:** `Connector.PipeSystemType` and `PipingSystemType.SystemClassification` have the same names and the same
integer values for every piping class, so the code can compare them as `(int)` or by name.
Note: in a C# snippet, `PipeSystemType` must be written as `Autodesk.Revit.DB.Plumbing.PipeSystemType`
(the bare name is ambiguous or inaccessible). The connector direction is `CoordinateSystem.BasisZ`, and it points
**out of** the fixture (sprinkler +Z up to the branch, lavatory supplies -Z down).

## Implications for Task 3

Exact API sequence that worked (internal feet, inside the component's transaction):

1. **Read the fixture connectors:** `fi.MEPModel.ConnectorManager.Connectors`, filtered to `Domain == DomainPiping`
   and not `IsConnected`. Read `c.Origin`, `c.CoordinateSystem.BasisZ` (the drop direction), `c.Radius*2` (the drop
   diameter) and `c.PipeSystemType`.
2. **Pick a branch:** use only candidates whose
   `((PipingSystemType)doc.GetElement(pipe.get_Parameter(RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId())).SystemClassification`
   has the same `(int)` value as `c.PipeSystemType`.
3. **Create the drop:** `Pipe.Create(doc, branchSysTypeId, pipeTypeId, levelId, c.Origin, end)`, then set
   `RBS_PIPE_DIAMETER_PARAM`, then `doc.Regenerate()`. A 12.7 mm diameter was accepted as written.
4. **Connect drop ↔ fixture:**
   - same size (`|r_pipe - r_conn| < ~1e-6 ft`): `dropStartConnector.ConnectTo(fixtureConnector)`
   - different size: `doc.Create.NewTransitionFitting(dropStartConnector, fixtureConnector)`. **Do not** use
     `ConnectTo` here, because it connects silently with no fitting. The drop is trimmed by the transition length.
     After this, fetch connectors again and do not cache them.
5. **Tap onto the branch:** `doc.Create.NewTakeoffFitting(armoverOrDropEndConnector, branchPipe)`, with the end
   connector on the branch centreline. The branch keeps its id and geometry, so RirKit tracking is safe.
   Precondition: the branch pipe type's `RoutingPreferenceManager` must have a Junction rule whose part is a
   tap/spud family. If none is present:
   - fail that fixture with a detail line ("pipe type has no tap rule"), **or**
   - append the rule (`AddRule(Junctions, new RoutingPreferenceRule(tapSymbolId, ...))`, keep `PreferredJunctionType`)
     and then call **`doc.Regenerate()`** before `NewTakeoffFitting`.
     This changes the user's pipe type, so the controller or user has to decide.
   Tap family search: FamilySymbols in `OST_PipeFitting` whose `FAMILY_CONTENT_PART_TYPE` is
   `TapPerpendicular/TapAdjustable/SpudPerpendicular/SpudAdjustable` (repit: `Branch Connection - Threaded/Welded - Generic`).
6. **System merge** (the drop's system takes the branch's system) cannot be seen before commit. Do not assert it
   inside the solve; check it in the end-to-end run after commit.
7. **Lavatory and WC CW connectors are not vertical drops in every case.** The WC CW points +Y (horizontal) and the
   lavatory drain points -Y. "Straight run along `BasisZ`" therefore covers horizontal stubs too; the route code must
   not assume ±Z.
