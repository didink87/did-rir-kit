using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Core;
using DID.RirKit.Revit;

namespace DID.RirKit.LiveTests;

/// <summary>Thrown by the Fixtures assertions; reported without its type name.</summary>
public sealed class LiveAssertException : Exception
{
    public LiveAssertException(string message) : base(message) { }
}

/// <summary>Lookups and assertions shared by live tests.</summary>
public static class Fixtures
{
    internal const double MmPerFoot = 304.8;

    /// <summary>The lowest level in the document.</summary>
    public static Level AnyLevel(Document doc)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(l => l.ProjectElevation)
            .FirstOrDefault()
            ?? throw new LiveAssertException("fixture: document has no level");
    }

    /// <summary>
    /// Makes <paramref name="level"/>'s ProjectElevation - Elevation exactly <paramref name="feet"/> (levels whose type uses
    /// Elevation Base = Project Base Point): sets that base on the level type, then moves the Project Base Point by the
    /// difference to the offset measured now, so repeated calls do not accumulate. Needs an open transaction; asserts the result.
    /// </summary>
    public static void OffsetElevationBase(Document doc, Level level, double feet)
    {
        var basePoint = BasePoint.GetProjectBasePoint(doc);
        if (basePoint.Pinned) basePoint.Pinned = false;
        var levelType = (LevelType)doc.GetElement(level.GetTypeId());
        levelType.get_Parameter(BuiltInParameter.LEVEL_RELATIVE_BASE_TYPE)?.Set(0); // 0 = Project Base Point
        doc.Regenerate();
        var delta = feet - (level.ProjectElevation - level.Elevation);
        if (Math.Abs(delta) > 1e-9) ElementTransformUtils.MoveElement(doc, basePoint.Id, new XYZ(0, 0, delta));
        doc.Regenerate();
        var offset = (level.ProjectElevation - level.Elevation) * MmPerFoot;
        if (Math.Abs(offset - feet * MmPerFoot) > 0.5)
            throw new LiveAssertException($"setup: elevation base offset is {offset:0.#} mm, expected {feet * MmPerFoot:0.#} mm");
    }

    public static PipeType PipeTypeNamed(Document doc, string name)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>()
            .FirstOrDefault(t => t.Name == name)
            ?? throw new LiveAssertException($"fixture: pipe type '{name}' not found");
    }

    public static PipingSystemType SystemNamed(Document doc, string name)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>()
            .FirstOrDefault(t => t.Name == name)
            ?? throw new LiveAssertException($"fixture: piping system type '{name}' not found");
    }

    /// <summary>Duct type of the given shape (Round, Rectangular or Oval) by name.</summary>
    public static DuctType DuctTypeOf(Document doc, ConnectorProfileType shape, string name = "Default")
    {
        return new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>()
            .FirstOrDefault(t => t.Name == name && t.Shape == shape)
            ?? throw new LiveAssertException($"fixture: duct type '{name}' ({shape}) not found");
    }

    /// <summary>
    /// Duplicate of the Round 'Default' duct type named 'DID Test Round Tee' whose only Junction rule is the
    /// 'Round Tee' family (PreferredJunctionType Tee). Create it inside the test's rolled-back scope.
    /// </summary>
    public static DuctType RoundTeeType(Document doc)
    {
        var symbol = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .FirstOrDefault(s => s.FamilyName == "Round Tee")
            ?? throw new LiveAssertException("fixture: family 'Round Tee' not loaded");
        var type = (DuctType)DuctTypeOf(doc, ConnectorProfileType.Round).Duplicate("DID Test Round Tee");
        var manager = type.RoutingPreferenceManager;
        const RoutingPreferenceRuleGroupType group = RoutingPreferenceRuleGroupType.Junctions;
        int old = manager.GetNumberOfRules(group);
        manager.AddRule(group, new RoutingPreferenceRule(symbol.Id, "Round Tee"), manager.GetNumberOfRules(group));
        for (int i = old - 1; i >= 0; i--) manager.RemoveRule(group, i);
        manager.PreferredJunctionType = PreferredJunctionType.Tee;
        return type;
    }

    /// <summary>
    /// Duplicate of the pipe type 'Default' named 'DID Test Pipe Tap' whose only Junction rule is the pipe
    /// 'Branch Connection - Welded - Generic' (a spud/tap family; works at 90 degrees only). Null when that
    /// family is not loaded. Create it inside the test's rolled-back scope.
    /// </summary>
    public static PipeType? PipeTapType(Document doc)
    {
        var symbol = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .FirstOrDefault(s => s.FamilyName == "Branch Connection - Welded - Generic");
        if (symbol is null) return null;
        var type = (PipeType)PipeTypeNamed(doc, "Default").Duplicate("DID Test Pipe Tap");
        var manager = type.RoutingPreferenceManager;
        const RoutingPreferenceRuleGroupType group = RoutingPreferenceRuleGroupType.Junctions;
        int old = manager.GetNumberOfRules(group);
        manager.AddRule(group, new RoutingPreferenceRule(symbol.Id, "Branch Connection"), manager.GetNumberOfRules(group));
        for (int i = old - 1; i >= 0; i--) manager.RemoveRule(group, i);
        return type;
    }

    public static MechanicalSystemType DuctSystemNamed(Document doc, string name)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystemType)).Cast<MechanicalSystemType>()
            .FirstOrDefault(t => t.Name == name)
            ?? throw new LiveAssertException($"fixture: mechanical system type '{name}' not found");
    }

    /// <summary>
    /// Duct on system 'Supply Air' between two points (feet). Sizes in mm; hMm is ignored for a Round type.
    /// </summary>
    public static Duct MakeDuct(Document doc, DuctType t, double wMm, double hMm, XYZ a, XYZ b)
    {
        var duct = Duct.Create(doc, DuctSystemNamed(doc, "Supply Air").Id, t.Id, AnyLevel(doc).Id, a, b);
        if (t.Shape == ConnectorProfileType.Round)
            duct.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM).Set(wMm / MmPerFoot);
        else
        {
            duct.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(wMm / MmPerFoot);
            duct.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(hMm / MmPerFoot);
        }
        return duct;
    }

    /// <summary>The first floor type by name that is not a foundation slab.</summary>
    public static FloorType AnyFloorType(Document doc)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>()
            .Where(t => !t.IsFoundationSlab)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .FirstOrDefault()
            ?? throw new LiveAssertException("fixture: document has no (non-foundation) floor type");
    }

    public static RailingType RailingTypeNamed(Document doc, string name)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(RailingType)).Cast<RailingType>()
            .FirstOrDefault(t => t.Name == name)
            ?? throw new LiveAssertException($"fixture: railing type '{name}' not found");
    }

    /// <summary>The end connector of an MEP curve closest to <paramref name="point"/>.</summary>
    public static Connector ConnectorNear(MEPCurve curve, XYZ point)
    {
        return curve.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End)
            .OrderBy(c => c.Origin.DistanceTo(point))
            .FirstOrDefault()
            ?? throw new LiveAssertException("fixture: MEP curve has no end connector");
    }

    /// <summary>Millimetres to a Revit internal point (feet).</summary>
    public static XYZ Mm(double x, double y, double z)
    {
        return new XYZ(x / MmPerFoot, y / MmPerFoot, z / MmPerFoot);
    }

    /// <summary>Axis-aligned rectangle loop (mm) on the horizontal plane Z = zFeet, counter-clockwise.</summary>
    public static CurveLoop RectangleMm(double xMm, double yMm, double widthMm, double depthMm, double zFeet)
    {
        var lift = new XYZ(0, 0, zFeet);
        var p0 = Mm(xMm, yMm, 0) + lift;
        var p1 = Mm(xMm + widthMm, yMm, 0) + lift;
        var p2 = Mm(xMm + widthMm, yMm + depthMm, 0) + lift;
        var p3 = Mm(xMm, yMm + depthMm, 0) + lift;
        var loop = new CurveLoop();
        loop.Append(Line.CreateBound(p0, p1));
        loop.Append(Line.CreateBound(p1, p2));
        loop.Append(Line.CreateBound(p2, p3));
        loop.Append(Line.CreateBound(p3, p0));
        return loop;
    }

    // ---- Stairs fixtures (shared by StairsTests and StairsRailingTests; need NO open transaction, see tests/live/README.md) ----

    /// <summary>Millimetres to internal feet.</summary>
    public static double Ft(double mm) => mm / MmPerFoot;

    /// <summary>Creates a base level and a top level (own committed transaction; the runner's TransactionGroup rolls them back).</summary>
    public static (Level Base, Level Top) MakeLevels(Document doc, double baseMm = 0, double heightMm = 3000)
    {
        using var t = new Transaction(doc, "test levels");
        t.Start();
        var b = Level.Create(doc, Ft(baseMm));
        var top = Level.Create(doc, Ft(baseMm + heightMm));
        t.Commit();
        return (b, top);
    }

    public static StairsType ComponentType(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(StairsType)).Cast<StairsType>()
            .Where(t => t.ConstructionMethod == StairsConstructionMethod.Assembled)
            .OrderBy(t => t.Id.Value).FirstOrDefault()
        ?? throw new LiveAssertException("fixture: no by-component stairs type");

    /// <summary>Straight run input in mm (plan; z2Mm only to test the plan projection).</summary>
    public static StairRunInput StairLine(double x1, double y1, double x2, double y2, double z2Mm = 0) =>
        new(RunKind.Line, new Vec3(Ft(x1), Ft(y1), 0), new Vec3(Ft(x2), Ft(y2), Ft(z2Mm)), Vec3.Zero, 0, 0);

    /// <summary>Arc run input in mm / degrees.</summary>
    public static StairRunInput StairArc(double cx, double cy, double radiusMm, double startDeg, double sweepDeg)
    {
        var a0 = startDeg * Math.PI / 180;
        var a1 = (startDeg + sweepDeg) * Math.PI / 180;
        return new StairRunInput(RunKind.Arc,
            new Vec3(Ft(cx + radiusMm * Math.Cos(a0)), Ft(cy + radiusMm * Math.Sin(a0)), 0),
            new Vec3(Ft(cx + radiusMm * Math.Cos(a1)), Ft(cy + radiusMm * Math.Sin(a1)), 0),
            new Vec3(Ft(cx), Ft(cy), 0), Ft(radiusMm), sweepDeg * Math.PI / 180);
    }

    public static StairsSpec StairSpec(Document doc, Level b, Level top, IReadOnlyList<StairRunInput> runs,
        IReadOnlyList<int>? landingSteps = null, double widthMm = 1000, double landingMm = 1000) =>
        new(b.Id, top.Id, ComponentType(doc).Id, Ft(widthMm), runs, landingSteps ?? new int[0], Ft(landingMm),
            StairsRunJustification.Center, "test-sig");

    /// <summary>
    /// Builds a real by-component stair (levels 0..3000 mm by default; default railings of Revit kept) with <see cref="StairsFactory.Build"/>.
    /// Default: one straight 4000 mm run. Needs NO open transaction (use [LiveTest(NoTransaction = true)]).
    /// </summary>
    public static Stairs BuildTestStair(Document doc, IReadOnlyList<StairRunInput>? runs = null, IReadOnlyList<int>? landingSteps = null, double baseMm = 0)
    {
        var (b, top) = MakeLevels(doc, baseMm);
        var r = StairsFactory.Build(doc, StairSpec(doc, b, top, runs ?? new[] { StairLine(0, 0, 4000, 0) }, landingSteps));
        return (Stairs)doc.GetElement(r.StairsId);
    }

    public static void AssertTrue(bool condition, string message)
    {
        if (!condition) throw new LiveAssertException(message);
    }

    public static void AssertNear(double expected, double actual, double tol, string message)
    {
        if (double.IsNaN(actual) || Math.Abs(expected - actual) > tol)
            throw new LiveAssertException($"{message} (expected {expected:R}, actual {actual:R}, tol {tol:R})");
    }
}
