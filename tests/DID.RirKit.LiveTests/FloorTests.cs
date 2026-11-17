using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using DID.RirKit.Core;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>
/// SlopedFloorFactory against a live document. Every floor is 10 m x 4 m
/// (X 0..10000 mm, Y 0..4000 mm) on the lowest level; geometry is measured on the
/// top face after doc.Regenerate().
/// </summary>
public static class FloorTests
{
    private const double MmPerFoot = 304.8;
    private const double WidthMm = 10000;
    private const double DepthMm = 4000;

    [LiveTest]
    public static void Floor_ArrowAndAngle_10Degrees(Document doc)
    {
        var level = AnyLevel(doc);
        var floor = CreateRect(doc, level, ArrowAlongY(level), Math.Tan(Deg(10)));
        doc.Regenerate();

        double rise = TopZAtYMm(floor, DepthMm) - TopZAtYMm(floor, 0);
        AssertNear(DepthMm * Math.Tan(Deg(10)), rise, 1.0, "top-face rise from Y=0 to Y=4000 mm");
    }

    [LiveTest]
    public static void Floor_FlatBoundary_AngleOnly(Document doc)
    {
        var level = AnyLevel(doc);
        var z = level.ProjectElevation;
        var vertices = new List<Vec3>
        {
            new(0, 0, z),
            new(WidthMm / MmPerFoot, 0, z),
            new(WidthMm / MmPerFoot, DepthMm / MmPerFoot, z),
            new(0, DepthMm / MmPerFoot, z),
        };
        var seg = SlopeMath.ArrowAcross(vertices, Vec3.UnitZ, doc.Application.AngleTolerance);
        var arrow = Line.CreateBound(new XYZ(seg.A.X, seg.A.Y, seg.A.Z), new XYZ(seg.B.X, seg.B.Y, seg.B.Z));

        var floor = CreateRect(doc, level, arrow, Math.Tan(Deg(5)));
        doc.Regenerate();

        AssertTrue(floor.IsValidObject, "floor should be valid");
        var (minZ, maxZ) = TopZRangeMm(floor);
        AssertTrue(maxZ - minZ > 0, $"top-face Z span should be > 0 mm, was {maxZ - minZ:R}");
        // The flat-boundary arrow points +Y over the 4000 mm depth, so the span is 4000 tan 5deg.
        AssertNear(DepthMm * Math.Tan(Deg(5)), maxZ - minZ, 1.0, "top-face Z span for 5 degrees");
    }

    [LiveTest]
    public static void Floor_ZeroSlope_IsFlat(Document doc)
    {
        var level = AnyLevel(doc);
        var floor = CreateRect(doc, level, ArrowAlongY(level), 0);
        doc.Regenerate();

        var (minZ, maxZ) = TopZRangeMm(floor);
        AssertTrue(maxZ - minZ < 0.01, $"top-face Z span should be < 0.01 mm, was {maxZ - minZ:R}");
    }

    [LiveTest]
    public static void Floor_FindSlopeArrow_NotNull(Document doc)
    {
        var level = AnyLevel(doc);
        var floor = CreateRect(doc, level, ArrowAlongY(level), Math.Tan(Deg(5)));
        doc.Regenerate();

        var arrow = SlopedFloorFactory.FindSlopeArrow(floor);
        AssertTrue(arrow is not null, "FindSlopeArrow returned null for a floor created with an arrow");
        AssertTrue(arrow!.get_Parameter(BuiltInParameter.SPECIFY_SLOPE_OR_OFFSET) is not null,
            "returned element has no SPECIFY_SLOPE_OR_OFFSET parameter");
    }

    [LiveTest]
    public static void Floor_TryUpdateSlope_ChangesSlope(Document doc)
    {
        var level = AnyLevel(doc);
        var arrow = ArrowAlongY(level);
        var floor = CreateRect(doc, level, arrow, Math.Tan(Deg(5)));
        doc.Regenerate();

        double riseBefore = TopZAtYMm(floor, DepthMm) - TopZAtYMm(floor, 0);
        AssertNear(DepthMm * Math.Tan(Deg(5)), riseBefore, 1.0, "rise before update (5 degrees)");

        bool updated = SlopedFloorFactory.TryUpdateSlope(floor, arrow, Math.Tan(Deg(10)));
        AssertTrue(updated, "TryUpdateSlope returned false for a floor with an arrow");
        doc.Regenerate();

        double riseAfter = TopZAtYMm(floor, DepthMm) - TopZAtYMm(floor, 0);
        AssertNear(DepthMm * Math.Tan(Deg(10)), riseAfter, 1.0, "rise after update (10 degrees)");
    }

    [LiveTest]
    public static void Floor_SetHeightAboveLevel(Document doc)
    {
        var level = AnyLevel(doc);
        var floor = CreateRect(doc, level, ArrowAlongY(level), Math.Tan(Deg(5)));
        doc.Regenerate();
        double minBefore = BoundingMinZMm(floor);

        SlopedFloorFactory.SetHeightAboveLevel(floor, 300 / MmPerFoot);
        doc.Regenerate();
        double minAfter = BoundingMinZMm(floor);

        AssertNear(300, minAfter - minBefore, 0.01, "bounding-box min Z should rise 300 mm");
    }

    // ---- helpers ----

    private static double Deg(double degrees) => degrees * Math.PI / 180.0;

    private static Line ArrowAlongY(Level level)
    {
        var lift = new XYZ(0, 0, level.ProjectElevation);
        return Line.CreateBound(Mm(0, 0, 0) + lift, Mm(0, DepthMm, 0) + lift);
    }

    private static Floor CreateRect(Document doc, Level level, Line arrow, double riseOverRun)
    {
        var loops = new List<CurveLoop> { RectangleMm(0, 0, WidthMm, DepthMm, level.ProjectElevation) };
        var floor = SlopedFloorFactory.Create(doc, loops, AnyFloorType(doc).Id, level.Id,
            structural: false, arrow, riseOverRun);
        AssertTrue(floor is not null, "SlopedFloorFactory.Create returned null");
        return floor;
    }

    /// <summary>Triangulated vertices (mm) of the floor's top face(s).</summary>
    private static List<XYZ> TopFacePointsMm(Floor floor)
    {
        var points = new List<XYZ>();
        foreach (var reference in HostObjectUtils.GetTopFaces(floor))
        {
            if (floor.GetGeometryObjectFromReference(reference) is not Face face) continue;
            var mesh = face.Triangulate();
            for (int i = 0; i < mesh.Vertices.Count; i++)
                points.Add(mesh.Vertices[i] * MmPerFoot);
        }
        AssertTrue(points.Count > 0, "floor has no top-face geometry");
        return points;
    }

    private static (double Min, double Max) TopZRangeMm(Floor floor)
    {
        var pts = TopFacePointsMm(floor);
        return (pts.Min(p => p.Z), pts.Max(p => p.Z));
    }

    /// <summary>Mean Z (mm) of top-face vertices lying on the edge Y = yMm (within 1 mm).</summary>
    private static double TopZAtYMm(Floor floor, double yMm)
    {
        var onEdge = TopFacePointsMm(floor).Where(p => Math.Abs(p.Y - yMm) < 1.0).ToList();
        AssertTrue(onEdge.Count > 0, $"no top-face vertex on edge Y={yMm} mm");
        return onEdge.Average(p => p.Z);
    }

    private static double BoundingMinZMm(Floor floor)
    {
        var box = floor.get_BoundingBox(null);
        AssertTrue(box is not null, "floor has no bounding box");
        return box!.Min.Z * MmPerFoot;
    }
}
