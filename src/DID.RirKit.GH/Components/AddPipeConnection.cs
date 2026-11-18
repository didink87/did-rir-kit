using System;
using DID.RirKit.GH.Support;
using RhinoInside.Revit.GH.Components;
using ARDB = Autodesk.Revit.DB;

namespace DID.RirKit.GH.Components;

public class AddPipeConnection : MepConnectionComponent
{
    public override Guid ComponentGuid => new("933B9801-18A5-49F2-A041-0D4BACF00175");
    protected override System.Drawing.Bitmap Icon => Icons.Get("PipeConnection");

    public AddPipeConnection() : base
    (
        name: "Add Pipe Connection",
        nickname: "PipeConn",
        description: "Adds a fitting wherever the given pipes meet: elbow, tee, cross, transition or union. A fitting that already connects a joint exactly is kept"
    )
    { }

    protected override string CurvesInputName => "Pipes";
    protected override string CurveNoun => "pipe";
    protected override Type CurveClass => typeof(ARDB.Plumbing.Pipe);
    protected override ARDB.BuiltInCategory FittingCategory => ARDB.BuiltInCategory.OST_PipeFitting;

    protected override ParamDefinition[] Inputs => inputs;
    static readonly ParamDefinition[] inputs = BuildInputs
    (
        "Pipes", "P",
        "Document the pipes belong to. Empty uses the active Revit document",
        "Pipes to connect. All branches form one network: pipe ends that meet at one point form one joint",
        ARDB.BuiltInCategory.OST_PipeFitting, "pipe"
    );
}
