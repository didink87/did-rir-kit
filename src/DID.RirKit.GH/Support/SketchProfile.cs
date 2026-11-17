using System;
using System.Collections.Generic;
using System.Reflection;
using Rhino.Geometry;
using ARDB = Autodesk.Revit.DB;

namespace DID.RirKit.GH.Support;

/// <summary>
/// Edits a sketch profile in place through RIR's internal
/// <c>RhinoInside.Revit.GH.Types.Sketch.SetProfile(ARDB.Sketch, IList&lt;Curve&gt;, Vector3d)</c>.
/// The method is looked up once by reflection; when it is missing (another RIR version) every call
/// returns false and the caller recreates the element instead.
/// </summary>
static class SketchProfile
{
    static readonly Lazy<MethodInfo?> SetProfileMethod = new(FindSetProfile);

    static MethodInfo? FindSetProfile()
    {
        try
        {
            var method = typeof(RhinoInside.Revit.GH.Types.Sketch).GetMethod
            (
                "SetProfile",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public,
                binder: null,
                types: new[] { typeof(ARDB.Sketch), typeof(IList<Curve>), typeof(Vector3d) },
                modifiers: null
            );

            return method is not null && method.ReturnType == typeof(bool) ? method : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>True when the RIR method exists in the loaded RIR build.</summary>
    public static bool IsAvailable => SetProfileMethod.Value is not null;

    /// <summary>
    /// Replaces the profile of <paramref name="sketch"/> with <paramref name="boundaries"/> (Rhino model units,
    /// one curve per existing loop, horizontal sketch). False when the method is unavailable or reports failure.
    /// </summary>
    public static bool TrySet(ARDB.Sketch sketch, IList<Curve> boundaries)
    {
        var method = SetProfileMethod.Value;
        if (method is null || sketch is null || boundaries is null) return false;

        try
        {
            return method.Invoke(null, new object[] { sketch, boundaries, Vector3d.ZAxis }) is true;
        }
        catch (Exception)
        {
            // TargetInvocationException wraps whatever RIR or Revit threw; recreating is the fallback.
            return false;
        }
    }
}
