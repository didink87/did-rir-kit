using System.Linq;
using Autodesk.Revit.DB;

namespace DID.RirKit.Revit;

/// <summary>Chooses a level for an element from an internal-coordinate Z.</summary>
public static class LevelPicker
{
    /// <summary>
    /// The highest level at or below <paramref name="z"/> (feet, internal coordinates), else the
    /// lowest level, else null when the document has no levels. Compares with
    /// <see cref="Level.ProjectElevation"/> (relative to the internal origin), not
    /// <see cref="Level.Elevation"/>, which is relative to the level type's Elevation Base.
    /// </summary>
    public static Level? AtOrBelow(Document doc, double z)
    {
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(l => l.ProjectElevation).ToList();
        var tol = doc.Application.VertexTolerance;
        return levels.LastOrDefault(l => l.ProjectElevation <= z + tol) ?? levels.FirstOrDefault();
    }
}
