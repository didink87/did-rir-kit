using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace DID.RirKit.Revit;

/// <summary>
/// Marks the railings this kit created on a stair (Extensible Storage on each railing): the placement position and the size of the set.
/// Revit offers no way to read the placement position (Treads/Stringer) of an existing railing: the railing's parameters only expose a
/// side effect ("Offset from Path": +25.4 mm for Treads, -25 mm for Stringer with the 900mm type, measured live), which depends on the
/// railing type, so a stored marker is the only reliable memory. A railing without a marker (Revit's default railings of a new stair, a
/// railing made by hand) is treated as "position unknown" and is replaced.
/// </summary>
public static class StairsRailingSource
{
    private const string SchemaName = "DID_RirKit_StairsRailingSource";
    private static readonly Guid SchemaGuid = new("5C1E7B24-93A8-4F60-8D2B-6E4A0F917C35");
    private const string PositionField = "Position";
    private const string CountField = "Count";

    /// <summary>Requires an open transaction.</summary>
    public static void Write(Element railing, RailingPlacementPosition position, int count)
    {
        var entity = new Entity(GetOrCreateSchema());
        entity.Set(PositionField, position.ToString());
        entity.Set(CountField, count);
        railing.SetEntity(entity);
    }

    public static bool TryRead(Element railing, out string position, out int count)
    {
        position = string.Empty;
        count = 0;
        try
        {
            var schema = Schema.Lookup(SchemaGuid);
            if (schema is null) return false;
            var entity = railing.GetEntity(schema);
            if (entity is null || !entity.IsValid()) return false;
            var p = entity.Get<string>(PositionField);
            var n = entity.Get<int>(CountField);
            position = p;
            count = n;
            return true;
        }
        catch (Exception)
        {
            // A foreign schema with our GUID but other fields: treat as unmarked ("position unknown"), never crash a solve.
            position = string.Empty;
            count = 0;
            return false;
        }
    }

    private static Schema GetOrCreateSchema()
    {
        var existing = Schema.Lookup(SchemaGuid);
        if (existing is not null) return existing;

        var builder = new SchemaBuilder(SchemaGuid);
        builder.SetSchemaName(SchemaName);
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.SetDocumentation("Placement position and set size of the railings DID RIR Kit created on a stairs.");
        builder.AddSimpleField(PositionField, typeof(string));
        builder.AddSimpleField(CountField, typeof(int));
        return builder.Finish();
    }
}

/// <summary>
/// Native stair railings (<c>Railing.Create(doc, stairsId, typeId, position)</c>, both sides, hosted on the stair; tests/live/stairs-spike.md).
/// No edit scope is needed, so unlike <see cref="StairsFactory"/> this may run inside an open transaction (then a <see cref="SubTransaction"/>
/// is used and the outer transaction owns failure handling); without one it opens its own transaction with the shared
/// <see cref="StairsFactory.Guard"/> (warnings deleted, errors roll back, no modal dialog). The stair must not be in edit mode.
/// <para>Facts (measured live): a new stair has 2 default railings and <c>Railing.Create</c> throws while any are associated, so every
/// (re)creation first deletes ALL associated railings; one call then gives 2 railings (both sides). The railings survive in-place stair edits
/// and run replacement, so a later <see cref="Update"/> keeps their ids.</para>
/// <para>"Matches": a railing set is kept when every associated railing carries our marker (<see cref="StairsRailingSource"/>) with the wanted
/// position and the marker's set size equals the number of associated railings. A type difference alone is fixed with <c>ChangeTypeId</c> (verified,
/// otherwise the set is recreated). No marker, another position, or a changed number (one railing deleted by hand) recreates the set: new ids,
/// never orphans. Results are sorted by <c>Id</c>.</para>
/// <para>What is lost: the kit owns the railing set of a stair. Whenever the set is recreated (the position changes, the count differs, or the
/// railings carry no marker) every railing associated with the stair is deleted and made again, so manual edits of those railings (instance
/// parameters, sketch edits), extra railings made by hand on the same stair, and a hand retype that cannot be reconciled are lost. A type
/// difference alone is fixed by retyping (ids kept). When everything matches, <see cref="Update"/> reads only and changes nothing
/// (<see cref="IsUpToDate"/>), so a hand edit survives until the position or the set changes.</para>
/// </summary>
public static class StairsRailingFactory
{
    /// <summary>The railings associated (hosted) with the stairs, sorted by Id.</summary>
    public static IReadOnlyList<Railing> Existing(Document doc, Stairs stairs)
    {
        Check(doc, stairs);
        return Read(doc, stairs);
    }

    public static IReadOnlyList<Railing> Build(Document doc, ElementId stairsId, ElementId railingTypeId, RailingPlacementPosition position) =>
        Build(doc, AsStairs(doc, stairsId), railingTypeId, position);

    public static IReadOnlyList<Railing> Update(Document doc, ElementId stairsId, ElementId railingTypeId, RailingPlacementPosition position) =>
        Update(doc, AsStairs(doc, stairsId), railingTypeId, position);

    /// <summary>Deletes every railing associated with the stairs (Revit's defaults included) and creates the set again on both sides.</summary>
    public static IReadOnlyList<Railing> Build(Document doc, Stairs stairs, ElementId railingTypeId, RailingPlacementPosition position)
    {
        Check(doc, stairs);
        CheckInput(doc, railingTypeId, position);
        return InTransaction(doc, () => Replace(doc, stairs, railingTypeId, position));
    }

