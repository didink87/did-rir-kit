using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace DID.RirKit.Revit;

/// <summary>One end of an MEP curve that a manually placed fitting has to join. EndIndex: 0 = start, 1 = end.</summary>
public sealed record ManualTarget(MEPCurve Curve, int EndIndex);

/// <summary>
/// Places a fitting family by hand (NewFamilyInstance) for joints Revit cannot make itself: wyes, laterals
/// and caps on ducts, wyes and laterals on pipes. The family is sized and angled through its instance
/// parameters (found by probing, because Connector.Radius/Width/Height are not writable), rotated so every
/// fitting connector faces its curve, moved onto the joint point, and the curve ends are then moved to the
/// connector origins and connected. Lengths in feet. Assumes a transaction is open; opens only a
/// SubTransaction, which is rolled back on any failure so no instance is left behind and the curves are
/// restored. Every failure is an <see cref="InvalidOperationException"/> that names the family.
/// </summary>
public static class ManualFitting
{
    private const double MmPerFoot = 304.8;
    private const double DirectionTolerance = 0.5 * Math.PI / 180;   // fitting connector vs. curve direction, radians
    private const double AxisTolerance = 1.0 / MmPerFoot;            // curve end must lie within 1 mm of the connector axis
    private const double SizeTolerance = 1e-5;                       // feet, about 3 micrometres
    private const double ProbeLength = 10.0 / MmPerFoot;             // size probe step
    private const double ProbeAngle = 5.0 * Math.PI / 180;           // angle probe step

