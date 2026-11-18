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
        switch (kind)
        {
            case JointKind.Elbow: group = RoutingPreferenceRuleGroupType.Elbows; groupName = "Elbow"; break;
            case JointKind.Tee: group = RoutingPreferenceRuleGroupType.Junctions; groupName = "Junction"; break;
            case JointKind.Cross: group = RoutingPreferenceRuleGroupType.Crosses; groupName = "Cross"; break;
            case JointKind.Transition: group = RoutingPreferenceRuleGroupType.Transitions; groupName = "Transition"; break;
            case JointKind.Union: group = RoutingPreferenceRuleGroupType.Unions; groupName = "Union"; break;
            default: return null;
        }

        var label = type is DuctType ? "Duct" : "Pipe";
        var manager = type.RoutingPreferenceManager;
        if (!HasFittingRule(type.Document, manager, group))
            return $"{label} type '{type.Name}' has no {groupName} rule in its Routing Preferences.";

        if (kind == JointKind.Tee && manager.PreferredJunctionType != PreferredJunctionType.Tee)
            return $"{label} type '{type.Name}' prefers {manager.PreferredJunctionType} junctions; " +
                   "a Tee needs Preferred Junction Type 'Tee' in its Routing Preferences.";

        return null;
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
