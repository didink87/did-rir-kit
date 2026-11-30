using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace DID.RirKit.Spike;

public sealed class Fp : IFailuresPreprocessor
{
    public static readonly List<string> Seen = new();
    public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
    {
        foreach (var m in a.GetFailureMessages())
            Seen.Add(m.GetSeverity() + ":" + m.GetDescriptionText());
        return FailureProcessingResult.Continue;
    }
}

/// <summary>Direct experiments, run from an idle action (no transaction open).</summary>
public static class Exp
{
    const double MM = 304.8;
    static double F(double mm) => mm / MM;
    static double Mm(double ft) => ft * MM;

    public static string Run(Document doc, string name, string arg)
    {
        var sb = new StringBuilder();
        var a = Args(arg);
        try
        {
            sb.AppendLine("exp=" + name + " arg=" + arg + " modifiable=" + doc.IsModifiable);
            Fp.Seen.Clear();
            switch (name)
            {
                case "setup": Setup(doc, sb); break;
                case "cleanup": Cleanup(doc, sb); break;
                case "plain": Plain(doc, sb, a); break;
                case "intx": InTx(doc, sb, a); break;
                case "ingroup": InGroup(doc, sb, a); break;
                case "landing": Landing(doc, sb, a); break;
                case "arc": Arc(doc, sb, a); break;
                case "rail": Rail(doc, sb, a); break;
                case "dump": sb.Append(ApiDump.Run()); break;
                case "count": sb.AppendLine("count=" + Count(doc)); break;
                default: sb.AppendLine("unknown experiment"); break;
            }
        }
        catch (Exception ex) { sb.AppendLine("EX " + ex.GetType().Name + ": " + ex.Message); }
        if (Fp.Seen.Count > 0) sb.AppendLine("failures: " + string.Join(" | ", Fp.Seen));
        return sb.ToString();
    }

    static Dictionary<string, string> Args(string s)
    {
        var d = new Dictionary<string, string>();
        foreach (var p in (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = p.Split('=');
            d[kv[0].Trim()] = kv.Length > 1 ? kv[1].Trim() : "1";
        }
        return d;
    }
    static double D(Dictionary<string, string> a, string k, double def) => a.TryGetValue(k, out var v) ? double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : def;
    static int Count(Document doc) => new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();

    public static ElementId L1(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).First().Id;
    public static ElementId L2(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().First(l => l.Name == "SpikeL2").Id;
    static ElementId StairType(Document doc) => new ElementId(141734L);

    static void Setup(Document doc, StringBuilder sb)
    {
        sb.AppendLine("count0=" + Count(doc));
        using var t = new Transaction(doc, "spike level");
        t.Start();
        var l = Level.Create(doc, F(3000));
        l.Name = "SpikeL2";
        t.Commit();
        sb.AppendLine("L2=" + l.Id + " count=" + Count(doc));
    }

    static void Cleanup(Document doc, StringBuilder sb)
    {
        using var t = new Transaction(doc, "spike cleanup");
        t.Start();
        var ids = new List<ElementId>();
        foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(Stairs)).ToElementIds()) ids.Add(s);
        foreach (var l in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().Where(l => l.Name == "SpikeL2")) ids.Add(l.Id);
        foreach (var id in ids) if (doc.GetElement(id) != null) { try { doc.Delete(id); } catch (Exception ex) { sb.AppendLine("del fail " + id + " " + ex.Message); } }
        t.Commit();
        sb.AppendLine("count=" + Count(doc));
    }

    public static void DeleteStairs(Document doc, ElementId sid)
    {
        using var t = new Transaction(doc, "spike delete stairs");
        t.Start();
        if (doc.GetElement(sid) != null) doc.Delete(sid);
        t.Commit();
    }

    // ---- scope helper -------------------------------------------------------------------------
    public static ElementId Build(Document doc, StringBuilder sb, Action<ElementId> build, bool setType = true)
    {
        using var scope = new StairsEditScope(doc, "spike stairs");
        try
        {
            sb.AppendLine("IsPermitted=" + scope.IsPermitted + " IsActive(before)=" + scope.IsActive);
            var sid = scope.Start(L1(doc), L2(doc));
            sb.AppendLine("started sid=" + sid + " IsActive=" + scope.IsActive);
            if (setType)
            {
                using var t = new Transaction(doc, "type");
                t.Start();
                doc.GetElement(sid).ChangeTypeId(StairType(doc));
                t.Commit();
            }
            build(sid);
            scope.Commit(new Fp());
            sb.AppendLine("committed IsActive=" + scope.IsActive);
            return sid;
        }
        finally { if (scope.IsActive) { scope.Cancel(); sb.AppendLine("CANCELLED scope"); } }
    }

