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
    /// The pipe fittings (OST_PipeFitting or OST_DuctFitting) connected to end <paramref name="endIndex"/> (0 = start,
    /// 1 = end), following fitting-to-fitting connections (for example reducer then tee) until another
    /// non-fitting element is met. Pipes and other elements are never included.
    /// </summary>
    public static IReadOnlyList<FamilyInstance> At(MEPCurve pipe, int endIndex)
    {
        var result = new List<FamilyInstance>();
        var visited = new HashSet<ElementId> { pipe.Id };
        var queue = new Queue<Connector>();
        queue.Enqueue(EndConnector(pipe, endIndex));
        Follow(queue, visited, result);
        return result;
    }

    /// <summary>
    /// <paramref name="fitting"/> followed by the reducers attached to it: pipe fittings with at most two
    /// physical connectors (transitions, couplings) reached through fitting-to-fitting connections.
    /// A fitting with more connectors (another joint's tee or elbow, or one the user placed) stops the
    /// walk, and so does any id in <paramref name="keep"/> (for example fittings written this solve).
    /// Pipes and other elements are never included. Empty when <paramref name="fitting"/> is no longer
    /// valid or is itself in <paramref name="keep"/>.
    /// </summary>
    public static IReadOnlyList<FamilyInstance> Of(FamilyInstance fitting, ICollection<ElementId>? keep = null)
    {
        var result = new List<FamilyInstance>();
        if (fitting is null || !fitting.IsValidObject || keep?.Contains(fitting.Id) == true) return result;

        result.Add(fitting);
        var visited = new HashSet<ElementId> { fitting.Id };
        var queue = new Queue<FamilyInstance>();
        queue.Enqueue(fitting);
        while (queue.Count > 0)
        {
            foreach (Connector connector in Connectors(queue.Dequeue()))
            {
                if (!IsPhysical(connector) || !connector.IsConnected) continue;
                foreach (Connector other in connector.AllRefs)
                {
                    if (!IsPhysical(other)) continue;
                    if (other.Owner is not FamilyInstance next || !IsPipeFitting(next)) continue;
                    if (keep?.Contains(next.Id) == true || !visited.Add(next.Id)) continue;
                    if (Connectors(next).Count(IsPhysical) > 2) continue; // not a reducer: leave it alone

                    result.Add(next);
                    queue.Enqueue(next);
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Deletes the chain returned by <see cref="Of"/>: the fitting and its reducers. Used for a tracked
    /// fitting that is being dropped, because RIR's tracking would delete only the fitting itself and
    /// leave its reducers behind. Returns how many fittings were deleted.
    /// </summary>
    public static int DeleteChainOf(FamilyInstance fitting, ICollection<ElementId>? keep = null)
    {
        var chain = Of(fitting, keep);
        if (chain.Count == 0) return 0;
        var doc = chain[0].Document;
        doc.Delete(chain.Select(f => f.Id).ToList());
        return chain.Count;
    }

    private static IEnumerable<Connector> Connectors(FamilyInstance fitting) =>
        fitting.MEPModel?.ConnectorManager?.Connectors?.Cast<Connector>() ?? Enumerable.Empty<Connector>();

    private static void Follow(Queue<Connector> queue, HashSet<ElementId> visited, List<FamilyInstance> result)
    {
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
    }

    /// <summary>Deletes the chain returned by <see cref="At"/>; returns how many fittings were deleted.</summary>
    public static int DeleteAt(MEPCurve pipe, int endIndex)
    {
        var ids = At(pipe, endIndex).Select(f => f.Id).ToList();
        if (ids.Count > 0) pipe.Document.Delete(ids);
        return ids.Count;
    }

    /// <summary>
    /// Disconnects end <paramref name="endIndex"/> from any other pipe or duct it is joined to directly (a
    /// fitting-less union made with ConnectTo). Fittings are not touched (see <see cref="DeleteAt"/>).
    /// A curve that stays connected to a neighbour can ignore Duct.SetSystemType and keeps a stale link
    /// after its joint is gone. Returns how many links were removed.
    /// </summary>
    public static int DisconnectDirect(MEPCurve pipe, int endIndex)
    {
        var connector = EndConnector(pipe, endIndex);
        if (!connector.IsConnected) return 0;
        int removed = 0;
        foreach (Connector other in connector.AllRefs.Cast<Connector>().ToList())
        {
            if (!IsPhysical(other) || other.Owner is not MEPCurve || other.Owner.Id == pipe.Id) continue;
            connector.DisconnectFrom(other);
            removed++;
        }
        return removed;
    }

    /// <summary>
    /// The end connector (ConnectorType.End) closest to the source point of that end (PipeSource), or
    /// to that end of the LocationCurve when the pipe has no source.
    /// </summary>
    public static Connector EndConnector(MEPCurve pipe, int endIndex)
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
        instance.Category?.BuiltInCategory is BuiltInCategory.OST_PipeFitting or BuiltInCategory.OST_DuctFitting;
}
