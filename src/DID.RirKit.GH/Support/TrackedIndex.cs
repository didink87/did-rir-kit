using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ARDB = Autodesk.Revit.DB;

namespace DID.RirKit.GH.Support;

/// <summary>
/// The stream position RIR stored on a tracked element, read through RIR's internal
/// <c>RhinoInside.Revit.GH.ElementTracking.TrackedElementsDictionary.TryGetValue(Element, out int flags,
/// out IList&lt;Guid&gt; authority, out string name, out int index)</c> (RhinoInside.Revit.dll, 1.35).
/// RIR's element stream has a single cursor: <c>Read</c> moves to the next position and the following
/// <c>Write</c> stores at that same position, so a component cannot read several positions of one output
/// before writing them. A component that needs every previous element first looks them up by this index
/// instead. The method is found once by reflection; when it is missing (another RIR build)
/// <see cref="IsAvailable"/> is false.
/// </summary>
static class TrackedIndex
{
    static readonly Lazy<MethodInfo?> TryGetValueMethod = new(Find);

    static MethodInfo? Find()
    {
        try
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "RhinoInside.Revit");
            var type = asm?.GetType("RhinoInside.Revit.GH.ElementTracking.TrackedElementsDictionary");
            var method = type?.GetMethod
            (
                "TryGetValue",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                types: new[]
                {
                    typeof(ARDB.Element), typeof(int).MakeByRefType(), typeof(IList<Guid>).MakeByRefType(),
                    typeof(string).MakeByRefType(), typeof(int).MakeByRefType()
                },
                modifiers: null
            );
            return method is not null && method.ReturnType == typeof(bool) ? method : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static bool IsAvailable => TryGetValueMethod.Value is not null;

    /// <summary>The stored stream position of <paramref name="element"/>; false when it is not tracked or the method is unavailable.</summary>
    public static bool TryGet(ARDB.Element element, out int index)
    {
        index = -1;
        var method = TryGetValueMethod.Value;
        if (method is null || element is not { IsValidObject: true }) return false;
        try
        {
            var args = new object?[] { element, null, null, null, null };
            if (method.Invoke(null, args) is not true) return false;
            index = (int) args[4]!;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