    public static StairsRun Straight(Document doc, ElementId sid, double x0, double y0, double x1, double y1, StairsRunJustification j = StairsRunJustification.Center, double width = 1000)
    {
        using var t = new Transaction(doc, "run");
        t.Start();
        var run = StairsRun.CreateStraightRun(doc, sid, Line.CreateBound(new XYZ(F(x0), F(y0), 0), new XYZ(F(x1), F(y1), 0)), j);
        run.ActualRunWidth = F(width);
        t.Commit();
        return run;
    }

    public static void Describe(Document doc, ElementId sid, StringBuilder sb)
    {
        doc.Regenerate();
        var st = doc.GetElement(sid) as Stairs;
        if (st == null) { sb.AppendLine("stairs missing"); return; }
        sb.AppendLine($"stairs {sid} type={st.GetTypeId()} DesiredRisers={st.DesiredRisersNumber} ActualRisers={st.ActualRisersNumber} Treads={st.ActualTreadsNumber} TreadDepth={Mm(st.ActualTreadDepth):0.##} RiserH={Mm(st.ActualRiserHeight):0.##} Height={Mm(st.Height):0.##} Base={Mm(st.BaseElevation):0.##} Top={Mm(st.TopElevation):0.##} inEdit={st.IsInEditMode()}");
        foreach (var rid in st.GetStairsRuns())
        {
            var r = (StairsRun)doc.GetElement(rid);
            string path = "";
            try { path = string.Join(" ", r.GetStairsPath().Select(c => $"[{Pt(c.GetEndPoint(0))}->{Pt(c.GetEndPoint(1))} len={Mm(c.Length):0.#}]")); } catch (Exception ex) { path = "pathEX " + ex.Message; }
            sb.AppendLine($"  run {rid} style={r.StairsRunStyle} risers={r.ActualRisersNumber} treads={r.ActualTreadsNumber} base={Mm(r.BaseElevation):0.##} top={Mm(r.TopElevation):0.##} H={Mm(r.Height):0.##} width={Mm(r.ActualRunWidth):0.##} beginsRiser={r.BeginsWithRiser} endsRiser={r.EndsWithRiser} just={r.LocationLineJustification} path={path}");
        }
        foreach (var lid in st.GetStairsLandings())
        {
            var l = (StairsLanding)doc.GetElement(lid);
            sb.AppendLine($"  landing {lid} auto={l.IsAutomaticLanding} base={Mm(l.BaseElevation):0.##} thick={Mm(l.Thickness):0.##}");
        }
        sb.AppendLine("  railings=" + st.GetAssociatedRailings().Count + " supports=" + st.GetStairsSupports().Count);
    }
    static string Pt(XYZ p) => $"({Mm(p.X):0.#},{Mm(p.Y):0.#},{Mm(p.Z):0.#})";

    // ---- experiments --------------------------------------------------------------------------
    static void Plain(Document doc, StringBuilder sb, Dictionary<string, string> a)
    {
        int c0 = Count(doc);
        double len = D(a, "len", 4000);
        var sid = Build(doc, sb, id => Straight(doc, id, 0, 0, len, 0));
        Describe(doc, sid, sb);
        sb.AppendLine("count after build=" + Count(doc));
        if (!a.ContainsKey("keep")) { DeleteStairs(doc, sid); sb.AppendLine("deleted; count=" + Count(doc) + " start=" + c0); }
    }

    static void InTx(Document doc, StringBuilder sb, Dictionary<string, string> a)
    {
        int c0 = Count(doc);
        using var tx = new Transaction(doc, "outer");
        tx.Start();
        try
        {
            using var scope = new StairsEditScope(doc, "spike in tx");
            sb.AppendLine("IsPermitted(in tx)=" + scope.IsPermitted);
            try { var sid = scope.Start(L1(doc), L2(doc)); sb.AppendLine("Start OK in tx sid=" + sid); }
            catch (Exception ex) { sb.AppendLine("Start THREW " + ex.GetType().Name + ": " + ex.Message); }
            finally { if (scope.IsActive) { scope.Cancel(); sb.AppendLine("cancelled"); } }
        }
        finally { if (tx.GetStatus() == TransactionStatus.Started) tx.RollBack(); }
        sb.AppendLine("count=" + Count(doc) + " start=" + c0);
    }

