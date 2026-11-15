using System;

namespace DID.RirKit.LiveTests;

/// <summary>
/// Marks a <c>public static void M(Document doc)</c> method as a live Revit test
/// discovered by <see cref="LiveRunner"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LiveTestAttribute : Attribute { }
