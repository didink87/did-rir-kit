using System;
using System.Collections.Generic;
using System.Linq;

namespace DID.RirKit.Core;

public enum JointKind { OpenEnd, Union, Transition, Elbow, Tee, Cross, Unsupported, Lateral, Wye, Tap }

/// <summary>
/// One end of a pipe. <see cref="Outward"/> is the unit vector from the pipe body out through this end.
/// Equal <see cref="SystemKey"/> = same piping system. <see cref="Diameter"/> is the diameter, or the width of a
/// rectangular duct; <see cref="Height"/> is 0 for round.
/// </summary>
public readonly record struct PipeEnd(int PipeIndex, int EndIndex, Vec3 Point, Vec3 Outward, double Diameter, long SystemKey, double Height = 0);

/// <summary>A straight pipe/duct body, used to detect taps (ends landing in the middle of a body).</summary>
public readonly record struct CurveBody(int CurveIndex, Vec3 A, Vec3 B, long SystemKey);

public sealed record Joint(JointKind Kind, Vec3 Point, IReadOnlyList<PipeEnd> Ends, string Note)
{
    /// <summary>For <see cref="JointKind.Tap"/>: index of the host curve; otherwise -1.</summary>
    public int TapHost { get; init; } = -1;
}

public static class JointClassifier
{
    const double DiameterEpsilon = 1e-9;

    /// <summary>How far (radians, 3 degrees) the second run of a cross may bend at the joint.</summary>
    const double CrossKinkRadians = 3 * Math.PI / 180;

    static readonly JointKind[] SummaryOrder =
        { JointKind.Elbow, JointKind.Tee, JointKind.Lateral, JointKind.Wye, JointKind.Tap, JointKind.Cross, JointKind.Transition, JointKind.Union, JointKind.Unsupported };

    /// <summary>
    /// Groups ends within <paramref name="tolerance"/> of each other (transitively) and classifies each group.
    /// The result is ordered by the joint point rounded to <paramref name="tolerance"/> (X, then Y, then Z),
    /// independent of the order of <paramref name="ends"/>.
    /// </summary>
    public static IReadOnlyList<Joint> Classify(IReadOnlyList<PipeEnd> ends, double tolerance, double angleToleranceRadians,
        IReadOnlyList<CurveBody>? bodies = null)
    {
        if (!(tolerance > 0)) throw new ArgumentOutOfRangeException(nameof(tolerance), "Tolerance must be positive.");

        // Canonical input order makes clustering, averaging and tie-breaks independent of the caller's order.
        var sorted = ends.OrderBy(e => e, IdentityComparer.Instance).ToArray();

        var parent = Enumerable.Range(0, sorted.Length).ToArray();
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        for (int a = 0; a < sorted.Length; a++)
            for (int b = a + 1; b < sorted.Length; b++)
                if (sorted[a].Point.DistanceTo(sorted[b].Point) <= tolerance)
                {
                    int ra = Find(a), rb = Find(b);
                    if (ra != rb) parent[Math.Max(ra, rb)] = Math.Min(ra, rb);
                }

        var cosTol = Math.Cos(angleToleranceRadians);
        var joints = Enumerable.Range(0, sorted.Length)
            .GroupBy(Find)
            .Select(g => Build(g.Select(k => sorted[k]).ToArray(), cosTol, tolerance, bodies))
            .ToList();

        // Rounded keys first (as specified), then exact coordinates and the first end's identity, so that two
        // joints sharing a rounded key still get a total, input-order-independent order. The joint points are
        // computed from the canonical order above, so the same network always yields bit-identical points and
        // therefore the same rounding, even next to a rounding boundary.
        return joints
            .OrderBy(j => Math.Round(j.Point.X / tolerance))
            .ThenBy(j => Math.Round(j.Point.Y / tolerance))
            .ThenBy(j => Math.Round(j.Point.Z / tolerance))
            .ThenBy(j => j.Point.X).ThenBy(j => j.Point.Y).ThenBy(j => j.Point.Z)
            .ThenBy(j => j.Ends.Min(IdentityComparer.Instance), IdentityComparer.Instance)
            .ToList();
    }

