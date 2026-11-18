using System;
using System.Linq;
using DID.RirKit.GH.Support;
using DID.RirKit.Revit;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Rhino.Geometry;
using RhinoInside.Revit.Convert.Geometry;
using RhinoInside.Revit.GH.Components;
using RhinoInside.Revit.GH.Exceptions;
using ARDB = Autodesk.Revit.DB;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;
using RirTypes = RhinoInside.Revit.GH.Types;

namespace DID.RirKit.GH.Components;

public class AddDuct : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("C7ED7F01-0F5D-4804-9D3C-8604AA08A091");
    protected override System.Drawing.Bitmap Icon => Icons.Get("Duct");

    public AddDuct() : base
    (
        name: "Add Duct",
        nickname: "Duct",
        description: "Given a straight curve, adds a Duct element to the Revit document. Re-solving with unchanged inputs leaves the duct and its fittings untouched",
        category: "RI Tools",
        subCategory: "MEP"
    )
    { }

    protected override ParamDefinition[] Inputs => inputs;
    static readonly ParamDefinition[] inputs =
    {
        new ParamDefinition
        (
            new RirParams.Document
            {
                Name = "Document",
                NickName = "DOC",
                Description = "Document to add the duct to. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Curve
            {
                Name = "Curve",
                NickName = "C",
                Description = "Straight line the duct follows. Use 'Split Pipe Curves' to break polylines into segments",
                Access = GH_ParamAccess.item
            }
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "System Type",
                NickName = "ST",
                Description = "Duct system type. Empty uses the first one by name",
                Optional = true,
                SelectedBuiltInCategory = ARDB.BuiltInCategory.OST_DuctSystem
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "Duct Type",
                NickName = "DT",
                Description = "Duct type. Empty uses the document's default duct type",
                Optional = true,
                SelectedBuiltInCategory = ARDB.BuiltInCategory.OST_DuctCurves
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Diameter",
                NickName = "D",
                Description = "Duct diameter in Rhino model units, for a Round duct type. Empty leaves the diameter unchanged (new ducts get the duct type's default)",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Width",
                NickName = "W",
                Description = "Duct width in Rhino model units, for a Rectangular or Oval duct type. Empty leaves the width unchanged",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Height",
                NickName = "H",
                Description = "Duct height in Rhino model units, for a Rectangular or Oval duct type. Empty leaves the height unchanged",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new RirParams.Level
            {
                Name = "Level",
                NickName = "L",
                Description = "Reference level. Empty uses the highest level at or below the lowest point of the curve",
                Optional = true
            }, ParamRelevance.Occasional
        ),
    };

    protected override ParamDefinition[] Outputs => outputs;
    static readonly ParamDefinition[] outputs =
    {
        new ParamDefinition
        (
            new RirParams.HostObject
            {
                Name = _Duct_,
                NickName = "D",
                Description = "Duct element"
            }
        )
    };

    const string _Duct_ = "Duct";

    int ductCount;
    bool systemRemarkAdded;
    bool ignoredRemarkAdded;

    protected override void BeforeSolveInstance()
    {
        ductCount = 0;
        systemRemarkAdded = false;
        ignoredRemarkAdded = false;
        base.BeforeSolveInstance();
    }

    protected override void AfterSolveInstance()
    {
        base.AfterSolveInstance();
        Message = $"{ductCount} ducts";
    }

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;

        // Set once from what ReconstructElement returns (see Add Pipe): created or updated duct, or an
        // unpinned one returned unchanged so Add Duct Connection keeps its fittings.
        var duct = ReconstructElement<ARDB.Mechanical.Duct>
        (
            doc.Value, _Duct_, previous =>
            {
                var document = doc.Value;

                // Curve (Rhino model units)
                if (!GhInputs.TryGet<Curve>(this, DA, "Curve", out var curve)) return null!;

                if (!Conversions.TryGetLine(curve, Tolerances.Vertex(document), out var line))
                    throw new RuntimeException("Curve must be a straight line. Use 'Split Pipe Curves' to break polylines into segments.");
                if (line.Length < Tolerances.ShortCurve(document))
                    throw new RuntimeException("Curve is too short to become a duct.");

                // System type
                ARDB.Mechanical.MechanicalSystemType systemType;
                if (GhInputs.TryGet<RirTypes.ElementType>(this, DA, "System Type", out var systemGoo))
                {
                    systemType = systemGoo.Value as ARDB.Mechanical.MechanicalSystemType ??
                        throw new RuntimeException($"System Type '{systemGoo.Nomen}' is not a mechanical (duct) system type.");
                }
                else
                {
                    using var collector = new ARDB.FilteredElementCollector(document);
                    systemType = collector.OfClass(typeof(ARDB.Mechanical.MechanicalSystemType))
                        .Cast<ARDB.Mechanical.MechanicalSystemType>()
                        .OrderBy(t => t.Name, StringComparer.CurrentCulture)
                        .FirstOrDefault() ??
                        throw new RuntimeException("The document has no mechanical system type. Add one in Revit or connect 'System Type'.");

                    if (!systemRemarkAdded)
                    {
                        systemRemarkAdded = true;
                        AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, $"System Type not set, using '{systemType.Name}'.");
                    }
                }

                // Duct type
                ARDB.Mechanical.DuctType ductType;
                if (GhInputs.TryGet<RirTypes.ElementType>(this, DA, "Duct Type", out var ductTypeGoo))
                {
                    ductType = ductTypeGoo.Value as ARDB.Mechanical.DuctType ??
                        throw new RuntimeException($"Duct Type '{ductTypeGoo.Nomen}' is not a duct type.");
                }
                else
                {
                    ductType = document.GetElement(document.GetDefaultElementTypeId(ARDB.ElementTypeGroup.DuctType)) as ARDB.Mechanical.DuctType ??
                        throw new RuntimeException("The document has no default duct type. Connect 'Duct Type'.");
                }

                // Sizes: Rhino model units -> feet
                double? diameter = ReadSize("Diameter", DA);
                double? width = ReadSize("Width", DA);
                double? height = ReadSize("Height", DA);

                var shape = ductType.Shape;
                if (!ignoredRemarkAdded)
                {
                    if (shape == ARDB.ConnectorProfileType.Round && (width.HasValue || height.HasValue))
                    {
                        ignoredRemarkAdded = true;
                        AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, $"Width/Height ignored: duct type '{ductType.Name}' is Round.");
                    }
                    else if (shape != ARDB.ConnectorProfileType.Round && diameter.HasValue)
                    {
                        ignoredRemarkAdded = true;
                        AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, $"Diameter ignored: duct type '{ductType.Name}' is {shape}.");
                    }
                }
                if (DuctFactory.CheckSize(ductType, diameter, width, height) is string warning)
                    AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, warning);

                // Level: highest level at or below the lowest Z of the curve (feet), else the lowest level
                ARDB.Level level;
                if (GhInputs.TryGet<RirTypes.Level>(this, DA, "Level", out var levelGoo))
                {
                    level = levelGoo.Value;
                }
                else
                {
                    var lowestZ = GeometryEncoder.ToInternalLength(Math.Min(line.FromZ, line.ToZ));
                    level = LevelPicker.AtOrBelow(document, lowestZ) ??
                        throw new RuntimeException("The document has no levels. Add one in Revit or connect 'Level'.");
                }

                var spec = new DuctSpec
                (
                    systemType.Id, ductType.Id, level.Id,
                    line.From.ToXYZ(), line.To.ToXYZ(), // Rhino model units -> feet
                    diameter, width, height
                );

                ARDB.Mechanical.Duct result;
                if (previous is null || !previous.IsValidObject)
                {
                    result = DuctFactory.Create(document, spec);
                }
                else if (DuctFactory.NeedsRecreate(previous, ductType.Id))
                {
                    // Another shape: a new duct; RIR tracking deletes the old one when this one is written.
                    result = DuctFactory.Create(document, spec);
                }
                else
                {
                    // Unchanged: the duct is not written to at all. Updated: edited in place, same ElementId.
                    DuctFactory.Update(previous, spec, document.Application.VertexTolerance);
                    result = previous;
                }

                ++ductCount;
                return result;
            }
        );

        if (duct is not null) DA.SetData(_Duct_, duct);
    }

    /// <summary>A size input in feet, null when empty. Throws when it is not greater than zero.</summary>
    double? ReadSize(string name, IGH_DataAccess DA)
    {
        if (!GhInputs.TryGet(this, DA, name, out double value)) return null;
        if (!(value > 0.0)) throw new RuntimeException($"{name} must be greater than zero.");
        return GeometryEncoder.ToInternalLength(value);
    }
}
