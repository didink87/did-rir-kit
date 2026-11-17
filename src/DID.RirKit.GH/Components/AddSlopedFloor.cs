// Ported from RhinoInside.Revit `AddSlopedFloor.cs` (MIT, © Robert McNeel & Associates). See THIRD-PARTY-NOTICES.md.
// Adapted to the public API of RhinoInside.Revit 1.35 (build 1.35.9540, commit 8d2191f5).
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
using RhinoInside.Revit.External.DB.Extensions;
using RhinoInside.Revit.GH.Components;
using RhinoInside.Revit.GH.Exceptions;
using ARDB = Autodesk.Revit.DB;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;
using RirTypes = RhinoInside.Revit.GH.Types;

namespace DID.RirKit.GH.Components;

public class AddSlopedFloor : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("1AF05789-CD5D-4117-A0B3-73161FCD724E");
    protected override System.Drawing.Bitmap Icon => Icons.Get("SlopedFloor");

    // Hide this port once the installed RIR ships its own 'Add Floor (Sloped)' (RIR 1.37+).
    static readonly bool OfficialComponentInstalled =
        typeof(RhinoInside.Revit.GH.Components.AddFloor).Assembly.GetType("RhinoInside.Revit.GH.Components.AddSlopedFloor") is not null;

    public override GH_Exposure Exposure => OfficialComponentInstalled ? GH_Exposure.hidden : GH_Exposure.primary;

    public AddSlopedFloor() : base
    (
        name: "Add Floor (Sloped)",
        nickname: "S-Floor",
        description: "Given its boundary and an optional slope arrow, adds a sloped Floor element to the Revit document",
        category: "RI Tools",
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
                Description = "Document to add the floor to. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Curve
            {
                Name = "Boundary",
                NickName = "B",
                Description = "Closed planar curves on one plane (outer loop first, then holes). The plane may be sloped but not vertical",
                Access = GH_ParamAccess.list
            }
        ),
        new ParamDefinition
        (
            new RirParams.HostObjectType
            {
                Name = "Type",
                NickName = "T",
                Description = "Floor type. Empty uses the document's default floor type",
                Optional = true,
                SelectedBuiltInCategory = ARDB.BuiltInCategory.OST_Floors
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new RirParams.Level
            {
                Name = "Level",
                NickName = "L",
                Description = "Base level. Empty uses the level nearest to the lowest point of the boundary",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Boolean
            {
                Name = "Structural",
                NickName = "S",
                Description = "Whether the floor is structural. Empty means true",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Line
            {
                Name = "Slope Arrow",
                NickName = "SA",
                Description = "Line pointing uphill in plan. Its start point sets the height the floor passes through. " +
                              "Empty computes it from the boundary: from the lowest point up its plane, or across a flat boundary",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Slope",
                NickName = "SL",
                Description = "Slope angle along the slope arrow. Empty takes the slope from the arrow's rise over its run",
                Optional = true,
                AngleParameter = true
            }, ParamRelevance.Primary
        ),
    };

    protected override ParamDefinition[] Outputs => outputs;
    static readonly ParamDefinition[] outputs =
    {
        new ParamDefinition
        (
            new RirParams.Floor
            {
                Name = _Floor_,
                NickName = "F",
                Description = "Sloped floor element"
            }
        )
    };

    const string _Floor_ = "Floor";

    const string BoundaryError = "Boundary must be closed, planar and not vertical. All loops must lie on the same plane.";

    // Same list as RIR's AddFloor / AddSlopedFloor.
    static readonly ARDB.BuiltInParameter[] ExcludeUniqueProperties =
    {
        ARDB.BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM,
        ARDB.BuiltInParameter.ELEM_FAMILY_PARAM,
        ARDB.BuiltInParameter.ELEM_TYPE_PARAM,
        ARDB.BuiltInParameter.LEVEL_PARAM,
        ARDB.BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM,
        ARDB.BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL
    };

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;

        ReconstructElement<ARDB.Floor>
        (
            doc.Value, _Floor_, floor =>
            {
                var document = doc.Value;

                // Boundary (Rhino model units)
                if (!GhInputs.TryGetList(this, DA, "Boundary", out List<Curve> boundary)) return null!;

                var vertexTol = Tolerances.Vertex(document);
                var shortTol = Tolerances.ShortCurve(document);
                var plane = Plane.Unset;
                for (int index = 0; index < boundary.Count; ++index)
                {
                    var loop = boundary[index];
                    if (loop is null) return null!;

                    if (!IsValidLoop(loop, vertexTol, shortTol, out var loopPlane))
                        throw new RuntimeException(BoundaryError);

                    if (index == 0)
                        plane = loopPlane;
                    else if
                    (
                        loopPlane.Normal.IsParallelTo(plane.Normal, Tolerances.Angle) == 0 ||
                        Math.Abs(plane.DistanceTo(loop.PointAtStart)) > vertexTol
                    )
                        throw new RuntimeException(BoundaryError);

                    boundary[index] = loop.Simplify(CurveSimplifyOptions.All & ~CurveSimplifyOptions.Merge, vertexTol, Tolerances.Angle) ?? loop;
                }

                var bbox = BoundingBox.Empty;
                foreach (var loop in boundary)
                    bbox.Union(loop.GetBoundingBox(true));

                if (!bbox.IsValid) return null!;

                // Type
                if (!RirParams.ElementType.GetDataOrDefault(this, DA, "Type", out RirTypes.HostObjectType type, doc, ARDB.ElementTypeGroup.FloorType)) return null!;

                if (type.Value is not ARDB.FloorType floorType)
                    throw new RuntimeException($"Type '{type.Nomen}' is not a valid floor type.");
                if (floorType.IsFoundationSlab)
                    throw new RuntimeException($"'{floorType.Name}' is a foundation slab type. Use 'Add Foundation (Slab)' instead.");

                // Level, nearest to the lowest boundary point (elevation in Rhino model units)
                if (!RirParams.Level.GetDataOrDefault(this, DA, "Level", out RirTypes.Level level, doc, bbox.Min.Z)) return null!;

                var structural = GhInputs.TryGet(this, DA, "Structural", out bool s) ? s : true;

                double? angle = GhInputs.TryGet(this, DA, "Slope", out double a) ? a : null;
                if (angle.HasValue && GhInputs.UsesDegrees(this, "Slope"))
                    angle = Rhino.RhinoMath.ToRadians(angle.Value);

                // Slope arrow (Rhino model units, 3D)
                var arrow = default(Line);
                if (GhInputs.TryGet(this, DA, "Slope Arrow", out Line userArrow))
                {
                    if (userArrow.IsValid && PlanLength(userArrow) >= shortTol)
                        arrow = userArrow;
                    else
                        AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "'Slope Arrow' is too short in plan, so it was computed from 'Boundary'.");
                }

                if (!arrow.IsValid || PlanLength(arrow) < shortTol)
                {
                    var across = SlopeMath.ArrowAcross(SampleVertices(boundary[0]), plane.Normal.ToVec3(), Tolerances.Angle);
                    arrow = new Line(across.A.ToPoint3d(), across.B.ToPoint3d());
                    if (!arrow.IsValid || PlanLength(arrow) < shortTol)
                        throw new RuntimeException(BoundaryError);
                }

                // Revit keeps the slope as rise over run.
                var riseOverRun = angle.HasValue ?
                    SlopeMath.RiseOverRunFromAngle(angle.Value) :
                    SlopeMath.RiseOverRunFromArrow(new Segment3(arrow.From.ToVec3(), arrow.To.ToVec3()));

                // Revit wants horizontal loops and an arrow on their plane: project both to the lowest boundary Z.
                var refZ = bbox.Min.Z;
                var horizontal = new Plane(new Point3d(0.0, 0.0, refZ), Vector3d.ZAxis);
                var plan = new List<Curve>(boundary.Count);
                foreach (var loop in boundary)
                    plan.Add(Curve.ProjectToPlane(loop, horizontal) ?? throw new RuntimeException(BoundaryError));

                var planArrow = new Line
                (
                    new Point3d(arrow.FromX, arrow.FromY, refZ),
                    new Point3d(arrow.ToX, arrow.ToY, refZ)
                );
                var slopeArrow = planArrow.ToLine(); // Rhino model units -> feet

                // Compute
                var result = Reconstruct(floor, document, plan, floorType, level.Value, structural, slopeArrow, riseOverRun);

                if (result is not null)
                {
                    // The arrow's start is where the floor is at its height.
                    var heightAboveLevel = GeometryEncoder.ToInternalLength(arrow.FromZ) - level.Value.GetElevation();
                    SlopedFloorFactory.SetHeightAboveLevel(result, heightAboveLevel);
                    Message = SlopeMath.Format(riseOverRun);
                }

                DA.SetData(_Floor_, result);
                return result!;
            }
        );
    }

    static bool IsValidLoop(Curve loop, double vertexTol, double shortTol, out Plane plane)
    {
        plane = Plane.Unset;
        if (!loop.IsValid || loop.IsShort(shortTol) || !loop.IsClosed) return false;
        if (!loop.TryGetPlane(out plane, vertexTol)) return false;
        return !SlopeMath.IsVertical(plane.Normal.ToVec3(), Tolerances.Angle);
    }

    static double PlanLength(Line line) => new Vector2d(line.ToX - line.FromX, line.ToY - line.FromY).Length;

    /// <summary>Points describing <paramref name="curve"/> for SlopeMath.ArrowAcross: start, the next vertex, then the rest and the Z extremes.</summary>
    static List<Vec3> SampleVertices(Curve curve)
    {
        var points = new List<Point3d>();
        if (curve.TryGetPolyline(out Polyline polyline))
            points.AddRange(polyline);
        else if (curve.DivideByCount(64, true) is double[] parameters)
            points.AddRange(parameters.Select(curve.PointAt));

        if (points.Count < 2)
        {
            points.Clear();
            points.Add(curve.PointAtStart);
            points.Add(curve.PointAtNormalizedLength(0.25));
        }

        if (curve.ExtremeParameters(Vector3d.ZAxis) is double[] extremes)
            points.AddRange(extremes.Select(curve.PointAt));

        return points.ConvertAll(p => p.ToVec3());
    }

    static bool UpdateInteger(ARDB.Parameter? parameter, int value)
    {
        if (parameter is null || parameter.IsReadOnly) return false;
        if (parameter.HasValue && parameter.AsInteger() == value) return true;
        return parameter.Set(value);
    }

    static bool UpdateElementId(ARDB.Parameter? parameter, ARDB.ElementId value)
    {
        if (parameter is null || parameter.IsReadOnly) return false;
        if (parameter.HasValue && parameter.AsElementId() == value) return true;
        return parameter.Set(value);
    }

    static bool Reuse
    (
        ref ARDB.Floor? floor, IList<Curve> plan,
        ARDB.FloorType type, ARDB.Level level, bool structural,
        ARDB.Line slopeArrow, double riseOverRun
    )
    {
        if (floor is null || !floor.IsValidObject) return false;

        // A floor created without a slope arrow can not get one afterwards.
        if (SlopedFloorFactory.FindSlopeArrow(floor) is not ARDB.CurveElement current) return false;

        if (floor.Document.GetElement(floor.SketchId) is not ARDB.Sketch sketch) return false;
        if (!SketchProfile.TrySet(sketch, plan)) return false;

        if (floor.GetTypeId() != type.Id)
        {
            if (!ARDB.Element.IsValidType(floor.Document, new[] { floor.Id }, type.Id)) return false;

            if (floor.ChangeTypeId(type.Id) is ARDB.ElementId id && id != ARDB.ElementId.InvalidElementId)
                floor = floor.Document.GetElement(id) as ARDB.Floor;

            if (floor is null) return false;
        }

        bool succeed = true;
        succeed &= UpdateInteger(floor.get_Parameter(ARDB.BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL), structural ? 1 : 0);
        succeed &= UpdateElementId(floor.get_Parameter(ARDB.BuiltInParameter.LEVEL_PARAM), level.Id);

        // A new arrow moves the current one, at the height the sketch keeps it; an unchanged one stays put.
        var move = (ARDB.Line?) slopeArrow;
        if (current.GeometryCurve is ARDB.Curve curve)
        {
            var z = curve.GetEndPoint(0).Z;
            var start = new ARDB.XYZ(slopeArrow.GetEndPoint(0).X, slopeArrow.GetEndPoint(0).Y, z);
            var end = new ARDB.XYZ(slopeArrow.GetEndPoint(1).X, slopeArrow.GetEndPoint(1).Y, z);
            var tol = floor.Document.Application.VertexTolerance;
            if (curve.GetEndPoint(0).IsAlmostEqualTo(start, tol) && curve.GetEndPoint(1).IsAlmostEqualTo(end, tol))
                move = null;
        }

        succeed &= SlopedFloorFactory.TryUpdateSlope(floor, move, riseOverRun);
        return succeed;
    }

    static ARDB.Floor Create
    (
        ARDB.Document document, IList<Curve> plan,
        ARDB.FloorType type, ARDB.Level level, bool structural,
        ARDB.Line slopeArrow, double riseOverRun
    )
    {
        var loops = plan.Select(GeometryEncoder.ToCurveLoop).ToList(); // Rhino model units -> feet
        return SlopedFloorFactory.Create(document, loops, type.Id, level.Id, structural, slopeArrow, riseOverRun);
    }

    static ARDB.Floor? Reconstruct
    (
        ARDB.Floor? floor, ARDB.Document document, IList<Curve> plan,
        ARDB.FloorType type, ARDB.Level level, bool structural,
        ARDB.Line slopeArrow, double riseOverRun
    )
    {
        if (!Reuse(ref floor, plan, type, level, structural, slopeArrow, riseOverRun))
        {
            // ReplaceElement copies parameters from the old floor (null is allowed); the tracking param deletes it.
            if (floor is not null && !floor.IsValidObject) floor = null;
            floor = floor!.ReplaceElement
            (
                Create(document, plan, type, level, structural, slopeArrow, riseOverRun),
                ExcludeUniqueProperties
            );

            // Necessary to set SpanDirectionAngle right after creation.
            floor.Document.Regenerate();
        }

        if (floor is not null)
            SlopedFloorFactory.SetSpanDirection(floor, slopeArrow);

        return floor;
    }
}
