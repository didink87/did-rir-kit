using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DID.RirKit.Core;

public static class RailSignature
{
    /// <summary>Quantised hash of input values: SHA-256 of rounded values, first 16 hex chars, upper case.</summary>
    public static string Of(IEnumerable<double> values, double quantum)
    {
        var text = string.Join(";", values.Select(v => ((long)Math.Round(v / quantum)).ToString(CultureInfo.InvariantCulture)));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash).Substring(0, 16);
    }
}
