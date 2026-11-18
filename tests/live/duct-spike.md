# Duct spike (2026-11-18, Revit 2026, Project1, Revit MCP, all rolled back)

## Document content
- Duct types: `Default` Rectangular, `Default` Round, `Default` Oval; all PreferredJunctionType = Tee.
  - Rect rules: Elbow `Rectangular Elbow - Radius1`, Junction `M_Rectangular Duct Takeoff1` (a TAP family), Cross `Rectangular Cross1`, Transition `Rectangular Length Eccentric Transition - DTL1`, Union none, Cap `Rectangular Endcap - DTL1`.
  - Round rules: Elbow `Round Elbow - Pleated1`, Junction `Rectangular to Round Takeoff with Damper - High Efficiency1` (TAP), Cross `Round Cross - Beveled1`, Transition `Round Transition - DTL1`, Union `Round Union1`, Cap `Round Endcap - DTL1`.
  - Oval: no rules at all.
- Mechanical system types: Supply Air, Return Air, Exhaust Air.
- 153 duct fitting symbols loaded (round tees, laterals, wyes, takeoffs, rect elbows, endcaps...). No rectangular-to-rectangular tee and no rectangular union family exist in the project **or** in `C:\ProgramData\Autodesk\RVT 2026\Libraries` (rect junctions are takeoffs in the Revit library).

## Elevation and slope
| Case | Result |
| --- | --- |
| Duct Rect/Round/Oval, flat Z 2500, flat Z 4000 | Z read back exact; Start/End Offset = Z (level 0) |
| Duct Rect/Round/Oval, sloped Z 2500→3500 over 4000 | Z exact, slope 25 % |
| Elbow flat → sloped (14°) Rect, Round | OK |
| Elbow flat → sloped Oval | FAIL (no rules) |
| Pipe sloped + elbow flat→sloped | OK (`Bend - PVC - Sch 40 - DWV1`) |

## Joints with `Default` types
| Joint | Rect | Round |
| --- | --- | --- |
| Elbow 90, 45, riser (horizontal→vertical) | OK | OK |
| Tee 90 (main split) | FAIL "failed to insert tee" (junction rule is a takeoff) | FAIL (same) |
| Tee lateral 45 | FAIL angle too small/large | FAIL |
| Tap 90 (`NewTakeoffFitting`, main unsplit) | OK `M_Rectangular Duct Takeoff` TapAdjustable | OK TapPerpendicular |
| Tap 45 | OK | FAIL (family) |
| Wye 120°/Y 45-45 via NewTeeFitting | FAIL | FAIL |
| Cross | OK | OK |
| Transition size | OK | OK |
| Transition Round 300 → Rect 400×300 | OK `Round to Rectangular Transition - Length` | |
| Round tap on Rect main | OK | |
| Union | FAIL (no rule) | OK `Round Union` |
| Cap `PlumbingUtils.PlaceCapOnOpenEnds` | FAIL "neither pipe curve, pipe fitting nor pipe accessory" | FAIL |
| Elbow trims duct | 3000 → 2400 | 3000 → 2100 |
| `ChangeTypeId` Round → Rect | OK, same ElementId | |

## With edited routing rules (duplicated Round type)
- `AddRule(group, rule, index)` works; `AddRule(group, rule)` without index threw. **Wye families (PartType Wye) cannot be added to Junctions** ("The rule cannot be added to the groupType").
- Junction `Round Tee` → Tee 90 OK (PartType Tee). NewTeeFitting picks the first junction rule; angle is not considered.
- `Round Tee - Lateral`, `Round Tee with Transition - Lateral` as only rule: NewTeeFitting FAILS for every branch angle 30–135° → **NewTeeFitting makes only 90° tees**.
- Takeoff families: `Round Takeoff`, `Round Takeoff - Conical` OK at 45°, FAIL at 90°; `Round Takeoff - Shoe` FAIL both; the default `Rectangular to Round Takeoff with Damper` OK at 90°. Tap success depends on the family.
- After NewTeeFitting, `ChangeTypeId` to another tee family keeps all 3 connections.

## Manual placement (NewFamilyInstance + parameters + rotate + move duct ends + ConnectTo)
- `Round Wye` (connectors: main −X, branches ±45° in XY; param `Duct Radius 1`, `Angle 3`): Y 45/45 → 3 connectors connected, PartType Wye.
- `Round Tee - Lateral` (params `Duct Radius 1`, `Duct Radius 3`, `Angle 1`; run along local X, branch on an axis through the insertion point): branch 60° with main along +Y, after 2 rotations (run axis, then about run axis) → 3 connectors connected.
- Endcaps: size via family parameters (`Duct Width`/`Duct Height` rect, `Duct Radius` round), then `ConnectTo` → connected, 600×300 / D400. Setting `Connector.Width/Radius` directly throws.
- Rect union fallback: two same-size collinear rect ducts `ConnectTo` directly → connected.

