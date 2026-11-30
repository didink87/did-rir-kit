using System;
using System.Collections.Generic;
using System.Linq;

namespace DID.RirKit.Core;

/// <summary>One straight run of a stair: a distance range along curve <see cref="CurveIndex"/>. <see cref="RiserOffset"/> = risers below the piece's base (base elevation = RiserOffset * riserHeight).</summary>
public readonly record struct RunPiece(int CurveIndex, double StartDistance, double EndDistance, int Risers, int RiserOffset);

/// <summary>Pieces in stair order; <c>LandingAfterPiece[i]</c> is the index of the piece after which a landing sits.</summary>
public sealed record StairPlan(IReadOnlyList<RunPiece> Pieces, IReadOnlyList<int> LandingAfterPiece);

/// <summary>Raised when a stair cannot be planned; the message names the offending step or curve.</summary>
public sealed class StairPlanException : Exception
{
    public StairPlanException(string message) : base(message) { }
}

/// <summary>Pure stair maths (no Revit): riser count, riser distribution over curves, runs cut at landings. Units are consistent (millimetres in tests).</summary>
public static class StairPlanner
{
    const double Tolerance = 1e-6;

    public static int TotalRisers(double rise, double maxRiser)
    {
        if (!(maxRiser > 0)) throw new StairPlanException("Max riser height must be positive.");
        if (!(rise > 0) || double.IsInfinity(rise)) throw new StairPlanException("Level height must be a positive number.");
        return Math.Max(1, (int)Math.Ceiling(rise / maxRiser - 1e-9));
    }

    /// <summary>Largest-remainder split of <paramref name="totalRisers"/> proportional to curve length, at least 1 per curve.
    /// Proportional lengths only hold when the factory trims or stretches runs to fit.</summary>
    public static int[] DistributeRisers(int totalRisers, IReadOnlyList<double> curveLengths)
    {
        var n = curveLengths.Count;
        if (n == 0) throw new StairPlanException("No curves to distribute risers over.");
        if (totalRisers < n)
            throw new StairPlanException($"{totalRisers} risers cannot cover {n} curves (at least 1 riser per curve).");
        var sum = curveLengths.Sum();
        if (sum <= 0) throw new StairPlanException("Curves have no length.");

        var ideal = curveLengths.Select(l => totalRisers * l / sum).ToArray();
        var result = ideal.Select(x => Math.Max(1, (int)Math.Floor(x + 1e-9))).ToArray();
        var rem = ideal.Select((x, i) => x - result[i]).ToArray();

        while (result.Sum() < totalRisers)
        {
            var i = Enumerable.Range(0, n).OrderByDescending(k => rem[k]).First();
            result[i]++; rem[i] -= 1;
        }
        while (result.Sum() > totalRisers)
        {
            var i = Enumerable.Range(0, n).Where(k => result[k] > 1).OrderBy(k => rem[k]).First();
            result[i]--; rem[i] += 1;
        }
        return result;
    }

    /// <summary>Length of a run with <paramref name="risers"/> risers: (risers - 1) * treadDepth (spike-measured; always a multiple of tread depth).</summary>
    public static double RunLength(int risers, double treadDepth) => (risers - 1) * treadDepth;

    /// <summary>Plans runs over the curves. <paramref name="landingAfterSteps"/> are global riser numbers (1..total-1) after which a landing is cut inside a curve;
    /// landings also sit between consecutive curves.</summary>
    public static StairPlan Plan(int totalRisers, IReadOnlyList<double> curveLengths, IReadOnlyList<int> landingAfterSteps, double treadDepth, double landingDepth)
    {
        if (!(treadDepth > 0)) throw new StairPlanException("Tread depth must be positive.");
        if (!(landingDepth >= 0)) throw new StairPlanException("Landing depth cannot be negative.");
        if (totalRisers < 1) throw new StairPlanException("A stair needs at least 1 riser.");
        for (var i = 0; i < curveLengths.Count; i++)
            if (!(curveLengths[i] > 0) || double.IsInfinity(curveLengths[i]))
                throw new StairPlanException($"Curve {i} has no usable length.");
        var risersPerCurve = DistributeRisers(totalRisers, curveLengths);
        var boundaries = new HashSet<int>();
        var acc = 0;
        foreach (var r in risersPerCurve) { acc += r; boundaries.Add(acc); }

        var steps = new SortedSet<int>();
        foreach (var s in landingAfterSteps)
        {
            if (s < 1 || s > totalRisers - 1)
                throw new StairPlanException($"Step {s} is outside 1..{totalRisers - 1}.");
            if (boundaries.Contains(s))
                throw new StairPlanException($"Step {s} coincides with the end of a curve (a landing already sits there).");
            if (!steps.Add(s))
                throw new StairPlanException($"Step {s} is listed more than once.");
        }

        var pieces = new List<RunPiece>();
        var landings = new List<int>();
        var offset = 0;
        for (var c = 0; c < curveLengths.Count; c++)
        {
            var curveEnd = offset + risersPerCurve[c];
            var cuts = steps.Where(s => s > offset && s < curveEnd).ToList();
            cuts.Add(curveEnd);

            var start = 0.0;
            var pieceBase = offset;
            foreach (var cut in cuts)
            {
                var risers = cut - pieceBase;
                var end = start + RunLength(risers, treadDepth);
                if (end > curveLengths[c] + Tolerance)
                    throw new StairPlanException($"Curve {c} is too short: {risers} risers need {end:0.##} but it is {curveLengths[c]:0.##} long.");
                pieces.Add(new RunPiece(c, start, end, risers, pieceBase));
                if (cut != curveEnd || c < curveLengths.Count - 1)
                    landings.Add(pieces.Count - 1);
                start = end + landingDepth;
                pieceBase = cut;
            }
            offset = curveEnd;
        }
        return new StairPlan(pieces, landings);
    }
}
