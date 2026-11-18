using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Plumbing;

namespace DID.RirKit.Revit;

/// <summary>
/// Stores the untrimmed source line of a pipe in Extensible Storage. Fittings trim pipes, so the
/// pipe's LocationCurve is not the source of truth once it is connected. Points are in feet.
/// </summary>
public static class PipeSource
{
    private const string SchemaName = "DID_RirKit_PipeSource";
    private static readonly Guid SchemaGuid = new("090617CF-9D35-498E-9CEC-D240CDFEA1CB");
    private const string StartField = "Start";
    private const string EndField = "End";

    /// <summary>Writes (or overwrites) the source points. Requires an open transaction.</summary>
    public static void Write(MEPCurve pipe, XYZ start, XYZ end)
    {
        var entity = new Entity(GetOrCreateSchema());
        entity.Set(StartField, start, UnitTypeId.Feet);
        entity.Set(EndField, end, UnitTypeId.Feet);
        pipe.SetEntity(entity);
    }

    /// <summary>Reads the source points; false when the pipe has none.</summary>
    public static bool TryRead(MEPCurve pipe, out XYZ start, out XYZ end)
    {
        start = XYZ.Zero;
        end = XYZ.Zero;

        // A schema that is not registered in this session cannot have data on any element.
        var schema = Schema.Lookup(SchemaGuid);
        if (schema is null) return false;

        var entity = pipe.GetEntity(schema);
        if (entity is null || !entity.IsValid()) return false;

        start = entity.Get<XYZ>(StartField, UnitTypeId.Feet);
        end = entity.Get<XYZ>(EndField, UnitTypeId.Feet);
        return true;
    }

    // Schemas live in the Revit session (they survive a rolled-back transaction), so look up first:
    // building a second schema with the same GUID throws.
    private static Schema GetOrCreateSchema()
    {
        var existing = Schema.Lookup(SchemaGuid);
        if (existing is not null) return existing;

        var builder = new SchemaBuilder(SchemaGuid);
        builder.SetSchemaName(SchemaName);
        builder.SetReadAccessLevel(AccessLevel.Public);
        builder.SetWriteAccessLevel(AccessLevel.Public);
        builder.SetDocumentation("Untrimmed source line of a pipe created by DID RIR Kit (feet).");
        // XYZ fields must declare a spec, and Get/Set must pass a matching unit (feet).
        builder.AddSimpleField(StartField, typeof(XYZ)).SetSpec(SpecTypeId.Length);
        builder.AddSimpleField(EndField, typeof(XYZ)).SetSpec(SpecTypeId.Length);
        return builder.Finish();
    }
}
