using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace DID.RirKit.Revit;

/// <summary>
/// Chooses a loaded fitting family for a manual joint (wye, lateral, cap). Assumes a transaction is
/// open where it probes; the probe happens inside a SubTransaction that is always rolled back.
/// </summary>
public static class FittingPicker
{
    private readonly record struct Key(long SymbolId, ConnectorProfileType Shape, int Connectors, bool Angle);

    // One answer per symbol and requirement, per document. A family's connectors do not change while the document is open.
    private static readonly ConditionalWeakTable<Document, Dictionary<Key, bool>> Cache = new();

    /// <summary>
    /// The first loaded symbol of <paramref name="category"/>, ordered by FamilyName then Name, whose
    /// family part type is one of <paramref name="partTypes"/> and which has exactly
    /// <paramref name="connectorCount"/> physical connectors, all of <paramref name="shape"/>, and (when
    /// asked) a writable angle parameter. Null when none qualifies. Checked by placing a temporary instance.
    /// </summary>
    public static FamilySymbol? Pick(Document doc, BuiltInCategory category, PartType[] partTypes,
                                     ConnectorProfileType shape, int connectorCount, bool needsAngleParameter) =>
        PickAll(doc, category, partTypes, shape, connectorCount, needsAngleParameter).FirstOrDefault();

    /// <summary>
    /// Every symbol that <see cref="Pick"/> would accept, in the same order (lazily checked), so a caller can
    /// try the next one when a family does not fit the geometry at hand.
    /// </summary>
    public static IEnumerable<FamilySymbol> PickAll(Document doc, BuiltInCategory category, PartType[] partTypes,
                                                    ConnectorProfileType shape, int connectorCount, bool needsAngleParameter)
    {
        var cache = Cache.GetOrCreateValue(doc);
        var candidates = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(category)
            .Cast<FamilySymbol>()
            .Where(s => partTypes.Contains(PartTypeOf(s)))
            .OrderBy(s => s.FamilyName, StringComparer.Ordinal)
            .ThenBy(s => s.Name, StringComparer.Ordinal);

        foreach (var symbol in candidates)
        {
            var key = new Key(symbol.Id.Value, shape, connectorCount, needsAngleParameter);
            if (!cache.TryGetValue(key, out bool ok))
            {
                ok = Qualifies(doc, symbol, shape, connectorCount, needsAngleParameter, out bool definitive);
                // A failure caused by an exception may be transient (document state), so only a clean
                // answer is cached; otherwise a later call retries instead of excluding the symbol for good.
                if (definitive) cache[key] = ok;
            }
            if (ok) yield return symbol;
        }
    }

    /// <summary>The family of the first rule of the Caps group of <paramref name="type"/>'s routing preferences; null when there is none.</summary>
    public static FamilySymbol? CapFor(MEPCurveType type)
    {
        var manager = type.RoutingPreferenceManager;
        int count = manager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Caps);
        for (int i = 0; i < count; i++)
        {
            var rule = manager.GetRule(RoutingPreferenceRuleGroupType.Caps, i);
            if (rule.MEPPartId == ElementId.InvalidElementId) continue;
            if (type.Document.GetElement(rule.MEPPartId) is FamilySymbol symbol && symbol.Family is not null) return symbol;
        }
        return null;
    }

    private static PartType PartTypeOf(FamilySymbol symbol)
    {
        var p = symbol.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)
                ?? symbol.Family?.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
        return p is null ? PartType.Undefined : (PartType)p.AsInteger();
    }

    private static bool Qualifies(Document doc, FamilySymbol symbol, ConnectorProfileType shape, int connectorCount, bool needsAngle, out bool definitive)
    {
        definitive = true;
        var sub = new SubTransaction(doc);
        sub.Start();
        try
        {
            if (!symbol.IsActive) symbol.Activate();
            var instance = doc.Create.NewFamilyInstance(XYZ.Zero, symbol, StructuralType.NonStructural);
            doc.Regenerate();

            var connectors = instance.MEPModel?.ConnectorManager?.Connectors?.Cast<Connector>()
                .Where(c => (c.ConnectorType & ConnectorType.Physical) != 0).ToList();
            if (connectors is null || connectors.Count != connectorCount || connectors.Any(c => c.Shape != shape)) return false;

            if (needsAngle)
            {
                bool hasAngle = instance.Parameters.Cast<Parameter>().Any(p =>
                    p.StorageType == StorageType.Double && !p.IsReadOnly
                    && (p.Definition.GetDataType() == SpecTypeId.Angle
                        || p.Definition.Name.Contains("Angle", StringComparison.OrdinalIgnoreCase)));
                if (!hasAngle) return false;
            }
            return true;
        }
        catch
        {
            definitive = false;
            return false;
        }
        finally
        {
            if (sub.GetStatus() == TransactionStatus.Started) sub.RollBack();
            sub.Dispose();
        }
    }
}