    /// <summary>Counts per kind in a fixed order, e.g. "Elbow 8, Tee 19"; open ends are not counted.</summary>
    public static string Summarize(IReadOnlyList<Joint> joints)
    {
        var parts = SummaryOrder
            .Select(k => (Kind: k, Count: joints.Count(j => j.Kind == k)))
            .Where(p => p.Count > 0)
            .Select(p => $"{p.Kind} {p.Count}")
            .ToList();
        return parts.Count == 0 ? "No connections" : string.Join(", ", parts);
    }

    // group is in canonical identity order (pipe, end).
    static Joint Build(PipeEnd[] group, double cosTol, double tolerance, IReadOnlyList<CurveBody>? bodies)
    {
        var sum = Vec3.Zero;
        foreach (var e in group) sum += e.Point;
        var point = sum * (1.0 / group.Length);

        Joint Make(JointKind kind, IEnumerable<PipeEnd> order, string note = "") => new(kind, point, order.ToArray(), note);
        IEnumerable<PipeEnd> BySize(IEnumerable<PipeEnd> es) => es.OrderBy(e => e, SizeComparer.Instance);

        if (group.Any(e => e.SystemKey != group[0].SystemKey))
            return Make(JointKind.Unsupported, BySize(group), "mixed piping systems");
        if (group.Length > 4)
            return Make(JointKind.Unsupported, BySize(group), "more than 4 pipes meet here");
        if (group.Length == 1)
        {
            var tap = bodies == null ? null : FindTapHost(group[0], bodies, tolerance, cosTol);
            if (tap is { } host)
                return host.SystemKey != group[0].SystemKey
                    ? Make(JointKind.Unsupported, group, "mixed piping systems")
                    : new Joint(JointKind.Tap, group[0].Point, group, "") { TapHost = host.CurveIndex };
            return Make(JointKind.OpenEnd, group);
        }

        var pairs = new List<(int A, int B)>();
        for (int a = 0; a < group.Length; a++)
            for (int b = a + 1; b < group.Length; b++)
                if (group[a].Outward.Unit().Dot(group[b].Outward.Unit()) <= -cosTol) pairs.Add((a, b));

        var sinTol = Math.Sqrt(Math.Max(0, 1 - cosTol * cosTol));

        switch (group.Length)
        {
            case 2 when pairs.Count == 1:
                var sameDia = SameSize(group[0], group[1]);
                return Make(sameDia ? JointKind.Union : JointKind.Transition, BySize(group));
            case 2:
                return Make(JointKind.Elbow, BySize(group));
            case 3 when pairs.Count == 1:
                var (ma, mb) = pairs[0];
                var branch = group.Where((_, k) => k != ma && k != mb);
                var runDir = group[ma].Outward.Unit();
                var perpendicular = Math.Abs(branch.First().Outward.Unit().Dot(runDir)) <= sinTol;
                return Make(perpendicular ? JointKind.Tee : JointKind.Lateral,
                    BySize(new[] { group[ma], group[mb] }).Concat(branch));
            case 3 when pairs.Count == 0 && Coplanar(group, sinTol):
                return Make(JointKind.Wye, BySize(group));
            case 3 when pairs.Count == 0:
                return Make(JointKind.Unsupported, BySize(group), "no straight run through this junction");
            case 3:
                return Make(JointKind.Unsupported, BySize(group), "ambiguous straight run through this junction");
            case 4 when pairs.Count == 2 && Disjoint(pairs[0], pairs[1]):
                var runs = pairs
                    .Select(p => BySize(new[] { group[p.A], group[p.B] }).ToArray())
                    .OrderBy(r => r[0], SizeComparer.Instance)
                    .ToArray();
                return Make(JointKind.Cross, runs[0].Concat(runs[1]));
            case 4 when pairs.Count == 1 && KinkedRun(group, pairs[0]) is { } kinked:
                // The exact run leads: the fitting aligns with it and angles each branch on its own.
                var straight = BySize(new[] { group[pairs[0].A], group[pairs[0].B] });
                return Make(JointKind.Cross, straight.Concat(BySize(kinked)));
            default:
                return Make(JointKind.Unsupported, BySize(group), "no two straight runs through this junction");
        }
    }

