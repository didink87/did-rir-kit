using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace DID.RirKit.Revit;

/// <summary>Stores the input signature of a stairs in Extensible Storage.</summary>
public static class StairsSource
{
    private const string SchemaName = "DID_RirKit_StairsSource";
    private static readonly Guid SchemaGuid = new("8B2F6A10-4C7E-4D35-9E81-3A5C0D7F2B64");
    private const string SignatureField = "Signature";

    /// <summary>Writes (or overwrites) the signature. Requires an open transaction.</summary>
    public static void Write(Element stairs, string signature)
    {
        var entity = new Entity(GetOrCreateSchema());
        entity.Set(SignatureField, signature);
        stairs.SetEntity(entity);
    }

    /// <summary>Reads the signature; false when the element has none.</summary>
    public static bool TryRead(Element stairs, out string signature)
    {
        signature = string.Empty;
        try
        {
            var schema = Schema.Lookup(SchemaGuid);
            if (schema is null) return false;

            var entity = stairs.GetEntity(schema);
            if (entity is null || !entity.IsValid()) return false;

            signature = entity.Get<string>(SignatureField);
            return true;
        }
        catch (Exception)
        {
            // A foreign schema with our GUID but other fields: treat as unmarked, never crash a solve.
            signature = string.Empty;
            return false;
        }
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
        builder.SetDocumentation("Input signature of a stairs created by DID RIR Kit.");
        builder.AddSimpleField(SignatureField, typeof(string));
        return builder.Finish();
    }
}
