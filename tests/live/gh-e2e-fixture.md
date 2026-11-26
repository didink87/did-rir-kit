# GH end-to-end test: Add Fixture Connection (Task 4)

Date: _(fill in)_. Revit 2026 (live doc `Project1`, cm), Rhino 8 inside Revit, Rhino.Inside.Revit 1.35.9540.
Installed build: HEAD _(fill in)_ (`DID.RirKit.gha` _(timestamp)_, deployed with `deploy.ps1` while Revit was closed, Revit restarted).
Run method: GH document built by code and solved through RIR's `EnqueueIdlingAction` (see `gh-e2e.md`), or by hand on the canvas.
Lengths are cm in Rhino (50 mm is typed as `5`).

Prerequisite: pipe type `Baja Sch 40 - Sprinkler (ulir)` has a tap rule (Branch Connection) under Junctions in
Routing Preferences. Without it every connector fails with "has no tap: add a Branch Connection/tap family ...".

## Checklist

- [ ] **0 loaded**: `Add Fixture Connection` (`FixCon`) appears in RI Tools / MEP with its icon; `LoadingExceptions` = 0.
- [ ] **1 branches**: 2 straight curves (horizontal, same Z, a few metres apart) → `Add Pipe`, System Type `Sprinkler`,
      Pipe Type `Baja Sch 40 - Sprinkler (ulir)`, Diameter `5`. 2 pipes made.
- [ ] **2 heads**: 6 points below the branches (within 2 m) → RIR `Add Component (Location)` with a pendent sprinkler type
      (`Sprinkler - Pendent` / `M_Sprinkler - Pendent`). 6 heads made.
- [ ] **3 connect**: heads → `Fixture`, both Add Pipe outputs → `Pipes` (flattened). Message `6 connected / 0 failed`;
      every Detail line `connector N (FireProtect...): connected to pipe <id> · ...`; no Warning other than size warnings.
      Record pipe / fitting ids (Pipes and Fittings outputs). Revit: each head connector `IsConnected`, branch ids and end points unchanged.
- [ ] **4 move one head** in Rhino (move its point): only that head's drop/arm/elbow/tap update (same ids or rebuilt for that
      head only); the other 5 heads keep all their pipe and fitting ids. Message still `6 connected / 0 failed`.
- [ ] **5 re-solve unchanged** (Recompute twice): no element changes, all ids identical, Details show `kept` joints.
- [ ] **6 Tab-select** in Revit on one branch: the selection walks through both branches, all drops, taps and heads as one
      connected system.
- [ ] **7 cleanup** (optional): disconnect `Fixture` → drops, arms, elbows, taps gone in one solve, no orphan fitting left on
      the heads (`FittingChain.DeleteAt(drop, 0)` release), branches and heads untouched. Nothing saved.

## Results

| Step | Result | Evidence |
| --- | --- | --- |
| 0 loaded | | |
| 1 branches | | |
| 2 heads | | |
| 3 connect | | |
| 4 move one head | | |
| 5 re-solve unchanged | | |
| 6 Tab-select | | |
| 7 cleanup | | |

## Findings

_(fill in)_
