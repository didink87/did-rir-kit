using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace DID.RirKit.Revit;

/// <summary>Sorts the elements given to a Connection component into usable curves and counted rejects.</summary>
public static class MepCurveFilter
{
    /// <summary>
    /// The curves of type <typeparamref name="T"/> (Pipe or Duct) in input order, each once. Invalid counts
    /// null, deleted and wrong-kind items; OtherDocument counts curves of a document other than
    /// <paramref name="doc"/>; Repeated counts further occurrences of a curve already taken.
    /// </summary>
    public static (List<T> Valid, int Invalid, int OtherDocument, int Repeated) Filter<T>(IEnumerable<Element?> items, Document doc)
        where T : MEPCurve
    {
        var valid = new List<T>();
        var seen = new HashSet<ElementId>();
        int invalid = 0, otherDocument = 0, repeated = 0;
        foreach (var item in items)
        {
            if (item is not T { IsValidObject: true } curve) { invalid++; continue; }
            if (!curve.Document.Equals(doc)) { otherDocument++; continue; }
            if (!seen.Add(curve.Id)) { repeated++; continue; }
            valid.Add(curve);
        }
        return (valid, invalid, otherDocument, repeated);
    }
}
