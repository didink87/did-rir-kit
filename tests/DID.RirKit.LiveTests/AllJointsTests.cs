using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using DID.RirKit.Core;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>
/// PipeJoiner for every joint kind (elbow, tee, cross, transition, union, lateral, wye, tap) on ducts and
/// pipes. Ducts: 'Default' types, system 'Supply Air'; pipes: 'Default' type, 'Domestic Cold Water'.
/// Every curve gets a stored source line, as the components make them.
/// </summary>
public static class AllJointsTests
{
    private const double MmPerFoot = 304.8;
    private const double Z = 3000;

    // ---- ducts: classic kinds ----

    [LiveTest]
    public static void Join_DuctElbow90_45_Riser_Sloped(Document doc)
    {
        foreach (var shape in new[] { ConnectorProfileType.Round, ConnectorProfileType.Rectangular })
        {
            var type = DuctTypeOf(doc, shape);
            var curves = new List<MEPCurve>();
            for (int k = 0; k < 4; k++)
            {
                var corner = Mm(0, 10000 * k, Z);
                curves.Add(D(doc, type, 400, 300, corner + Mm(-3000, 0, 0), corner));
                XYZ end = k switch
                {
                    0 => corner + Mm(0, 3000, 0),                                           // 90 degrees
                    1 => corner + Mm(2121, 2121, 0),                                        // 45 degrees
                    2 => corner + Mm(0, 0, 3000),                                           // horizontal to vertical
                    _ => corner + Mm(3000 * Math.Cos(14 * Math.PI / 180), 0, 3000 * Math.Sin(14 * Math.PI / 180)), // flat to sloped
                };
                curves.Add(D(doc, type, 400, 300, corner, end));
            }
            doc.Regenerate();
            var (joints, results) = JoinAll(doc, curves, false);
            AssertTrue(JointClassifier.Summarize(joints) == "Elbow 4", $"{shape}: summary '{JointClassifier.Summarize(joints)}'");
            AssertJoined(joints, results, curves, $"{shape} elbows");
        }
    }

