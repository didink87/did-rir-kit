using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DID.RirKit.Core;

/// <summary>A steel plate: boundary outline, thickness and justification. Round-trips through a text form.</summary>
public sealed record PlateRecord(PlateOutline Outline, double Thickness, PlateJustification Justification)
{
    private static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    private static string P(Vec3 v) => $"{N(v.X)},{N(v.Y)},{N(v.Z)}";

    /// <summary>Format: points(x,y,z;...)|normal(x,y,z)|thickness|justification.</summary>
    public string Serialize() =>
        string.Join("|",
            string.Join(";", Outline.Points.Select(P)),
            P(Outline.Normal),
            N(Thickness),
            Justification.ToString());

    public static PlateRecord Parse(string text)
    {
        try
        {
            var parts = (text ?? "").Split('|');
            if (parts.Length != 4) throw new FormatException("expected 4 sections");
            var pts = parts[0].Split(';').Select(ParseVec).ToList();
            if (pts.Count < 3) throw new FormatException("expected at least 3 points");
            var normal = ParseVec(parts[1]);
            var t = double.Parse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture);
            if (!Enum.TryParse<PlateJustification>(parts[3], false, out var j) || !Enum.IsDefined(j))
                throw new FormatException("unknown justification");
            return new PlateRecord(new PlateOutline(pts, normal), t, j);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            throw new ArgumentException($"Cannot parse plate record: {ex.Message}", nameof(text), ex);
        }
    }

    private static Vec3 ParseVec(string s)
    {
        var c = s.Split(',');
        if (c.Length != 3) throw new FormatException("expected x,y,z");
        double D(string v) => double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);
        return new Vec3(D(c[0]), D(c[1]), D(c[2]));
    }
}
