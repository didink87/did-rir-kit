// Verified live in Revit 2026 (reflection on PlumbingUtils):
//   void PlumbingUtils.PlaceCapOnOpenEnds(Document document, ElementId elemId, ElementId typeId)
//   bool PlumbingUtils.HasOpenConnector(Document document, ElementId elemId)
// typeId = ElementId.InvalidElementId takes the cap family from the pipe type's Caps routing rule.
// One call caps every open end of the element; caps do not trim the pipe. Calling it on an element
// without an open connector throws ArgumentException ("The element elemId has no opened piping connector.").

using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace DID.RirKit.Revit;

/// <summary>Caps the open ends of a pipe. Assumes a transaction is already open; creates none.</summary>
public static class PipeCaps
{
    /// <summary>
    /// Always two elements: index 0 = cap at the start, 1 = cap at the end; null where that end is
    /// connected to something other than a cap. A <paramref name="previous"/> cap (two elements, may be
    /// null) is kept when it is still valid and still the only fitting on the same end.
    /// </summary>
    public static FamilyInstance?[] CapOpenEnds(Document doc, MEPCurve curve, FamilyInstance?[]? previous)
    {
        if (curve is not Pipe pipe) throw new System.NotSupportedException("Duct caps: see Task 8");
        doc.Regenerate();
        if (PlumbingUtils.HasOpenConnector(doc, pipe.Id))
        {
            PlumbingUtils.PlaceCapOnOpenEnds(doc, pipe.Id, ElementId.InvalidElementId);
            doc.Regenerate();
        }

        // A previous cap that is still attached closes its end, so no new cap is placed there and
        // CapAt returns that same element: reuse needs no separate bookkeeping.
        return new[] { CapAt(pipe, 0), CapAt(pipe, 1) };
    }

    // The single cap that is the whole fitting chain on this end, or null.
    private static FamilyInstance? CapAt(MEPCurve pipe, int endIndex)
    {
        if (!FittingChain.EndConnector(pipe, endIndex).IsConnected) return null;
        var chain = FittingChain.At(pipe, endIndex);
        return chain.Count == 1 && (chain[0].MEPModel as MechanicalFitting)?.PartType == PartType.Cap ? chain[0] : null;
    }
}
