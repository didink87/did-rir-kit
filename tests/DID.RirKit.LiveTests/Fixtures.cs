using System;
using System.Linq;
using Autodesk.Revit.DB;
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

    /// <summary>The lowest level in the document.</summary>
    public static Level AnyLevel(Document doc)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(l => l.Elevation)
            .FirstOrDefault()
            ?? throw new LiveAssertException("fixture: document has no level");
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

    /// <summary>Millimetres to a Revit internal point (feet).</summary>
    public static XYZ Mm(double x, double y, double z)
    {
        return new XYZ(x / MmPerFoot, y / MmPerFoot, z / MmPerFoot);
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
