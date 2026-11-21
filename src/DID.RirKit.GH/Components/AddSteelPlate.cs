using System;
using System.Collections.Generic;
using System.Linq;
using DID.RirKit.Core;
using DID.RirKit.GH.Support;
using DID.RirKit.Revit;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Rhino.Geometry;
using RhinoInside.Revit.Convert.Geometry;
using RhinoInside.Revit.GH.Components;
using RhinoInside.Revit.GH.ElementTracking;
using RhinoInside.Revit.GH.Exceptions;
using ARDB = Autodesk.Revit.DB;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;
using RirTypes = RhinoInside.Revit.GH.Types;

namespace DID.RirKit.GH.Components;

public class AddSteelPlate : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("D978BBF8-28B4-449E-BA3F-91419565F3F6");
    protected override System.Drawing.Bitmap Icon => Icons.Get("SteelPlate");

    public override GH_Exposure Exposure => GH_Exposure.primary;

    public AddSteelPlate() : base
    (
        name: "DID Steel Plate RIR",
        nickname: "S-Plate",
        description: "Adds a steel plate (DirectShape) from a closed boundary of straight segments, with optional round holes. The boundary may be flat, sloped or vertical.",
        category: "DID",
        subCategory: "Struktur"
    )
    { }

    protected override ParamDefinition[] Inputs => inputs;
    static readonly ParamDefinition[] inputs =
    {
        new ParamDefinition
        (
            new RirParams.Document
            {
                Name = "Document",
                NickName = "DOC",
                Description = "Document to add the plate to. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Curve
            {
                Name = "Boundary",
                NickName = "B",
                Description = "Closed curve made of straight segments (a polyline). It may be flat, sloped or vertical but must be planar",
                Access = GH_ParamAccess.item
            }
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Thickness",
                NickName = "T",
                Description = "Plate thickness in model units. Empty means 10 mm",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Integer
            {
                Name = "Justification",
                NickName = "J",
                Description = "Where the boundary lies in the thickness: 0 Bottom (thickness towards the plate normal), 1 Center, 2 Top. Empty means 0",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Boolean
            {
                Name = "Flip",
                NickName = "F",
                Description = "Flips the plate normal (the side the thickness grows to). Normal points up for flat and sloped plates. Empty means false",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Point
            {
                Name = "Holes",
                NickName = "H",
                Description = "Hole centres. Each is projected onto the plate and must lie inside the boundary, at least one hole radius from the edge",
                Access = GH_ParamAccess.list,
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Hole Diameter",
                NickName = "HD",
                Description = "Diameter of the holes in model units. Empty means 18 mm",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new RirParams.Material
            {
                Name = "Material",
                NickName = "M",
                Description = "Material of the plate. Empty leaves the plate without a material",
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
                Name = _Plate_,
                NickName = "P",
                Description = "Steel plate element"
            }
        ),
    };

    const string _Plate_ = "Plate";

    static Vec3 ToFeet(Point3d p) => new
    (
        GeometryEncoder.ToInternalLength(p.X),
        GeometryEncoder.ToInternalLength(p.Y),
        GeometryEncoder.ToInternalLength(p.Z)
    );

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;

        var document = doc.Value;

        ReconstructElement<ARDB.Element>
        (
            document, _Plate_, old =>
            {
                if (!GhInputs.TryGet<Curve>(this, DA, "Boundary", out var curve)) return null!;

                if (!curve.IsValid || !curve.IsClosed || !curve.TryGetPolyline(out Polyline polyline))
                    throw new RuntimeException("Boundary must be a closed curve made of straight segments. Use Curve To Polyline or Explode/Join.");

                var thickness = GhInputs.TryGet(this, DA, "Thickness", out double t) ? t : GeometryDecoder.ToModelLength(10 / 304.8);
                if (!(thickness > 0))
                    throw new RuntimeException("Thickness must be greater than zero.");

                var holeDiameter = GhInputs.TryGet(this, DA, "Hole Diameter", out double hd) ? hd : GeometryDecoder.ToModelLength(18 / 304.8);
                if (!(holeDiameter > 0))
                    throw new RuntimeException("Hole Diameter must be greater than zero.");

                var justification = GhInputs.TryGet(this, DA, "Justification", out int j) ? j : 0;
                if (justification is < 0 or > 2)
                    throw new RuntimeException("Justification must be 0 (Bottom), 1 (Center) or 2 (Top).");

                var flip = GhInputs.TryGet(this, DA, "Flip", out bool f) && f;

                var materialId = ARDB.ElementId.InvalidElementId;
                if (GhInputs.TryGet<RirTypes.Material>(this, DA, "Material", out var material) && material.IsValid)
                    materialId = material.Value.Id;

                // Rhino model units -> feet
                var vertices = polyline.Select(ToFeet).ToList();
                var holes = GhInputs.TryGetList<Point3d>(this, DA, "Holes", out var holePoints) ?
                    holePoints.Select(ToFeet).ToList() : new List<Vec3>();

                var tol = document.Application.VertexTolerance;
                var thicknessFeet = GeometryEncoder.ToInternalLength(thickness);
                var holeDiameterFeet = GeometryEncoder.ToInternalLength(holeDiameter);

                PlateRecord record;
                try
                {
                    var outline = PlateOutline.From(vertices, flip, tol);
                    record = new PlateRecord(outline, thicknessFeet, (PlateJustification) justification);
                    SteelShapes.ValidatePlateEdges(outline, holes.Count > 0 ? holeDiameterFeet : 0, document.Application.ShortCurveTolerance);
                    SteelShapes.ValidateHoles(outline, holes, holeDiameterFeet, tol);
                }
                catch (ArgumentException e) { throw new RuntimeException(e.Message); }

                var signature = SteelSignature.Plate(record, holes, holeDiameterFeet, materialId.Value, tol);
                var typeName = SteelDirectShape.TypeName(SteelKind.Plate, thicknessFeet * 304.8, 0);
                Message = typeName;

                ARDB.Element plate;
                if (SteelDirectShape.IsUnchanged(old, signature))
                {
                    plate = old;
                }
                else
                {
                    try
                    {
                        var holeCenters = holes.Select(h => new ARDB.XYZ(h.X, h.Y, h.Z)).ToList();
                        var solid = SteelSolids.Plate(record, holeCenters, holeDiameterFeet, materialId);
                        plate = SteelDirectShape.CreateOrUpdate(document, old, SteelKind.Plate, new List<ARDB.GeometryObject> { solid }, typeName, signature, record.Serialize());
                    }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
                    {
                        throw new RuntimeException(e.Message);
                    }
                }

                DA.SetData(_Plate_, plate);
                return plate;
            }
        );
    }
}
