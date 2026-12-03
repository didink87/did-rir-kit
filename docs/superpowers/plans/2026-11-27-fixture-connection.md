# Add Fixture Connection Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** GH component that routes and connects a short pipe run from each sprinkler / plumbing fixture / equipment connector to the nearest matching branch pipe (Revit "Connect Into" behaviour).

**Architecture:** Pure route geometry in `DID.RirKit.Core` (`FixtureRoute`), Revit work in `DID.RirKit.Revit` (`FixtureConnector`: pick connector, create pipes with `PipeFactory`, join with `PipeJoiner` incl. taps, `ConnectTo` the fixture), thin GH component in `DID.RirKit.GH` using the same tracked-element pattern as `AddCapOpenEnds`.

**Tech Stack:** C# net8.0-windows, Revit 2026 API, Rhino.Inside.Revit 1.35 (`RhinoInside.Revit.GH`), xUnit (Core), LiveRunner via Revit MCP (Revit layer).

**Spec:** `docs/superpowers/specs/2026-11-27-fixture-connection-design.md`

## Global Constraints
- Branch from `main` as `feat/fixture-connection` (worktree `RirKit-fixture` beside the repo, like `RirKit-duct`).
- Component tab `RI Tools`, panel `MEP`; every length input in Rhino model units (convert with `GeometryEncoder.ToInternalLength` / `GeometryDecoder.ToModelLength`).
- Never create a `Transaction` in component code; live tests never commit (LiveRunner rolls back).
- Never split or move the branch pipe; never connect across system classifications.
- One bad fixture → `RhinoInside.Revit.GH.Exceptions.RuntimeException`, others keep solving.
- Do not call Revit MCP and Rhino MCP in parallel (timeouts).
- Deploy only through `deploy.ps1` with Revit closed (user gate).

## Review Focus
- Connector already connected (re-solve, or user connected by hand) → leave it, report "already connected", no duplicate pipes. Test in Task 3.
- Branch directly above the head (zero armover) → one straight pipe + tap, no elbow. Tests in Task 2 and 3.
- Closest point falls on a branch end / inside fitting clearance → skip that branch, try next, report if none. Test in Task 2.
- Lavatory with CW + HW + sanitary connectors and only a CW pipe given → connect CW only, report the other two as "no matching pipe". Test in Task 3.
- Unit mismatch: Max Distance / Diameter given in model cm, route computed in feet. Test in Task 4 e2e (50 mm written as `5`).

---

### Task 1: Live spike (Revit API assumptions)

**Files:**
- Create: `tests/live/fixture-spike.md`

Prove with throwaway `send_code_to_revit` snippets in Project1 (roll back, no save):
1. `Connector.ConnectTo` between a new pipe end and a sprinkler `M_Sprinkler - Pendent` connector of the same size → `IsConnected` true, pipe system becomes the branch's system after tap.
2. Same with pipe 25 mm vs connector 15 mm → does `ConnectTo` succeed? If not, does `doc.Create.NewTransitionFitting(pipeEnd, fixtureConnector)` work? Record which.
3. `NewTakeoffFitting(armoverEnd, branchPipe)` on a pipe created by RirKit `Add Pipe` leaves the branch un-split (same ElementId, same endpoints).
4. Connector classification values seen on `M_Sprinkler`, `M_Lavatory`, `M_Water Closet - Flush Valve` (`Connector.PipeSystemType`) vs `PipingSystemType.SystemClassification` of branch systems in repit (`Sprinkler`, `Clean Water`, `Sanitary Limbah Cair`).

- [ ] Step 1: run the four snippets, paste results into `fixture-spike.md` with a GO/adjust line per item.
- [ ] Step 2: if item 2 needs a transition, note it; Task 3 uses that branch. Commit `docs: fixture connection spike`.

### Task 2: Core route geometry

**Files:**
- Create: `src/DID.RirKit.Core/FixtureRoute.cs`
- Test: `tests/DID.RirKit.Core.Tests/FixtureRouteTests.cs`