    [LiveTest]
    public static void Join_DuctTeeRound(Document doc)
    {
        var type = RoundTeeType(doc);
        var p = Mm(0, 0, Z);
        var curves = new List<MEPCurve>
        {
            D(doc, type, 400, 0, p + Mm(-3000, 0, 0), p),
            D(doc, type, 400, 0, p, p + Mm(3000, 0, 0)),
            D(doc, type, 400, 0, p, p + Mm(0, 3000, 0)),
        };
        doc.Regenerate();
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Tee 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "round tee");
        AssertTrue(PartTypeOf(results.Single(r => r.Fitting is not null).Fitting!) == PartType.Tee, "PartType should be Tee");
    }

    [LiveTest]
    public static void Join_DuctCross(Document doc)
    {
        foreach (var shape in new[] { ConnectorProfileType.Round, ConnectorProfileType.Rectangular })
        {
            var type = DuctTypeOf(doc, shape);
            var p = Mm(0, shape == ConnectorProfileType.Round ? 0 : 10000, Z);
            var curves = new List<MEPCurve>
            {
                D(doc, type, 400, 300, p + Mm(-3000, 0, 0), p),
                D(doc, type, 400, 300, p, p + Mm(3000, 0, 0)),
                D(doc, type, 400, 300, p + Mm(0, -3000, 0), p),
                D(doc, type, 400, 300, p, p + Mm(0, 3000, 0)),
            };
            doc.Regenerate();
            var (joints, results) = JoinAll(doc, curves, false);
            AssertTrue(JointClassifier.Summarize(joints) == "Cross 1", $"{shape}: summary '{JointClassifier.Summarize(joints)}'");
            AssertJoined(joints, results, curves, $"{shape} cross");
        }
    }

    [LiveTest]
    public static void Join_DuctTransitionSize(Document doc)
    {
        foreach (var shape in new[] { ConnectorProfileType.Round, ConnectorProfileType.Rectangular })
        {
            var type = DuctTypeOf(doc, shape);
            var p = Mm(0, shape == ConnectorProfileType.Round ? 0 : 10000, Z);
            var curves = new List<MEPCurve>
            {
                D(doc, type, 400, 300, p + Mm(-3000, 0, 0), p),
                D(doc, type, 300, 200, p, p + Mm(3000, 0, 0)),
            };
            doc.Regenerate();
            var (joints, results) = JoinAll(doc, curves, false);
            AssertTrue(JointClassifier.Summarize(joints) == "Transition 1", $"{shape}: summary '{JointClassifier.Summarize(joints)}'");
            AssertJoined(joints, results, curves, $"{shape} transition");
        }
    }

    [LiveTest]
    public static void Join_DuctRoundToRect_Transition(Document doc)
    {
        var p = Mm(0, 0, Z);
        var curves = new List<MEPCurve>
        {
            D(doc, DuctTypeOf(doc, ConnectorProfileType.Round), 300, 0, p + Mm(-3000, 0, 0), p),
            D(doc, DuctTypeOf(doc, ConnectorProfileType.Rectangular), 400, 300, p, p + Mm(3000, 0, 0)),
        };
        doc.Regenerate();
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Transition 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "round to rect");
    }

    [LiveTest]
    public static void Join_DuctUnionRound(Document doc)
    {
        var type = DuctTypeOf(doc, ConnectorProfileType.Round);
        var p = Mm(0, 0, Z);
        var curves = new List<MEPCurve>
        {
            D(doc, type, 400, 0, p + Mm(-3000, 0, 0), p),
            D(doc, type, 400, 0, p, p + Mm(3000, 0, 0)),
        };
        doc.Regenerate();
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Union 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "round union");
        var u = results[Connected(joints).Single()];
        AssertTrue(u.Fitting is not null && !u.Detail.EndsWith("· direct"), $"a round union has a fitting: {u.Detail}");
    }

    [LiveTest]
    public static void Join_DuctUnionRect_Direct(Document doc)
    {
        var type = DuctTypeOf(doc, ConnectorProfileType.Rectangular);
        var p = Mm(0, 0, Z);
        var curves = RectUnion(doc, type, p);
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Union 1", $"summary '{JointClassifier.Summarize(joints)}'");
        var u = results[Connected(joints).Single()];
        AssertTrue(u.Fitting is null, "a direct union has no fitting");
        AssertTrue(u.Detail.EndsWith("· direct"), $"detail should end with '· direct': {u.Detail}");
        AssertTrue(!u.Reused, "a new direct union is not reused");
        AssertAllEndsConnected(joints, curves);
    }

    // ---- ducts: taps ----

    [LiveTest]
    public static void Join_DuctTap90_Rect(Document doc) => DuctTap(doc, ConnectorProfileType.Rectangular, ConnectorProfileType.Rectangular, 90);

    [LiveTest]
    public static void Join_DuctTap45_Rect(Document doc) => DuctTap(doc, ConnectorProfileType.Rectangular, ConnectorProfileType.Rectangular, 45);

    [LiveTest]
    public static void Join_DuctRoundTapOnRect(Document doc) => DuctTap(doc, ConnectorProfileType.Rectangular, ConnectorProfileType.Round, 90);

    private static void DuctTap(Document doc, ConnectorProfileType hostShape, ConnectorProfileType branchShape, double degrees)
    {
        var curves = TapCurves(doc, hostShape, branchShape, degrees);
        var (joints, results) = JoinAll(doc, curves, true);
        AssertTrue(JointClassifier.Summarize(joints) == "Tap 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "tap");
        AssertTrue(joints.Single(j => j.Kind == JointKind.Tap).TapHost == 0, "host should be curve 0");
        AssertTrue(results.Single(r => r.Fitting is not null).Detail.StartsWith("Tap"), "detail names the kind");
        AssertTrue(curves[0].Location is LocationCurve lc && lc.Curve.Length > 5900 / MmPerFoot, "the host stays one duct");
    }

    private static List<MEPCurve> TapCurves(Document doc, ConnectorProfileType hostShape, ConnectorProfileType branchShape, double degrees)
    {
        var p = Mm(3000, 0, Z);
        double r = degrees * Math.PI / 180;
        var curves = new List<MEPCurve>
        {
            D(doc, DuctTypeOf(doc, hostShape), 600, 300, Mm(0, 0, Z), Mm(6000, 0, Z)),
            D(doc, DuctTypeOf(doc, branchShape), 250, 200, p, p + Mm(3000 * Math.Cos(r), 3000 * Math.Sin(r), 0)),
        };
        doc.Regenerate();
        return curves;
    }

    // ---- ducts: lateral and wye ----

    [LiveTest]
    public static void Join_DuctLateralRound45(Document doc)
    {
        var type = RoundTeeType(doc);
        var curves = RoundLateral(doc, type, 45);
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Lateral 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "round lateral");
        AssertTrue(results.Single(r => r.Fitting is not null).Detail.StartsWith("Lateral"), "detail names the kind");
        AssertBranchAngle(results.Single(r => r.Fitting is not null).Fitting!, curves[2], 45);
    }

    [LiveTest]
    public static void Join_DuctWyeRound(Document doc)
    {
        var curves = RoundWye(doc);
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Wye 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "round wye");
        AssertTrue(PartTypeOf(results.Single(r => r.Fitting is not null).Fitting!) == PartType.Wye, "PartType should be Wye");
    }

    [LiveTest]
    public static void Join_RectLateral_NoFamily_Message(Document doc)
    {
        var type = DuctTypeOf(doc, ConnectorProfileType.Rectangular);
        double s = Math.Sin(Math.PI / 3), c = Math.Cos(Math.PI / 3);
        var p = Mm(0, 0, Z);
        var curves = new List<MEPCurve>
        {
            D(doc, type, 400, 300, p + Mm(0, -3000, 0), p),
            D(doc, type, 400, 300, p, p + Mm(0, 3000, 0)),
            D(doc, type, 400, 300, p, p + Mm(3000 * s, 3000 * c, 0)),
        };
        doc.Regenerate();
        int before = FittingCount(doc);
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Lateral 1", $"summary '{JointClassifier.Summarize(joints)}'");
        const string expected = "failed: No loaded duct fitting family for a Rectangular lateral. Load one or connect 'Lateral Fitting'. " +
                                "For rectangular branches use 'Taps'.";
        var detail = results.Single(r => r.Detail.StartsWith("failed")).Detail;
        AssertTrue(detail == expected, $"got '{detail}'");
        AssertTrue(FittingCount(doc) == before, "nothing is left behind");
    }

    [LiveTest]
    public static void Join_Wye_Rejoin_Kept(Document doc)
    {
        var curves = RoundWye(doc);
        var (joints, first) = JoinAll(doc, curves, false);
        AssertJoined(joints, first, curves, "round wye");
        Rejoin(doc, curves, false, joints, first);
    }

    [LiveTest]
    public static void Join_Lateral_Rejoin_Kept(Document doc)
    {
        var curves = RoundLateral(doc, RoundTeeType(doc), 45);
        var (joints, first) = JoinAll(doc, curves, false);
        AssertJoined(joints, first, curves, "round lateral");
        Rejoin(doc, curves, false, joints, first);
    }

    [LiveTest]
    public static void Join_Tap_Rejoin_Kept(Document doc)
    {
        var curves = TapCurves(doc, ConnectorProfileType.Rectangular, ConnectorProfileType.Rectangular, 90);
        var (joints, first) = JoinAll(doc, curves, true);
        AssertJoined(joints, first, curves, "tap");
        Rejoin(doc, curves, true, joints, first);
    }

    [LiveTest]
    public static void Join_UnionDirect_Rejoin_Kept(Document doc)
    {
        var curves = RectUnion(doc, DuctTypeOf(doc, ConnectorProfileType.Rectangular), Mm(0, 0, Z));
        var (joints, first) = JoinAll(doc, curves, false);
        int k = Connected(joints).Single();
        AssertTrue(first[k].Detail.EndsWith("· direct"), $"setup: {first[k].Detail}");
        var (joints2, second) = JoinAll(doc, curves, false, first.Select(r => r.Fitting).ToArray());
        AssertTrue(Connected(joints2).Single() == k && joints2[k].Kind == JointKind.Union, "same single union joint");
        AssertTrue(second[k].Reused, $"a direct union should be reused: {second[k].Detail}");
        AssertTrue(second[k].Detail.EndsWith("· direct · kept"), $"detail: {second[k].Detail}");
        AssertAllEndsConnected(joints2, curves);
    }

    // ---- pipes ----

    [LiveTest]
    public static void Join_PipeLateral45(Document doc)
    {
        var curves = PipeLateral(doc, PipeTypeNamed(doc, "Default"), 45);
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Lateral 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "pipe lateral");
        AssertTrue(results.Single(r => r.Fitting is not null).Detail.StartsWith("Lateral"), "detail names the kind");
        AssertBranchAngle(results.Single(r => r.Fitting is not null).Fitting!, curves[2], 45);
    }

    /// <summary>
    /// Crosses that NewCrossFitting refuses: skewed branches, one of them also kinked. Uses the first pipe
    /// type whose cross rule is a family with two branch angle parameters ('M_Cross - Generic').
    /// </summary>
    [LiveTest]
    public static void Join_PipeObliqueCross(Document doc)
    {
        var type = new FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>().FirstOrDefault(t =>
        {
            var m = t.RoutingPreferenceManager;
            return m.GetNumberOfRules(RoutingPreferenceRuleGroupType.Crosses) > 0 &&
                   doc.GetElement(m.GetRule(RoutingPreferenceRuleGroupType.Crosses, 0).MEPPartId) is FamilySymbol s &&
                   s.FamilyName == "M_Cross - Generic";
        }) ?? throw new LiveAssertException("fixture: no pipe type with 'M_Cross - Generic' as cross");
        var system = new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).FirstElementId();

        // branch directions in degrees from the run: skewed, skewed + kinked both ways
        var cases = new[] { (95.1, 275.1), (94.7, 275.8), (85.8, 264.6) };
        var curves = new List<MEPCurve>();
        for (int k = 0; k < cases.Length; k++)
        {
            var p = Mm(0, 10000 * k, Z);
            XYZ Arm(double deg) => p + Mm(2500 * Math.Cos(deg * Math.PI / 180), 2500 * Math.Sin(deg * Math.PI / 180), 0);
            foreach (var deg in new[] { 0, 180, cases[k].Item1, cases[k].Item2 })
                curves.Add(PipeFactory.Create(doc, new PipeSpec(system, type.Id, AnyLevel(doc).Id, p, Arm(deg), 15 / MmPerFoot)));
        }
        doc.Regenerate();
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Cross 3", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "oblique cross");
        foreach (var i in Connected(joints))
        {
            AssertTrue(results[i].Detail.Contains(" · angled"), results[i].Detail);
            foreach (var end in joints[i].Ends)
            {
                var c = FittingChain.EndConnector(curves[end.PipeIndex], end.EndIndex);
                var other = c.AllRefs.Cast<Connector>().First(r => r.Owner.Id == results[i].Fitting!.Id);
                double off = 180 - c.CoordinateSystem.BasisZ.AngleTo(other.CoordinateSystem.BasisZ) * 180 / Math.PI;
                AssertNear(0, off, 0.5, $"joint {i} pipe {end.PipeIndex}: fitting connector off the pipe axis (deg)");
            }
        }
        Rejoin(doc, curves, false, joints, results);
    }

    [LiveTest]
    public static void Join_DuctLateralRound60(Document doc)
    {
        var curves = RoundLateral(doc, RoundTeeType(doc), 60);
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Lateral 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "round lateral 60");
        AssertBranchAngle(results.Single(r => r.Fitting is not null).Fitting!, curves[2], 60);
    }

    // ---- direct unions after a size change (Task 9 F1 / N1) ----

    private static DuctSpec RectSpec(Document doc, XYZ a, XYZ b, double wMm, double hMm) =>
        new(DuctSystemNamed(doc, "Supply Air").Id, DuctTypeOf(doc, ConnectorProfileType.Rectangular).Id,
            AnyLevel(doc).Id, a, b, null, wMm / MmPerFoot, hMm / MmPerFoot);

    private static List<DuctSpec> ConvergeSpecs(Document doc, double r1Mm, double r2Mm, double r2Y = 0) => new()
    {
        RectSpec(doc, Mm(0, -3000, Z), Mm(0, 0, Z), 600, 300),                 // elbow arm
        RectSpec(doc, Mm(0, 0, Z), Mm(3000, 0, Z), r1Mm, 300),                 // R1
        RectSpec(doc, Mm(3000, r2Y, Z), Mm(6000, r2Y, Z), r2Mm, 300),          // R2
        RectSpec(doc, Mm(6000, r2Y, Z), Mm(6000, r2Y + 3000, Z), 400, 300),    // elbow arm
    };

    // One component solve: update every duct to its spec, then Restore, Regenerate, Classify, Join.
    private static (IReadOnlyList<Joint> Joints, List<JoinResult> Results) Solve(
        Document doc, List<MEPCurve> ducts, List<DuctSpec> specs, FamilyInstance?[]? previous)
    {
        for (int i = 0; i < ducts.Count; i++)
            DuctFactory.Update((Duct)ducts[i], specs[i], doc.Application.VertexTolerance);
        doc.Regenerate();
        return JoinAll(doc, ducts, false, previous);
    }

    private static void AssertSameSystem(Document doc, List<MEPCurve> ducts)
    {
        long expected = DuctSystemNamed(doc, "Supply Air").Id.Value;
        for (int i = 0; i < ducts.Count; i++)
            AssertTrue(MepSize.SystemKey(ducts[i]) == expected, $"duct {i} system {MepSize.SystemKey(ducts[i])}, expected {expected}");
    }

    private static List<MEPCurve> BuildConverge(Document doc, out FamilyInstance?[] previous)
    {
        var specs = ConvergeSpecs(doc, 600, 400);
        var ducts = specs.Select(sp => (MEPCurve)DuctFactory.Create(doc, sp)).ToList();
        doc.Regenerate();
        var (joints, first) = Solve(doc, ducts, specs, null);
        AssertTrue(JointClassifier.Summarize(joints) == "Elbow 2, Transition 1" || JointClassifier.Summarize(joints).Contains("Transition"),
            $"setup summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, first, ducts, "setup");
        previous = first.Select(r => r.Fitting).ToArray();
        return ducts;
    }

    [LiveTest]
    public static void Join_DuctSizesConverge_KeepsSystem_DirectUnion(Document doc)
    {
        var ducts = BuildConverge(doc, out var previous);
        // R1 widens first (still a transition), then R2 follows (equal sizes: direct union), then a quiet solve.
        var stages = new[] { ConvergeSpecs(doc, 800, 400), ConvergeSpecs(doc, 800, 800), ConvergeSpecs(doc, 800, 800) };
        for (int solve = 0; solve < stages.Length; solve++)
        {
            var specs = stages[solve];
            var (joints, results) = Solve(doc, ducts, specs, previous);
            if (solve == 0) { previous = results.Select(r => r.Fitting).ToArray(); AssertSameSystem(doc, ducts); continue; }
            previous = results.Select(r => r.Fitting).ToArray();
            AssertTrue(!joints.Any(j => j.Kind == JointKind.Unsupported),
                $"solve {solve}: unsupported joints: {string.Join(" | ", results.Where(r => r.Detail.StartsWith("Unsupported")).Select(r => r.Detail))}");
            AssertSameSystem(doc, ducts);
            AssertJoined(joints, results, ducts, $"solve {solve}");
            var union = results[joints.Select((j, i) => (j, i)).Single(t => t.j.Kind == JointKind.Union).i];
            AssertTrue(union.Detail.Contains("· direct"), $"solve {solve}: the equal ducts join directly: {union.Detail}");
            AssertTrue(FittingChain.EndConnector(ducts[1], 1).IsConnected && FittingChain.EndConnector(ducts[2], 0).IsConnected,
                $"solve {solve}: R1/R2 ends are connected");
        }
    }

    [LiveTest]
    public static void Join_DirectUnionReleased_WhenDuctMovesAway(Document doc)
    {
        var ducts = BuildConverge(doc, out var previous);
        var (_, direct) = Solve(doc, ducts, ConvergeSpecs(doc, 800, 800), previous);
        previous = direct.Select(r => r.Fitting).ToArray();
        AssertTrue(direct.Any(r => r.Detail.Contains("· direct")), "setup: R1/R2 are joined directly");

        var moved = ConvergeSpecs(doc, 800, 800, 5000); // R2 and its arm move 5 m away from R1
        var (joints, results) = Solve(doc, ducts, moved, previous);

        var r1End = FittingChain.EndConnector(ducts[1], 1);
        var r2Start = FittingChain.EndConnector(ducts[2], 0);
        AssertTrue(!r1End.IsConnected || !r1End.AllRefs.Cast<Connector>().Any(c => c.Owner.Id == ducts[2].Id),
            "R1 must not stay linked to R2 after R2 moved away");
        AssertTrue(!r2Start.IsConnected || !r2Start.AllRefs.Cast<Connector>().Any(c => c.Owner.Id == ducts[1].Id),
            "R2 must not stay linked to R1 after it moved away");
        AssertTrue(!joints.Any(j => j.Kind == JointKind.Unsupported),
            $"unsupported joints: {string.Join(" | ", results.Where(r => r.Detail.StartsWith("Unsupported")).Select(r => r.Detail))}");
        AssertSameSystem(doc, ducts);
    }

    [LiveTest]
    public static void Join_PipeWye(Document doc)
    {
        var type = PipeTypeNamed(doc, "Default");
        var p = Mm(0, 0, Z);
        double c = Math.Cos(Math.PI / 4), s = Math.Sin(Math.PI / 4);
        var curves = new List<MEPCurve>
        {
            P(doc, type, 100, p + Mm(-3000, 0, 0), p),
            P(doc, type, 100, p, p + Mm(3000 * c, 3000 * s, 0)),
            P(doc, type, 100, p, p + Mm(3000 * c, -3000 * s, 0)),
        };
        doc.Regenerate();
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Wye 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "pipe wye");
        AssertTrue(PartTypeOf(results.Single(r => r.Fitting is not null).Fitting!) == PartType.Wye, "PartType should be Wye");
    }

    /// <summary>
    /// A 90-degree tap needs a tap/spud family in the pipe type's Junction rules. 'Default' has none (preflight
    /// message); the fixture duplicates it with 'Branch Connection - Welded - Generic' so a real tap is tested.
    /// </summary>
    [LiveTest]
    public static void Join_PipeTap(Document doc)
    {
        var tapType = PipeTapType(doc);
        if (tapType is null)
        {
            var curvesNone = PipeTapCurves(doc, PipeTypeNamed(doc, "Default"));
            var (_, noneResults) = JoinAll(doc, curvesNone, true);
            AssertTrue(noneResults.Any(r => r.Detail.StartsWith("failed: Pipe type 'Default' has no tap (takeoff) family")),
                $"expected the preflight message, got '{string.Join(" | ", noneResults.Select(r => r.Detail))}'");
            return;
        }

        var curves = PipeTapCurves(doc, tapType);
        var (joints, results) = JoinAll(doc, curves, true);
        AssertTrue(JointClassifier.Summarize(joints) == "Tap 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, results, curves, "pipe tap");
        var (joints2, second) = JoinAll(doc, curves, true, results.Select(r => r.Fitting).ToArray());
        AssertTrue(second.Where((_, i) => joints2[i].Kind == JointKind.Tap).All(r => r.Reused), "pipe tap rejoin is kept");

        // 'Default' has no tap family: the preflight explains it.
        var plain = PipeTapCurves(doc, PipeTypeNamed(doc, "Default"), 20000);
        var (_, plainResults) = JoinAll(doc, plain, true);
        AssertTrue(plainResults.Any(r => r.Detail.StartsWith("failed: Pipe type 'Default' has no tap (takeoff) family")),
            $"expected the preflight message, got '{string.Join(" | ", plainResults.Select(r => r.Detail))}'");
    }

    private static List<MEPCurve> PipeTapCurves(Document doc, PipeType type, double y = 0)
    {
        var p = Mm(3000, y, Z);
        var curves = new List<MEPCurve>
        {
            P(doc, type, 100, Mm(0, y, Z), Mm(6000, y, Z)),
            P(doc, type, 50, p, p + Mm(0, 3000, 0)),
        };
        doc.Regenerate();
        return curves;
    }

    /// <summary>A branch 0.1 degrees off perpendicular classifies as Lateral, but the old Tee path still makes it.</summary>
    [LiveTest]
    public static void Join_PipeNear90_UsesTeePath(Document doc)
    {
        var curves = PipeLateral(doc, PipeTypeNamed(doc, "Default"), 89.9);
        var (joints, first) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Lateral 1", $"summary '{JointClassifier.Summarize(joints)}'");
        AssertJoined(joints, first, curves, "near-90 pipe");
        var fitting = first.Single(r => r.Fitting is not null).Fitting!;
        AssertTrue(PartTypeOf(fitting) == PartType.Tee, $"PartType should be Tee, is {PartTypeOf(fitting)} ({fitting.Symbol.FamilyName})");
        AssertTrue(fitting.Symbol.FamilyName.StartsWith("Tee - PVC - Sch"), $"family should come from the Tee rule: '{fitting.Symbol.FamilyName}'");
        Rejoin(doc, curves, false, joints, first);
    }

    [LiveTest]
    public static void Join_PipeUnionNoRule_Direct(Document doc)
    {
        var type = (PipeType)PipeTypeNamed(doc, "Default").Duplicate("DID test no union " + Guid.NewGuid().ToString("N"));
        var manager = type.RoutingPreferenceManager;
        while (manager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Unions) > 0)
            manager.RemoveRule(RoutingPreferenceRuleGroupType.Unions, 0);
        var p = Mm(0, 0, Z);
        var curves = new List<MEPCurve>
        {
            P(doc, type, 100, p + Mm(-3000, 0, 0), p),
            P(doc, type, 100, p, p + Mm(3000, 0, 0)),
        };
        doc.Regenerate();
        var (joints, results) = JoinAll(doc, curves, false);
        AssertTrue(JointClassifier.Summarize(joints) == "Union 1", $"summary '{JointClassifier.Summarize(joints)}'");
        var u = results[Connected(joints).Single()];
        AssertTrue(u.Fitting is null && u.Detail.EndsWith("· direct"), $"expected a direct union: {u.Detail}");
        AssertAllEndsConnected(joints, curves);
    }

    // ---- shared geometry ----

    private static List<MEPCurve> RectUnion(Document doc, DuctType type, XYZ p)
    {
        var curves = new List<MEPCurve>
        {
            D(doc, type, 400, 300, p + Mm(-3000, 0, 0), p),
            D(doc, type, 400, 300, p, p + Mm(3000, 0, 0)),
        };
        doc.Regenerate();
        return curves;
    }

    /// <summary>Run along +Y through the origin (two ducts), branch (index 2) at <paramref name="degrees"/> to the run.</summary>
    private static List<MEPCurve> RoundLateral(Document doc, DuctType type, double degrees)
    {
        double s = Math.Sin(degrees * Math.PI / 180), c = Math.Cos(degrees * Math.PI / 180);
        var p = Mm(0, 0, Z);
        var curves = new List<MEPCurve>
        {
            D(doc, type, 400, 0, p + Mm(0, -3000, 0), p),
            D(doc, type, 400, 0, p, p + Mm(0, 3000, 0)),
            D(doc, type, 250, 0, p, p + Mm(3000 * s, 3000 * c, 0)),
        };
        doc.Regenerate();
        return curves;
    }

    private static List<MEPCurve> RoundWye(Document doc)
    {
        var type = DuctTypeOf(doc, ConnectorProfileType.Round);
        var p = Mm(0, 0, Z);
        double c = Math.Cos(Math.PI / 4), s = Math.Sin(Math.PI / 4);
        var curves = new List<MEPCurve>
        {
            D(doc, type, 400, 0, p + Mm(-3000, 0, 0), p),
            D(doc, type, 400, 0, p, p + Mm(3000 * c, 3000 * s, 0)),
            D(doc, type, 400, 0, p, p + Mm(3000 * c, -3000 * s, 0)),
        };
        doc.Regenerate();
        return curves;
    }

    /// <summary>Run along +X through the origin (two pipes), branch (index 2) at <paramref name="degrees"/> to the run.</summary>
    private static List<MEPCurve> PipeLateral(Document doc, PipeType type, double degrees)
    {
        double c = Math.Cos(degrees * Math.PI / 180), s = Math.Sin(degrees * Math.PI / 180);
        var p = Mm(0, 0, Z);
        var curves = new List<MEPCurve>
        {
            P(doc, type, 100, p + Mm(-3000, 0, 0), p),
            P(doc, type, 100, p, p + Mm(3000, 0, 0)),
            P(doc, type, 50, p, p + Mm(3000 * c, -3000 * s, 0)),
        };
        doc.Regenerate();
        return curves;
    }

    private static Duct D(Document doc, DuctType type, double wMm, double hMm, XYZ a, XYZ b)
    {
        var duct = MakeDuct(doc, type, wMm, hMm, a, b);
        PipeSource.Write(duct, a, b);
        return duct;
    }

    private static Pipe P(Document doc, PipeType type, double diameterMm, XYZ a, XYZ b)
    {
        return PipeFactory.Create(doc, new PipeSpec(SystemNamed(doc, "Domestic Cold Water").Id, type.Id, AnyLevel(doc).Id,
            a, b, diameterMm / MmPerFoot));
    }

    // ---- the component's contract ----

    /// <summary>
    /// Restore, Regenerate, CollectEnds, Classify (with bodies when <paramref name="taps"/>), Join per joint.
    /// A failing join becomes a Detail starting with 'failed: ' (the component reports it the same way).
    /// </summary>
    private static (IReadOnlyList<Joint> Joints, List<JoinResult> Results) JoinAll(
        Document doc, IReadOnlyList<MEPCurve> curves, bool taps, FamilyInstance?[]? previous = null)
    {
        PipeJoiner.RestoreTrimmedFreeEnds(curves, doc.Application.VertexTolerance);
        doc.Regenerate();
        var joints = JointClassifier.Classify(PipeJoiner.CollectEnds(curves), 1 / MmPerFoot, 1e-3,
            taps ? PipeJoiner.CollectBodies(curves) : null);
        var results = new List<JoinResult>();
        for (int i = 0; i < joints.Count; i++)
        {
            var prev = previous is not null && i < previous.Length ? previous[i] : null;
            try
            {
                results.Add(PipeJoiner.Join(doc, joints[i], curves, prev));
            }
            catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                results.Add(new JoinResult(null, "failed: " + ex.Message, false));
            }
        }
        doc.Regenerate();
        return (joints, results);
    }

    private static void Rejoin(Document doc, IReadOnlyList<MEPCurve> curves, bool taps, IReadOnlyList<Joint> joints, List<JoinResult> first)
    {
        int count = FittingCount(doc);
        var ids = first.Select(r => r.Fitting?.Id.Value).ToList();
        var (joints2, second) = JoinAll(doc, curves, taps, first.Select(r => r.Fitting).ToArray());
        AssertTrue(joints2.Count == joints.Count, "rejoin sees the same joints");
        foreach (var i in Connected(joints2))
        {
            AssertTrue(second[i].Reused, $"joint {i} should be reused: {second[i].Detail}");
            AssertTrue(second[i].Fitting?.Id.Value == ids[i], $"joint {i}: id {ids[i]} -> {second[i].Fitting?.Id.Value}");
            AssertTrue(second[i].Detail.EndsWith(" · kept"), $"joint {i}: '{second[i].Detail}' should end with ' · kept'");
        }
        AssertTrue(FittingCount(doc) == count, $"fitting count changed on rejoin: {count} -> {FittingCount(doc)}");
    }

    private static IEnumerable<int> Connected(IReadOnlyList<Joint> joints) =>
        Enumerable.Range(0, joints.Count).Where(i => joints[i].Kind is not (JointKind.OpenEnd or JointKind.Unsupported));

    private static void AssertJoined(IReadOnlyList<Joint> joints, List<JoinResult> results, IReadOnlyList<MEPCurve> curves, string what)
    {
        foreach (var i in Connected(joints))
            AssertTrue(!results[i].Detail.StartsWith("failed"), $"{what}: {results[i].Detail}");
        AssertAllEndsConnected(joints, curves);
    }

    private static void AssertAllEndsConnected(IReadOnlyList<Joint> joints, IReadOnlyList<MEPCurve> curves)
    {
        foreach (var i in Connected(joints))
            foreach (var end in joints[i].Ends)
                AssertTrue(FittingChain.EndConnector(curves[end.PipeIndex], end.EndIndex).IsConnected,
                    $"{joints[i].Kind} {i}: curve {end.PipeIndex} end {end.EndIndex} is not connected");
    }

    /// <summary>The fitting connector joined to <paramref name="branch"/> leaves the joint at <paramref name="degrees"/> to the run, within 1 degree.</summary>
    private static void AssertBranchAngle(FamilyInstance fitting, MEPCurve branch, double degrees)
    {
        var connectors = fitting.MEPModel.ConnectorManager.Connectors.Cast<Connector>()
            .Where(c => (c.ConnectorType & ConnectorType.Physical) != 0).ToList();
        var b = connectors.First(c => c.AllRefs.Cast<Connector>().Any(o => o.Owner.Id == branch.Id));
        var others = connectors.Where(c => c.Id != b.Id).ToList();
        var run = others.OrderBy(c => c.CoordinateSystem.BasisZ.AngleTo(b.CoordinateSystem.BasisZ)).First();
        // The run connector closest to the branch direction gives the lateral's included angle.
        double included = run.CoordinateSystem.BasisZ.AngleTo(b.CoordinateSystem.BasisZ) * 180 / Math.PI;
        AssertNear(degrees, included, 1.0, "branch angle to the nearer run connector (deg)");
    }

    private static PartType PartTypeOf(FamilyInstance f) =>
        (f.MEPModel as MechanicalFitting)?.PartType ?? PartType.Undefined;

    private static int FittingCount(Document doc) =>
        new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_PipeFitting).WhereElementIsNotElementType().GetElementCount()
        + new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_DuctFitting).WhereElementIsNotElementType().GetElementCount();
}
