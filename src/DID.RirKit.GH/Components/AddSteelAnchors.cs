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

public class AddSteelAnchors : AddSteelFastenerBase
{
    public override Guid ComponentGuid => new("30AA885D-0710-413B-B7D2-52670A9233D9");
    protected override System.Drawing.Bitmap Icon => Icons.Get("SteelAnchors");

    public override GH_Exposure Exposure => GH_Exposure.primary;

    public AddSteelAnchors() : base
    (
        name: "DID Steel Anchors RIR",
        nickname: "S-Anchor",
        description: "Adds one anchor rod (DirectShape) per point through a steel base plate made by DID Steel Plate RIR. The nut and washer sit on top of the plate; the rod runs below it."
    )
    { }

    protected override SteelKind Kind => SteelKind.Anchor;
    protected override string OutputName => "Anchor";
    protected override string HostInputName => "Host";
    protected override double DefaultDiameterMm => 20;
    protected override double DefaultLengthMm => 400;

    protected override (IList<ARDB.GeometryObject> Shape, double LengthOrGrip, string SignatureKind) Build(FastenerFrame frame, double grip, double diameter, double length, ARDB.ElementId materialId)
    {
        var layout = AnchorLayout.For(diameter, length, grip);
        return (SteelSolids.Anchor(frame, layout, diameter, materialId), length, "anchor");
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
                Description = "Document to add the anchor to. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new RirParams.GraphicalElement
            {
                Name = "Host",
                NickName = "H",
                Description = "Base plate made by DID Steel Plate RIR that the anchor goes through",
                Access = GH_ParamAccess.item
            }
        ),
        new ParamDefinition
        (
            new Param_Point
            {
                Name = "Point",
                NickName = "P",
                Description = "Anchor position. It is projected onto the plate and must lie inside its boundary",
                Access = GH_ParamAccess.item
            }
        ),
        new ParamDefinition
        (
            new Param_Vector
            {
                Name = "Direction",
                NickName = "D",
                Description = "Anchor axis, pointing from the rod end towards the nut. Empty uses the plate normal, so Flip=true on the plate makes the anchor point the other way; give Direction to override",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Diameter",
                NickName = "Dia",
                Description = "Rod diameter in model units. Empty means 20 mm",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Length",
                NickName = "L",
                Description = "Rod length below the bottom face of the plate, in model units. Empty means 400 mm",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new RirParams.Material
            {
                Name = "Material",
                NickName = "M",
                Description = "Material of the anchor. Empty leaves the anchor without a material",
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
                Name = "Anchor",
                NickName = "A",
                Description = "Anchor element"
            }
        ),
    };
}