**Interfaces:**
- Produces:
  - `public readonly record struct BranchCandidate(int Index, Vec3 A, Vec3 B, double Diameter);`
  - `public sealed record RoutePlan(int BranchIndex, Vec3 Start, Vec3 Knee, Vec3 Tap, bool Straight, double Length);` (`Straight` = knee ≈ tap, one pipe)
  - `public static class FixtureRoute { public static RoutePlan? Plan(Vec3 origin, Vec3 direction, IReadOnlyList<BranchCandidate> branches, double maxDistance, double tolerance, out string reason); }`

Algorithm: for each branch, closest points between ray `origin + t·direction (t>0)` and segment AB. Knee = point on ray, Tap = point on AB. Reject when: AB ∥ direction (|dot| > cos 1°); t ≤ tolerance (branch behind or at connector); Tap closer than `Diameter` to A or B; `|Knee−Tap| > maxDistance`. Pick smallest `t + |Knee−Tap|`. `Straight` when `|Knee−Tap| ≤ tolerance`. `reason` explains the last rejection when null.

- [ ] Step 1: write tests (units arbitrary, tol 0.01):
  - `DropThenArmover`: origin (0,0,0) dir (0,0,1), branch (−5,2,3)–(5,2,3) d 0.1 → Knee (0,0,3), Tap (0,2,3), Straight false, Length 5.
  - `BranchDirectlyAbove_IsStraight`: branch (−5,0,3)–(5,0,3) → Straight true, Knee == Tap == (0,0,3).
  - `BranchBehind_Rejected`: branch at z = −3 → null, reason contains "behind".
  - `TapNearEnd_TriesNext`: branch0 (0,2,3)–(5,2,3) (tap at A), branch1 (−5,4,3)–(5,4,3) → BranchIndex 1.
  - `TooFar_Rejected`: maxDistance 1, branch at y=2 → null, reason contains "Max Distance".
  - `Parallel_Rejected`: vertical branch (0,2,0)–(0,2,9) → null.
  - `PicksShortest`: two valid branches y=2 and y=1 → BranchIndex of y=1.
- [ ] Step 2: `dotnet test tests/DID.RirKit.Core.Tests --filter FixtureRoute` → FAIL (type missing).
- [ ] Step 3: implement `FixtureRoute.Plan`.
- [ ] Step 4: run again → PASS; full Core suite still green.
- [ ] Step 5: commit `feat(core): fixture route planning`.

### Task 3: Revit layer — FixtureConnector

**Files:**
- Create: `src/DID.RirKit.Revit/FixtureConnector.cs`
- Test: `tests/DID.RirKit.LiveTests/FixtureConnectorTests.cs`

**Interfaces:**
- Consumes: `FixtureRoute.Plan`, `PipeFactory.Create/Update(PipeSpec)`, `PipeJoiner.CollectEnds/CollectBodies/Join`, `JointClassifier.Classify(ends, tol, ang, bodies)`, `MepSize.SystemKey`.
- Produces:
  - `public sealed record FixtureSlot(Pipe? Drop, Pipe? Arm, FamilyInstance? Elbow, FamilyInstance? Tap);`
  - `public sealed record FixtureResult(IReadOnlyList<FixtureSlot> Slots, IReadOnlyList<string> Details);`
  - `public static class FixtureConnector { public const int MaxConnectors = 4; public static FixtureResult Connect(Document doc, FamilyInstance fixture, IReadOnlyList<Pipe> branches, ElementId? pipeTypeId, double? armDiameterFeet, double maxDistanceFeet, IReadOnlyList<FixtureSlot?> previous); }`

