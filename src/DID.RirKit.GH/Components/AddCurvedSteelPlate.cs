using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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

/// <summary>
/// Curved steel plate: the surface is thickened and drilled in Rhino and sent to Revit as a DirectShape (solid; mesh when the solid cannot be made or is rejected).
/// An unchanged signature keeps the element. Only an empty Surface input deletes it; every error keeps the old element.
/// </summary>
public class AddCurvedSteelPlate : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("7C1E4B9A-52D3-4F18-A6B0-93D2C8E7F145");
    protected override System.Drawing.Bitmap Icon => Icons.Get("CurvedSteelPlate");

    public override GH_Exposure Exposure => GH_Exposure.primary;

    public AddCurvedSteelPlate() : base
    (
        name: "DID Curved Steel Plate RIR",
        nickname: "S-CPlate",
        description: "Adds a curved steel plate (DirectShape) from a surface, with optional round holes directed by planes. Flat, curved and trimmed surfaces are accepted.",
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
            new Param_Brep
            {
                Name = "Surface",
                NickName = "S",
                Description = "Surface or face of the plate, flat or curved, may be trimmed (openings are kept). A joined polysurface works when it can be thickened into one solid",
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
                Description = "Where the surface lies in the thickness: 0 Bottom (thickness towards the surface normal), 1 Center, 2 Top. Empty means 0",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Boolean
            {
                Name = "Flip",
                NickName = "F",
                Description = "Flips the plate normal (the side the thickness grows to). The normal points up on average; an upright surface keeps its own. Empty means false",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Plane
            {
                Name = "Holes",
                NickName = "H",
                Description = "Hole planes. Each hole runs along the plane Z axis and is centred where that axis meets the surface (the meeting point nearest the plane origin)",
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
                Description = "Hole diameters in model units: one for all holes or one per hole. Empty means 18 mm",
                Access = GH_ParamAccess.list,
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
                Description = "Curved steel plate element"
            }
        ),
        new ParamDefinition
        (
            new Param_Brep
            {
                Name = _Geometry_,
                NickName = "G",
                Description = "The finished plate solid, in model units"
            }
        ),
    };

    const string _Plate_ = "Plate";
    const string _Geometry_ = "Geometry";
    const string SentAsMesh = "Sent as mesh.";
    const string NoMaterialMark = "|nomaterial";

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;

        var document = doc.Value;

        // The plate output is set once, from what ReconstructElement returns: the created, updated or kept plate, or a plate the
        // user unpinned (or grouped), which it returns unchanged without calling the delegate, so its bolts are kept.
        var result = ReconstructElement<ARDB.Element>
        (
            document, _Plate_, old =>
            {
                // The only way to delete the plate.
                if (!GhInputs.TryGet<Brep>(this, DA, "Surface", out var surface)) return null!;

                // Taken before the solve: rolling back a half made change can invalidate the managed handle of the old element.
                var oldId = old is { IsValidObject: true } ? old.Id : null;

                try
                {
                    var (plate, solid) = Solve(DA, document, old, surface);
                    DA.SetData(_Geometry_, solid);
                    return plate;
                }
                catch (Exception e) when (!IsCancellation(e) && oldId is not null && document.GetElement(oldId) is { IsValidObject: true } kept)
                {
                    // RIR clears the outputs of an item that throws, so a kept plate is reported as a warning.
                    AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, e.Message + " The existing plate was kept.");
                    Message = SteelDirectShape.AppliedTypeName(document, kept) ?? string.Empty;
                    return kept;
                }
                catch (Exception e) when (!IsCancellation(e) && e is ArgumentException or InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
                {
                    throw new RuntimeException(e.Message);
                }
            }
        );

        if (result is not null) DA.SetData(_Plate_, result);
    }

    /// <summary>A cancelled solve is passed on as it is. Revit's exception does not derive from the .NET one.</summary>
    static bool IsCancellation(Exception e) => e is OperationCanceledException or Autodesk.Revit.Exceptions.OperationCanceledException;

    (ARDB.Element Plate, Brep Solid) Solve(IGH_DataAccess DA, ARDB.Document document, ARDB.Element? old, Brep surface)
    {
        var thickness = GhInputs.TryGet(this, DA, "Thickness", out double t) ? t : GeometryDecoder.ToModelLength(10 / 304.8);
        if (!(thickness > 0))
            throw new RuntimeException("Thickness must be greater than zero.");

        var justification = GhInputs.TryGet(this, DA, "Justification", out int j) ? j : 0;
        var flip = GhInputs.TryGet(this, DA, "Flip", out bool f) && f;

        var holes = GhInputs.TryGetList<Plane>(this, DA, "Holes", out var planes) ? planes : new List<Plane>();
        var diameters = GhInputs.TryGetList<double>(this, DA, "Hole Diameter", out var given) ?
            given : new List<double> { GeometryDecoder.ToModelLength(18 / 304.8) };

        var materialId = ARDB.ElementId.InvalidElementId;
        if (GhInputs.TryGet<RirTypes.Material>(this, DA, "Material", out var material) && material.IsValid)
            materialId = material.Value.Id;

        // Geometry is built at the Rhino document tolerance. The signature is quantised with the Revit vertex tolerance,
        // which is the same in every session for the same model unit.
        var signatureTolerance = Tolerances.Vertex(document);
        var tolerance = Rhino.RhinoDoc.ActiveDoc?.ModelAbsoluteTolerance ?? signatureTolerance;

        // Built on every solve: the Geometry output needs it even when the element is unchanged.
        var built = CurvedPlateGeometry.Build(surface, thickness, justification, flip, holes, diameters, tolerance);
        var signature = CurvedPlateGeometry.Signature(surface, thickness, justification, flip, holes, diameters, materialId.Value, signatureTolerance);

        var thicknessMm = GeometryEncoder.ToInternalLength(thickness) * 304.8;
        var typeName = SteelDirectShape.TypeName(SteelKind.Plate, thicknessMm, 0);

        if (old is { IsValidObject: true } && SteelDirectShape.IsUnchanged(old, signature) && CurvedPlateSource.TryRead(old, out _))
        {
            Message = typeName;
            if (IsMesh(old)) AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, SentAsMesh);
            return (old, built.Solid);
        }

        // Everything that can fail without touching the document comes first.
        var payload = CurvedPlatePayload.Serialize(built.Unholed, built.Base, GeometryEncoder.ToInternalLength(1.0));

        // Element, signature and payload change together or not at all, so a kept plate is never half updated.
        var oldId = old is { IsValidObject: true } ? old.Id : null;
        var (solid, materialFailure) = ToSolid(built.Solid, document, materialId);
        ARDB.Element? plate = null;
        var asMesh = false;
        using (var change = new ARDB.SubTransaction(document))
        {
            change.Start();
            try
            {
                ARDB.Element Store(ARDB.Element? target, IList<ARDB.GeometryObject> shape, bool materialMissing)
                {
                    // A plate left without its material is marked, so the next solve does not count it as unchanged and tries again.
                    var written = materialMissing ? signature + NoMaterialMark : signature;
                    // The flat plate record stays empty: the curved payload marks this plate.
                    var stored = SteelDirectShape.CreateOrUpdate(document, target, SteelKind.Plate, shape, typeName, written, string.Empty);
                    CurvedPlateSource.Write(stored, payload);
                    return stored;
                }

                if (solid is not null)
                {
                    // A nested step, so a rejected solid leaves no empty new element and no half written old one.
                    using var attempt = new ARDB.SubTransaction(document);
                    attempt.Start();
                    try
                    {
                        plate = Store(old, new List<ARDB.GeometryObject> { solid }, materialFailure is not null);
                        attempt.Commit();
                    }
                    catch (Autodesk.Revit.Exceptions.ArgumentException)   // the DirectShape does not accept the solid
                    {
                        attempt.RollBack();
                        plate = null;
                        // The roll back can invalidate the managed handle of the old element.
                        old = oldId is null ? null : document.GetElement(oldId);
                    }
                }

                if (plate is null)
                {
                    asMesh = true;
                    // Mesh faces carry the material themselves.
                    plate = Store(old, ToMesh(built.Solid, materialId, document.Application.VertexTolerance), false);
                }

                change.Commit();
            }
            catch
            {
                if (change.HasStarted() && !change.HasEnded()) change.RollBack();
                throw;
            }
        }

        if (asMesh)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, SentAsMesh);
        else if (materialFailure is not null)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "The material could not be applied to the plate solid: " + materialFailure);

        Message = typeName;
        return (plate, built.Solid);
    }

    /// <summary>
    /// The Revit solid of the plate, or null when RIR cannot convert it into one (the caller then sends a mesh).
    /// <c>MaterialFailure</c> is set when a material was asked for and could not be given to the solid.
    /// </summary>
    static (ARDB.Solid? Solid, string? MaterialFailure) ToSolid(Brep brep, ARDB.Document document, ARDB.ElementId materialId)
    {
        IDisposable? context = null;
        string? materialFailure = null;
        ARDB.Solid? solid = null;
        try
        {
            if (materialId != ARDB.ElementId.InvalidElementId)
            {
                try { context = PushMaterial(document, materialId); }
                catch (Exception e) { materialFailure = (e.InnerException ?? e).Message; }
            }
            try { solid = GeometryEncoder.ToSolid(brep); }
            catch (Exception e) when (!IsCancellation(e)) { solid = null; }   // the mesh is the fallback
        }
        finally { context?.Dispose(); }           // the context is a stack shared by every RIR conversion

        return (solid is { Faces.Size: > 0 } ? solid : null, materialFailure);
    }

    /// <summary>
    /// Pushes RIR's encoder context with the material for the next conversion. The context type is not public in RIR,
    /// so it is reached by reflection and may be missing in another RIR version.
    /// </summary>
    static IDisposable PushMaterial(ARDB.Document document, ARDB.ElementId materialId)
    {
        var type = typeof(GeometryEncoder).GetNestedType("Context", BindingFlags.Public | BindingFlags.NonPublic);
        var push = type?.GetMethod("Push", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(ARDB.Document) }, null);
        var field = type?.GetField("MaterialId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (push is null || field is null || !typeof(IDisposable).IsAssignableFrom(push.ReturnType))
            throw new MissingMemberException("This Rhino.Inside.Revit version has no usable geometry encoder context.");

        var context = (IDisposable) push.Invoke(null, new object[] { document })!;
        try { field.SetValue(context, materialId); }
        catch
        {
            context.Dispose();
            throw;
        }
        return context;
    }

    /// <summary>A Revit mesh of the plate. <paramref name="brep"/> is in model units, <paramref name="vertexTolerance"/> in feet.</summary>
    static IList<ARDB.GeometryObject> ToMesh(Brep brep, ARDB.ElementId materialId, double vertexTolerance)
    {
        const string failure = "The plate could not be converted into a Revit solid or mesh.";

        static ARDB.XYZ ToFeet(Point3d p) => new
        (
            GeometryEncoder.ToInternalLength(p.X),
            GeometryEncoder.ToInternalLength(p.Y),
            GeometryEncoder.ToInternalLength(p.Z)
        );

        var meshes = Mesh.CreateFromBrep(brep, MeshingParameters.QualityRenderMesh);
        if (meshes is null || meshes.Length == 0) throw new InvalidOperationException(failure);

        using var builder = new ARDB.TessellatedShapeBuilder
        {
            Target = ARDB.TessellatedShapeBuilderTarget.Mesh,
            Fallback = ARDB.TessellatedShapeBuilderFallback.Salvage
        };
        builder.OpenConnectedFaceSet(false);
        var count = 0;
        foreach (var mesh in meshes)
        {
            mesh.Faces.ConvertQuadsToTriangles();
            foreach (var face in mesh.Faces)
            {
                var a = ToFeet(mesh.Vertices.Point3dAt(face.A));
                var b = ToFeet(mesh.Vertices.Point3dAt(face.B));
                var c = ToFeet(mesh.Vertices.Point3dAt(face.C));
                if (a.DistanceTo(b) <= vertexTolerance || b.DistanceTo(c) <= vertexTolerance || c.DistanceTo(a) <= vertexTolerance) continue;

                using var triangle = new ARDB.TessellatedFace(new List<ARDB.XYZ> { a, b, c }, materialId);
                if (!builder.DoesFaceHaveEnoughLoopsAndVertices(triangle)) continue;
                builder.AddFace(triangle);
                count++;
            }
        }
        builder.CloseConnectedFaceSet();
        if (count == 0) throw new InvalidOperationException(failure);

        builder.Build();
        var shape = builder.GetBuildResult().GetGeometricalObjects();
        if (shape.Count == 0) throw new InvalidOperationException(failure);
        return shape;
    }

    /// <summary>True when the element was sent as a mesh, so the warning stays on later solves that leave it unchanged.</summary>
    static bool IsMesh(ARDB.Element element)
    {
        using var options = new ARDB.Options();
        return element.get_Geometry(options)?.Any(g => g is ARDB.Mesh) == true;
    }
}
