using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DID.RirKit.Core;
using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace DID.RirKit.GH.Support;

/// <summary>
/// <see cref="Solid"/> is the finished plate, <see cref="Unholed"/> the same plate before the holes, <see cref="Base"/> the input surface
/// with its face normals turned the way the plate uses them.
/// </summary>
sealed record CurvedPlate(Brep Solid, Brep Unholed, Brep Base);

/// <summary>
/// Curved steel plate geometry, RhinoCommon only. Lengths are in the units of the input (model units for
/// <see cref="Build"/> and <see cref="Signature"/>, feet for <see cref="Span"/>). Failures are <see cref="ArgumentException"/>.
/// </summary>
static class CurvedPlateGeometry
{
    const double MaxHoleTilt = 75;          // degrees between hole axis and surface normal
    const int CurvatureGrid = 25;           // samples per face direction
    const int TrimSamples = 32;             // samples per trim edge
    const int RimSamples = 32;              // lines around a hole used to size its cutter
    const double SpanTolerance = 1e-5;      // feet: largest intersection tolerance of Span

    public static CurvedPlate Build(Brep surface, double thickness, int justification, bool flip,
        IReadOnlyList<Plane> holePlanes, IReadOnlyList<double> diameters, double tol)
    {
        if (!(tol > 0)) throw new ArgumentException("Tolerance must be greater than zero.");
        if (surface is null || !surface.IsValid) throw new ArgumentException("Surface is not valid.");
        if (surface.IsSolid) throw new ArgumentException("Surface must be open, not a closed solid.");
        if (!(thickness > tol) || double.IsInfinity(thickness)) throw new ArgumentException("Thickness must be greater than the tolerance.");
        if (justification is < 0 or > 2) throw new ArgumentException("Justification must be 0 (Bottom), 1 (Center) or 2 (Top).");

        var holeCount = holePlanes?.Count ?? 0;
        if (holeCount > 0)
        {
            var count = diameters?.Count ?? 0;
            if (count != 1 && count != holeCount)
                throw new ArgumentException($"Hole Diameter needs one value or one per hole ({holeCount}), got {count}.");
            for (var i = 0; i < holeCount; i++)
            {
                var d = diameters![count == 1 ? 0 : i];
                if (!(d > 2 * tol) || double.IsInfinity(d)) throw new ArgumentException($"Hole {i}: the diameter must be greater than zero.");
            }
        }

        var oriented = Orient(surface, flip);

        var bottom = justification switch { 0 => 0.0, 1 => -thickness / 2, _ => -thickness };
        CheckCurvature(oriented, thickness, bottom, bottom + thickness);

        var start = bottom == 0 ? oriented : Shift(oriented, bottom, tol);
        var unholed = Thicken(start, thickness, tol);

        var solid = unholed;
        for (var i = 0; i < holeCount; i++)
            solid = Drill(solid, unholed, oriented, holePlanes![i], diameters![diameters.Count == 1 ? 0 : i] / 2, thickness, bottom, tol, i);

        if (ReferenceEquals(solid, unholed)) solid = unholed.DuplicateBrep();
        return new CurvedPlate(solid, unholed, oriented);
    }

