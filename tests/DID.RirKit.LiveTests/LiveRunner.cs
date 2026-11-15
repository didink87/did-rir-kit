using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Autodesk.Revit.DB;

namespace DID.RirKit.LiveTests;

/// <summary>
/// Runs [LiveTest] methods against a live Revit document. Every test runs inside a
/// SubTransaction that is always rolled back, so nothing is left in the document.
/// </summary>
public static class LiveRunner
{
    public static string RunAll(Document doc, string filter)
    {
        var tests = FindTests(filter);
        var lines = new List<string>();
        int pass = 0, fail = 0;

        // The Revit MCP template is already inside a transaction. If not, open one
        // here purely so SubTransactions are allowed, and roll it back at the end.
        Transaction? outer = null;
        if (!doc.IsModifiable)
        {
            outer = new Transaction(doc, "DID live tests");
            outer.Start();
        }

        try
        {
            foreach (var test in tests)
            {
                string? error = RunOne(doc, test);
                if (error is null)
                {
                    pass++;
                    lines.Add($"PASS {test.Name}");
                }
                else
                {
                    fail++;
                    lines.Add($"FAIL {test.Name}: {error}");
                }
            }
        }
        finally
        {
            if (outer is not null)
            {
                if (outer.HasStarted() && !outer.HasEnded()) outer.RollBack();
                outer.Dispose();
            }
        }

        lines.Add($"TOTAL {tests.Count} PASS {pass} FAIL {fail}");
        return string.Join(Environment.NewLine, lines);
    }

    private static List<MethodInfo> FindTests(string filter)
    {
        return typeof(LiveRunner).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<LiveTestAttribute>() is not null)
            .Where(m => string.IsNullOrEmpty(filter) || m.Name.Contains(filter, StringComparison.Ordinal))
            .OrderBy(m => m.DeclaringType!.FullName, StringComparer.Ordinal)
            .ThenBy(m => m.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Returns null on success, otherwise the failure message.</summary>
    private static string? RunOne(Document doc, MethodInfo test)
    {
        var parameters = test.GetParameters();
        if (parameters.Length != 1 || parameters[0].ParameterType != typeof(Document))
            return "signature must be static void M(Document doc)";

        using var sub = new SubTransaction(doc);
        try
        {
            sub.Start();
            test.Invoke(null, new object[] { doc });
            return null;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            return Describe(ex.InnerException);
        }
        catch (Exception ex)
        {
            return Describe(ex);
        }
        finally
        {
            if (sub.HasStarted() && !sub.HasEnded()) sub.RollBack();
        }
    }

    private static string Describe(Exception ex)
    {
        var sb = new StringBuilder();
        if (ex is not LiveAssertException) sb.Append(ex.GetType().Name).Append(": ");
        sb.Append(ex.Message.Replace(Environment.NewLine, " "));
        return sb.ToString();
    }
}
