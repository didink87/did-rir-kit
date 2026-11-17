using System.Text.RegularExpressions;
using DID.RirKit.Core;
using Xunit;

namespace DID.RirKit.Core.Tests;

public class RailSignatureTests
{
    [Fact]
    public void Signature_SameWithinQuantum() =>
        Assert.Equal(RailSignature.Of(new[] { 1.0, 2.0 }, 0.001), RailSignature.Of(new[] { 1.0004, 1.9996 }, 0.001));

    [Fact]
    public void Signature_DiffersWhenValueChanges() =>
        Assert.NotEqual(RailSignature.Of(new[] { 1.0, 2.0 }, 0.001), RailSignature.Of(new[] { 1.0, 2.01 }, 0.001));

    [Fact]
    public void Signature_NegativeZero_EqualsZero() =>
        Assert.Equal(RailSignature.Of(new[] { 0.0, 1.0 }, 0.001), RailSignature.Of(new[] { -0.0, 1.0 }, 0.001));

    [Fact]
    public void Signature_Format() =>
        Assert.Matches(new Regex("^[0-9A-F]{16}$"), RailSignature.Of(new[] { 1.0, 2.0 }, 0.001));
}
