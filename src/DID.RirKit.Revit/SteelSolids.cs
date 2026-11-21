using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using DID.RirKit.Core;

namespace DID.RirKit.Revit;

/// <summary>Builds the Revit solids of steel plates, bolts and anchor rods. All lengths in feet.</summary>
public static class SteelSolids
{
    internal static XYZ ToXyz(Vec3 v) => new(v.X, v.Y, v.Z);

    /// <summary>
    /// Plate: the outline shifted to the bottom face along the normal and extruded by the thickness, minus
    /// cylinders (axis = plate normal, longer than the plate) at the hole centres. Callers validate the holes
    /// with <see cref="SteelShapes.ValidateHoles"/> first.
    /// </summary>
    public static Solid Plate(PlateRecord r, IReadOnlyList<XYZ> holeCenters, double holeDiameter, ElementId materialId)
    {
        var options = new SolidOptions(materialId, ElementId.InvalidElementId);
        var n = r.Outline.Normal.Unit();
        var (bottom, _) = SteelShapes.PlateFaces(r.Thickness, r.Justification);
        var pts = r.Outline.Points;

        var loop = new CurveLoop();
        for (var i = 0; i < pts.Count; i++)
        {
            var a = ToXyz(pts[i] + n * bottom);
            var b = ToXyz(pts[(i + 1) % pts.Count] + n * bottom);
            loop.Append(Line.CreateBound(a, b));
        }

        var plate = GeometryCreationUtilities.CreateExtrusionGeometry(new[] { loop }, ToXyz(n), r.Thickness, options);
        if (holeCenters.Count == 0) return plate;

        var frame = FastenerFrame.At(pts[0], n);
        var margin = r.Thickness;
        var radius = holeDiameter / 2;
        try
        {
            foreach (var c in holeCenters)
            {
                var onBottom = FastenerFrame.ProjectToPlane(new Vec3(c.X, c.Y, c.Z), pts[0] + n * bottom, n);
                var cyl = Cylinder(new FastenerFrame(onBottom, frame.XAxis, frame.YAxis, frame.Axis), radius, -margin, r.Thickness + margin, options);
                plate = BooleanOperationsUtils.ExecuteBooleanOperation(plate, cyl, BooleanOperationsType.Difference);
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            throw new InvalidOperationException("Cutting the holes out of the steel plate failed (plate hole step): " + ex.Message, ex);
        }
        return plate;
    }

    /// <summary>Hex head, round shank and hex nut along the fastener axis.</summary>
    public static IList<GeometryObject> Bolt(FastenerFrame f, BoltLayout l, double d, ElementId materialId)
    {
        var options = new SolidOptions(materialId, ElementId.InvalidElementId);
        return new List<GeometryObject>
        {
            HexPrism(f, l.AcrossFlats, l.HeadFrom, l.HeadTo, options),
            Cylinder(f, d / 2, l.ShankFrom, l.HeadFrom, options),
            HexPrism(f, l.AcrossFlats, l.NutFrom, l.NutTo, options),
        };
    }

    /// <summary>Round rod, square washer and hex nut along the fastener axis.</summary>
    public static IList<GeometryObject> Anchor(FastenerFrame f, AnchorLayout l, double d, ElementId materialId)
    {
        var options = new SolidOptions(materialId, ElementId.InvalidElementId);
        return new List<GeometryObject>
        {
            Cylinder(f, d / 2, l.RodFrom, l.RodTo, options),
            SquarePrism(f, l.WasherSide, l.WasherFrom, l.WasherTo, options),
            HexPrism(f, l.AcrossFlats, l.NutFrom, l.NutTo, options),
        };
    }

    private static Solid Extrude(CurveLoop loop, FastenerFrame f, double from, double to, SolidOptions options)
        => GeometryCreationUtilities.CreateExtrusionGeometry(new[] { loop }, ToXyz(f.Axis), to - from, options);

    // Cylinder from two half circles, in the plane at 'from' along the axis, extruded to 'to'.
    private static Solid Cylinder(FastenerFrame f, double radius, double from, double to, SolidOptions options)
    {
        var centre = ToXyz(f.Origin + f.Axis * from);
        var x = ToXyz(f.XAxis);
        var y = ToXyz(f.YAxis);
        var loop = new CurveLoop();
        loop.Append(Arc.Create(centre, radius, 0, Math.PI, x, y));
        loop.Append(Arc.Create(centre, radius, Math.PI, 2 * Math.PI, x, y));
        return Extrude(loop, f, from, to, options);
    }

    private static Solid HexPrism(FastenerFrame f, double acrossFlats, double from, double to, SolidOptions options)
    {
        var plane = f with { Origin = f.Origin + f.Axis * from };
        var hex = SteelShapes.Hexagon(plane, acrossFlats);
        var loop = new CurveLoop();
        for (var i = 0; i < hex.Count; i++)
            loop.Append(Line.CreateBound(ToXyz(hex[i]), ToXyz(hex[(i + 1) % hex.Count])));
        return Extrude(loop, f, from, to, options);
    }

    private static Solid SquarePrism(FastenerFrame f, double side, double from, double to, SolidOptions options)
    {
        var o = f.Origin + f.Axis * from;
        var h = side / 2;
        var p = new[]
        {
            o + f.XAxis * -h + f.YAxis * -h,
            o + f.XAxis * h + f.YAxis * -h,
            o + f.XAxis * h + f.YAxis * h,
            o + f.XAxis * -h + f.YAxis * h,
        };
        var loop = new CurveLoop();
        for (var i = 0; i < 4; i++)
            loop.Append(Line.CreateBound(ToXyz(p[i]), ToXyz(p[(i + 1) % 4])));
        return Extrude(loop, f, from, to, options);
    }
}