    /// <summary>"cplate|" + SHA-256 of the input data rounded to the tolerance; no Rhino binary serialisation.</summary>
    public static string Signature(Brep surface, double thickness, int justification, bool flip,
        IReadOnlyList<Plane> holePlanes, IReadOnlyList<double> diameters, long materialId, double tol)
    {
        if (!(tol > 0)) throw new ArgumentException("Tolerance must be greater than zero.");
        if (surface is null) throw new ArgumentException("Surface is not valid.");

        var text = new StringBuilder();
        void Raw(string s) => text.Append(s).Append(';');
        void Int(long v) => Raw(v.ToString(CultureInfo.InvariantCulture));
        void Num(double v, double step)
        {
            var q = Math.Round(v / step, MidpointRounding.AwayFromZero);
            if (q == 0) q = 0; // normalise -0
            Raw(q.ToString("R", CultureInfo.InvariantCulture));
        }
        void Point(Point3d p) { Num(p.X, tol); Num(p.Y, tol); Num(p.Z, tol); }

        Raw("v1");                          // version of this text layout
        Int(surface.Faces.Count);
        foreach (var face in surface.Faces)
        {
            var nurbs = face.UnderlyingSurface().ToNurbsSurface()
                ?? throw new ArgumentException("Surface cannot be read as NURBS.");
            Raw("face");
            Int(face.OrientationIsReversed ? 1 : 0);
            Int(nurbs.OrderU); Int(nurbs.OrderV);
            Int(nurbs.Points.CountU); Int(nurbs.Points.CountV);
            for (var u = 0; u < nurbs.Points.CountU; u++)
                for (var v = 0; v < nurbs.Points.CountV; v++)
                {
                    var cp = nurbs.Points.GetControlPoint(u, v);
                    Point(cp.Location);
                    Num(cp.Weight, 1e-8);
                }
            foreach (var knot in nurbs.KnotsU) Num(knot, 1e-6);
            Raw("v");
            foreach (var knot in nurbs.KnotsV) Num(knot, 1e-6);

            Int(face.Loops.Count);
            foreach (var loop in face.Loops)
            {
                Raw("loop");
                Int((int)loop.LoopType);
                foreach (var trim in loop.Trims)
                {
                    var edge = trim.Edge;
                    if (edge is null) continue; // singular trim
                    Raw("edge");
                    for (var k = 0; k <= TrimSamples; k++)
                        Point(edge.PointAt(edge.Domain.ParameterAt((double)k / TrimSamples)));
                }
            }
        }

        Raw("numbers");
        Num(thickness, tol);
        Int(justification);
        Int(flip ? 1 : 0);
        Int(materialId);
        Int(holePlanes?.Count ?? 0);
        if (holePlanes is { Count: > 0 })
        {
            // A hole depends only on the plane origin and Z axis.
            foreach (var plane in holePlanes)
            {
                Point(plane.Origin);
                var z = plane.ZAxis;
                Num(z.X, 1e-6); Num(z.Y, 1e-6); Num(z.Z, 1e-6);
            }
            Int(diameters?.Count ?? 0);
            if (diameters is not null)
                foreach (var d in diameters) Num(d, tol);
        }

        return "cplate|" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }

    /// <summary>
    /// Where the line through <paramref name="point"/> along <paramref name="unitAxis"/> is inside the plate, as parameters from the point.
    /// On a folded plate the pass containing the point, otherwise the nearest one, is returned.
    /// </summary>
    public static AxisSpan Span(Brep unholedFeet, Point3d point, Vector3d unitAxis, double tol)
    {
        const string miss = "The fastener axis misses the curved plate.";
        if (unholedFeet is null || !unholedFeet.IsSolid) throw new ArgumentException("The curved plate is not a solid.");
        var axis = unitAxis;
        if (!point.IsValid || !axis.Unitize()) throw new ArgumentException("The fastener axis has zero length.");

        // Tighter than the Revit vertex tolerance (about 0.16 mm), so the ends of the span, and with them the grip, are accurate.
        var spans = InsideSpans(unholedFeet, point, axis, Math.Min(tol, SpanTolerance));
        if (spans.Count == 0) throw new ArgumentException(miss);

        var best = spans.OrderBy(s => Distance(s)).First();
        return new AxisSpan(best.From, best.To);
    }

    /// <summary>How far parameter 0 is from the span.</summary>
    static double Distance((double From, double To) span) => Math.Max(0, Math.Max(span.From, -span.To));

    /// <summary>Every pass of the line through the solid, as parameters from <paramref name="point"/>.</summary>
    static List<(double From, double To)> InsideSpans(Brep solid, Point3d point, Vector3d axis, double tol)
    {
        var hits = AxisHits(solid, point, axis, tol, out var overlaps);
        var cuts = hits.Concat(overlaps).Select(p => (p - point) * axis).OrderBy(s => s).ToList();
        for (var i = cuts.Count - 1; i > 0; i--)
            if (cuts[i] - cuts[i - 1] <= tol) cuts.RemoveAt(i);

        // Intervals are classified by their midpoint, so grazing and double hits on edges do not upset the pairing.
        var spans = new List<(double From, double To)>();
        for (var i = 0; i + 1 < cuts.Count; i++)
        {
            if (!solid.IsPointInside(point + axis * ((cuts[i] + cuts[i + 1]) / 2), tol, true)) continue;
            if (spans.Count > 0 && spans[^1].To == cuts[i]) spans[^1] = (spans[^1].From, cuts[i + 1]);
            else spans.Add((cuts[i], cuts[i + 1]));
        }
        return spans;
    }

