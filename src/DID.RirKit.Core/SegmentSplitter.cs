using System;
using System.Collections.Generic;
using System.Linq;

namespace DID.RirKit.Core;

public static class SegmentSplitter
{
    /// <summary>
    /// result[i] = pieces of segments[i], ordered A→B. A cut point is the projection onto segment i of an
    /// endpoint of ANOTHER segment that lies within <paramref name="tolerance"/> of segment i and more than
    /// <paramref name="minLength"/> from both ends of segment i. Cut points within <paramref name="tolerance"/>
    /// of each other (the same junction) are merged into their average. Pieces shorter than
    /// <paramref name="minLength"/> are dropped (so a segment shorter than <paramref name="minLength"/> yields
    /// no pieces). Crossings without a touching endpoint are not split.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Segment3>> SplitAtTouchingEndpoints(
        IReadOnlyList<Segment3> segments, double tolerance, double minLength)
    {
        var result = new IReadOnlyList<Segment3>[segments.Count];
        for (int i = 0; i < segments.Count; i++)
            result[i] = SplitOne(segments, i, tolerance, minLength);
        return result;
    }

    static IReadOnlyList<Segment3> SplitOne(IReadOnlyList<Segment3> segments, int i, double tolerance, double minLength)
    {
        var seg = segments[i];
        var length = seg.Length;
        if (length < minLength || length == 0) return Array.Empty<Segment3>();

        var dir = seg.Direction;
        var cuts = new List<double>();
        for (int j = 0; j < segments.Count; j++)
        {
            if (j == i) continue;
            foreach (var p in new[] { segments[j].A, segments[j].B })
            {
                var t = (p - seg.A).Dot(dir);
                if (t <= minLength || t >= length - minLength) continue;
                if (p.DistanceTo(seg.A + dir * t) <= tolerance) cuts.Add(t);
            }
        }
        cuts.Sort();

        // Cuts within tolerance of the group's first cut are the same junction: they are all pairwise within
        // tolerance, so their average stays within tolerance of every cut it replaces (no chain drift).
        // Cuts farther apart stay separate; a piece between them shorter than minLength is dropped below.
        var merged = new List<double>();
        for (int k = 0; k < cuts.Count;)
        {
            int start = k++;
            while (k < cuts.Count && cuts[k] - cuts[start] <= tolerance) k++;
            merged.Add(cuts.Skip(start).Take(k - start).Average());
        }

        var points = new List<Vec3> { seg.A };
        points.AddRange(merged.Select(t => seg.A + dir * t));
        points.Add(seg.B);

        var pieces = new List<Segment3>(points.Count - 1);
        for (int k = 0; k + 1 < points.Count; k++)
        {
            var piece = new Segment3(points[k], points[k + 1]);
            if (piece.Length >= minLength) pieces.Add(piece);
        }
        return pieces;
    }
}
