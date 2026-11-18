using System;
using System.Linq;
using DID.RirKit.GH.Support;
using DID.RirKit.Revit;
using Grasshopper.Kernel;
using RhinoInside.Revit.GH.Components;
using RhinoInside.Revit.GH.ElementTracking;
using ARDB = Autodesk.Revit.DB;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;
using RirTypes = RhinoInside.Revit.GH.Types;

namespace DID.RirKit.GH.Components;

public class AddCapOpenEnds : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("CCE1A4EC-63B3-459A-8B68-84A6EBCF2516");
    protected override System.Drawing.Bitmap Icon => Icons.Get("PipeCap");

    public AddCapOpenEnds() : base
    (
        name: "Add Cap Open Ends",
        nickname: "PipeCap",
        description: "Adds a cap on each open end of a pipe. Ends connected to another element are left alone",
        category: "RI Tools",
        subCategory: "MEP"
    )
    { }

    protected override ParamDefinition[] Inputs => inputs;
    static readonly ParamDefinition[] inputs =
    {
        new ParamDefinition
        (
            new RirParams.HostObject
            {
                Name = "Pipes",
                NickName = "P",
                Description = "Pipe or duct to cap",
                Access = GH_ParamAccess.item
            }
        ),
    };

    protected override ParamDefinition[] Outputs => outputs;
    static readonly ParamDefinition[] outputs =
    {
        new ParamDefinition
        (
            new RirParams.FamilyInstance
            {
                Name = _Caps_,
                NickName = "C",
                Description = "Caps added at the open ends",
                Access = GH_ParamAccess.list
            }
        )
    };

    const string _Caps_ = "Caps";

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        var valid = GhInputs.TryGet<RirTypes.Element>(this, DA, "Pipes", out var goo) && goo.Value is ARDB.Plumbing.Pipe or ARDB.Mechanical.Duct;
        var pipe = valid ? (ARDB.MEPCurve) goo!.Value! : null;

        ARDB.Document doc;
        if (pipe is not null) doc = pipe.Document;
        else if (RirParams.Document.TryGetCurrentDocument(this, out var current)) doc = current.Value;
        else return;

        UpdateDocument(doc, () =>
        {
            // Each iteration owns exactly two tracked positions: the start end, then the end end.
            Params.ReadTrackedElement(_Caps_, doc, out ARDB.FamilyInstance? previousStart);
            Params.ReadTrackedElement(_Caps_, doc, out ARDB.FamilyInstance? previousEnd);

            if (pipe is null)
            {
                Params.WriteTrackedElement(_Caps_, doc, (ARDB.FamilyInstance?) null!);
                Params.WriteTrackedElement(_Caps_, doc, (ARDB.FamilyInstance?) null!);
                return;
            }

            ARDB.FamilyInstance?[] caps;
            try
            {
                caps = PipeCaps.CapOpenEnds(doc, pipe, new[] { previousStart, previousEnd }, out var capWarnings);
                foreach (var note in capWarnings)
                    AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Cap · {note}");
            }
            catch
            {
                Params.WriteTrackedElement(_Caps_, doc, (ARDB.FamilyInstance?) null!);
                Params.WriteTrackedElement(_Caps_, doc, (ARDB.FamilyInstance?) null!);
                throw;
            }

            Params.WriteTrackedElement(_Caps_, doc, caps[0]!);
            Params.WriteTrackedElement(_Caps_, doc, caps[1]!);

            DA.SetDataList(_Caps_, caps.Where(c => c is not null));
        });
    }
}
