using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using DID.RirKit.Core;

namespace DID.RirKit.Revit;

/// <summary>Stores the input signature (and, for plates, the plate record) of a steel DirectShape in Extensible Storage.</summary>
public static class SteelSource
{
    private const string SchemaName = "DID_RirKit_SteelDsSource";
    private static readonly Guid SchemaGuid = new("713B34A6-FEA8-4A45-AA4D-12E9C918B875");
    private const string SignatureField = "Signature";
    private const string PlateField = "Plate";

    /// <summary>Writes (or overwrites) the source. <paramref name="plateRecord"/> is empty for bolts and anchors. Requires an open transaction.</summary>
    public static void Write(Element e, string signature, string plateRecord)
    {
        var entity = new Entity(GetOrCreateSchema());
        entity.Set(SignatureField, signature ?? string.Empty);
        entity.Set(PlateField, plateRecord ?? string.Empty);
        e.SetEntity(entity);
    }

    public static bool TryReadSignature(Element e, out string sig)
    {
        sig = string.Empty;
        if (!TryEntity(e, out var entity)) return false;
        sig = entity.Get<string>(SignatureField);
        return true;
    }

    public static bool TryReadPlate(Element e, out PlateRecord rec)
    {
        rec = null!;
        if (!TryEntity(e, out var entity)) return false;
        var text = entity.Get<string>(PlateField);
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            rec = PlateRecord.Parse(text);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool TryEntity(Element e, out Entity entity)
    {
        entity = null!;
        var schema = Schema.Lookup(SchemaGuid);
        if (schema is null) return false;
        var found = e.GetEntity(schema);
        if (found is null || !found.IsValid()) return false;
        entity = found;
        return true;
    }

    // Schemas live in the Revit session: look up first, a second schema with the same GUID throws.
    private static Schema GetOrCreateSchema()
    {
        var existing = Schema.Lookup(SchemaGuid);
        if (existing is not null) return existing;

        var builder = new SchemaBuilder(SchemaGuid);
        builder.SetSchemaName(SchemaName);
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.SetDocumentation("Input signature of a steel DirectShape created by DID RIR Kit.");
        builder.AddSimpleField(SignatureField, typeof(string));
        builder.AddSimpleField(PlateField, typeof(string));
        return builder.Finish();
    }
}
