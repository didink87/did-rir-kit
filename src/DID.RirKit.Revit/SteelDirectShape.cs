using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace DID.RirKit.Revit;

public enum SteelKind { Plate, Bolt, Anchor }

/// <summary>Creates and updates the DirectShape elements of steel plates, bolts and anchors. No transactions are opened here.</summary>
public static class SteelDirectShape
{
    private const string AppId = "DID.RirKit";
    private static readonly Dictionary<SteelKind, ElementId> CategoryCache = new();

    /// <summary>
    /// First valid category of [kind-specific structural connection category, Structural Connections, Generic Models].
    /// Cached per kind for the session.
    /// </summary>
    public static ElementId CategoryFor(Document doc, SteelKind k)
    {
        if (CategoryCache.TryGetValue(k, out var cached)) return cached;
        foreach (var bic in Candidates(k))
        {
            var id = new ElementId(bic);
            if (DirectShape.IsValidCategoryId(id, doc))
            {
                CategoryCache[k] = id;
                return id;
            }
        }
        throw new InvalidOperationException($"No valid DirectShape category found for {k}.");
    }

    internal static BuiltInCategory[] Candidates(SteelKind k) => new[]
    {
        k switch
        {
            SteelKind.Plate => BuiltInCategory.OST_StructConnectionPlates,
            SteelKind.Bolt => BuiltInCategory.OST_StructConnectionBolts,
            _ => BuiltInCategory.OST_StructConnectionAnchors,
        },
        BuiltInCategory.OST_StructConnections,
        BuiltInCategory.OST_GenericModel,
    };

    private static string R(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>Type name; for plates <paramref name="dMm"/> is the thickness. Numbers are rounded to whole mm.</summary>
    public static string TypeName(SteelKind k, double dMm, double lengthMm) => k switch
    {
        SteelKind.Plate => $"DID PL {R(dMm)}",
        SteelKind.Bolt => $"DID Bolt M{R(dMm)}",
        _ => $"DID Anchor M{R(dMm)} L{R(lengthMm)}",
    };

    /// <summary>Updates <paramref name="old"/> in place when it is a valid DirectShape of the same category; otherwise creates a new one.</summary>
    public static DirectShape CreateOrUpdate(Document doc, Element? old, SteelKind kind, IList<GeometryObject> shape, string typeName, string signature, string plateRecord)
    {
        var category = CategoryFor(doc, kind);
        DirectShape ds;
        if (old is DirectShape existing && existing.IsValidObject && existing.Category?.Id == category)
        {
            ds = existing;
        }
        else
        {
            ds = DirectShape.CreateElement(doc, category);
            ds.ApplicationId = AppId;
            ds.ApplicationDataId = kind.ToString();
        }
        ds.SetShape(shape);
        ApplyType(doc, ds, category, typeName);
        SteelSource.Write(ds, signature, plateRecord);
        return ds;
    }

    public static bool IsUnchanged(Element? old, string signature)
        => old is not null && old.IsValidObject && SteelSource.TryReadSignature(old, out var sig) && sig == signature;

    /// <summary>The DID type name of a steel DirectShape (type name, or the comment fallback), or null.</summary>
    public static string? AppliedTypeName(Document doc, Element e)
    {
        var comment = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString();
        if (!string.IsNullOrEmpty(comment) && OwnedComment.IsMatch(comment)) return comment;
        return doc.GetElement(e.GetTypeId())?.Name;
    }

    /// <summary>True when the element's type is a real DirectShapeType with the given name (not the comment fallback).</summary>
    public static bool TypeApplied(Document doc, Element e, string typeName)
        => doc.GetElement(e.GetTypeId()) is DirectShapeType t && t.Name == typeName;

    private static readonly System.Text.RegularExpressions.Regex OwnedComment = new(@"^DID (PL|Bolt|Anchor) ", System.Text.RegularExpressions.RegexOptions.Compiled);

    // Assigns a DirectShapeType (find-or-create by name + category) when Revit accepts it. The type name is always
    // written to Comments too (the only schedulable carrier in the Structural Connection categories), but a user
    // comment is never overwritten.
    private static void ApplyType(Document doc, DirectShape ds, ElementId category, string typeName)
    {
        try
        {
            var type = new FilteredElementCollector(doc).OfClass(typeof(DirectShapeType)).Cast<DirectShapeType>()
                .FirstOrDefault(t => t.Name == typeName && t.Category?.Id == category)
                ?? DirectShapeType.Create(doc, typeName, category);
            ds.SetTypeId(type.Id);
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException) { }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException) { }

        var comments = ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
        if (comments is null || comments.IsReadOnly) return;
        var current = comments.AsString();
        if (string.IsNullOrEmpty(current) || OwnedComment.IsMatch(current!))
            comments.Set(typeName);
    }
}