## Spike 2 (2026-11-18, Revit 2026, Revit MCP, every attempt in a rolled-back SubTransaction)

### 2.1 Manual placement of pipe wye/lateral (NewFamilyInstance + Pipe.Create at connector origins + ConnectTo)
Fitting at (0,0,10 ft); main pipes on c1 (-X) and c2 (+X), branch pipe on c3 (45 deg, dir 0.71,-0.71). `Default` pipe type.
| Family | all 100 mm | main 100 / branch 50 |
| --- | --- | --- |
| `Wye 45 Deg - PVC - Sch 40 - DWV` | 3/3 connectors connected | 3/3 connected |
| `Lateral 45 Deg - Flanged - CS - Class 150` | 3/3 connected | 3/3 connected |
The fitting size is set with `Nominal Radius` (all three connectors move together); `ConnectTo` with a smaller branch pipe is accepted (no reducer). Result: positive.

### 2.2 Parameter probe (instance Double params matching Radius|Diameter|Width|Height|Size|Angle; +10 mm or +5 deg, Regenerate)
Every size parameter changes connectors. GATE CONDITION MET.
| Family | Parameter | Effect on connectors |
| --- | --- | --- |
| `Round Wye` (duct) | `Duct Radius 1` | radius of c1, c2, c3 all together (152.4 -> 162.4); connector origins move out |
| | `Angle 3` | branch directions c2/c3 rotate (45 -> 50 deg half-angle); radii unchanged |
| `Round Tee - Lateral` (duct) | `Duct Radius 1` | run connectors c1 and c2 (304.8 -> 314.8) |
| | `Duct Radius 3` | branch c3 only (254 -> 264) |
| | `Angle 1` | branch c3 direction (45 -> 50 deg) and origins |
| `Round Endcap` | `Duct Radius` | c1 radius (152.4 -> 162.4) |
| `Rectangular Endcap` | `Duct Width` / `Duct Height` | c1 W / H independently |
| `Wye 45 Deg - PVC - Sch 40 - DWV` (pipe) | `Nominal Radius` | all three connectors (15.88 -> 25.88) |
| | `Angle` | branch c3 direction/origin |
| `Lateral 45 Deg - Flanged - CS - Class 150` (pipe) | `Nominal Radius` | all three connectors (12.7 -> 22.7) |
| | `Angle` | branch c3 direction/origin |
Notes: Round Wye has one radius for main and both branches; Round Tee - Lateral has independent run (Radius 1) and branch (Radius 3). Pipe wye/lateral have a single `Nominal Radius` (no reducing branch). Angle params are Double in radians internally (SpecTypeId.Angle).

### 2.3 Pipe taps
Loaded in Project1 already (and loadable from `C:\ProgramData\Autodesk\RVT 2026\Libraries\English\US\Pipe\Fittings\Generic\`): `M_Branch Connection - Threaded - Generic.rfa` and `M_Branch Connection - Welded - Generic.rfa`, both PartType `Spud - Perpendicular` (symbols 771141 / 772026 in Project1, family names `Branch Connection - Threaded|Welded - Generic`). No `TapPerpendicular`, `TapAdjustable` or `SpudAdjustable` pipe family exists in the project or the library (the library has no other Branch/Tap/Spud pipe fittings).
Test: duplicate of `Default` with Junction rules replaced by one rule (the branch connection symbol), `NewTakeoffFitting(branchEndConnector, main)`: 90 deg OK (both families); 45 deg FAIL "Failed to insert takeoff" (both). LIMITATION: pipe tap only at 90 deg. Fixture family for Task 7: `Branch Connection - Welded - Generic` (or Threaded), already loaded.
Project-loaded duct tap families (for reference): TapAdjustable 11, TapPerpendicular 7. Loaded pipe fitting PartTypes: Elbow 23, Tee 27, Spud-Perpendicular 2, Cap 18, Union 13, Multi Port 3, Transition 20, Cross 18, Lateral Tee 1, Wye 6.

### 2.4 NewTakeoffFitting side effects (pipe, 100 mm main, 50 mm branch, 90 deg)
- The branch IS trimmed: 500 mm -> 404.5 mm (Threaded) / 405.3 mm (Welded). The main stays ONE pipe of 2000 mm (not split); pipe count 2.
- Fitting connector 1 connects to the main pipe's `Curve` type connector (main pipe gains a third connector, id 2, ConnectorType.Curve, IsConnected = true; its two End connectors stay unconnected). Fitting connector 2 connects to the branch pipe End connector (plus a Logical PipingSystem reference).

### 2.5 Direct ConnectTo of two collinear pipes/ducts of the same size
Pipes (Default, same dia) and rectangular ducts (400x300): `ConnectTo` gives `IsConnected = true` on both ends, no fitting created (pipe fittings count 0).
