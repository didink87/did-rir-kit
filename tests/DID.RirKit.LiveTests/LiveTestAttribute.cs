using System;

namespace DID.RirKit.LiveTests;

/// <summary>
/// Marks a <c>public static void M(Document doc)</c> method as a live Revit test
/// discovered by <see cref="LiveRunner"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LiveTestAttribute : Attribute
{
    /// <summary>
    /// True for tests that must run with NO transaction open (for example StairsEditScope work).
    /// They run only through <see cref="LiveRunner.RunAllNoTransaction"/>, inside a TransactionGroup that is always
    /// rolled back, and open their own transactions. False (default) tests run through <see cref="LiveRunner.RunAll"/>.
    /// </summary>
    public bool NoTransaction { get; set; }
}
