// Verified live in Revit 2026 (reflection on PlumbingUtils):
//   void PlumbingUtils.PlaceCapOnOpenEnds(Document document, ElementId elemId, ElementId typeId)
//   bool PlumbingUtils.HasOpenConnector(Document document, ElementId elemId)
// typeId = ElementId.InvalidElementId takes the cap family from the pipe type's Caps routing rule.
// One call caps every open end of the element; caps do not trim the pipe. Calling it on an element
// without an open connector throws ArgumentException ("The element elemId has no opened piping connector.").

using System.Collections.Generic;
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
    public static FamilyInstance?[] CapOpenEnds(Document doc, MEPCurve curve, FamilyInstance?[]? previous) =>
        CapOpenEnds(doc, curve, previous, out _);

    /// <summary>
    /// As above; <paramref name="warnings"/> lists notes from placing duct caps (for example a cap family
    /// whose size could not be matched). Pipes use the Caps routing rule through PlumbingUtils; ducts place
    /// the Caps-rule family of the duct type with ManualFitting.PlaceCap on every open end, and throw
    /// InvalidOperationException when the type has no Cap rule.
    /// </summary>
    public static FamilyInstance?[] CapOpenEnds(Document doc, MEPCurve curve, FamilyInstance?[]? previous, out List<string> warnings)
    {
        warnings = new List<string>();
        doc.Regenerate();
        if (curve is Duct duct)
        {
            CapDuctEnds(doc, duct, warnings);
            return new[] { CapAt(duct, 0), CapAt(duct, 1) };
        }
        if (curve is not Pipe pipe) throw new System.NotSupportedException($"Capping {curve.GetType().Name} is not supported.");
        if (PlumbingUtils.HasOpenConnector(doc, pipe.Id))
        {
            PlumbingUtils.PlaceCapOnOpenEnds(doc, pipe.Id, ElementId.InvalidElementId);
            doc.Regenerate();
        }

        // A previous cap that is still attached closes its end, so no new cap is placed there and
        // CapAt returns that same element: reuse needs no separate bookkeeping.
        return new[] { CapAt(pipe, 0), CapAt(pipe, 1) };
    }

    private static void CapDuctEnds(Document doc, Duct duct, List<string> warnings)
    {
        FamilySymbol? cap = null;
        for (int end = 0; end < 2; end++)
        {
            if (FittingChain.EndConnector(duct, end).IsConnected)
            {
                // A cap kept from an earlier solve: report a size mismatch again, as on placement.
                var kept = CapAt(duct, end);
                if (kept is not null && !CapSizeMatches(kept, duct)) warnings.Add("size not matched");
                continue;
            }
            var type = (DuctType)MepSize.TypeOf(duct);
            cap ??= FittingPicker.CapFor(type)
                ?? throw new System.InvalidOperationException($"Duct type '{type.Name}' has no Cap rule in its Routing Preferences.");
            ManualFitting.PlaceCap(doc, cap, duct, end, out var warning);
            if (warning is not null) warnings.Add(warning);
            doc.Regenerate();
        }
    }

    // The cap's connector on the duct against the duct's own size (feet; 0.01 mm tolerance like the tests).
    private static bool CapSizeMatches(FamilyInstance cap, Duct duct)
    {
        const double tolerance = 0.01 / 304.8;
        var (width, height) = MepSize.Of(duct);
        foreach (Connector c in cap.MEPModel.ConnectorManager.Connectors)
            foreach (Connector other in c.AllRefs)
            {
                if (other.Owner.Id != duct.Id) continue;
                return MepSize.Shape(duct) == ConnectorProfileType.Round
                    ? System.Math.Abs(c.Radius * 2 - width) <= tolerance
                    : System.Math.Abs(c.Width - width) <= tolerance && System.Math.Abs(c.Height - height) <= tolerance;
            }
        return true; // not attached to this duct: nothing to compare
    }

    // The single cap that is the whole fitting chain on this end, or null.
    private static FamilyInstance? CapAt(MEPCurve pipe, int endIndex)
    {
        if (!FittingChain.EndConnector(pipe, endIndex).IsConnected) return null;
        var chain = FittingChain.At(pipe, endIndex);
        return chain.Count == 1 && (chain[0].MEPModel as MechanicalFitting)?.PartType == PartType.Cap ? chain[0] : null;
    }
}