    private static readonly Regex SizeName = new("Radius|Diameter|Width|Height|Size", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AngleName = new("Angle", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Places <paramref name="symbol"/> at <paramref name="point"/> and joins it to every target. The number
    /// of physical connectors of the family must equal the number of targets.
    /// </summary>
    public static FamilyInstance Place(Document doc, FamilySymbol symbol, XYZ point, IReadOnlyList<ManualTarget> targets) =>
        Place(doc, symbol, point, targets, out _);

    /// <summary>
    /// As <see cref="Place(Document, FamilySymbol, XYZ, IReadOnlyList{ManualTarget})"/>; <paramref name="warning"/>
    /// is "size not matched" when a connector could not be given the size of its curve (the fitting is kept),
    /// otherwise null.
    /// </summary>
    public static FamilyInstance Place(Document doc, FamilySymbol symbol, XYZ point, IReadOnlyList<ManualTarget> targets, out string? warning)
    {
        warning = null;
        if (targets is null || targets.Count == 0) throw new ArgumentException("At least one target is required.", nameof(targets));

        string family = symbol.FamilyName;
        var sub = new SubTransaction(doc);
        sub.Start();
        try
        {
            var instance = PlaceCore(doc, symbol, point, targets, out warning);
            sub.Commit();
            return instance;
        }
        catch (Exception ex)
        {
            warning = null;
            if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
            if (ex is InvalidOperationException) throw;
            throw new InvalidOperationException($"Fitting '{family}': {ex.Message}", ex);
        }
        finally
        {
            sub.Dispose();
        }
    }

    /// <summary>
    /// A cap family on end <paramref name="endIndex"/> of <paramref name="curve"/>: its connector sits on the
    /// curve end and does not trim the curve.
    /// </summary>
    public static FamilyInstance PlaceCap(Document doc, FamilySymbol symbol, MEPCurve curve, int endIndex) =>
        PlaceCap(doc, symbol, curve, endIndex, out _);

    public static FamilyInstance PlaceCap(Document doc, FamilySymbol symbol, MEPCurve curve, int endIndex, out string? warning)
    {
        var point = FittingChain.EndConnector(curve, endIndex).Origin;
        return Place(doc, symbol, point, new[] { new ManualTarget(curve, endIndex) }, out warning);
    }

    // ------------------------------------------------------------------------------------------------

    private static FamilyInstance PlaceCore(Document doc, FamilySymbol symbol, XYZ point, IReadOnlyList<ManualTarget> targets, out string? warning)
    {
        string family = symbol.FamilyName;
        warning = null;

        // 1. Instance.
        if (!symbol.IsActive)
        {
            symbol.Activate();
            doc.Regenerate();
        }
        var instance = doc.Create.NewFamilyInstance(point, symbol, StructuralType.NonStructural);
        doc.Regenerate();

        var connectorCount = Snap(instance).Count;
        if (connectorCount != targets.Count)
            throw Fail(family, $"has {connectorCount} connector(s) but the joint has {targets.Count} end(s)");

        List<TargetEnd> ends;
        try { ends = targets.Select(t => TargetEnd.Of(t)).ToList(); }
        catch (InvalidOperationException ex) { throw Fail(family, ex.Message.TrimEnd('.')); }
        var want = ends.Select(e => e.Want).ToList();

        // 2. Probe size and angle parameters.
        var probes = Probe(doc, instance);

        // 3. Angle.
        if (targets.Count >= 3)
        {
            var anglePlans = probes.Where(p => p.PairSlopes is not null).ToList();
            if (anglePlans.Count > 0
                && !(targets.Count == 4 && FitBranchAngles(doc, instance, anglePlans, want))
                && !FitAngle(doc, instance, anglePlans, want))
            {
                double deg = PairAngles(want).Min() * 180 / Math.PI;
                throw Fail(family, $"angle parameter of '{family}' does not match {deg.ToString("0.##", CultureInfo.InvariantCulture)}°", prefixed: false);
            }
        }

        // 4. Pairing and rotation.
        var pairing = PairAndRotate(doc, instance, ends, family);

        // 5. Sizes.
        bool sizeOk = ApplySizes(doc, instance, probes, ends, pairing);

        // 6. Position.
        var snap = Snap(instance);
        XYZ shift;
        if (ends.Count == 1)
            shift = point - snap[0].Origin;
        else
            shift = point - NearestPointToAxes(snap, ((LocationPoint)instance.Location).Point);
        if (shift.GetLength() > 1e-9)
        {
            ElementTransformUtils.MoveElement(doc, instance.Id, shift);
            doc.Regenerate();
        }

        // 7. Hook up.
        Hook(doc, instance, ends, pairing, family);

        if (!sizeOk) warning = "size not matched";
        return instance;
    }

    private static InvalidOperationException Fail(string family, string message, bool prefixed = true) =>
        new(prefixed ? $"Fitting '{family}' {message}." : $"{message}.");

    // ---- connector snapshots ---------------------------------------------------------------------

    private sealed record ConnSnap(int Id, XYZ Origin, XYZ Dir, XYZ BasisX, ConnectorProfileType Shape, double Radius, double Width, double Height);

    private static List<Connector> PhysicalConnectors(FamilyInstance fi) =>
        (fi.MEPModel?.ConnectorManager?.Connectors?.Cast<Connector>() ?? Enumerable.Empty<Connector>())
            .Where(c => (c.ConnectorType & ConnectorType.Physical) != 0)
            .OrderBy(c => c.Id)
            .ToList();

    private static List<ConnSnap> Snap(FamilyInstance fi) =>
        PhysicalConnectors(fi).Select(c =>
        {
            var cs = c.CoordinateSystem;
            bool round = c.Shape == ConnectorProfileType.Round;
            return new ConnSnap(c.Id, c.Origin, cs.BasisZ.Normalize(), cs.BasisX.Normalize(), c.Shape,
                round ? c.Radius : 0, round ? 0 : c.Width, round ? 0 : c.Height);
        }).ToList();

    private static Connector ConnectorById(FamilyInstance fi, int id) =>
        PhysicalConnectors(fi).First(c => c.Id == id);

    // ---- targets ---------------------------------------------------------------------------------

    private sealed class TargetEnd
    {
        public MEPCurve Curve = null!;
        public int EndIndex;
        public XYZ Want = null!;        // direction a fitting connector must have: from the joint into the curve
        public XYZ BasisX = null!;      // width axis of the curve's end connector
        public ConnectorProfileType Shape;
        public double Width, Height;    // round: Width = diameter

        public static TargetEnd Of(ManualTarget t)
        {
            if (t.Curve.Location is not LocationCurve lc) throw new InvalidOperationException($"Curve {t.Curve.Id} has no location curve.");
            if (t.EndIndex is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(t), "End index must be 0 or 1.");
            var curve = lc.Curve;
            var outward = (curve.GetEndPoint(t.EndIndex) - curve.GetEndPoint(1 - t.EndIndex)).Normalize();
            var connector = FittingChain.EndConnector(t.Curve, t.EndIndex);
            var (w, h) = MepSize.Of(t.Curve);
            return new TargetEnd
            {
                Curve = t.Curve, EndIndex = t.EndIndex, Want = -outward,
                BasisX = connector.CoordinateSystem.BasisX.Normalize(), Shape = connector.Shape, Width = w, Height = h,
            };
        }
    }

    // ---- probe -----------------------------------------------------------------------------------

    private enum Qty { Radius, Width, Height }

    private sealed class ParamProbe
    {
        public Parameter Param = null!;
        public List<(int Conn, Qty Quantity, double Ratio)> Sizes = new();   // connector quantity change per unit of parameter
        public double[]? PairSlopes;                                         // change of each pairwise connector angle per unit; null when no direction changes
        public List<int> Turned = new();                                     // ids of the connectors whose direction changes
    }

    /// <summary>
    /// Nudges every writable Double instance parameter named like a size or an angle, records which
    /// connectors move, and puts the value back.
    /// </summary>
    private static List<ParamProbe> Probe(Document doc, FamilyInstance fi)
    {
        var result = new List<ParamProbe>();
        var parameters = fi.Parameters.Cast<Parameter>()
            .Where(p => p.StorageType == StorageType.Double && !p.IsReadOnly)
            .ToList();

        foreach (var p in parameters)
        {
            string name = p.Definition.Name;
            bool isAngle = AngleName.IsMatch(name) || p.Definition.GetDataType() == SpecTypeId.Angle;
            if (!isAngle && !SizeName.IsMatch(name)) continue;

            double original = p.AsDouble();
            double step = isAngle ? ProbeAngle : ProbeLength;
            var before = Snap(fi);

            ParamProbe? probe = null;
            foreach (double sign in new[] { 1.0, -1.0 })
            {
                double delta = sign * step;
                List<ConnSnap> after;
                try
                {
                    if (!p.Set(original + delta)) continue;
                    doc.Regenerate();
                    after = Snap(fi);
                }
                catch
                {
                    Restore(doc, p, original);
                    continue;
                }
                Restore(doc, p, original);
                probe = Compare(p, before, after, delta);
                if (probe is not null) break;
            }
            if (probe is not null) result.Add(probe);
        }
        return result;
    }

    private static void Restore(Document doc, Parameter p, double original)
    {
        try { p.Set(original); doc.Regenerate(); } catch { /* the caller rolls back on a real failure */ }
    }

    private static ParamProbe? Compare(Parameter p, List<ConnSnap> before, List<ConnSnap> after, double delta)
    {
        if (before.Count != after.Count) return null;
        var probe = new ParamProbe { Param = p };
        bool dirChanged = false;
        for (int i = 0; i < before.Count; i++)
        {
            var b = before[i];
            var a = after[i];
            if (b.Id != a.Id) return null;
            if (b.Dir.AngleTo(a.Dir) > 1e-6) { dirChanged = true; probe.Turned.Add(b.Id); }
            if (Math.Abs(a.Radius - b.Radius) > 1e-9) probe.Sizes.Add((b.Id, Qty.Radius, (a.Radius - b.Radius) / delta));
            if (Math.Abs(a.Width - b.Width) > 1e-9) probe.Sizes.Add((b.Id, Qty.Width, (a.Width - b.Width) / delta));
            if (Math.Abs(a.Height - b.Height) > 1e-9) probe.Sizes.Add((b.Id, Qty.Height, (a.Height - b.Height) / delta));
        }
        if (dirChanged)
        {
            var pb = PairAngles(before.Select(s => s.Dir).ToList());
            var pa = PairAngles(after.Select(s => s.Dir).ToList());
            probe.PairSlopes = pb.Select((v, i) => (pa[i] - v) / delta).ToArray();
        }
        return dirChanged || probe.Sizes.Count > 0 ? probe : null;
    }

    // ---- angle -----------------------------------------------------------------------------------

    /// <summary>Angles between every pair of unit vectors, in pair order (0,1) (0,2) ... (1,2) ...</summary>
    private static double[] PairAngles(IReadOnlyList<XYZ> dirs)
    {
        var list = new List<double>();
        for (int i = 0; i < dirs.Count; i++)
            for (int j = i + 1; j < dirs.Count; j++)
                list.Add(Math.Acos(Math.Max(-1, Math.Min(1, dirs[i].DotProduct(dirs[j])))));
        return list.ToArray();
    }

    /// <summary>Largest difference between the sorted pairwise angles of the fitting connectors and of the targets.</summary>
    private static double AngleError(FamilyInstance fi, double[] wantSorted)
    {
        var have = PairAngles(Snap(fi).Select(s => s.Dir).ToList()).OrderBy(v => v).ToArray();
        return have.Select((v, i) => Math.Abs(v - wantSorted[i])).Max();
    }

    /// <summary>
    /// Finds a value of one angle parameter that makes the angles between the fitting connectors equal the
    /// angles between the target directions (independent of which connector goes where, so the parameter
    /// meaning, half-angle or supplementary, does not have to be known). Each candidate comes from the
    /// probe slope of one fitting pair aimed at one target pair, then is refined with measured slopes.
    /// </summary>
    private static bool FitAngle(Document doc, FamilyInstance fi, List<ParamProbe> plans, IReadOnlyList<XYZ> want)
    {
        var wantPairs = PairAngles(want);
        var wantSorted = wantPairs.OrderBy(v => v).ToArray();
        if (AngleError(fi, wantSorted) <= DirectionTolerance) return true;

        foreach (var plan in plans)
        {
            var p = plan.Param;
            double v0 = p.AsDouble();
            var havePairs = PairAngles(Snap(fi).Select(s => s.Dir).ToList());

            var candidates = new List<(double Value, int Have, int Want)>();
            for (int j = 0; j < havePairs.Length; j++)
            {
                if (Math.Abs(plan.PairSlopes![j]) < 1e-9) continue;
                for (int k = 0; k < wantPairs.Length; k++)
                    candidates.Add((v0 + (wantPairs[k] - havePairs[j]) / plan.PairSlopes[j], j, k));
            }

            double bestErr = double.MaxValue;
            double bestValue = v0;
            foreach (var (value, have, wantIndex) in candidates.DistinctBy(c => Math.Round(c.Value, 6)))
            {
                double err = TryAngle(doc, fi, p, value, wantSorted);
                if (err < bestErr) { bestErr = err; bestValue = value; }
                if (err <= DirectionTolerance) return true;
            }

            // Refine the best candidate with a measured secant step (for nonlinear parameters).
            for (int iteration = 0; iteration < 3 && bestErr > DirectionTolerance && bestErr < double.MaxValue; iteration++)
            {
                if (TryAngle(doc, fi, p, bestValue, wantSorted) > 1) break;
                var now = PairAngles(Snap(fi).Select(s => s.Dir).ToList()).OrderBy(v => v).ToArray();
                int worst = Enumerable.Range(0, now.Length).OrderByDescending(i => Math.Abs(now[i] - wantSorted[i])).First();
                double slope = plan.PairSlopes!.OrderByDescending(Math.Abs).First();
                double next = bestValue + (wantSorted[worst] - now[worst]) / slope;
                double err = TryAngle(doc, fi, p, next, wantSorted);
                if (err < bestErr) { bestErr = err; bestValue = next; }
                else break;
            }
            if (bestErr <= DirectionTolerance)
            {
                TryAngle(doc, fi, p, bestValue, wantSorted);
                return true;
            }
            Restore(doc, p, v0);
        }
        return false;
    }

    /// <summary>
    /// A cross whose two branches have an angle parameter each (M_Cross 'Angle 1' / 'Angle 2'): sets both so
    /// the angle from a run connector to each branch connector equals the angle between the target
    /// directions. Targets are in joint order: run, run, branch, branch. Parameters are restored on failure.
    /// </summary>
    private static bool FitBranchAngles(Document doc, FamilyInstance fi, List<ParamProbe> plans, IReadOnlyList<XYZ> want)
    {
        var branches = plans.Where(p => p.Turned.Count == 1).GroupBy(p => p.Turned[0])
            .Select(g => (Conn: g.Key, g.First().Param)).ToList();
        if (branches.Count != 2) return false;
        var runs = Snap(fi).Select(s => s.Id).Where(id => branches.All(b => b.Conn != id)).ToList();
        if (runs.Count != 2) return false;

        var wantSorted = PairAngles(want).OrderBy(v => v).ToArray();
        var originals = branches.Select(b => b.Param.AsDouble()).ToArray();

        // Which run connector faces target 0 and which branch takes target 2 follows from the family; try all.
        foreach (int run in runs)
        foreach (var (first, second) in new[] { (branches[0], branches[1]), (branches[1], branches[0]) })
        {
            if (SetAngle(doc, fi, first.Param, run, first.Conn, want[0].AngleTo(want[2])) &&
                SetAngle(doc, fi, second.Param, run, second.Conn, want[0].AngleTo(want[3])) &&
                AngleError(fi, wantSorted) <= DirectionTolerance)
                return true;
            for (int i = 0; i < branches.Count; i++) Restore(doc, branches[i].Param, originals[i]);
        }
        return false;
    }

    /// <summary>Secant search for the parameter value that puts <paramref name="target"/> radians between two connectors.</summary>
    private static bool SetAngle(Document doc, FamilyInstance fi, Parameter p, int fromId, int toId, double target)
    {
        double Measure()
        {
            var snap = Snap(fi);
            return snap.First(s => s.Id == fromId).Dir.AngleTo(snap.First(s => s.Id == toId).Dir);
        }

        try
        {
            double value = p.AsDouble(), angle = Measure();
            double next = value - ProbeAngle;
            for (int i = 0; i < 6; i++)
            {
                if (Math.Abs(angle - target) <= 1e-6) return true;
                if (!p.Set(next)) return false;
                doc.Regenerate();
                double measured = Measure();
                double slope = (measured - angle) / (next - value);
                (value, angle) = (next, measured);
                if (Math.Abs(angle - target) <= 1e-6) return true;
                if (Math.Abs(slope) < 1e-9) return false;
                next = value + (target - angle) / slope;
            }
            return Math.Abs(angle - target) <= DirectionTolerance / 2;
        }
        catch
        {
            return false;
        }
    }

    private static double TryAngle(Document doc, FamilyInstance fi, Parameter p, double value, double[] wantSorted)
    {
        try
        {
            if (!p.Set(value)) return double.MaxValue;
            doc.Regenerate();
            return AngleError(fi, wantSorted);
        }
        catch
        {
            return double.MaxValue;
        }
    }

    // ---- pairing and rotation --------------------------------------------------------------------

    /// <summary>Connector index (in snapshot order) to target index.</summary>
    private static int[] PairAndRotate(Document doc, FamilyInstance fi, IReadOnlyList<TargetEnd> ends, string family)
    {
        var snap = Snap(fi);
        int n = ends.Count;
        bool collinear = ends.All(e => Math.Abs(e.Want.CrossProduct(ends[0].Want).GetLength()) < 1e-6);

        int[]? bestPairing = null;
        Quat bestRotation = Quat.Identity;
        double bestError = double.MaxValue;
        double bestAngle = double.MaxValue;

        foreach (var perm in Permutations(n))
        {
            if (Enumerable.Range(0, n).Any(i => snap[i].Shape != ends[perm[i]].Shape)) continue;

            foreach (double secondarySign in collinear ? new[] { 1.0, -1.0 } : new[] { 1.0 })
            {
                var from = new List<(XYZ, XYZ, double)>();
                for (int i = 0; i < n; i++)
                {
                    from.Add((snap[i].Dir, ends[perm[i]].Want, 1.0));
                    if (collinear && snap[i].Shape != ConnectorProfileType.Round)
                        from.Add((snap[i].BasisX, ends[perm[i]].BasisX * secondarySign, 0.5));
                }
                var q = Quat.Align(from);
                double err = Enumerable.Range(0, n).Max(i => q.Rotate(snap[i].Dir).AngleTo(ends[perm[i]].Want));
                double angle = q.Angle;

                bool better = Math.Round(err, 6) < Math.Round(bestError, 6)
                              || (Math.Round(err, 6) == Math.Round(bestError, 6) && angle < bestAngle);
                if (better) { bestPairing = perm; bestRotation = q; bestError = err; bestAngle = angle; }
            }
        }

        if (bestPairing is null || bestError > DirectionTolerance)
            throw Fail(family, "cannot match the joint directions");

        var origin = ((LocationPoint)fi.Location).Point;
        if (bestRotation.Angle > 1e-9)
        {
            var axis = Line.CreateUnbound(origin, bestRotation.Axis);
            ElementTransformUtils.RotateElement(doc, fi.Id, axis, bestRotation.Angle);
            doc.Regenerate();
            if (MeasuredError(fi, ends, bestPairing) > DirectionTolerance)
            {
                // Rotation sense is not what the matrix assumed: turn back and the other way.
                ElementTransformUtils.RotateElement(doc, fi.Id, axis, -2 * bestRotation.Angle);
                doc.Regenerate();
            }
        }
        if (MeasuredError(fi, ends, bestPairing) > DirectionTolerance)
            throw Fail(family, "cannot match the joint directions");
        return bestPairing;
    }

    private static double MeasuredError(FamilyInstance fi, IReadOnlyList<TargetEnd> ends, int[] pairing)
    {
        var snap = Snap(fi);
        return Enumerable.Range(0, ends.Count).Max(i => snap[i].Dir.AngleTo(ends[pairing[i]].Want));
    }

    private static IEnumerable<int[]> Permutations(int n)
    {
        var items = Enumerable.Range(0, n).ToArray();
        return Permute(items, 0);

        static IEnumerable<int[]> Permute(int[] a, int k)
        {
            if (k == a.Length - 1 || a.Length == 0) { yield return (int[])a.Clone(); yield break; }
            for (int i = k; i < a.Length; i++)
            {
                (a[k], a[i]) = (a[i], a[k]);
                foreach (var p in Permute(a, k + 1)) yield return p;
                (a[k], a[i]) = (a[i], a[k]);
            }
        }
    }

    /// <summary>Unit quaternion rotation found with Horn's method (largest eigenvector of a 4x4 matrix).</summary>
    private readonly struct Quat
    {
        public readonly double W, X, Y, Z;
        public Quat(double w, double x, double y, double z) { W = w; X = x; Y = y; Z = z; }
        public static Quat Identity => new(1, 0, 0, 0);

        public double Angle => 2 * Math.Atan2(Math.Sqrt(X * X + Y * Y + Z * Z), W);
        public XYZ Axis
        {
            get
            {
                double l = Math.Sqrt(X * X + Y * Y + Z * Z);
                return l < 1e-12 ? XYZ.BasisZ : new XYZ(X / l, Y / l, Z / l);
            }
        }

        public XYZ Rotate(XYZ v)
        {
            double w = W, x = X, y = Y, z = Z;
            return new XYZ(
                (1 - 2 * (y * y + z * z)) * v.X + 2 * (x * y - w * z) * v.Y + 2 * (x * z + w * y) * v.Z,
                2 * (x * y + w * z) * v.X + (1 - 2 * (x * x + z * z)) * v.Y + 2 * (y * z - w * x) * v.Z,
                2 * (x * z - w * y) * v.X + 2 * (y * z + w * x) * v.Y + (1 - 2 * (x * x + y * y)) * v.Z);
        }

        /// <summary>The rotation that takes each a to its b as closely as possible (weighted least squares).</summary>
        public static Quat Align(IReadOnlyList<(XYZ A, XYZ B, double Weight)> pairs)
        {
            double sxx = 0, sxy = 0, sxz = 0, syx = 0, syy = 0, syz = 0, szx = 0, szy = 0, szz = 0;
            foreach (var (a, b, w) in pairs)
            {
                sxx += w * a.X * b.X; sxy += w * a.X * b.Y; sxz += w * a.X * b.Z;
                syx += w * a.Y * b.X; syy += w * a.Y * b.Y; syz += w * a.Y * b.Z;
                szx += w * a.Z * b.X; szy += w * a.Z * b.Y; szz += w * a.Z * b.Z;
            }
            var n = new double[,]
            {
                { sxx + syy + szz, syz - szy,        szx - sxz,        sxy - syx },
                { syz - szy,       sxx - syy - szz,  sxy + syx,        szx + sxz },
                { szx - sxz,       sxy + syx,       -sxx + syy - szz,  syz + szy },
                { sxy - syx,       szx + sxz,        syz + szy,       -sxx - syy + szz },
            };
            var v = TopEigenvector(n);
            double len = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2] + v[3] * v[3]);
            double sign = v[0] < 0 ? -1 : 1;
            return new Quat(sign * v[0] / len, sign * v[1] / len, sign * v[2] / len, sign * v[3] / len);
        }

        /// <summary>Jacobi iteration; eigenvector (column) of the largest eigenvalue of a symmetric 4x4 matrix.</summary>
        private static double[] TopEigenvector(double[,] a)
        {
            const int n = 4;
            var v = new double[n, n];
            for (int i = 0; i < n; i++) v[i, i] = 1;

            for (int sweep = 0; sweep < 60; sweep++)
            {
                double off = 0;
                for (int p = 0; p < n; p++) for (int q = p + 1; q < n; q++) off += a[p, q] * a[p, q];
                if (off < 1e-26) break;

                for (int p = 0; p < n; p++)
                {
                    for (int q = p + 1; q < n; q++)
                    {
                        if (Math.Abs(a[p, q]) < 1e-300) continue;
                        double theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                        double t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < n; k++)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq; a[k, q] = s * akp + c * akq;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk; a[q, k] = s * apk + c * aqk;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double vkp = v[k, p], vkq = v[k, q];
                            v[k, p] = c * vkp - s * vkq; v[k, q] = s * vkp + c * vkq;
                        }
                    }
                }
            }

            int best = 0;
            for (int i = 1; i < n; i++) if (a[i, i] > a[best, best]) best = i;
            return new[] { v[0, best], v[1, best], v[2, best], v[3, best] };
        }
    }

    // ---- sizes -----------------------------------------------------------------------------------

    private static double TargetQuantity(TargetEnd end, Qty q) => q switch
    {
        Qty.Radius => end.Width / 2,
        Qty.Width => end.Width,
        _ => end.Height,
    };

    private static double CurrentQuantity(ConnSnap s, Qty q) => q switch
    {
        Qty.Radius => s.Radius,
        Qty.Width => s.Width,
        _ => s.Height,
    };

    /// <summary>
    /// Sets the size parameters so each connector gets the size of its curve. A parameter that drives
    /// connectors with different sizes (a wye has one radius for all legs) takes the largest one.
    /// Returns false when some connector still differs afterwards.
    /// </summary>
    private static bool ApplySizes(Document doc, FamilyInstance fi, List<ParamProbe> probes, IReadOnlyList<TargetEnd> ends, int[] pairing)
    {
        var sizeProbes = probes.Where(p => p.Sizes.Count > 0).ToList();
        for (int pass = 0; pass < 2 && sizeProbes.Count > 0; pass++)
        {
            var snap = Snap(fi);
            foreach (var probe in sizeProbes)
            {
                // The effect aiming at the largest wanted quantity decides.
                var (conn, qty, ratio) = probe.Sizes
                    .OrderByDescending(s => TargetQuantity(ends[pairing[snap.FindIndex(c => c.Id == s.Conn)]], s.Quantity))
                    .First();
                int index = snap.FindIndex(c => c.Id == conn);
                double target = TargetQuantity(ends[pairing[index]], qty);
                double next = probe.Param.AsDouble() + (target - CurrentQuantity(snap[index], qty)) / ratio;
                if (next <= 1e-9) continue;
                try { probe.Param.Set(next); } catch { /* checked below */ }
            }
            doc.Regenerate();
        }

        var final = Snap(fi);
        for (int i = 0; i < final.Count; i++)
        {
            var end = ends[pairing[i]];
            if (final[i].Shape == ConnectorProfileType.Round)
            {
                if (Math.Abs(final[i].Radius - end.Width / 2) > SizeTolerance) return false;
            }
            else if (Math.Abs(final[i].Width - end.Width) > SizeTolerance || Math.Abs(final[i].Height - end.Height) > SizeTolerance)
            {
                return false;
            }
        }
        return true;
    }

    // ---- position --------------------------------------------------------------------------------

    /// <summary>
    /// Least-squares point closest to the axis lines of all connectors. When the lines do not fix a point
    /// (all parallel) the point nearest to <paramref name="preferred"/> on them is returned.
    /// </summary>
    private static XYZ NearestPointToAxes(IReadOnlyList<ConnSnap> snap, XYZ preferred)
    {
        const double eps = 1e-9;
        var a = new double[3, 3];
        var b = new double[3];
        foreach (var s in snap)
        {
            var d = new[] { s.Dir.X, s.Dir.Y, s.Dir.Z };
            var o = new[] { s.Origin.X, s.Origin.Y, s.Origin.Z };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    double m = (i == j ? 1 : 0) - d[i] * d[j];
                    a[i, j] += m;
                    b[i] += m * o[j];
                }
        }
        var p = new[] { preferred.X, preferred.Y, preferred.Z };
        for (int i = 0; i < 3; i++) { a[i, i] += eps; b[i] += eps * p[i]; }

        double det = Det(a);
        var x = new double[3];
        for (int k = 0; k < 3; k++)
        {
            var m = (double[,])a.Clone();
            for (int i = 0; i < 3; i++) m[i, k] = b[i];
            x[k] = Det(m) / det;
        }
        return new XYZ(x[0], x[1], x[2]);
    }

    private static double Det(double[,] m) =>
        m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
        - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
        + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

    // ---- connecting ------------------------------------------------------------------------------

    private static void Hook(Document doc, FamilyInstance fi, IReadOnlyList<TargetEnd> ends, int[] pairing, string family)
    {
        var snap = Snap(fi);
        double shortTolerance = doc.Application.ShortCurveTolerance;

        // Move every curve end onto its fitting connector (the other end stays), after checking all of them.
        var moves = new List<(MEPCurve Curve, Line NewLine, XYZ Origin)>();
        for (int i = 0; i < ends.Count; i++)
        {
            var end = ends[pairing[i]];
            var origin = snap[i].Origin;
            var curve = ((LocationCurve)end.Curve.Location).Curve;
            var other = curve.GetEndPoint(1 - end.EndIndex);
            var axis = (curve.GetEndPoint(end.EndIndex) - other).Normalize();

            var offset = origin - other;
            double along = offset.DotProduct(axis);
            double off = (offset - axis * along).GetLength();
            if (off > AxisTolerance)
                throw Fail(family, $"connector is {off * MmPerFoot:0.##} mm away from the axis of curve {end.Curve.Id}");
            if (along <= shortTolerance)
                throw Fail(family, $"would shorten curve {end.Curve.Id} to nothing");

            var line = end.EndIndex == 1 ? Line.CreateBound(other, origin) : Line.CreateBound(origin, other);
            moves.Add((end.Curve, line, origin));
        }

        foreach (var (curve, line, _) in moves)
            ((LocationCurve)curve.Location).Curve = line;
        doc.Regenerate();

        for (int i = 0; i < ends.Count; i++)
        {
            var end = ends[pairing[i]];
            var fittingConnector = ConnectorById(fi, snap[i].Id);
            var origin = moves.First(m => m.Curve.Id == end.Curve.Id).Origin;
            var curveConnector = end.Curve.ConnectorManager.Connectors.Cast<Connector>()
                .Where(c => c.ConnectorType == ConnectorType.End)
                .OrderBy(c => c.Origin.DistanceTo(origin))
                .First();
            if (fittingConnector.IsConnectedTo(curveConnector)) continue;
            try
            {
                fittingConnector.ConnectTo(curveConnector);
            }
            catch (Exception ex)
            {
                throw Fail(family, $"could not connect to curve {end.Curve.Id} ({ex.Message.Replace(Environment.NewLine, " ")})");
            }
        }
        doc.Regenerate();

        if (PhysicalConnectors(fi).Any(c => !c.IsConnected))
            throw Fail(family, "has a connector that is not connected after placing");
    }
}
