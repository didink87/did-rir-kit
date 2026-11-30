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
/// If a rollback fails the run stops, because the document state is no longer trusted.
/// </summary>
public static class LiveRunner
{
    public static string RunAll(Document doc, string filter)
    {
        var lines = new List<string>();
        int pass = 0, fail = 0;

        try
        {
            var tests = FindTests(filter, noTransaction: false);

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
                for (int i = 0; i < tests.Count; i++)
                {
                    var test = tests[i];
                    var (error, rollbackFailed) = RunOne(doc, test);
                    if (error is null)
                    {
                        pass++;
                        lines.Add($"PASS {test.Name}");
                        continue;
                    }

                    fail++;
                    if (rollbackFailed)
                    {
                        int skipped = tests.Count - i - 1;
                        lines.Add($"FAIL {test.Name}: {error}; run stopped, {skipped} test(s) skipped");
                        break;
                    }
                    lines.Add($"FAIL {test.Name}: {error}");
                }
            }
            finally
            {
                if (outer is not null)
                {
                    string? outerError = TryRollBack(outer.HasStarted() && !outer.HasEnded(), () => outer.RollBack());
                    outer.Dispose();
                    if (outerError is not null)
                    {
                        fail++;
                        lines.Add($"FAIL (outer transaction): {outerError}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            fail++;
            lines.Add($"FAIL (runner): {Describe(ex)}");
        }

        lines.Add($"TOTAL {pass + fail} PASS {pass} FAIL {fail}");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Runs the [LiveTest(NoTransaction = true)] tests with no transaction open. Precondition: <c>!doc.IsModifiable</c>
    /// (call it from RIR's idling action, see tests/live/README.md; the Revit MCP template is already inside a transaction).
    /// Each test runs inside a <see cref="TransactionGroup"/> that is always rolled back; the element count must be the
    /// same before and after, otherwise the test fails. Same report format as <see cref="RunAll"/>.
    /// </summary>
    public static string RunAllNoTransaction(Document doc, string filter)
    {
        if (doc.IsModifiable)
            return "FAIL (runner): document is modifiable (a transaction is open); run from RIR's idling action, not from the Revit MCP template"
                + Environment.NewLine + "TOTAL 0 PASS 0 FAIL 1";

        var lines = new List<string>();
        int pass = 0, fail = 0;
        try
        {
            var tests = FindTests(filter, noTransaction: true);
            for (int i = 0; i < tests.Count; i++)
            {
                var test = tests[i];
                var (error, rollbackFailed) = RunOneNoTransaction(doc, test);
                if (error is null) { pass++; lines.Add($"PASS {test.Name}"); continue; }
                fail++;
                if (rollbackFailed)
                {
                    lines.Add($"FAIL {test.Name}: {error}; run stopped, {tests.Count - i - 1} test(s) skipped");
                    break;
                }
                lines.Add($"FAIL {test.Name}: {error}");
            }
        }
        catch (Exception ex)
        {
            fail++;
            lines.Add($"FAIL (runner): {Describe(ex)}");
        }

        lines.Add($"TOTAL {pass + fail} PASS {pass} FAIL {fail}");
        return string.Join(Environment.NewLine, lines);
    }

    private static (string? Error, bool RollbackFailed) RunOneNoTransaction(Document doc, MethodInfo test)
    {
        var parameters = test.GetParameters();
        if (parameters.Length != 1 || parameters[0].ParameterType != typeof(Document))
            return ("signature must be static void M(Document doc)", false);

        int before = new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
        string? testError = null;
        string? rollbackError = null;
        using var group = new TransactionGroup(doc, "DID live test (rolled back)");
        try
        {
            group.Start();
            test.Invoke(null, new object[] { doc });
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null) { testError = Describe(ex.InnerException); }
        catch (Exception ex) { testError = Describe(ex); }
        finally
        {
            rollbackError = TryRollBack(group.HasStarted() && !group.HasEnded(), () => group.RollBack());
        }

        if (rollbackError is null)
        {
            int after = new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
            if (after != before)
                testError = (testError is null ? "" : testError + "; ") + $"element count changed after rollback ({before} -> {after})";
        }

        if (rollbackError is not null)
            return (testError is null ? rollbackError : $"{testError}; {rollbackError}", true);
        return (testError, false);
    }

    private static List<MethodInfo> FindTests(string filter, bool noTransaction)
    {
        return typeof(LiveRunner).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<LiveTestAttribute>() is { } a && a.NoTransaction == noTransaction)
            .Where(m => string.IsNullOrEmpty(filter) || m.Name.Contains(filter, StringComparison.Ordinal))
            .OrderBy(m => m.DeclaringType!.FullName, StringComparer.Ordinal)
            .ThenBy(m => m.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Error is null on success, otherwise the failure message. RollbackFailed is true
    /// when the SubTransaction could not be rolled back (the run must stop).
    /// </summary>
    private static (string? Error, bool RollbackFailed) RunOne(Document doc, MethodInfo test)
    {
        var parameters = test.GetParameters();
        if (parameters.Length != 1 || parameters[0].ParameterType != typeof(Document))
            return ("signature must be static void M(Document doc)", false);

        string? testError = null;
        string? rollbackError = null;
        var sub = new SubTransaction(doc);
        try
        {
            try
            {
                sub.Start();
                test.Invoke(null, new object[] { doc });
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                testError = Describe(ex.InnerException);
            }
            catch (Exception ex)
            {
                testError = Describe(ex);
            }
            finally
            {
                rollbackError = TryRollBack(sub.HasStarted() && !sub.HasEnded(), () => sub.RollBack());
            }
        }
        finally
        {
            try { sub.Dispose(); } catch (Exception ex) { rollbackError ??= "ROLLBACK FAILED (dispose " + Describe(ex) + ")"; }
        }

        if (rollbackError is not null)
            return (testError is null ? rollbackError : $"{testError}; {rollbackError}", true);
        return (testError, false);
    }

    /// <summary>Rolls back if needed; returns null on success, otherwise a ROLLBACK FAILED message.</summary>
    private static string? TryRollBack(bool needed, Func<TransactionStatus> rollBack)
    {
        if (!needed) return null;
        try
        {
            var status = rollBack();
            return status == TransactionStatus.RolledBack ? null : $"ROLLBACK FAILED (status {status})";
        }
        catch (Exception ex)
        {
            return $"ROLLBACK FAILED ({Describe(ex)})";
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
