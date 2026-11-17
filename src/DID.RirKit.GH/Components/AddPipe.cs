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

public class AddPipe : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("8B1AB7CD-78B8-4E30-900F-DA24895CA4B4");
    protected override System.Drawing.Bitmap Icon => Icons.Get("Pipe");

    public AddPipe() : base
    (
        name: "Add Pipe",
        nickname: "Pipe",
        description: "Given a straight curve, adds a Pipe element to the Revit document. Re-solving with unchanged inputs leaves the pipe and its fittings untouched",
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
                Description = "Document to add the pipe to. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new Param_Curve
            {
                Name = "Curve",
                NickName = "C",
                Description = "Straight line the pipe follows. Use 'Split Pipe Curves' to break polylines into segments",
                Access = GH_ParamAccess.item
            }
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "System Type",
                NickName = "ST",
                Description = "Piping system type. Empty uses the first one by name",
                Optional = true,
                SelectedBuiltInCategory = ARDB.BuiltInCategory.OST_PipingSystem
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "Pipe Type",
                NickName = "PT",
                Description = "Pipe type. Empty uses the document's default pipe type",
                Optional = true,
                SelectedBuiltInCategory = ARDB.BuiltInCategory.OST_PipeCurves
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Diameter",
                NickName = "D",
                Description = "Pipe diameter in Rhino model units. Empty keeps Revit's default for the pipe type",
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
                Name = _Pipe_,
                NickName = "P",
                Description = "Pipe element"
            }
        )
    };

    const string _Pipe_ = "Pipe";

    int pipeCount;
    bool systemRemarkAdded;

    protected override void BeforeSolveInstance()
    {
        pipeCount = 0;
        systemRemarkAdded = false;
        base.BeforeSolveInstance();
    }

    protected override void AfterSolveInstance()
    {
        base.AfterSolveInstance();
        Message = $"{pipeCount} pipes";
    }

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;

        // The output is set once, from what ReconstructElement returns: the created or updated pipe, or a
        // pipe the user unpinned (or grouped), which it returns unchanged without calling the delegate, so
        // Add Pipe Connection keeps its fittings. When the delegate throws, ReconstructElement rethrows and
        // nothing is output; when an input is missing the delegate returns null and nothing is output.
        var pipe = ReconstructElement<ARDB.Plumbing.Pipe>
        (
            doc.Value, _Pipe_, previous =>
            {
                var document = doc.Value;

                // Curve (Rhino model units)
                if (!GhInputs.TryGet<Curve>(this, DA, "Curve", out var curve)) return null!;

                if (!Conversions.TryGetLine(curve, Tolerances.Vertex(document), out var line))
                    throw new RuntimeException("Curve must be a straight line. Use 'Split Pipe Curves' to break polylines into segments.");
                if (line.Length < Tolerances.ShortCurve(document))
                    throw new RuntimeException("Curve is too short to become a pipe.");

                // System type
                ARDB.Plumbing.PipingSystemType systemType;
                if (GhInputs.TryGet<RirTypes.ElementType>(this, DA, "System Type", out var systemGoo))
                {
                    systemType = systemGoo.Value as ARDB.Plumbing.PipingSystemType ??
                        throw new RuntimeException($"System Type '{systemGoo.Nomen}' is not a piping system type.");
                }
                else
                {
                    using var collector = new ARDB.FilteredElementCollector(document);
                    systemType = collector.OfClass(typeof(ARDB.Plumbing.PipingSystemType))
                        .Cast<ARDB.Plumbing.PipingSystemType>()
                        .OrderBy(t => t.Name, StringComparer.CurrentCulture)
                        .FirstOrDefault() ??
                        throw new RuntimeException("The document has no piping system type. Add one in Revit or connect 'System Type'.");

                    if (!systemRemarkAdded)
                    {
                        systemRemarkAdded = true;
                        AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, $"System Type not set, using '{systemType.Name}'.");
                    }
                }

                // Pipe type
                ARDB.Plumbing.PipeType pipeType;
                if (GhInputs.TryGet<RirTypes.ElementType>(this, DA, "Pipe Type", out var pipeTypeGoo))
                {
                    pipeType = pipeTypeGoo.Value as ARDB.Plumbing.PipeType ??
                        throw new RuntimeException($"Pipe Type '{pipeTypeGoo.Nomen}' is not a pipe type.");
                }
                else
                {
                    pipeType = document.GetElement(document.GetDefaultElementTypeId(ARDB.ElementTypeGroup.PipeType)) as ARDB.Plumbing.PipeType ??
                        throw new RuntimeException("The document has no default pipe type. Connect 'Pipe Type'.");
                }

                // Diameter: Rhino model units -> feet
                double? diameter = null;
                if (GhInputs.TryGet(this, DA, "Diameter", out double d))
                {
                    if (!(d > 0.0))
                        throw new RuntimeException("Diameter must be greater than zero.");

                    diameter = GeometryEncoder.ToInternalLength(d);
                    if (PipeFactory.CheckDiameter(pipeType, diameter.Value) is string warning)
                        AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, warning);
                }

                // Level: highest level at or below the lowest Z of the curve (feet), else the lowest level
                ARDB.Level level;
                if (GhInputs.TryGet<RirTypes.Level>(this, DA, "Level", out var levelGoo))
                {
                    level = levelGoo.Value;
                }
                else
                {
                    var lowestZ = GeometryEncoder.ToInternalLength(Math.Min(line.FromZ, line.ToZ));
                    using var collector = new ARDB.FilteredElementCollector(document);
                    var levels = collector.OfClass(typeof(ARDB.Level)).Cast<ARDB.Level>().OrderBy(l => l.Elevation).ToList();
                    level = levels.LastOrDefault(l => l.Elevation <= lowestZ + document.Application.VertexTolerance) ??
                        levels.FirstOrDefault() ??
                        throw new RuntimeException("The document has no levels. Add one in Revit or connect 'Level'.");
                }

                var spec = new PipeSpec
                (
                    systemType.Id, pipeType.Id, level.Id,
                    line.From.ToXYZ(), line.To.ToXYZ(), // Rhino model units -> feet
                    diameter
                );

                ARDB.Plumbing.Pipe result;
                if (previous is null || !previous.IsValidObject)
                {
                    result = PipeFactory.Create(document, spec);
                }
                else
                {
                    // Unchanged: the pipe is not written to at all. Updated: edited in place, same ElementId.
                    PipeFactory.Update(previous, spec, document.Application.VertexTolerance);
                    result = previous;
                }

                ++pipeCount;
                return result;
            }
        );

        if (pipe is not null) DA.SetData(_Pipe_, pipe);
    }
}
