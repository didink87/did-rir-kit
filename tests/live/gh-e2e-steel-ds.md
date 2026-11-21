# GH end-to-end test: steel as DirectShape

Date: 2026-11-21. Revit 2026.3 (Project1, new project), Rhino 8 inside Revit (cm, tolerance 0.016 cm), RIR 1.35.
Installed build: deploy 2026-11-21 12:04 = commit 940629d. Method: in-memory `GH_Document` + `EnqueueIdlingAction`
(see `gh-e2e.md`); Revit MCP and Rhino MCP called one after the other.

Before the GH run: spike in Revit (rollback): `DirectShape.IsValidCategoryId` true for StructConnectionPlates,
Bolts, Anchors, StructConnections, GenericModel; `Pinned = true` accepted; `SolidOptions` material lands on faces;
`DirectShapeType.Create` + `SetTypeId` + `SetShape` keep the geometry (read after `doc.Regenerate()`).
Live suite: `SteelDs_` 11/11, all live tests 130/130, 0 elements left.

## Results

| Step | Result | Evidence |
| --- | --- | --- |
| 0 loaded | PASS | 3 GUIDs under DID/Struktur, LoadingExceptions 0 |
| 1 plate 30×20 cm, 4 holes Ø18 | PASS | DS 3079409, category Plates, type `DID PL 10`, pinned, dZ 10 mm, volume 589.82 cm³ (= 600 − 4·π·0.9²·1) |
| 1b recompute | PASS | id stays 3079409 |
| 2 thickness 10→20→10 mm | PASS | id stays, type `DID PL 20`, dZ 20 mm, then `DID PL 10` |
| 3/4 second plate 12 mm on top + 4 bolts through both | PASS | bolts 3079414…418 `DID Bolt M16`, Z −17.6…32 mm (head 22+0.625·16, nut 0−0.8·16, end −0.3·16) |
| 5 base plate 20 mm + 4 anchors | PASS | 3079420…424 `DID Anchor M20 L400`, Z −400…48 mm (rod 400 below the bottom face, top 20+1.4·20) |
| 4b recompute 11 elements | PASS | 11 identical ElementIds |
| 6 Boundary of plate 1 emptied | PASS | plate 1 deleted ("Boundary failed to collect data"); bolts updated in place (same ids), now through plate 2 only (Z −7.6…32) |
| 9 one anchor point outside the plate | PASS | item error "The fastener point is outside the first plate's boundary.", the other 4 anchors kept |
| 7 bolt unpinned + recompute | PASS | bolt 3079414 left alone, RIR warning "…not updated because are unpinned" |
| 8 plate 2 deleted by hand + recompute | PASS | new plate 3079425 `DID PL 12`; bolts keep their ids |
| 10 schedule | FAIL → fixed by writing the size into Comments | Count per category correct, but Structural Connection schedules have no Family and Type / Type Name field, and the steel fields (`STEEL_ELEM_PLATE_*`) are null on DirectShape. Only Comments and Mark are writable and schedulable |
| cleanup | PASS | all inputs emptied, solved, document disposed: 0 DirectShapes left |

No hang or crash during the whole run (compare the Advance Steel attempt of 2026-11-18).

## Behavior worth knowing

- A host in `Connect` that is empty or deleted is skipped; the bolt is rebuilt through the remaining plates.
- The bolt signature does not contain the host ElementId: a plate recreated with the same geometry keeps the bolts.

Note: `regress-v1.gh` (Task 5 step 2) was not re-run in GH; the shared code was not changed, and the full live suite (131/131) covered pipe/duct/floor/railing.
