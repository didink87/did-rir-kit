"""Sample pipe network for the DID RIR Kit end-to-end test (Task 12).

Run in Rhino 8 (ScriptEditor / RunPythonScript, or Rhino MCP run_python). Creates curves on layer
`MEP::Pipes`, each with User Text `System Type`, `Pipe Type` and `Diameter`. Geometry is given in
centimetres and scaled to the document's model units; `Diameter` is written in model units too, so
in a centimetre document it is "5" (= 50 mm).

Expected after Split Pipe Curves -> Add Pipe -> Add Pipe Connection:
    10 segments / pipes
    joints: 2 elbows, 2 tees, 1 cross, 6 open ends   (Add Pipe Connection Message "Elbow 2, Tee 2, Cross 1")
Run it again to replace the previous sample (objects on `MEP::Pipes` named `rirkit-sample-*`).
"""
import Rhino
import Rhino.Geometry as rg

try:
    doc = __rhino_doc__  # Rhino MCP / ScriptEditor
except NameError:
    import scriptcontext
    doc = scriptcontext.doc

SYSTEM_TYPE = "Domestic Cold Water"
PIPE_TYPE = "Default"
DIAMETER_CM = 5.0
Z = 300.0  # cm

scale = Rhino.RhinoMath.UnitScale(Rhino.UnitSystem.Centimeters, doc.ModelUnitSystem)


def pt(x, y, z=Z):
    return rg.Point3d(x * scale, y * scale, z * scale)


CURVES = {
    # Main: along X with a turn at (1000, 0): 1 elbow; split at x = 200, 400, 700 by the branches.
    "main": [pt(0, 0), pt(1000, 0), pt(1000, 600)],
    # Branch to +Y at x = 400: tee.
    "branch-1": [pt(400, 0), pt(400, 300)],
    # Branch to -Y at x = 700, then drops: tee at the main, elbow at the drop.
    "branch-2": [pt(700, 0), pt(700, -300), pt(700, -300, 0)],
    # Two arms at x = 200, one each side: cross on the main.
    "cross-up": [pt(200, 0), pt(200, 250)],
    "cross-down": [pt(200, 0), pt(200, -250)],
}


def ensure_layer():
    parent = doc.Layers.FindByFullPath("MEP", -1)
    if parent < 0:
        layer = Rhino.DocObjects.Layer()
        layer.Name = "MEP"
        parent = doc.Layers.Add(layer)
    index = doc.Layers.FindByFullPath("MEP::Pipes", -1)
    if index < 0:
        layer = Rhino.DocObjects.Layer()
        layer.Name = "Pipes"
        layer.ParentLayerId = doc.Layers[parent].Id
        index = doc.Layers.Add(layer)
    return index


def main():
    layer = ensure_layer()

    for obj in doc.Objects.FindByLayer(doc.Layers[layer]) or []:
        if (obj.Attributes.Name or "").startswith("rirkit-sample-"):
            doc.Objects.Delete(obj, True)

    diameter = "{:g}".format(DIAMETER_CM * scale)
    ids = []
    for name, points in CURVES.items():
        curve = rg.Polyline(points).ToPolylineCurve() if len(points) > 2 else rg.LineCurve(points[0], points[1])
        attributes = Rhino.DocObjects.ObjectAttributes()
        attributes.LayerIndex = layer
        attributes.Name = "rirkit-sample-" + name
        attributes.SetUserString("System Type", SYSTEM_TYPE)
        attributes.SetUserString("Pipe Type", PIPE_TYPE)
        attributes.SetUserString("Diameter", diameter)
        ids.append(doc.Objects.AddCurve(curve, attributes))

    doc.Views.Redraw()
    print("{} sample curves on MEP::Pipes, Diameter = {} (model units)".format(len(ids), diameter))
    return ids


main()
