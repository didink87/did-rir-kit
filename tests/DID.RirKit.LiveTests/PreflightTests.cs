using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Core;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>RoutingPreflight for taps, laterals, wyes and duct tees.</summary>
public static class PreflightTests
{
    [LiveTest]
    public static void Preflight_DuctTee_TapFamilyOnly_Message(Document doc)
    {
        var type = DuctTypeOf(doc, ConnectorProfileType.Rectangular);
        var message = RoutingPreflight.Check(type, JointKind.Tee);
        const string expected = "Duct type 'Default' has only tap families in its Junction rules; add a tee family " +
                                "(for example 'Round Tee') or turn on 'Taps' and do not split the main duct.";
        AssertTrue(message == expected, $"got '{message}'");
    }

    [LiveTest]
    public static void Preflight_DuctTee_RoundTeeType_Null(Document doc)
    {
        var message = RoutingPreflight.Check(RoundTeeType(doc), JointKind.Tee);
        AssertTrue(message is null, $"expected null, got '{message}'");
    }

    [LiveTest]
    public static void Preflight_DuctTap_Default_Null(Document doc)
    {
        foreach (var shape in new[] { ConnectorProfileType.Round, ConnectorProfileType.Rectangular })
        {
            var message = RoutingPreflight.Check(DuctTypeOf(doc, shape), JointKind.Tap);
            AssertTrue(message is null, $"{shape}: expected null, got '{message}'");
        }
    }

    [LiveTest]
    public static void Preflight_PipeTap_NoTakeoff_Message(Document doc)
    {
        var message = RoutingPreflight.Check(PipeTypeNamed(doc, "Default"), JointKind.Tap);
        AssertTrue(message == "Pipe type 'Default' has no tap (takeoff) family in its Junction rules.", $"got '{message}'");
    }

    [LiveTest]
    public static void Preflight_LateralWye_AlwaysNull(Document doc)
    {
        foreach (MEPCurveType type in new MEPCurveType[] { PipeTypeNamed(doc, "Default"), DuctTypeOf(doc, ConnectorProfileType.Rectangular) })
            foreach (var kind in new[] { JointKind.Lateral, JointKind.Wye })
            {
                var message = RoutingPreflight.Check(type, kind);
                AssertTrue(message is null, $"{type.Name} {kind}: expected null, got '{message}'");
            }
    }

    [LiveTest]
    public static void Preflight_PipeTee_Unchanged(Document doc)
    {
        var standard = PipeTypeNamed(doc, "Default");
        AssertTrue(RoutingPreflight.Check(standard, JointKind.Tee) is null, "'Default' pipe tee should be null");

        var type = (PipeType)standard.Duplicate("DID test no junction " + Guid.NewGuid().ToString("N"));
        var manager = type.RoutingPreferenceManager;
        while (manager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Junctions) > 0)
            manager.RemoveRule(RoutingPreferenceRuleGroupType.Junctions, 0);
        var message = RoutingPreflight.Check(type, JointKind.Tee);
        AssertTrue(message == $"Pipe type '{type.Name}' has no Junction rule in its Routing Preferences.", $"got '{message}'");
    }
}