Rules: slots follow the fixture's piping connectors ordered by `Connector.Id` (max 4; more → detail "only first 4"). Per connector: already `IsConnected` → keep previous slot elements as-is, detail "already connected". Candidate branches = those whose `PipingSystemType.SystemClassification` equals the connector's classification (`Connector.PipeSystemType`); none → "no matching pipe (<classification>)". Drop diameter = connector radius×2; arm = `armDiameterFeet ?? drop`; system/level from chosen branch; pipe type = `pipeTypeId ?? branch type`. Update previous pipes via `PipeFactory.Update` when present, else `Create`. Join `[drop, arm]` + branch body with taps on; `ConnectTo` drop start ↔ fixture connector (or transition per Task 1). Sanitary classification → detail "flat armover, check slope".

- [ ] Step 1: live tests (fixture: 100 mm `Sprinkler` branch at z 3000 mm along X, sprinkler pendent at (2000, 600, 2700)):
  - `Fixture_Sprinkler_ConnectsWithTap`: 1 slot, Drop+Arm+Elbow+Tap not null, fixture connector `IsConnected`, branch Id and endpoints unchanged.
  - `Fixture_Rerun_KeepsIds`: second `Connect` with first result as `previous` → same ElementIds.
  - `Fixture_DirectlyBelow_StraightNoElbow`: head at (2000, 0, 2700) → Arm null, Elbow null.
  - `Fixture_Lavatory_OnlyColdConnected`: `M_Lavatory` + only a Domestic Cold Water pipe → CW slot connected, other details contain "no matching pipe".
  - `Fixture_AlreadyConnected_NoDuplicates`: connect, then call with `previous` = null → pipe count unchanged, detail "already connected".
- [ ] Step 2: `tools\live-test.ps1 -Filter Fixture_` → paste snippet → FAIL.
- [ ] Step 3: implement `FixtureConnector`.
- [ ] Step 4: rerun → all PASS; `-Filter Joiner` regressions PASS; no element trace after rollback.
- [ ] Step 5: commit `feat(revit): fixture connector`.

### Task 4: GH component + deploy + e2e

**Files:**
- Create: `src/DID.RirKit.GH/Components/AddFixtureConnection.cs`
- Modify: `src/DID.RirKit.GH/Icons` (add `FixtureConnection` icon, same style as `Pipe`)
- Create: `tests/live/gh-e2e-fixture.md`

**Interfaces:**
- Consumes: `FixtureConnector.Connect`, `FixtureConnector.MaxConnectors`.
- Produces: component `Add Fixture Connection` / `FixCon`, new GUID. Inputs: `Document` (DOC, occasional), `Fixture` (F, item, same element param type as `AddCapOpenEnds` `Pipes`; accept `FamilyInstance` with `MEPModel` connectors), `Pipes` (P, list), `Pipe Type` (PT, opt), `Diameter` (D, opt), `Max Distance` (MD, opt, default 2 m → model units). Outputs: `Pipes` (P, list), `Fittings` (C, list), `Detail` (D, list text).

Tracking: per iteration read/write exactly `MaxConnectors × 4` tracked positions in fixed order (drop, arm, elbow, tap per slot) under output names, like `AddCapOpenEnds`; null slots written as null so positions never shift.

- [ ] Step 1: implement component; `Message` = "n connected / m failed".
- [ ] Step 2: build Release; user gate: close Revit → `deploy.ps1` → open Revit + RIR + GH.
- [ ] Step 3: e2e in Project1, record in `gh-e2e-fixture.md`: 2 branches (Add Pipe, system Sprinkler, `Baja Sch 40 - Sprinkler (ulir)`, D `5`), 6 heads via `Add Component (Location)` → 6 connected; move one head in Rhino → that run updates, others keep Ids; re-solve unchanged → no change; Tab-select shows one connected system.
- [ ] Step 4: commit `feat(gh): Add Fixture Connection`.

### Task 5: Docs + merge
- Modify: `README.md` (component table), `docs/PRINSIP-RIR.md` (findings from Task 1).
- [ ] Step 1: write docs; Step 2: final whole-branch review; Step 3: ask user before merge to `main` and push to `didink87/did-rir-kit`.
