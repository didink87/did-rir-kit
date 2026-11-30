using System;
using Autodesk.Revit.DB;

namespace DID.RirKit.Revit;

/// <summary>
/// Runs scope work (StairsEditScope) at a moment when Revit allows it (tests/live/stairs-spike.md, Edit scope strategy).
/// A <c>StairsEditScope</c> cannot start while a transaction is open (<c>IsPermitted == false</c>).
/// Strategy B: the caller (GH layer) runs this in a pre-pass at the very start of TrySolveInstance, while RIR's lazy
/// transaction chain is still closed (<c>doc.IsModifiable == false</c>). Fallback C (defer with RIR's EnqueueIdlingAction
/// and ExpireSolution) lives in the GH layer, because the Revit layer does not reference RIR: when <see cref="CanRunNow"/>
/// is false the caller must defer instead of calling <see cref="Run{T}"/>.
/// </summary>
public static class StairsScopeRunner
{
    /// <summary>True when no transaction is open, so an edit scope may start.</summary>
    public static bool CanRunNow(Document doc) => !doc.IsModifiable;

    /// <summary>Calls <paramref name="work"/> when no transaction is open; otherwise throws (the caller must use fallback C).</summary>
    public static T Run<T>(Document doc, Func<T> work)
    {
        if (doc is null) throw new ArgumentNullException(nameof(doc));
        if (work is null) throw new ArgumentNullException(nameof(work));
        if (!CanRunNow(doc))
            throw new InvalidOperationException(
                "A transaction is open, so a stairs edit scope cannot start. Defer the work with RIR's EnqueueIdlingAction (fallback C).");
        return work();
    }
}