    static void InGroup(Document doc, StringBuilder sb, Dictionary<string, string> a)
    {
        int c0 = Count(doc);
        using var tg = new TransactionGroup(doc, "spike group");
        tg.Start();
        try
        {
            var sid = Build(doc, sb, id => Straight(doc, id, 0, 0, 4000, 0));
            Describe(doc, sid, sb);
            sb.AppendLine("count in group=" + Count(doc));
        }
        catch (Exception ex) { sb.AppendLine("group EX " + ex.GetType().Name + ": " + ex.Message); }
        finally { if (tg.GetStatus() == TransactionStatus.Started) { var st = tg.RollBack(); sb.AppendLine("group rollback=" + st); } }
        sb.AppendLine("count=" + Count(doc) + " start=" + c0);
    }

    static void Landing(Document doc, StringBuilder sb, Dictionary<string, string> a)
    {
        int c0 = Count(doc);
        string geom = a.TryGetValue("geom", out var g) ? g : "collinear";
        double gap = D(a, "gap", 1000);
        double r1 = D(a, "r1", 2000), r2 = D(a, "r2", 2000);
        bool setElev = D(a, "setelev", 0) > 0;
        double h1 = D(a, "h1", 1500);
        double w = 1000;
        ElementId landingTried = ElementId.InvalidElementId;
        var sid = Build(doc, sb, id =>
        {
            StairsRun run1 = Straight(doc, id, 0, 0, r1, 0);
            StairsRun run2;
            switch (geom)
            {
                case "collinear": run2 = Straight(doc, id, r1 + gap, 0, r1 + gap + r2, 0); break;
                case "turn90": run2 = Straight(doc, id, r1 + w / 2, w / 2 + gap, r1 + w / 2, w / 2 + gap + r2); break;
                case "u180": run2 = Straight(doc, id, r1, w + gap, r1 - r2, w + gap); break;
                default: throw new Exception("geom");
            }
            sb.AppendLine("run1 base/top=" + Mm(run1.BaseElevation) + "/" + Mm(run1.TopElevation) + " run2 base/top=" + Mm(run2.BaseElevation) + "/" + Mm(run2.TopElevation));
            if (setElev)
            {
                using var t = new Transaction(doc, "elev");
                t.Start();
                run1.TopElevation = F(h1);
                run2.BaseElevation = F(h1);
                run2.TopElevation = F(3000);
                t.Commit();
                doc.Regenerate();
                sb.AppendLine("after set run1 base/top=" + Mm(run1.BaseElevation) + "/" + Mm(run1.TopElevation) + " run2 base/top=" + Mm(run2.BaseElevation) + "/" + Mm(run2.TopElevation));
            }
            bool can = StairsLanding.CanCreateAutomaticLanding(doc, run1.Id, run2.Id);
            sb.AppendLine("CanCreateAutomaticLanding=" + can);
            using (var t = new Transaction(doc, "landing"))
            {
                t.Start();
                try
                {
                    var ids = StairsLanding.CreateAutomaticLanding(doc, run1.Id, run2.Id);
                    sb.AppendLine("CreateAutomaticLanding -> " + ids.Count + " ids " + string.Join(",", ids));
                    t.Commit();
                }
                catch (Exception ex) { sb.AppendLine("CreateAutomaticLanding THREW " + ex.GetType().Name + ": " + ex.Message); t.RollBack(); }
            }
        });
        Describe(doc, sid, sb);
        if (!a.ContainsKey("keep")) { DeleteStairs(doc, sid); sb.AppendLine("deleted; count=" + Count(doc) + " start=" + c0); }
    }

    static void Arc(Document doc, StringBuilder sb, Dictionary<string, string> a)
    {
        int c0 = Count(doc);
        double radius = D(a, "r", 2000), sweep = D(a, "deg", 90) * Math.PI / 180, start = D(a, "start", 0) * Math.PI / 180;
        bool cw = D(a, "cw", 0) > 0;
        double z = D(a, "z", 0);
        var just = a.TryGetValue("just", out var js) ? (StairsRunJustification)Enum.Parse(typeof(StairsRunJustification), js) : StairsRunJustification.Center;
        var sid = Build(doc, sb, id =>
        {
            using var t = new Transaction(doc, "arc");
            t.Start();
            try
            {
                var run = StairsRun.CreateSpiralRun(doc, id, new XYZ(0, 0, F(z)), F(radius), start, sweep, cw, just);
                run.ActualRunWidth = F(1000);
                t.Commit();
                sb.AppendLine("CreateSpiralRun OK run=" + run.Id);
            }
            catch (Exception ex) { sb.AppendLine("CreateSpiralRun THREW " + ex.GetType().Name + ": " + ex.Message); t.RollBack(); }
        });
        Describe(doc, sid, sb);
        sb.AppendLine("arc length mm=" + (radius * sweep));
        if (!a.ContainsKey("keep")) { DeleteStairs(doc, sid); sb.AppendLine("deleted; count=" + Count(doc) + " start=" + c0); }
    }

