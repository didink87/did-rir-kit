# Sample pipe network

`make-sample-network.py` draws a small test network in Rhino so you can try *Split Pipe Curves*, *Add Pipe*, *Add Pipe Connection* and *Add Cap Open Ends* without drawing anything yourself.

## What it creates

Five curves on layer `MEP::Pipes` (created if missing), at Z = 300 cm. Each curve carries User Text:

| Key | Value |
| --- | --- |
| `System Type` | `Domestic Cold Water` |
| `Pipe Type` | `Default` |
| `Diameter` | `5` in a centimetre document (5 cm = 50 mm); the script scales it to the document's model units |

Curves (named `rirkit-sample-<name>`): `main` (a polyline with one turn), `branch-1`, `branch-2` (turns and drops), `cross-up` and `cross-down`.
Running the script again replaces the previous sample objects (only those named `rirkit-sample-*`).

Edit `SYSTEM_TYPE`, `PIPE_TYPE` and `DIAMETER_CM` at the top of the script to match the types in your Revit project. The names must exist in the project (`Domestic Cold Water` and `Default` exist in a typical template).

## Run it

In Rhino 8: open *ScriptEditor* (command `ScriptEditor`), load `samples/make-sample-network.py` and run it. It prints `5 sample curves on MEP::Pipes, Diameter = 5 (model units)`.

## Wire the definition

1. **Query Model Objects**: filter Layer = `MEP::Pipes`.
2. **User Text** on those objects with keys `System Type`, `Pipe Type`, `Diameter`.
3. **List Item** (indices 0, 1, 2) to get one value of each. Convert `Diameter` to a number (for example with a **Number** parameter set to convert text).
4. **Query Types**: Piping Systems (name from `System Type`) and Pipes (name from `Pipe Type`).
5. **Split Pipe Curves** from the object curves. One branch per input curve.
6. **Add Pipe**: Curve = result of step 5; System Type, Pipe Type and Diameter from steps 3 and 4. Each curve's attributes must match its branch, so keep them as one branch per curve.
7. **Add Pipe Connection**: Pipes = output of Add Pipe (no Flatten needed).
8. **Add Cap Open Ends**: Pipes = output of Add Pipe.

## Expected result

- 10 segments, so 10 pipes (`Add Pipe` message `10 pipes`).
- `Add Pipe Connection` message `Elbow 2, Tee 2, Cross 1`: 2 elbows, 2 tees, 1 cross and 6 open ends.
- Recompute the definition (Ctrl+F5 or Solve): no ElementId changes.
- `Add Cap Open Ends` puts a cap on each of the 6 open ends.

The pipe type needs routing rules for Elbow, Junction, Cross, Transition and Cap, otherwise the matching joint gets a warning instead of a fitting (see the main README).

# Sample duct network (all joint kinds)

This is the network used by the Grasshopper end-to-end run `tests/live/gh-e2e-duct.md` (there is no script for it yet: draw the curves in Rhino, or build them in a Grasshopper document). Coordinates are mm (divide by 10 in a centimetre document), `Z = 3000` unless a third coordinate is given.

**Rectangular ducts** (duct type `Default` Rectangular). Wire into `Split Pipe Curves` with `Split At Touch = false`, then `Add Duct` (Width x Height):

| Duct | From | To | Size | Joint it makes |
| --- | --- | --- | --- | --- |
| R1 | (0, 0) | (4000, 0) | 600 x 300 | Transition to R2 |
| R2 | (4000, 0) | (8000, 0) | 400 x 300 | |
| R3 | (8000, 0) | (8000, 3000) | 400 x 300 | Elbow with R2 |
| R4 | (8000, 3000, 3000) | (8000, 3000, 4500) | 400 x 300 | Elbow (riser) with R3 |
| R5 | (0, 0, 3000) | (-3000, 0, 3750) | 600 x 300 | Elbow (flat to sloped) with R1 |
| R6 | (2000, 0) | (2000, 2500) | 300 x 300 | Tap (90 degrees) on the body of R1 |
| R7 | (6000, 0) | (7500, 1500) | 300 x 300 | Tap (45 degrees) on the body of R2 |

**Round ducts** (a duct type whose Junction rule is a tee, for example a duplicate of `Default` Round with the `Round Tee` family as Junction rule; the end-to-end run used `DID Test Round Tee`). Diameter D in mm:

| Duct | From | To | D | Joint it makes |
| --- | --- | --- | --- | --- |
| A | (0, 8000) | (3000, 8000) | 400 | Tee (A, B, C) |
| B | (3000, 8000) | (6000, 8000) | 400 | |
| C | (3000, 8000) | (3000, 11000) | 250 | |
| D | (6000, 8000) | (8000, 10000) | 300 | Wye (B, D, E) |
| E | (6000, 8000) | (8000, 6000) | 300 | |
| H1 | (0, 14000) | (3000, 14000) | 400 | Lateral (H1, H2, H3) |
| H2 | (3000, 14000) | (6000, 14000) | 400 | |
| H3 | (3000, 14000) | (5000, 16000) | 250 | |
| K1 | (0, 20000) | (3000, 20000) | 300 | Cross (K1..K4) |
| K2 | (3000, 20000) | (6000, 20000) | 300 | |
| K3 | (3000, 17000) | (3000, 20000) | 300 | |
| K4 | (3000, 20000) | (3000, 23000) | 300 | |
| U1 | (0, 26000) | (3000, 26000) | 300 | Union |
| U2 | (3000, 26000) | (6000, 26000) | 300 | |
| T1 | (0, 30000) | (3000, 30000) | 300 | Transition Round to Rect with T2 |
| T2 (Rect) | (3000, 30000) | (6000, 30000) | 400 x 300 | |

Round curves go through their own `Split Pipe Curves` (`Split At Touch = false`) and `Add Duct`; both `Add Duct` outputs go into one `Add Duct Connection` (`Taps = true`).

## Expected result

- 23 ducts (8 rectangular including T2, 15 round).
- `Add Duct Connection` message `Elbow 3, Tee 1, Lateral 1, Wye 1, Tap 2, Cross 1, Transition 2, Union 1`: 12 fittings, no `failed:` in Details, 27 duct ends connected and 19 open ends.
- One Warning per metric size (imperial duct size table): 600, 400, 300 mm and D400, D250, D300.
- Recompute: no ElementId changes, Details `· kept`.
- `Add Cap Open Ends` on both `Add Duct` outputs: 19 caps (5 rectangular, 14 round). The rectangular cap family may give `Cap · size not matched`.
- Widening R1 and R2 to 800 mm makes their joint a rectangular union (`· direct`). The very first solve after that can show `Unsupported ... mixed piping systems` once; recompute heals it (see the main README).
