using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB.Architecture;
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

public class AddSlopedRailing : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("B7D4F394-7B8A-46CC-A877-C92FD4EFA360");
    protected override System.Drawing.Bitmap Icon => Icons.Get("SlopedRailing");

    public override GH_Exposure Exposure => GH_Exposure.primary;

    public AddSlopedRailing() : base
    (
        name: "DID Sloped Railing RIR",
        nickname: "S-Rail",
        description: "Adds a Railing that follows the curve in 3D by hosting it on a thin shaped floor strip. Accepts straight, curved and non-planar curves.",
        category: "DID",
        subCategory: "Arsitektur"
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
                Description = "Document to add the railing to. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Curve
            {
                Name = "Curve",
                NickName = "C",
                Description = "Railing path. Its Z is kept, so sloped, curved and non-planar curves give sloped railings",
                Access = GH_ParamAccess.item
            }
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "Type",
                NickName = "T",
                Description = "Railing type loaded in Revit. Empty uses the document's default railing type",
                Optional = true,
                SelectedBuiltInCategory = ARDB.BuiltInCategory.OST_StairsRailing
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new RirParams.Level
            {
                Name = "Level",
                NickName = "L",
                Description = "Base level. Empty uses the level nearest to the lowest point of the curve",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Host Width",
                NickName = "W",
                Description = "Total width of the floor strip the railing is hosted on. Empty means 100 mm",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "Host Type",
                NickName = "HT",
                Description = "Floor type of the host strip. Empty uses 'DID Railing Host' (0.8 mm, transparent), created automatically",
                Optional = true,
                SelectedBuiltInCategory = ARDB.BuiltInCategory.OST_Floors
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Boolean
            {
                Name = "Flipped",
                NickName = "F",
                Description = "Flips the railing to the other side of its path. Empty means false",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Tolerance",
                NickName = "Tol",
                Description = "Maximum deviation when the curve is converted to straight segments. Empty means 10 mm",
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
                Name = _Railing_,
                NickName = "R",
                Description = "Sloped railing element"
            }
        ),
        new ParamDefinition
        (
            new RirParams.GraphicalElement
            {
                Name = _Host_,
                NickName = "H",
                Description = "Floor strip hosting the railing"
            }
        ),
    };

    const string _Railing_ = "Railing";
    const string _Host_ = "Host";

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;

        var document = doc.Value;

        UpdateDocument(document, () =>
        {
            // Each iteration owns exactly two tracked positions: the railing, then its host.
            Params.ReadTrackedElement(_Railing_, document, out Railing? oldRail);
            Params.ReadTrackedElement(_Host_, document, out ARDB.Floor? oldHost);

            if (!GhInputs.TryGet<Curve>(this, DA, "Curve", out var curve))
            {
                Params.WriteTrackedElement<Railing>(_Railing_, document, null!);
                Params.WriteTrackedElement<ARDB.Floor>(_Host_, document, null!);
                return;
            }

            if (!curve.IsValid)
                throw new RuntimeException("Curve is not valid.");

            // Curve to straight segments (Rhino model units)
            var tol = GhInputs.TryGet(this, DA, "Tolerance", out double userTol) ? userTol : GeometryDecoder.ToModelLength(10 / 304.8);
            tol = Math.Max(tol, Tolerances.Vertex(document));

            var converted = curve.ToPolyline(0, 0, 0.1, 0, 0, tol, Tolerances.ShortCurve(document), 0, true);
            if (converted is null || !converted.TryGetPolyline(out Polyline polyline))
                throw new RuntimeException("Curve could not be converted to straight segments.");

            var points = polyline.ToList();
            var closed = curve.IsClosed;
            if (closed && points.Count > 1 && points[0].DistanceTo(points[points.Count - 1]) <= Tolerances.Vertex(document))
                points.RemoveAt(points.Count - 1);

            var bbox = curve.GetBoundingBox(true);

            // The railing path may not overlap itself in plan view.
            var plan = Curve.ProjectToPlane(curve, Plane.WorldXY);
            if (plan is not null && Rhino.Geometry.Intersect.Intersection.CurveSelf(plan, Math.Max(tol, GhInputs.TryGet(this, DA, "Host Width", out double wChk) ? wChk : 0)).Count > 0)
                throw new RuntimeException("Curve overlaps itself in plan. Split it into pieces that do not overlap in plan view.");

            // Railing type
            ARDB.ElementId railingTypeId;
            if (GhInputs.TryGet<RirTypes.ElementType>(this, DA, "Type", out var type))
            {
                if (type.Value is not RailingType railingType)
                    throw new RuntimeException($"Type '{type.Nomen}' is not a railing type.");
                railingTypeId = railingType.Id;
            }
            else
            {
                railingTypeId = SlopedRailingFactory.DefaultRailingTypeId(document);
                if (railingTypeId == ARDB.ElementId.InvalidElementId)
                    throw new RuntimeException("The document has no railing type. Load a railing family first.");
            }

            // Host type
            ARDB.ElementId hostTypeId;
            if (GhInputs.TryGet<RirTypes.ElementType>(this, DA, "Host Type", out var hostType))
            {
                if (hostType.Value is not ARDB.FloorType floorType)
                    throw new RuntimeException($"Host Type '{hostType.Nomen}' is not a floor type.");
                hostTypeId = floorType.Id;
            }
            else
            {
                try { hostTypeId = SlopedRailingFactory.EnsureHostTypeId(document); }
                catch (InvalidOperationException e) { throw new RuntimeException(e.Message); }
            }

            // Level, nearest to the lowest point of the curve (Rhino model units)
            if (!RirParams.Level.GetDataOrDefault(this, DA, "Level", out RirTypes.Level level, doc, bbox.Min.Z)) return;

            // Host width (Rhino model units -> feet)
            var width = GhInputs.TryGet(this, DA, "Host Width", out double userWidth) ? userWidth : GeometryDecoder.ToModelLength(100 / 304.8);
            if (!(width > 0))
                throw new RuntimeException("Host Width must be greater than zero.");
            var halfWidth = GeometryEncoder.ToInternalLength(width) / 2.0;

            var center = points.Select(p => new ARDB.XYZ
            (
                GeometryEncoder.ToInternalLength(p.X),
                GeometryEncoder.ToInternalLength(p.Y),
                GeometryEncoder.ToInternalLength(p.Z)
            )).ToList();

            var levelId = level.Value.Id;
            var values = center.SelectMany(p => new[] { p.X, p.Y, p.Z }).ToList();
            values.Add(halfWidth);
            values.Add(closed ? 1.0 : 0.0);
            values.Add((double) railingTypeId.Value);
            values.Add((double) hostTypeId.Value);
            values.Add((double) levelId.Value);
            var signature = RailSignature.Of(values, document.Application.VertexTolerance);

            var spec = new SlopedRailingSpec(center, closed, halfWidth, railingTypeId, hostTypeId, levelId, signature);

            if (SlopedRailingFactory.Validate(document, spec) is string message)
                throw new RuntimeException(message);

            var flipped = GhInputs.TryGet(this, DA, "Flipped", out bool f) && f;

            Railing rail;
            ARDB.Floor host;
            if
            (
                oldRail is not null && oldRail.IsValidObject && oldHost is not null && oldHost.IsValidObject &&
                RailingSource.TryRead(oldRail, out var oldSignature) && oldSignature == signature &&
                oldRail.HostId == oldHost.Id
            )
            {
                rail = oldRail;
                host = oldHost;
                if (flipped != rail.Flipped)
                    rail.Flip();
            }
            else
            {
                // Rebuild atomically: a failure must not leave a stray host strip or a half-moved railing.
                var hadOldRail = oldRail is not null && oldRail.IsValidObject;
                using var sub = new ARDB.SubTransaction(document);
                sub.Start();
                try
                {
                    host = SlopedRailingFactory.CreateHost(document, spec);
                    rail = hadOldRail ?
                        SlopedRailingFactory.Rehost(oldRail!, spec, host) :
                        SlopedRailingFactory.CreateRailing(document, spec, host);
                    if (flipped != rail.Flipped)
                        rail.Flip();
                    sub.Commit();
                }
                catch (Exception e)
                {
                    sub.RollBack();
                    if (e is ArgumentException or InvalidOperationException)
                        throw new RuntimeException(e.Message);
                    throw;
                }
            }

            // Railing first, then host: the old host is deleted by tracking once the railing has moved off it.
            Params.WriteTrackedElement(_Railing_, document, rail);
            Params.WriteTrackedElement(_Host_, document, host);

            DA.SetData(_Railing_, rail);
            DA.SetData(_Host_, host);

            var segments = new List<PathSeg>();
            for (var i = 0; i + 1 < center.Count; i++) segments.Add(Seg(center[i], center[i + 1]));
            if (closed && center.Count > 2) segments.Add(Seg(center[center.Count - 1], center[0]));
            Message = RailPath.Summary(segments);
        });
    }

    static PathSeg Seg(ARDB.XYZ a, ARDB.XYZ b)
    {
        var p = new Vec3(a.X, a.Y, a.Z);
        var q = new Vec3(b.X, b.Y, b.Z);
        return new PathSeg(SegKind.Line, p, (p + q) * 0.5, q);
    }
}