    /// <summary>Unit plate normal (face orientation respected) at the point of <paramref name="orientedBase"/> closest to <paramref name="point"/>.</summary>
    public static Vector3d NormalNear(Brep orientedBase, Point3d point)
    {
        if (orientedBase is null ||
            !orientedBase.ClosestPoint(point, out var closest, out var component, out var u, out var v, 0, out _))
            throw new ArgumentException("No point of the plate surface is near the given point.");

        BrepFace face;
        if (component.ComponentIndexType == ComponentIndexType.BrepFace)
            face = orientedBase.Faces[component.Index];
        else
        {
            // On an edge or vertex the returned parameters are not face parameters.
            var edge = component.ComponentIndexType == ComponentIndexType.BrepEdge
                ? orientedBase.Edges[component.Index]
                : orientedBase.Edges[orientedBase.Vertices[component.Index].EdgeIndices()[0]];
            face = orientedBase.Faces[edge.AdjacentFaces()[0]];
            if (!face.ClosestPoint(closest, out u, out v)) throw new ArgumentException("No point of the plate surface is near the given point.");
        }

        var normal = FaceNormal(face, u, v);
        if (!normal.IsValid || normal.IsZero) throw new ArgumentException("The plate surface has no normal at this point.");
        return normal;
    }

    static Vector3d FaceNormal(BrepFace face, double u, double v)
    {
        var n = face.UnderlyingSurface().NormalAt(u, v);
        if (!n.Unitize()) return Vector3d.Zero;
        return face.OrientationIsReversed ? -n : n;
    }

    /// <summary>Parameters inside the trimmed face: a grid, then points on the trims.</summary>
    static IEnumerable<(double U, double V, bool OnTrim)> Samples(BrepFace face, int grid)
    {
        var du = face.Domain(0);
        var dv = face.Domain(1);
        for (var i = 0; i < grid; i++)
            for (var k = 0; k < grid; k++)
            {
                var u = du.ParameterAt((i + 0.5) / grid);
                var v = dv.ParameterAt((k + 0.5) / grid);
                if (face.IsPointOnFace(u, v) != PointFaceRelation.Exterior) yield return (u, v, false);
            }
        foreach (var trim in face.Brep.Trims.Where(t => t.Face.FaceIndex == face.FaceIndex))
            for (var k = 0; k <= 8; k++)
            {
                var p = trim.PointAt(trim.Domain.ParameterAt(k / 8.0));
                yield return (p.X, p.Y, true);
            }
    }

    /// <summary>A copy whose normals point up on average (kept as they are when level), then flipped on request.</summary>
    static Brep Orient(Brep surface, bool flip)
    {
        var copy = surface.DuplicateBrep();
        double sum = 0;
        var count = 0;
        foreach (var face in copy.Faces)
        {
            var samples = Samples(face, CurvatureGrid).ToList();
            var inner = samples.Where(s => !s.OnTrim).ToList();
            foreach (var s in inner.Count > 0 ? inner : samples)
            {
                var n = FaceNormal(face, s.U, s.V);
                if (n.IsZero) continue;
                sum += n.Z;
                count++;
            }
        }
        if (count > 0 && sum / count < -1e-9) copy.Flip();
        if (flip) copy.Flip();
        return copy;
    }

    /// <summary>
    /// The plate occupies offsets [low, high] along the normal. Where it reaches towards the concave side of the surface,
    /// the thickness must stay below the radius of curvature there, otherwise the offset folds over itself.
    /// </summary>
    static void CheckCurvature(Brep oriented, double thickness, double low, double high)
    {
        foreach (var face in oriented.Faces)
        {
            var srf = face.UnderlyingSurface();
            foreach (var s in Samples(face, CurvatureGrid))
            {
                var curvature = srf.CurvatureAt(s.U, s.V);
                if (curvature is null) continue;
                var n = FaceNormal(face, s.U, s.V);
                if (n.IsZero) continue;
                for (var i = 0; i < 2; i++)
                {
                    if (!(Math.Abs(curvature.Kappa(i)) > 1e-12)) continue;
                    var circle = curvature.OsculatingCircle(i);
                    var radius = circle.Radius;
                    if (!(radius > 0) || thickness < radius * (1 - 1e-6)) continue;
                    var towardsNormal = (circle.Center - curvature.Point) * n > 0;
                    if (towardsNormal ? high > 0 : low < 0)
                        throw new ArgumentException(string.Format(CultureInfo.InvariantCulture,
                            "Thickness {0:0.###} is not smaller than the minimum curvature radius {1:0.###} on the concave side of the surface.",
                            thickness, radius));
                }
            }
        }
    }

