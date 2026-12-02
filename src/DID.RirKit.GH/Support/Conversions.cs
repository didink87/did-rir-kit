using System;
using System.Collections.Generic;
using DID.RirKit.Core;
using Rhino.Geometry;
using RhinoInside.Revit.Convert.Geometry;
using RhinoInside.Revit.GH.Exceptions;
using ARDB = Autodesk.Revit.DB;

namespace DID.RirKit.GH.Support;

/// <summary>
/// Plain value conversions between RhinoCommon, Revit and Core types. No unit scaling happens here:
/// lengths keep the units of their source. Rhino ↔ Revit scaling goes through RIR's GeometryEncoder/Decoder.
/// </summary>
static class Conversions
{
    public static Vec3 ToVec3(this Point3d p) => new(p.X, p.Y, p.Z);

    public static Vec3 ToVec3(this Vector3d v) => new(v.X, v.Y, v.Z);

    public static Vec3 ToVec3(this ARDB.XYZ p) => new(p.X, p.Y, p.Z);

    public static Point3d ToPoint3d(this Vec3 v) => new(v.X, v.Y, v.Z);

    /// <summary>True when <paramref name="curve"/> is a straight segment within <paramref name="tolerance"/>.</summary>
    public static bool TryGetLine(Curve curve, double tolerance, out Line line)
    {
        line = Line.Unset;
        if (curve is null || !curve.IsValid || curve.IsClosed) return false;
        if (!curve.IsLinear(tolerance)) return false;

        line = new Line(curve.PointAtStart, curve.PointAtEnd);
        return line.IsValid && line.Length > tolerance;
    }

    /// <summary>
    /// Stair run curves to Core inputs (internal feet). A line becomes <see cref="RunKind.Line"/>; an arc becomes <see cref="RunKind.Arc"/> with its centre,
    /// radius and signed sweep (positive = counter-clockwise seen from +Z, from the arc plane normal against +Z); a polyline or polycurve is exploded in order,
    /// each segment being a line or an arc. Anything else throws <see cref="RuntimeException"/>. An arc whose plane is not horizontal is refused (use a horizontal arc); lines keep their plan
    /// projection (start and end keep their Z, so the factory notes that the curve was projected). <paramref name="tolerance"/> is in Rhino model units.
    /// </summary>
    /// <summary>The corners (internal feet, plan view) of a closed polyline curve, in order, without the repeated first point. A polyline or a polycurve of lines is accepted.</summary>
    public static IReadOnlyList<Vec3> ToTopLandingCorners(Curve curve)
    {
        if (curve is null || !curve.IsValid) throw new RuntimeException("The top landing curve is not valid.");
        if (!curve.IsClosed || !curve.TryGetPolyline(out var polyline))
            throw new RuntimeException("The top landing must be a closed polyline (straight edges only).");
        var corners = new List<Vec3>();
        for (var i = 0; i < polyline.Count - 1; i++) corners.Add(Feet(polyline[i]));
        if (corners.Count < 3) throw new RuntimeException("The top landing needs at least 3 corners.");
        return corners;
    }

    public static IReadOnlyList<StairRunInput> ToStairRunInputs(IEnumerable<Curve> curves, double tolerance)
    {
        var result = new List<StairRunInput>();
        foreach (var curve in curves)
        {
            if (curve is null || !curve.IsValid) throw new RuntimeException("A run curve is not valid.");
            if (TryOne(curve, tolerance, out var one)) { result.Add(one); continue; }

            var segments = curve.DuplicateSegments();
            if (segments is null || segments.Length < 2 || curve.IsClosed && segments.Length < 3)
                throw new RuntimeException("Runs only accepts lines and horizontal arcs (a tilted arc is refused; use a horizontal arc)");
            foreach (var segment in segments)
            {
                if (!TryOne(segment, tolerance, out var part)) throw new RuntimeException("Runs only accepts lines and horizontal arcs (a tilted arc is refused; use a horizontal arc)");
                result.Add(part);
            }
        }
        return result;
    }

    static bool TryOne(Curve curve, double tolerance, out StairRunInput input)
    {
        input = default;
        if (TryGetLine(curve, tolerance, out var line))
        {
            input = new StairRunInput(RunKind.Line, Feet(line.From), Feet(line.To), Vec3.Zero, 0, 0);
            return true;
        }
        if (!TryGetPlanArc(curve, tolerance, out var arc)) return false;

        var sign = arc.Plane.Normal.Z < 0 ? -1.0 : 1.0;
        var center = arc.Center;
        input = new StairRunInput(RunKind.Arc, Feet(curve.PointAtStart), Feet(curve.PointAtEnd), Feet(new Point3d(center.X, center.Y, 0)),
            GeometryEncoder.ToInternalLength(arc.Radius), sign * arc.Angle);
        return true;
    }

    static bool TryGetPlanArc(Curve curve, double tolerance, out Arc arc)
    {
        arc = Arc.Unset;
        if (curve.TryGetArc(out arc, tolerance) && arc.IsValid && Math.Abs(arc.Plane.Normal.Z) > 1 - 1e-6) return true;

        var plan = Curve.ProjectToPlane(curve, Plane.WorldXY);
        return plan is not null && plan.TryGetArc(out arc, tolerance) && arc.IsValid && Math.Abs(arc.Plane.Normal.Z) > 1 - 1e-6;
    }

    static Vec3 Feet(Point3d p) => new(GeometryEncoder.ToInternalLength(p.X), GeometryEncoder.ToInternalLength(p.Y), GeometryEncoder.ToInternalLength(p.Z));
}
