# DID Stairs for Rhino.Inside.Revit - Design

Date: 2026-11-30. Status: scope answered by the user, plan written; this document is the design the plan implements.
Source video: `D:\Library\AI\Plugin Rhino\RHINO INSIDE UPDATE 2.1\Tangga\SaveClip.App_AQNI6m3N0vU2JtVwk0F2ISObhynOyG1mgLqzSYVwJz9076K9Imtz05MJHRW6Pixfpmk8exWeRxKfcwgC2QgfDKa-z4DAbhXL2BAoE9Q.mp4` (110 s, "Spiral Stairs and Railings", RIR community, skool.com/rhinoinsiderevit).

## Intent

The user draws stair paths as Rhino curves (straight lines and arcs) and gets **native Revit stairs** (`Stairs` by component: `StairsRun`, `StairsLanding`) plus native railings, driven from Grasshopper inside Rhino.Inside.Revit. Changing the curves, levels, width or type updates the same Revit stair in place. The immediate use is the Jembatan stairs (straight - landing - straight) and curved/spiral stairs like the video.

## What the video does (analysis)

| Video node | Role | Inputs / outputs shown |
| --- | --- | --- |
| Construct Point + Arc + Degrees slider (355) -> Radians -> Construct Domain | Arc in Rhino: centre, radius 1000, sweep up to 355 degrees | plain Grasshopper |
| Query Levels (names L1, L2) -> Dispatch | picks base and top level, `List A` = base, `List B` = top | RIR + native GH |
| Query Types (Family `Assembled Stair`, Type `190mm max riser 250mm going`) | stair type | RIR |
| **Add Stairs (Runs)** | creates the stair | in: `Runs`, `Base Level`, `Top Level`, `Type`, `Width` (1000). out: `Stairs`, `Runs`, `Landings` |
| Query Types (Family `Railing`, Type `900mm`) | railing type | RIR |
| **Add Stairs Railing** | railings on both sides, automatic | in: `Stairs`, `Type`, `Position`. out: `Railings` |
| Behaviour | radius 1000 -> 1161 -> 1250: stair and railings update in place in Revit | parametric, tracked |

Only the two bold components are new. Query Levels/Types, Dispatch and curve construction already exist.

## Findings that shape the design

1. RIR 1.35.9540 (installed) and upstream `1.x` contain **no stair components** (only `Add Railing`, which is always flat). The video components come from a closed community pack. We build clean-room from the video's behaviour and the public Revit API, as for the pipe kit. Description texts, icons and code are our own.
2. Revit builds by-component stairs only inside a `StairsEditScope`, with transactions inside it. RIR's `TransactionalChainComponent` keeps one transaction chain open during a solve, and an edit scope may refuse to start while a transaction is open. RIR's own `EditScope` class is a UI scope and does not help. How to run the scope from a solve is therefore **unknown and is the first task (a spike with a go/no-go gate)**.
3. The Revit MCP `send_code_to_revit` template is already inside a transaction (PRINSIP 3.6), so stair live tests cannot run through the existing `LiveRunner` unchanged; a no-transaction runner is part of the spike.
4. Track and idempotency rules from `docs/PRINSIP-RIR.md` apply: positional tracking (section 4), a rebuilt stair may delete railings hosted on it (6b), ids must stay stable on recompute (checklist).
5. Never test on `repit.rvt`; use `Project1` (memory `rir-tracking-shrink-deletes`).

## Goals

- `DID Stairs (Runs) RIR`: inputs and outputs named exactly like the video (`Runs`, `Base Level`, `Top Level`, `Type`, `Width`; `Stairs`, `Runs`, `Landings`), plus optional extras below.
- Runs are Rhino **lines and arcs** (straight and curved stairs, up to a 355 degree arc as in the video).
- **Landings are automatic** where two runs meet, and **at chosen steps**: an optional list of step numbers cuts a run in two and inserts a landing there.
- `DID Stairs Railing RIR`: inputs `Stairs`, `Type`, `Position`; output `Railings`; both sides, automatic.
- Final result is a **native Revit stair and railing**. No DirectShape anywhere in this feature.
- Recompute without input change keeps every ElementId; changed input updates the same stair when possible.

## Non-goals and anti-goals

- Not in v1: sketched free-form runs (`CreateSketchedRun` from arbitrary boundaries), monolithic/precast stair types, ramps, supports/stringers editing, multistory stairs, spline/polyline free curves (a polyline is split into its line/arc segments only if it is already made of lines and arcs).
- Anti-goal: a stair that looks right but is a DirectShape/generic model, or a component that silently deletes user railings or other stairs (see `rir-tracking-shrink-deletes`).
- Anti-goal: hanging or crashing Revit. A failed build must roll back and report on the component, never leave half a stair.

## Decisions (how it is built - our calls, not the user's)

- Home: existing RirKit repo, new worktree `RirKit-stairs`, branch `feat/stairs` from `main` 0781bbe. Tab `DID`, panel `Arsitektur` (same as Sloped Railing). Names: `DID Stairs (Runs) RIR` (nickname `Stairs`), `DID Stairs Railing RIR` (nickname `S-Rail`).
- Layers as in the kit: pure maths in `DID.RirKit.Core` (unit tests), Revit operations in `DID.RirKit.Revit` (live tests), thin components in `DID.RirKit.GH`.
- Extra optional inputs on Add Stairs (Runs): `Landing After Step` (integers, riser number counted from the bottom of the whole stair; the run is cut after that riser), `Landing Depth` (Rhino units; empty = `Width`), `Justification` (Left/Center/Right; empty = Center). Automatic landing between consecutive input curves needs no extra input.
- Riser count comes from Revit's rule for the type (level height divided by the type's maximum riser, rounded up); tread depth from the type's minimum tread. The kit computes the distribution of risers over runs itself in Core so it can be tested, then checks it against what Revit reports.
- Arc runs: arc segments are made with the spiral/curved run API if the spike confirms it, else sketched runs from the same arc (fallback chosen by the spike).
- Tracking: `Stairs` output is a normal RIR tracked output. Runs and Landings are children of the stair and are output without tracking. Railings: one tracked slot list per stair, or Extensible-Storage-signature fallback, decided in the railing task.
- Signature in Extensible Storage on the stair (like `DID_RirKit_PipeSource`): skip rebuild when unchanged.
- Execution model: all tasks run on Sonnet 5.5; Task 1 is a go/no-go gate and Tasks 6, 8, 10 are flagged high-risk with a stop-and-report rule.

## Left to the builder

Exact Revit API overloads (the plan lists them as unverified until the spike), icons, message wording, extra safety checks. Everything uncertain is written as a fallback in the plan.

## Acceptance

Live in `Project1`: line stair, arc stair (355 degrees and a smaller arc), straight-landing-straight stair, landing at a given step, railings on both sides, move/resize/recompute keeps ids, emptied input deletes the stair, and the existing `regress-v1` set still passes.
