using System;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using DID.RirKit.Revit;
using static DID.RirKit.LiveTests.Fixtures;

namespace DID.RirKit.LiveTests;

/// <summary>Extensible Storage of the curved plate payload; each test runs inside the runner's rolled-back SubTransaction.</summary>
public static class CurvedPlateSourceTests
{
    private static readonly Guid SchemaGuid = new("6F0B2C41-9D57-4E0B-9C3A-2B7E5D1A8F64");

    [LiveTest]
    public static void CurvedSource_RoundTrip_300KB(Document doc)
    {
        var element = MakeElement(doc);
        var payload = Payload(300_000);

        CurvedPlateSource.Write(element, payload);
        doc.Regenerate();

        AssertTrue(CurvedPlateSource.TryRead(element, out var read), "payload should be readable");
        AssertTrue(read.Length == 300_000, $"payload length should be 300000, was {read.Length}");
        AssertTrue(string.Equals(read, payload, StringComparison.Ordinal), "payload should round-trip unchanged");

        var schema = Schema.Lookup(SchemaGuid);
        AssertTrue(schema is not null, "schema should exist after Write");
        AssertTrue(schema!.SchemaName == "DID_RirKit_CurvedPlate", $"unexpected schema name '{schema.SchemaName}'");
        var version = element.GetEntity(schema).Get<int>("Version");
        AssertTrue(version == 1, $"Version should be 1, was {version}");

        CurvedPlateSource.Write(element, "second");
        AssertTrue(CurvedPlateSource.TryRead(element, out var second) && second == "second", "a second Write should overwrite");

        CurvedPlateSource.Clear(element);
        AssertTrue(!CurvedPlateSource.TryRead(element, out var cleared) && cleared.Length == 0, "Clear should remove the payload");
    }

    [LiveTest]
    public static void CurvedSource_Absent_False(Document doc)
    {
        // Write to another element first so the schema exists and the missing-entity path is exercised.
        CurvedPlateSource.Write(MakeElement(doc), "other");
        var element = MakeElement(doc);

        AssertTrue(!CurvedPlateSource.TryRead(element, out var read), "an element without payload should return false");
        AssertTrue(read.Length == 0, "payload should be empty when absent");
        CurvedPlateSource.Clear(element); // must not throw
        AssertTrue(!CurvedPlateSource.TryRead(element, out _), "still absent after Clear");
    }

    private static DirectShape MakeElement(Document doc)
        => DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));

    /// <summary>Non-uniform text of exactly <paramref name="length"/> chars, so truncation or shifts are detected.</summary>
    private static string Payload(int length)
    {
        var sb = new StringBuilder(length + 16);
        for (int i = 0; sb.Length < length; i++) sb.Append(i).Append(';');
        return sb.ToString(0, length);
    }
}