    static void Rail(Document doc, StringBuilder sb, Dictionary<string, string> a)
    {
        int c0 = Count(doc);
        var railType = new ElementId(25224L);
        var sid = Build(doc, sb, id => Straight(doc, id, 0, 0, 4000, 0));
        Describe(doc, sid, sb);
        foreach (var pos in new[] { RailingPlacementPosition.Treads, RailingPlacementPosition.Stringer })
        {
            using var t = new Transaction(doc, "rail " + pos);
            t.Start();
            try
            {
                var rs = Railing.Create(doc, sid, railType, pos);
                doc.Regenerate();
                sb.AppendLine($"Railing.Create({pos}) -> {rs.GetType().Name} count={rs.Count}");
                foreach (var rid in rs)
                {
                    var r = (Railing)doc.GetElement(rid);
                    sb.AppendLine($"   rail {rid} host={r.HostId} (stairs={sid}) type={r.GetTypeId()} level={r.LevelId} cls={r.GetType().Name}");
                }
                var assoc = ((Stairs)doc.GetElement(sid)).GetAssociatedRailings();
                sb.AppendLine("   GetAssociatedRailings=" + string.Join(",", assoc));
                t.RollBack();
            }
            catch (Exception ex) { sb.AppendLine($"Railing.Create({pos}) THREW {ex.GetType().Name}: {ex.Message}"); if (t.GetStatus() == TransactionStatus.Started) t.RollBack(); }
        }
        // both positions kept for the rebuild test
        if (a.ContainsKey("rebuild"))
        {
            using (var t = new Transaction(doc, "rail keep")) { t.Start(); var rs = Railing.Create(doc, sid, railType, RailingPlacementPosition.Treads); t.Commit(); sb.AppendLine("kept rails " + string.Join(",", rs)); }
            // edit the stair in place: move the run path
            using (var scope = new StairsEditScope(doc, "spike edit"))
            {
                try
                {
                    scope.Start(sid);
                    var st = (Stairs)doc.GetElement(sid);
                    var run = (StairsRun)doc.GetElement(st.GetStairsRuns().First());
                    using (var t = new Transaction(doc, "move path"))
                    {
                        t.Start();
                        var ok = StairsRun.SetLocationPathForStraightRun(run, Line.CreateBound(new XYZ(0, F(500), 0), new XYZ(F(4500), F(500), 0)));
                        sb.AppendLine("SetLocationPathForStraightRun -> " + ok);
                        t.Commit();
                    }
                    scope.Commit(new Fp());
                    sb.AppendLine("edit committed");
                }
                finally { if (scope.IsActive) scope.Cancel(); }
            }
            Describe(doc, sid, sb);
            foreach (var rid in ((Stairs)doc.GetElement(sid)).GetAssociatedRailings()) sb.AppendLine("   rail after edit " + rid + " valid=" + (doc.GetElement(rid) != null));
            // rebuild: delete the run and make a new one
            using (var scope = new StairsEditScope(doc, "spike rebuild"))
            {
                try
                {
                    scope.Start(sid);
                    var st = (Stairs)doc.GetElement(sid);
                    using (var t = new Transaction(doc, "delete runs"))
                    {
                        t.Start();
                        foreach (var rid in st.GetStairsRuns().ToList()) doc.Delete(rid);
                        t.Commit();
                    }
                    Straight(doc, sid, 0, 0, 4000, 0);
                    scope.Commit(new Fp());
                    sb.AppendLine("rebuild committed");
                }
                finally { if (scope.IsActive) scope.Cancel(); }
            }
            Describe(doc, sid, sb);
            sb.AppendLine("   rails existing in doc=" + new FilteredElementCollector(doc).OfClass(typeof(Railing)).GetElementCount());
        }
        if (!a.ContainsKey("keep")) { DeleteStairs(doc, sid); sb.AppendLine("deleted; count=" + Count(doc) + " start=" + c0); }
    }
}
