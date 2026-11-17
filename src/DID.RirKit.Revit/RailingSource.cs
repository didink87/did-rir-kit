using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace DID.RirKit.Revit;

/// <summary>Stores the input signature of a sloped railing in Extensible Storage.</summary>
public static class RailingSource
{
    private const string SchemaName = "DID_RirKit_RailingSource";
    private static readonly Guid SchemaGuid = new("295D615A-603F-4782-AC4B-7A610D333B68");
    private const string SignatureField = "Signature";

    /// <summary>Writes (or overwrites) the signature. Requires an open transaction.</summary>
    public static void Write(Element railing, string signature)
    {
        var entity = new Entity(GetOrCreateSchema());
        entity.Set(SignatureField, signature);
        railing.SetEntity(entity);
    }

    /// <summary>Reads the signature; false when the element has none.</summary>
    public static bool TryRead(Element railing, out string signature)
    {
        signature = string.Empty;
        var schema = Schema.Lookup(SchemaGuid);
        if (schema is null) return false;

        var entity = railing.GetEntity(schema);
        if (entity is null || !entity.IsValid()) return false;

        signature = entity.Get<string>(SignatureField);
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
        builder.SetDocumentation("Input signature of a sloped railing created by DID RIR Kit.");
        builder.AddSimpleField(SignatureField, typeof(string));
        return builder.Finish();
    }
}