    /// <summary>Keeps the railings that already match (ids unchanged), retypes the ones with another type, creates the set when it is missing
    /// or incomplete or the position differs, and takes over (replaces) Revit's default railings. Final count is what one Create call gives (2).</summary>
    public static IReadOnlyList<Railing> Update(Document doc, Stairs stairs, ElementId railingTypeId, RailingPlacementPosition position)
    {
        Check(doc, stairs);
        CheckInput(doc, railingTypeId, position);
        var now = Read(doc, stairs);
        if (Matches(now, railingTypeId, position)) return now;   // read-only fast path: no transaction, no change
        return InTransaction(doc, () =>
        {
            var current = Read(doc, stairs);
            if (!CanKeep(current, position)) return Replace(doc, stairs, railingTypeId, position);
            if (current.All(r => r.GetTypeId() == railingTypeId)) return current;
            try
            {
                foreach (var r in current) if (r.GetTypeId() != railingTypeId) r.ChangeTypeId(railingTypeId);
                var after = Read(doc, stairs);
                if (after.Count == current.Count && after.All(r => r.GetTypeId() == railingTypeId && r.HostId == stairs.Id))
                {
                    foreach (var r in after) StairsRailingSource.Write(r, position, after.Count);   // an element created by the retype has no marker yet
                    return after;
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { /* fall through to recreate */ }
            return Replace(doc, stairs, railingTypeId, position);
        });
    }

    /// <summary>True when <see cref="Update"/> would change nothing: the associated railings are our marked set, of this position and type. Read-only.</summary>
    public static bool IsUpToDate(Document doc, Stairs stairs, ElementId railingTypeId, RailingPlacementPosition position)
    {
        Check(doc, stairs);
        CheckInput(doc, railingTypeId, position);
        return Matches(Read(doc, stairs), railingTypeId, position);
    }

    private static bool Matches(IReadOnlyList<Railing> current, ElementId railingTypeId, RailingPlacementPosition position) =>
        CanKeep(current, position) && current.All(r => r.GetTypeId() == railingTypeId);

    private static bool CanKeep(IReadOnlyList<Railing> current, RailingPlacementPosition position)
    {
        if (current.Count == 0) return false;
        foreach (var r in current)
            if (!StairsRailingSource.TryRead(r, out var p, out var n) || p != position.ToString() || n != current.Count) return false;
        return true;
    }

    private static IReadOnlyList<Railing> Replace(Document doc, Stairs stairs, ElementId typeId, RailingPlacementPosition position)
    {
        var old = stairs.GetAssociatedRailings();
        if (old.Count > 0) doc.Delete(old.ToList());
        var ids = Railing.Create(doc, stairs.Id, typeId, position);
        var made = ids.Select(id => (Railing)doc.GetElement(id)).OrderBy(r => r.Id.Value).ToList();
        foreach (var r in made) StairsRailingSource.Write(r, position, made.Count);
        var live = Read(doc, stairs);
        if (live.Count != made.Count || live.Any(r => r.HostId != stairs.Id))
            throw new InvalidOperationException($"Railing.Create returned {made.Count} railings but the stairs has {live.Count} associated.");
        return live;
    }

    private static IReadOnlyList<Railing> Read(Document doc, Stairs stairs) =>
        stairs.GetAssociatedRailings().Select(id => doc.GetElement(id) as Railing)
            .Where(r => r is { IsValidObject: true }).Select(r => r!).OrderBy(r => r.Id.Value).ToList();

    private static Stairs AsStairs(Document doc, ElementId id)
    {
        if (doc is null) throw new ArgumentNullException(nameof(doc));
        if (id is null) throw new ArgumentNullException(nameof(id));
        return doc.GetElement(id) as Stairs ?? throw new ArgumentException($"Element {id.Value} is not a stairs.");
    }

    private static void Check(Document doc, Stairs stairs)
    {
        if (doc is null) throw new ArgumentNullException(nameof(doc));
        if (stairs is null) throw new ArgumentNullException(nameof(stairs));
        if (!stairs.IsValidObject) throw new ArgumentException("The stairs is no longer valid.");
        if (stairs.IsInEditMode()) throw new InvalidOperationException("The stairs is in edit mode; railings cannot be changed now.");
    }

    private static void CheckInput(Document doc, ElementId railingTypeId, RailingPlacementPosition position)
    {
        if (railingTypeId is null || doc.GetElement(railingTypeId) is not RailingType)
            throw new ArgumentException("The railing type is not a railing type.");
        if (position == RailingPlacementPosition.Undefined)
            throw new ArgumentException("The railing placement position must be Treads or Stringer.");
    }

    /// <summary>Inside an open transaction: a SubTransaction (rolled back on failure). Otherwise a guarded transaction of its own.</summary>
    private static T InTransaction<T>(Document doc, Func<T> work)
    {
        if (doc.IsModifiable)
        {
            using var st = new SubTransaction(doc);
            st.Start();
            try
            {
                var r = work();
                if (st.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("The railing sub-transaction did not commit.");
                return r;
            }
            catch
            {
                if (st.GetStatus() == TransactionStatus.Started) st.RollBack();
                throw;
            }
        }

        var pre = new StairsFailuresPreprocessor();
        using var t = new Transaction(doc, "DID Stairs railings");
        StairsFactory.Guard(t, pre);
        t.Start();
        try
        {
            var r = work();
            if (t.Commit() != TransactionStatus.Committed)
                throw new InvalidOperationException("Revit rolled back the railings transaction" + (pre.Warnings.Count > 0 ? ": " + string.Join("; ", pre.Warnings) : "."));
            return r;
        }
        catch
        {
            if (t.HasStarted() && !t.HasEnded()) t.RollBack();
            throw;
        }
    }
}
