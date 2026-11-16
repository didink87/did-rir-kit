using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Plumbing;

namespace DID.RirKit.LiveTests;

/// <summary>Thrown by the Fixtures assertions; reported without its type name.</summary>
public sealed class LiveAssertException : Exception
{
    public LiveAssertException(string message) : base(message) { }
}

/// <summary>Lookups and assertions shared by live tests.</summary>
public static class Fixtures
{
    private const double MmPerFoot = 304.8;

    /// <summary>The lowest level at or above Z 0 (tests place absolute Z values relative to a level at 0).</summary>
    public static Level AnyLevel(Document doc)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
            .Where(l => l.Elevation >= -1e-6)
            .OrderBy(l => l.Elevation)
            .FirstOrDefault()
            ?? throw new LiveAssertException("fixture: document has no level at or above Z 0");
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
