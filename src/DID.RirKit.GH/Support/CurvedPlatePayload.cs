using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using Rhino.FileIO;
using Rhino.Geometry;
using Rhino.Runtime;

namespace DID.RirKit.GH.Support;

/// <summary>The text stored on a curved plate element: the unholed solid and the oriented base surface as RhinoCommon JSON, in feet.</summary>
static class CurvedPlatePayload
{
    const int Version = 1;
    const string Unreadable = "The stored curved plate payload cannot be read.";

    sealed record Data(int V, string Unholed, string Base);

    static readonly JsonSerializerOptions json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary><paramref name="modelToFeet"/> is the length of one model unit in feet. The inputs are not modified.</summary>
    public static string Serialize(Brep unholed, Brep orientedBase, double modelToFeet)
    {
        if (unholed is null || orientedBase is null) throw new ArgumentException("The curved plate geometry is missing.");
        if (!(modelToFeet > 0)) throw new ArgumentException("The model unit scale must be greater than zero.");

        string Encode(Brep brep)
        {
            var copy = brep.DuplicateBrep();
            if (!copy.Transform(Transform.Scale(Point3d.Origin, modelToFeet)))
                throw new ArgumentException("The curved plate geometry cannot be scaled to feet.");
            return copy.ToJSON(new SerializationOptions());
        }

        return JsonSerializer.Serialize(new Data(Version, Encode(unholed), Encode(orientedBase)), json);
    }

    /// <summary>The geometry stored by <see cref="Serialize"/>, in feet.</summary>
    public static (Brep Unholed, Brep Base) Parse(string payload)
    {
        try
        {
            var data = JsonSerializer.Deserialize<Data>(payload, json);
            if (data is { V: Version, Unholed: not null, Base: not null } &&
                CommonObject.FromJSON(data.Unholed) is Brep { IsValid: true } unholed &&
                CommonObject.FromJSON(data.Base) is Brep { IsValid: true } orientedBase)
                return (unholed, orientedBase);
        }
        catch (Exception e)
        {
            throw new ArgumentException(Unreadable, e);
        }
        throw new ArgumentException(Unreadable);
    }
}
