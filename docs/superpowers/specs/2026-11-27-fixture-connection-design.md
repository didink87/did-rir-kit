# Add Fixture Connection — design (short)

Date 2026-11-27. Status: approach A chosen by user ("A saja").

## Intent
User models sprinkler networks (and later plumbing) with RirKit pipes in Rhino.Inside.Revit.
Heads are placed with RIR `Add Component (Location)`. Today the user must draw every drop by hand
and still click **Connect Into** in Revit per head. Hundreds of heads make that the bottleneck.
New GH component does what Revit's Connect Into does: from each fixture connector, route a short
pipe to the nearest suitable branch pipe and connect both ends.

## Goals
- One component for any family with pipe connectors: Sprinklers, Plumbing Fixtures, Mechanical
  Equipment, Pipe Accessories (user question: "same system as plumbing fixture?" → yes, same).
- Connector ↔ pipe pairing by **system classification** (sprinkler → Fire Protection, lavatory CW
  connector → Domestic Cold Water pipe, HW → Domestic Hot Water, drain → Sanitary).
- Route = straight run out of the connector along its direction (drop/rise), then a horizontal
  armover perpendicular to the branch, ending in a **tap** on the branch (branch is not split, so
  RirKit `Add Pipe` tracking stays intact). If the branch is directly in line, a single pipe.
- Drop diameter = fixture connector size; armover diameter = input (default = connector size).
  Reducers/elbows come from the pipe type's routing preferences via existing `PipeJoiner`.
- Re-solve with unchanged inputs keeps elements (same RIR tracking pattern as other RirKit comps).
- Output pipes, fittings, one detail line per fixture (what connected, what failed and why).

## Non-goals (v1)
- Slope on sanitary armover (flat; detail warns "check slope").
- Wye/45° branch for drains (tap is 90° only, known RirKit limit).
- Moving or rotating the fixture; choosing a branch outside `Max Distance`.
- Placing heads (RIR `Add Component (Location)` does that).

## Anti-goals
- Never split or modify the branch pipe geometry.
- Never connect to a pipe of another system classification.
- A failed fixture must not stop the others (RuntimeException per item, like other comps).

## Approaches
- **A (picked): component routes the last pipe itself** (Connect Into behaviour). Scales to hundreds
  of heads; route shape is decided by the component.
- B: user draws drops in Rhino; component only connects coincident ends. More control, too much
  drawing for large grids.
- Revit `Connect Into` via API: no public API exists, so not possible.

## Decided by Claude (user may correct)
- Name "Add Fixture Connection", nick `FixCon`, tab `RI Tools`, panel `MEP`.
- Inputs: Fixture (item), Pipes (list, candidate branches), Pipe Type (opt, default = branch type),
  Diameter (opt, model units), Max Distance (opt, default 2 m in model units), Document (occasional).
- Branch point must lie inside the branch with clearance ≥ branch diameter from both ends; else skip.
- Every fixture iteration owns a fixed set of tracked positions per connector slot (see plan).

## Left to builder
Exact tolerances, icon art, detail wording.
