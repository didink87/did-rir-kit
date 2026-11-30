using System;
using System.Linq;
using System.Reflection;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace DID.RirKit.Spike;

public static class ApiDump
{
    static string N(Type t) => t.IsGenericType ? t.Name.Split('`')[0] + "<" + string.Join(",", t.GetGenericArguments().Select(N)) + ">" : t.Name;
    static string Sig(MethodBase m) => (m.IsStatic ? "static " : "") + (m is MethodInfo mi ? N(mi.ReturnType) + " " : "") + m.Name + "(" + string.Join(", ", m.GetParameters().Select(p => N(p.ParameterType) + " " + p.Name)) + ")";
    public static string Run()
    {
        var sb = new StringBuilder();
        void D(Type t, bool declaredOnly, params string[] names)
        {
            sb.AppendLine("== " + t.FullName + " : " + t.BaseType?.Name);
            var fl = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | (declaredOnly ? BindingFlags.DeclaredOnly : 0);
            foreach (var m in t.GetMethods(fl).Where(m => !m.IsSpecialName && (names.Length == 0 || names.Contains(m.Name)))) sb.AppendLine("  " + Sig(m));
            foreach (var p in t.GetProperties(fl).Where(p => names.Length == 0 || names.Contains(p.Name))) sb.AppendLine("  prop " + N(p.PropertyType) + " " + p.Name + " {" + (p.CanRead ? "get;" : "") + (p.CanWrite ? "set;" : "") + "}");
        }
        D(typeof(EditScope), true);
        D(typeof(StairsEditScope), true);
        D(typeof(StairsRun), true, "CreateSketchedRun", "CreateSketchedRunWithSlopeData");
        D(typeof(StairsLanding), true, "CreateAutomaticLanding", "CreateSketchedLanding", "CreateSketchedLandingWithSlopeData");
        D(typeof(Railing), true, "Create");
        D(typeof(Stairs), true, "GetStairsRuns", "GetStairsLandings", "GetAssociatedRailings", "GetStairsSupports");
        D(typeof(StairsComponentConnection), true);
        D(typeof(IFailuresPreprocessor), false);
        return sb.ToString();
    }
}