    /// <summary>The surface moved <paramref name="distance"/> along its normals, keeping the same normal side.</summary>
    static Brep Shift(Brep oriented, double distance, double tol)
    {
        var result = Brep.CreateOffsetBrep(oriented, distance, false, false, tol, out _, out _);
        if (result is not { Length: 1 } || result[0] is null || !result[0].IsValid)
            throw new ArgumentException("The surface cannot be offset into one piece for this thickness and justification.");

        var shifted = result[0];
        var face = shifted.Faces[0];
        var sample = Samples(face, 5).First();
        var normal = FaceNormal(face, sample.U, sample.V);
        if (normal * NormalNear(oriented, face.PointAt(sample.U, sample.V)) < 0) shifted.Flip();
        return shifted;
    }

    static Brep Thicken(Brep start, double thickness, double tol)
    {
        var result = Brep.CreateOffsetBrep(start, thickness, true, false, tol, out _, out _);
        if (result is not { Length: 1 } || result[0] is null || !result[0].IsSolid || !result[0].IsValid)
            throw new ArgumentException("The surface cannot be thickened into one valid solid; reduce the thickness or simplify the surface.");
        var solid = result[0];
        if (solid.SolidOrientation == BrepSolidOrientation.Inward) solid.Flip();
        return solid;
    }

    /// <summary>Points where the line through <paramref name="point"/> meets the faces; overlap curve ends are reported separately.</summary>
    static Point3d[] AxisHits(Brep brep, Point3d point, Vector3d axis, double tol, out List<Point3d> overlapEnds)
    {
        var box = brep.GetBoundingBox(true);
        var reach = point.DistanceTo(box.Center) + box.Diagonal.Length + 1;
        using var line = new LineCurve(point - axis * reach, point + axis * reach);
        if (!Intersection.CurveBrep(line, brep, tol, out var overlaps, out var points))
            throw new ArgumentException("The axis could not be intersected with the plate.");
        overlapEnds = new List<Point3d>();
        foreach (var overlap in overlaps ?? Array.Empty<Curve>())
        {
            overlapEnds.Add(overlap.PointAtStart);
            overlapEnds.Add(overlap.PointAtEnd);
        }
        return points ?? Array.Empty<Point3d>();
    }

    static Brep Drill(Brep solid, Brep unholed, Brep oriented, Plane plane, double radius, double thickness, double bottom, double tol, int index)
    {
        ArgumentException Error(string reason) => new($"Hole {index}: {reason}");

        var axis = plane.ZAxis;
        if (!plane.IsValid || !plane.Origin.IsValid || !axis.Unitize()) throw Error("the plane is not valid.");

        var hits = AxisHits(oriented, plane.Origin, axis, tol, out var overlapEnds);
        if (overlapEnds.Count > 0) throw Error("the plane axis runs along the surface.");
        if (hits.Length == 0) throw Error("the plane axis does not pass through the surface.");
        var centre = hits.OrderBy(p => p.DistanceToSquared(plane.Origin)).First();

        var normal = NormalNear(oriented, centre);
        var cos = Math.Min(1, Math.Abs(axis * normal));
        var tilt = Math.Acos(cos) * 180 / Math.PI;
        if (tilt > MaxHoleTilt)
            throw Error(string.Format(CultureInfo.InvariantCulture, "the axis is {0:0.#} degrees from the surface normal; the limit is {1}.", tilt, MaxHoleTilt));

        // How far from its centre on the surface a hole reaches anywhere in the thickness: a tilted hole is an ellipse
        // (r / cos) whose centre drifts sideways with the offset. Vertical holes reach exactly their radius.
        var tan = Math.Tan(Math.Acos(cos));
        var clearance = radius / cos + Math.Max(Math.Abs(bottom), Math.Abs(bottom + thickness)) * tan;
        foreach (var edge in oriented.DuplicateNakedEdgeCurves(true, true))
            if (edge.ClosestPoint(centre, out var t) && edge.PointAt(t).DistanceTo(centre) < clearance)
                throw Error("it cuts the plate edge.");

        var (from, to, middle) = CutterExtent(unholed, centre, axis, normal, radius, thickness, bottom, tol, Error);
        var circle = new Circle(new Plane(centre + axis * from, axis), radius);
        var cutter = new Cylinder(circle, to - from).ToBrep(true, true);
        if (cutter.SolidOrientation == BrepSolidOrientation.Inward) cutter.Flip();

        var result = Brep.CreateBooleanDifference(solid, cutter, tol);
        if (result is not { Length: 1 } || result[0] is null || !result[0].IsSolid || !result[0].IsValid)
            throw Error("it could not be cut into one valid solid.");
        var holed = result[0];
        if (holed.SolidOrientation == BrepSolidOrientation.Inward) holed.Flip();
        if (holed.IsPointInside(middle, tol, true))
            throw Error("it did not cut the plate.");
        return holed;
    }

