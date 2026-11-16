using System;
using System.Collections.Generic;

namespace DID.RirKit.Core;

public enum SegKind { Line, Arc }

/// <summary>One path segment. Mid is the arc midpoint; for a line it is (Start+End)/2.</summary>
public readonly record struct PathSeg(SegKind Kind, Vec3 Start, Vec3 Mid, Vec3 End);

public static class RailPath
{
    public const int MaxSegments = 500;
    private const double HorizontalEpsilon = 1e-9;

    public static bool IsContinuous(IReadOnlyList<PathSeg> segs, double tol)
    {
        for (var i = 0; i + 1 < segs.Count; i++)
            if (segs[i].End.DistanceTo(segs[i + 1].Start) > tol) return false;
        return true;
    }

    public static bool IsClosed(IReadOnlyList<PathSeg> segs, double tol) =>
        segs.Count >= 2 && segs[segs.Count - 1].End.DistanceTo(segs[0].Start) <= tol;

    public static int FirstVertical(IReadOnlyList<PathSeg> segs, double angleTol)
    {
        var cos = Math.Cos(angleTol);
        for (var i = 0; i < segs.Count; i++)
        {
            var chord = segs[i].End - segs[i].Start;
            if (Math.Abs(chord.Unit().Dot(Vec3.UnitZ)) > cos) return i;
        }
        return -1;
    }

    public static int FirstShort(IReadOnlyList<PathSeg> segs, double minLength)
    {
        for (var i = 0; i < segs.Count; i++)
            if ((segs[i].End - segs[i].Start).Length < minLength) return i;
        return -1;
    }

    public static bool SameAs(IReadOnlyList<PathSeg> a, IReadOnlyList<PathSeg> b, double tol)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (a[i].Kind != b[i].Kind) return false;
            if (a[i].Start.DistanceTo(b[i].Start) > tol) return false;
            if (a[i].Mid.DistanceTo(b[i].Mid) > tol) return false;
            if (a[i].End.DistanceTo(b[i].End) > tol) return false;
        }
        return true;
    }

    public static double MaxRiseOverRun(IReadOnlyList<PathSeg> segs)
    {
        double max = 0;
        foreach (var s in segs)
        {
            var d = s.End - s.Start;
            var run = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (run < HorizontalEpsilon) continue; // vertical chord has no defined slope
            max = Math.Max(max, Math.Abs(d.Z) / run);
        }
        return max;
    }

    public static string Summary(IReadOnlyList<PathSeg> segs) =>
        $"{segs.Count} seg · {SlopeMath.Format(MaxRiseOverRun(segs))}";

    public static string? Validate(IReadOnlyList<PathSeg> segs, double tol, double minLength, double angleTol)
    {
        if (segs.Count == 0) return "Curve produced no railing segments.";
        if (segs.Count > MaxSegments) return $"Curve needs {segs.Count} segments (max {MaxSegments}). Increase 'Tolerance'.";
        if (!IsContinuous(segs, tol)) return "Curve is not continuous. Join it into one curve without gaps.";
        var s = FirstShort(segs, minLength);
        if (s >= 0) return $"Segment {s} is shorter than Revit's short-curve tolerance.";
        var v = FirstVertical(segs, angleTol);
        if (v >= 0) return $"Segment {v} is vertical. A railing cannot run straight up.";
        return null;
    }
}
