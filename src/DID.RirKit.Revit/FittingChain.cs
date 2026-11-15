using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace DID.RirKit.Revit;

/// <summary>
/// Finds and deletes the pipe fittings attached to one end of a pipe. Every method assumes a
/// transaction is already open where it modifies the document; none creates one.
/// </summary>
public static class FittingChain
{
    /// <summary>
    /// The pipe fittings (OST_PipeFitting) connected to end <paramref name="endIndex"/> (0 = start,
    /// 1 = end), following fitting-to-fitting connections (for example reducer then tee) until another
    /// non-fitting element is met. Pipes and other elements are never included.
    /// </summary>
    public static IReadOnlyList<FamilyInstance> At(Pipe pipe, int endIndex)
    {
        var result = new List<FamilyInstance>();
        var visited = new HashSet<ElementId> { pipe.Id };
        var queue = new Queue<Connector>();
        queue.Enqueue(EndConnector(pipe, endIndex));

        while (queue.Count > 0)
        {
            var connector = queue.Dequeue();
            if (!connector.IsConnected) continue;

            foreach (Connector other in connector.AllRefs)
            {
                if (!IsPhysical(other)) continue;
                if (other.Owner is not FamilyInstance fitting || !IsPipeFitting(fitting)) continue;
                if (!visited.Add(fitting.Id)) continue; // also stops on rings

                result.Add(fitting);
                var connectors = fitting.MEPModel?.ConnectorManager?.Connectors;
                if (connectors is null) continue;
                foreach (Connector next in connectors) queue.Enqueue(next);
            }
        }

        return result;
    }

    /// <summary>Deletes the chain returned by <see cref="At"/>; returns how many fittings were deleted.</summary>
    public static int DeleteAt(Pipe pipe, int endIndex)
    {
        var ids = At(pipe, endIndex).Select(f => f.Id).ToList();
        if (ids.Count > 0) pipe.Document.Delete(ids);
        return ids.Count;
    }

    /// <summary>
    /// The end connector (ConnectorType.End) closest to the source point of that end (PipeSource), or
    /// to that end of the LocationCurve when the pipe has no source.
    /// </summary>
    public static Connector EndConnector(Pipe pipe, int endIndex)
    {
        if (endIndex is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(endIndex), endIndex, "End index must be 0 or 1.");

        XYZ target;
        if (PipeSource.TryRead(pipe, out var start, out var end))
            target = endIndex == 0 ? start : end;
        else
            target = ((LocationCurve)pipe.Location).Curve.GetEndPoint(endIndex);

        return pipe.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => c.ConnectorType == ConnectorType.End)
            .OrderBy(c => c.Origin.DistanceTo(target))
            .FirstOrDefault()
            ?? throw new InvalidOperationException($"Pipe {pipe.Id} has no end connector.");
    }

    private static bool IsPhysical(Connector c) =>
        (c.ConnectorType & ConnectorType.Physical) != 0;

    private static bool IsPipeFitting(FamilyInstance instance) =>
        instance.Category?.BuiltInCategory == BuiltInCategory.OST_PipeFitting;
}