    /// <summary>
    /// Where the hole cutter starts and ends along the axis, measured from <paramref name="centre"/>: just beyond the two plate
    /// faces over the footprint of the hole, so that nearby folds of the plate are not touched. A flat plate gives the offset range
    /// divided by the cosine plus radius * tan(tilt); curvature and creases are measured on lines parallel to the axis.
    /// <c>Middle</c> is the point on the axis half way through the plate. Refuses the hole when the plate cannot be found on one
    /// of those lines, or when another pass of the plate along one of them lies within the cutter.
    /// </summary>
    static (double From, double To, Point3d Middle) CutterExtent(Brep unholed, Point3d centre, Vector3d axis, Vector3d normal,
        double radius, double thickness, double bottom, double tol, Func<string, ArgumentException> error)
    {
        var c = axis * normal;              // signed: the axis may point against the plate normal
        var tan = Math.Sqrt(Math.Max(0, 1 - c * c)) / Math.Abs(c);
        var middle = (bottom + thickness / 2) / c;
        var from = Math.Min(bottom / c, (bottom + thickness) / c) - radius * tan;
        var to = Math.Max(bottom / c, (bottom + thickness) / c) + radius * tan;

        // First direction along the tilt, so the extreme lines of a tilted hole are sampled exactly.
        var x = normal - axis * c;
        if (x.Length < 1e-9) x.PerpendicularTo(axis);
        x.Unitize();
        var y = Vector3d.CrossProduct(axis, x);

        var centreMiddle = middle;
        var others = new List<(double From, double To)>();      // other passes of the plate, from the centre like from and to
        foreach (var (ring, count) in new[] { (0.0, 1), (radius / 2, RimSamples / 4), (radius, RimSamples) })
            for (var k = 0; k < count; k++)
            {
                var angle = 2 * Math.PI * k / count;
                var offset = (x * Math.Cos(angle) + y * Math.Sin(angle)) * ring;
                var expected = middle - offset * normal / c;     // middle of the plate on this line if it were flat
                var probe = centre + offset + axis * expected;
                var spans = InsideSpans(unholed, probe, axis, tol).OrderBy(s => Distance(s)).ToList();
                if (spans.Count == 0 || Distance(spans[0]) > radius)
                    throw error("the plate cannot be followed over the whole footprint of the hole.");
                var own = spans[0];
                from = Math.Min(from, expected + own.From);
                to = Math.Max(to, expected + own.To);
                if (ring == 0) centreMiddle = expected + (own.From + own.To) / 2;
                others.AddRange(spans.Skip(1).Select(s => (expected + s.From, expected + s.To)));
            }

        var pad = 2 * tol + 0.02 * radius;  // clear of the faces, also between the sampled lines
        from -= pad;
        to += pad;
        if (others.Any(o => o.From < to && o.To > from))
            throw error("another part of the plate is within reach of the hole.");
        return (from, to, centre + axis * centreMiddle);
    }
}
