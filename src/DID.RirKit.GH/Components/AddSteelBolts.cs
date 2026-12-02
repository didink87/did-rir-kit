using System;
using System.Collections.Generic;
using DID.RirKit.Core;
using DID.RirKit.GH.Support;
using DID.RirKit.Revit;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using RhinoInside.Revit.GH.Components;
using ARDB = Autodesk.Revit.DB;
using RirParams = RhinoInside.Revit.GH.Parameters;

namespace DID.RirKit.GH.Components;

public class AddSteelBolts : AddSteelFastenerBase
{
    public override Guid ComponentGuid => new("D8ACAF2A-1847-409B-8D47-36A46A1F9AB0");
    protected override System.Drawing.Bitmap Icon => Icons.Get("SteelBolts");

    public override GH_Exposure Exposure => GH_Exposure.primary;

    public AddSteelBolts() : base
    (
        name: "DID Steel Bolts RIR",
        nickname: "S-Bolt",
        description: "Adds one bolt (DirectShape) per point through steel plates made by DID Steel Plate RIR or DID Curved Steel Plate RIR. The bolt axis through Point must cross every plate; the first plate sets the default Direction. The head sits on the outermost face along Direction; the nut beyond the opposite outermost face."
    )
    { }

    protected override SteelKind Kind => SteelKind.Bolt;
    protected override string OutputName => "Bolt";
    protected override string HostInputName => "Connect";
    protected override double DefaultDiameterMm => 16;

    protected override (IList<ARDB.GeometryObject> Shape, double LengthOrGrip, string SignatureKind) Build(FastenerFrame frame, double grip, double diameter, double length, ARDB.ElementId materialId)
    {
        var layout = BoltLayout.For(diameter, grip);
        return (SteelSolids.Bolt(frame, layout, diameter, materialId), grip, "bolt");
    }

    protected override ParamDefinition[] Inputs => inputs;
    static readonly ParamDefinition[] inputs =
    {
        new ParamDefinition
        (
            new RirParams.Document
            {
                Name = "Document",
                NickName = "DOC",
                Description = "Document to add the bolt to. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new RirParams.GraphicalElement
            {
                Name = "Connect",
                NickName = "C",
                Description = "Steel plates to connect, made by DID Steel Plate RIR or DID Curved Steel Plate RIR. The first plate sets the default Direction. The head sits on the outermost face along Direction; the nut beyond the opposite outermost face",
                Access = GH_ParamAccess.list
            }
        ),
        new ParamDefinition
        (
            new Param_Point
            {
                Name = "Point",
                NickName = "P",
                Description = "Bolt position; the bolt axis runs through it. On a flat first plate it is projected along the axis onto the plate and must lie inside its boundary. A curved plate is not projected onto: the axis must pass through it, and on a folded plate the pass nearest the point is used",
                Access = GH_ParamAccess.item
            }
        ),
        new ParamDefinition
        (
            new Param_Vector
            {
                Name = "Direction",
                NickName = "D",
                Description = "Bolt axis, pointing from the shaft towards the head. Empty uses the normal of the first plate (on a curved plate, the surface normal nearest Point)",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Diameter",
                NickName = "Dia",
                Description = "Bolt diameter in model units. Empty means 16 mm",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new RirParams.Material
            {
                Name = "Material",
                NickName = "M",
                Description = "Material of the bolt. Empty leaves the bolt without a material",
                Optional = true
            }, ParamRelevance.Occasional
        ),
    };

    protected override ParamDefinition[] Outputs => outputs;
    static readonly ParamDefinition[] outputs =
    {
        new ParamDefinition
        (
            new RirParams.GraphicalElement
            {
                Name = "Bolt",
                NickName = "B",
                Description = "Bolt element"
            }
        ),
    };
}
