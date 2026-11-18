using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Core;

namespace DID.RirKit.Revit;

/// <summary>Explains, before Revit fails, why a pipe type cannot produce the fitting a joint needs.</summary>
public static class RoutingPreflight
{
    /// <summary>
    /// Null when <paramref name="type"/> has a routing-preference rule (with a fitting family) for
    /// <paramref name="kind"/>, or when the kind needs no fitting (OpenEnd, Unsupported). Otherwise a
    /// message such as "Pipe type 'Default' has no Elbow rule in its Routing Preferences."
    /// Mapping: Elbow→Elbows, Tee→Junctions (PreferredJunctionType must be Tee), Cross→Crosses,
    /// Transition→Transitions, Union→Unions. The message names the group as the Routing Preferences
    /// dialog does (Elbow, Junction, Cross, Transition, Union).
    /// </summary>
    public static string? Check(MEPCurveType type, JointKind kind)
    {
        RoutingPreferenceRuleGroupType group;
        string groupName;
        var label = type is DuctType ? "Duct" : "Pipe";
        switch (kind)
        {
            case JointKind.Tap:
                // A tap (takeoff) is made from a tap/spud family in the Junction rules; the main stays unsplit.
                return HasJunctionFamily(type, IsTapPart)
                    ? null
                    : $"{label} type '{type.Name}' has no tap (takeoff) family in its Junction rules.";
            case JointKind.Lateral:
            case JointKind.Wye:
                return null; // placed by hand from a family; no routing rule needed
            case JointKind.Elbow: group = RoutingPreferenceRuleGroupType.Elbows; groupName = "Elbow"; break;
            case JointKind.Tee: group = RoutingPreferenceRuleGroupType.Junctions; groupName = "Junction"; break;
            case JointKind.Cross: group = RoutingPreferenceRuleGroupType.Crosses; groupName = "Cross"; break;
            case JointKind.Transition: group = RoutingPreferenceRuleGroupType.Transitions; groupName = "Transition"; break;
            case JointKind.Union: group = RoutingPreferenceRuleGroupType.Unions; groupName = "Union"; break;
            default: return null;
        }

        var manager = type.RoutingPreferenceManager;
        if (!HasFittingRule(type.Document, manager, group))
            return $"{label} type '{type.Name}' has no {groupName} rule in its Routing Preferences.";

        if (kind == JointKind.Tee && manager.PreferredJunctionType != PreferredJunctionType.Tee)
            return $"{label} type '{type.Name}' prefers {manager.PreferredJunctionType} junctions; " +
                   "a Tee needs Preferred Junction Type 'Tee' in its Routing Preferences.";

        // Duct junctions are often only takeoffs; a tee splits the main, so it needs a real tee family.
        if (kind == JointKind.Tee && type is DuctType && !HasJunctionFamily(type, p => p == PartType.Tee))
            return $"Duct type '{type.Name}' has only tap families in its Junction rules; add a tee family " +
                   "(for example 'Round Tee') or turn on 'Taps' and do not split the main duct.";

        return null;
    }

    private static bool IsTapPart(PartType p) =>
        p is PartType.TapPerpendicular or PartType.TapAdjustable
          or PartType.SpudPerpendicular or PartType.SpudAdjustable;

    private static bool HasJunctionFamily(MEPCurveType type, Func<PartType, bool> accept)
    {
        var doc = type.Document;
        var manager = type.RoutingPreferenceManager;
        const RoutingPreferenceRuleGroupType group = RoutingPreferenceRuleGroupType.Junctions;
        int count = manager.GetNumberOfRules(group);
        for (int i = 0; i < count; i++)
        {
            if (doc.GetElement(manager.GetRule(group, i).MEPPartId) is not FamilySymbol symbol) continue;
            var parameter = symbol.Family?.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE);
            if (parameter is not null && accept((PartType)parameter.AsInteger())) return true;
        }
        return false;
    }

    // A rule whose part is "None" (no family) cannot place a fitting, so it does not count.
    private static bool HasFittingRule(Document doc, RoutingPreferenceManager manager, RoutingPreferenceRuleGroupType group)
    {
        int count = manager.GetNumberOfRules(group);
        for (int i = 0; i < count; i++)
            if (doc.GetElement(manager.GetRule(group, i).MEPPartId) is FamilySymbol) return true;
        return false;
    }
}
