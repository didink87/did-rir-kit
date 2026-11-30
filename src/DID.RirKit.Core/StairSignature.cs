using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DID.RirKit.Core;

public enum RunKind { Line, Arc }

/// <summary>One run curve; Center/Radius/Sweep are ignored for lines. Sweep is signed, positive = counter-clockwise.</summary>
public readonly record struct StairRunInput(RunKind Kind, Vec3 Start, Vec3 End, Vec3 Center, double Radius, double SweepRadians);

public static class StairSignature
{
    private const double Quantum = 1e-6;

    /// <summary>Hash of all stair inputs (internal feet, rounded to 1e-6): SHA-256, first 16 hex chars. <paramref name="extras"/> are extra numbers that must change the hash.</summary>
    public static string Compute(IReadOnlyList<StairRunInput> runs, long baseLevelId, long topLevelId, long typeId,
        double width, IReadOnlyList<int> landingSteps, double landingDepth, int justification,
        IReadOnlyList<double>? extras = null)
    {
        var sb = new StringBuilder();
        sb.Append(baseLevelId.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(topLevelId.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(typeId.ToString(CultureInfo.InvariantCulture)).Append('|')
          .Append(Q(width)).Append('|').Append(Q(landingDepth)).Append('|')
          .Append(justification.ToString(CultureInfo.InvariantCulture)).Append('|');
        foreach (var n in landingSteps) sb.Append(n.ToString(CultureInfo.InvariantCulture)).Append(',');
        sb.Append('|');
        // Context outside the curves that changes the stair (level elevations, riser/tread limits of the type): appended only when given,
        // so signatures without extras stay as they were.
        if (extras is { Count: > 0 }) { foreach (var e in extras) sb.Append(Q(e)).Append(','); sb.Append('|'); }
        foreach (var r in runs)
        {
            sb.Append(r.Kind == RunKind.Line ? 'L' : 'A').Append(':');
            Pt(sb, r.Start); Pt(sb, r.End);
            if (r.Kind == RunKind.Arc) { Pt(sb, r.Center); sb.Append(Q(r.Radius)).Append(',').Append(Q(r.SweepRadians)).Append(','); }
            sb.Append(';');
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash).Substring(0, 16);
    }

    private static void Pt(StringBuilder sb, Vec3 p) =>
        sb.Append(Q(p.X)).Append(',').Append(Q(p.Y)).Append(',').Append(Q(p.Z)).Append(',');

    // The long cast turns -0 into 0.
    private static string Q(double v) => ((long)Math.Round(v / Quantum)).ToString(CultureInfo.InvariantCulture);
}
