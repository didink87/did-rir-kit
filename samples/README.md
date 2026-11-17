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
