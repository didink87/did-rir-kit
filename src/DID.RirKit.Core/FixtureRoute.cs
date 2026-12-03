using System;
using System.Collections.Generic;

namespace DID.RirKit.Core;

public readonly record struct BranchCandidate(int Index, Vec3 A, Vec3 B, double Diameter);

/// <summary>Route from a fixture connector: Start -> Knee (along connector direction) -> Tap (on branch).</summary>
public sealed record RoutePlan(int BranchIndex, Vec3 Start, Vec3 Knee, Vec3 Tap, bool Straight, double Length);

public static class FixtureRoute
{
    private static readonly double ParallelCos = Math.Cos(Math.PI / 180.0);

    public static RoutePlan? Plan(Vec3 origin, Vec3 direction, IReadOnlyList<BranchCandidate> branches,
        double maxDistance, double tolerance, out string reason)
    {
        var d = direction.Unit();
        if (d.Length == 0)
        {
            reason = "Connector direction is zero.";
            return null;
        }

        RoutePlan? best = null;
        var bestCost = double.MaxValue;
        reason = branches.Count == 0 ? "No branch candidates." : "";

        foreach (var br in branches)
        {
            var v = br.B - br.A;
            var c = v.Dot(v);
            if (c <= 0)
            {
                reason = $"Branch {br.Index} has zero length.";
                continue;
            }
            var len = Math.Sqrt(c);
            var b = d.Dot(v);
            if (Math.Abs(b) / len > ParallelCos)
            {
                reason = $"Branch {br.Index} is parallel to the connector direction.";
                continue;
            }

            var w = origin - br.A;
            var dw = d.Dot(w);
            var e = v.Dot(w);
            var denom = c - b * b; // a = 1
            var t = (b * e - c * dw) / denom;
            var s = (e - b * dw) / denom;

            if (t <= tolerance)
            {
                reason = $"Branch {br.Index} is behind the connector.";
                continue;
            }
            if (s * len < br.Diameter || (1 - s) * len < br.Diameter)
            {
                reason = $"Branch {br.Index}: tap point is too close to a branch end.";
                continue;
            }

            var knee = origin + d * t;
            var tap = br.A + v * s;
            var arm = knee.DistanceTo(tap);
            if (arm > maxDistance)
            {
                reason = $"Branch {br.Index} is beyond Max Distance.";
                continue;
            }

            // Between "on the axis" and one branch diameter off it there is no room for an elbow and a tap
            // (the elbow would sit inside the branch): reject this branch with a clear reason.
            if (arm > tolerance && arm < br.Diameter)
            {
                reason = $"Branch {br.Index}: armover is shorter than the branch diameter, too short for an elbow and a tap. " +
                         "Put the fixture on the branch axis or at least one branch diameter off it.";
                continue;
            }

            var cost = t + arm;
            if (cost < bestCost)
            {
                bestCost = cost;
                var straight = arm <= tolerance;
                best = new RoutePlan(br.Index, origin, knee, tap, straight, cost);
            }
        }

        if (best != null) reason = "";
        return best;
    }
}
