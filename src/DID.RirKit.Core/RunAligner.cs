using System;
using System.Collections.Generic;

namespace DID.RirKit.Core;

/// <summary>Cleans hand-drawn run curves before they reach Revit. Pure plan-view (XY) maths, consistent units.</summary>
public static class RunAligner
{
    /// <summary>Revit rejects an automatic landing between two straight runs that are only nearly collinear (measured: 0.44 mm sideways and
    /// 0.0086 degrees were enough). Each straight run that continues the previous one in the same direction, within
    /// <paramref name="lateralTolerance"/> sideways and <paramref name="angleTolerance"/> radians, is moved onto the previous run's axis; its along-axis
    /// position and length are kept. Turns, U-turns, offset parallel flights and arcs are left untouched.</summary>
    public static IReadOnlyList<StairRunInput> SnapCollinear(IReadOnlyList<StairRunInput> runs, double lateralTolerance, double angleTolerance)
    {
        var result = new List<StairRunInput>(runs);
        for (var i = 1; i < result.Count; i++)
        {
            var prev = result[i - 1];
            var cur = result[i];
            if (prev.Kind != RunKind.Line || cur.Kind != RunKind.Line) continue;

            var d1 = Direction(prev);
            var d2 = Direction(cur);
            if (d1 is null || d2 is null) continue;
            var (ax, ay) = d1.Value;
            var (bx, by) = d2.Value;

            var dot = ax * bx + ay * by;
            if (dot <= 0) continue;                                   // a turn of 90 degrees or more, or a U-turn
            var angle = Math.Atan2(Math.Abs(ax * by - ay * bx), dot);
            if (angle > angleTolerance) continue;

            var sx = cur.Start.X - prev.Start.X;
            var sy = cur.Start.Y - prev.Start.Y;
            var lateral = Math.Abs(ax * sy - ay * sx);
            if (lateral > lateralTolerance) continue;                 // an offset parallel flight, not a continuation
            if (angle == 0 && lateral == 0) continue;

            var along = ax * sx + ay * sy;
            var length = Math.Sqrt(Math.Pow(cur.End.X - cur.Start.X, 2) + Math.Pow(cur.End.Y - cur.Start.Y, 2));
            var start = new Vec3(prev.Start.X + ax * along, prev.Start.Y + ay * along, cur.Start.Z);
            var end = new Vec3(start.X + ax * length, start.Y + ay * length, cur.End.Z);
            result[i] = cur with { Start = start, End = end };
        }
        return result;
    }

    static (double X, double Y)? Direction(StairRunInput r)
    {
        var dx = r.End.X - r.Start.X;
        var dy = r.End.Y - r.Start.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        return len > 0 ? (dx / len, dy / len) : null;
    }
}