    static bool SameSize(PipeEnd a, PipeEnd b)
        => Math.Abs(a.Diameter - b.Diameter) <= DiameterEpsilon && Math.Abs(a.Height - b.Height) <= DiameterEpsilon;

    static double SizeMetric(PipeEnd e) => e.Height > 0 ? e.Diameter * e.Height : Math.PI / 4 * e.Diameter * e.Diameter;

    // Three outward directions lie in one plane (a Y shape rather than an orthogonal corner).
    // Existing behavior for non-planar corners (Unsupported) is kept.
    static bool Coplanar(PipeEnd[] g, double sinTol)
    {
        var n = g[0].Outward.Unit().Cross(g[1].Outward.Unit());
        return Math.Abs(n.Dot(g[2].Outward.Unit())) <= sinTol;
    }

    // Nearest body (then lowest curve index) that this lone end touches in the interior, not piercing along its axis.
    static CurveBody? FindTapHost(PipeEnd end, IReadOnlyList<CurveBody> bodies, double tol, double cosTol)
    {
        CurveBody? best = null;
        double bestDist = double.MaxValue;
        foreach (var b in bodies)
        {
            if (b.CurveIndex == end.PipeIndex) continue;
            var ab = b.B - b.A;
            var len2 = ab.Dot(ab);
            if (len2 <= 0) continue;
            var t = Math.Clamp((end.Point - b.A).Dot(ab) / len2, 0, 1);
            var proj = b.A + ab * t;
            var dist = proj.DistanceTo(end.Point);
            if (dist > tol) continue;
            if (proj.DistanceTo(b.A) <= tol || proj.DistanceTo(b.B) <= tol) continue;
            if (Math.Abs(end.Outward.Unit().Dot(ab.Unit())) > cosTol) continue;
            if (dist < bestDist || (dist == bestDist && best is { } cur && b.CurveIndex < cur.CurveIndex))
            {
                best = b; bestDist = dist;
            }
        }
        return best;
    }

    // The two ends outside the straight run, when they still face nearly opposite ways.
    static PipeEnd[]? KinkedRun(PipeEnd[] g, (int A, int B) run)
    {
        var rest = g.Where((_, k) => k != run.A && k != run.B).ToArray();
        return rest[0].Outward.Unit().Dot(rest[1].Outward.Unit()) <= -Math.Cos(CrossKinkRadians) ? rest : null;
    }

    static bool Disjoint((int A, int B) p, (int A, int B) q) => p.A != q.A && p.A != q.B && p.B != q.A && p.B != q.B;

    /// <summary>Pipe, end, then coordinates: a stable identity order.</summary>
    sealed class IdentityComparer : IComparer<PipeEnd>
    {
        public static readonly IdentityComparer Instance = new();
        public int Compare(PipeEnd x, PipeEnd y)
        {
            int c = x.PipeIndex.CompareTo(y.PipeIndex);
            if (c == 0) c = x.EndIndex.CompareTo(y.EndIndex);
            if (c == 0) c = x.Point.X.CompareTo(y.Point.X);
            if (c == 0) c = x.Point.Y.CompareTo(y.Point.Y);
            if (c == 0) c = x.Point.Z.CompareTo(y.Point.Z);
            return c;
        }
    }

    /// <summary>Cross-section size descending, then identity.</summary>
    sealed class SizeComparer : IComparer<PipeEnd>
    {
        public static readonly SizeComparer Instance = new();
        public int Compare(PipeEnd x, PipeEnd y)
        {
            int c = SizeMetric(y).CompareTo(SizeMetric(x));
            return c != 0 ? c : IdentityComparer.Instance.Compare(x, y);
        }
    }
}
