# Regression fixture v1 (build main 8cff39c, 2026-11-18)

Files: `tests/live/regress-v1.gh` (GH document saved with the v1 build: Param Curve x5 + Param Number 5 cm -> Split Pipe Curves -> Add Pipe -> Add Pipe Connection and Add Cap Open Ends, no Document input; Rhino model units cm, curves at Z 300 cm per `samples/make-sample-network.py`).
Revit copy: `C:\Users\LEGION\Documents\RirKit-regress\Project1-regress.rvt` (SaveAs of Project1 with the network present, 2026-11-18; Project1 itself had never been saved, so the live Revit document is now titled Project1-regress; the network was then removed from memory, not re-saved, so the file on disk still holds the 10 pipes, 5 joint fittings and 6 caps).
Solved through a new in-memory `GH_Document` and `EnqueueIdlingAction` (see `gh-e2e.md`). System Type left empty ("System Type not set, using 'Clean Water'" remark). Pipe Type empty (default).

## Component Messages
| Component | Message | Level |
| --- | --- | --- |
| Split Pipe Curves | `5 curves -> 10 segments` | none |
| Add Pipe | `10 pipes` | Remark "System Type not set, using 'Clean Water'." |
| Add Pipe Connection | `Elbow 2, Tee 2, Cross 1` (Connections 11, Details 11) | none |
| Add Cap Open Ends | (empty), Caps output 6 | none |

## ElementIds
- Pipes (10, D 50 mm): 3078581, 3078584, 3078587, 3078590, 3078593, 3078596, 3078599, 3078602, 3078605, 3078608
- Joint fittings: Cross 3078621 (`Cross - PVC - Sch 1`); Tee 3078624, 3078632 (`Tee - PVC - Sch 1`); Bend (Elbow) 3078627, 3078634 (`Bend - PVC - Sch 40 - DWV1`)
- Caps (6, `Cap - PVC - Sch 40 - DWV1`): 3078636, 3078639, 3078641, 3078643, 3078645, 3078647

## Use
Open the .rvt and the .gh with the same build to compare behaviour after the Add Duct changes (new build must still read the old file: Pipes input becomes tree, same result and ids on recompute). Note ids refer to the original Project1 session; after reopening the copy they are the same because the copy was saved with them.
