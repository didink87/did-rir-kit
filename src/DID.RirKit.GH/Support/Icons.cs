using System;
using System.Drawing;
using System.Reflection;

namespace DID.RirKit.GH.Support;

/// <summary>Loads the embedded 24x24 component icons.</summary>
internal static class Icons
{
    public static Bitmap Get(string name)
    {
        var asm = typeof(Icons).Assembly;
        using var stream = asm.GetManifestResourceStream($"DID.RirKit.GH.Resources.{name}.png");
        return stream is null ? null! : new Bitmap(stream);
    }
}
