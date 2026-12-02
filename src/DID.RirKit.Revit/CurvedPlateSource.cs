using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace DID.RirKit.Revit;

/// <summary>Stores the payload of a curved steel plate DirectShape in Extensible Storage.</summary>
public static class CurvedPlateSource
{
    private const string SchemaName = "DID_RirKit_CurvedPlate";
    private static readonly Guid SchemaGuid = new("6F0B2C41-9D57-4E0B-9C3A-2B7E5D1A8F64");
    private const string PayloadField = "Payload";
    private const string VersionField = "Version";
    private const int CurrentVersion = 1;

    /// <summary>Writes (or overwrites) the payload. Requires an open transaction.</summary>
    public static void Write(Element e, string payload)
    {
        var entity = new Entity(GetOrCreateSchema());
        entity.Set(PayloadField, payload ?? string.Empty);
        entity.Set(VersionField, CurrentVersion);
        e.SetEntity(entity);
    }

    /// <summary>False (and an empty <paramref name="payload"/>) when the element carries no curved plate payload.</summary>
    public static bool TryRead(Element e, out string payload)
    {
        payload = string.Empty;
        var schema = Schema.Lookup(SchemaGuid);
        if (schema is null) return false;
        var entity = e.GetEntity(schema);
        if (entity is null || !entity.IsValid()) return false;
        var text = entity.Get<string>(PayloadField);
        if (string.IsNullOrEmpty(text)) return false;
        payload = text;
        return true;
    }

    /// <summary>Removes the payload; does nothing when there is none. Requires an open transaction.</summary>
    public static void Clear(Element e)
    {
        var schema = Schema.Lookup(SchemaGuid);
        if (schema is null) return;
        var entity = e.GetEntity(schema);
        if (entity is null || !entity.IsValid()) return;
        e.DeleteEntity(schema);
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
        builder.SetDocumentation("Payload of a curved steel plate DirectShape created by DID RIR Kit.");
        builder.AddSimpleField(PayloadField, typeof(string));
        builder.AddSimpleField(VersionField, typeof(int));
        return builder.Finish();
    }
}
