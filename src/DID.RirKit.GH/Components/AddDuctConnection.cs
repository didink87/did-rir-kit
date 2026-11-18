using System;
using DID.RirKit.GH.Support;
using RhinoInside.Revit.GH.Components;
using ARDB = Autodesk.Revit.DB;

namespace DID.RirKit.GH.Components;

public class AddDuctConnection : MepConnectionComponent
{
    public override Guid ComponentGuid => new("B63C98FE-C812-4488-8115-1B48F6D26CB1");
    protected override System.Drawing.Bitmap Icon => Icons.Get("DuctConnection");

    public AddDuctConnection() : base
    (
        name: "Add Duct Connection",
        nickname: "DuctConn",
        description: "Adds a fitting wherever the given ducts meet: elbow, tee, lateral, wye, tap, cross, transition or union. A fitting that already connects a joint exactly is kept"
    )
    { }

    protected override string CurvesInputName => "Ducts";
    protected override string CurveNoun => "duct";
    protected override Type CurveClass => typeof(ARDB.Mechanical.Duct);
    protected override ARDB.BuiltInCategory FittingCategory => ARDB.BuiltInCategory.OST_DuctFitting;

    protected override ParamDefinition[] Inputs => inputs;
    static readonly ParamDefinition[] inputs = BuildInputs
    (
        "Ducts", "D",
        "Document the ducts belong to. Empty uses the active Revit document",
        "Ducts to connect. All branches form one network: duct ends that meet at one point form one joint",
        ARDB.BuiltInCategory.OST_DuctFitting, "duct"
    );
}
