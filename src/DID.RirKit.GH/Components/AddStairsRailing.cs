using System;
using System.Collections.Generic;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.GH.Support;
using DID.RirKit.Revit;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using RhinoInside.Revit.External.DB.Extensions;
using RhinoInside.Revit.GH.Components;
using RhinoInside.Revit.GH.Exceptions;
using ARDB = Autodesk.Revit.DB;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;
using RirTypes = RhinoInside.Revit.GH.Types;

namespace DID.RirKit.GH.Components;

/// <summary>
/// Native railings (both sides) on a by-component stairs.
///
/// Tracking shape (Task 8, step 1, ruling accepted): NO tracked output. Railings made by <c>Railing.Create(doc, stairsId, ...)</c> are children of the stair: they die
/// with it (the Stairs component deletes or rebuilds the stair and the railings go with it, no orphans) and they survive in-place stair edits, but
/// the set is owned by the stair, not by this component. <see cref="StairsRailingFactory.Update"/> is idempotent through the Extensible Storage marker
/// (position + count), so every solve is "read, and only when something differs, write". The real hazard of tracked per-iteration slots: RIR deletes the
/// tracked elements of an iteration that no longer exists, so when the Stairs list shrinks or is reordered the railings of stairs that are still alive
/// would be deleted or handed to the wrong stair. A stair that is rebuilt in the same solve would also leave tracked slots pointing at dead railings.
/// So this component never deletes a railing because an input is missing or changes: with no or a deleted stairs it shows a message and outputs nothing.
/// The brief's fallback clause "railings are removed when re-solved with a different stair" was deliberately dropped: when the Stairs input is switched
/// to another stair the old stair keeps its railings, and when the component is deleted the railings stay as ordinary Revit railings (in both cases
/// they die with their stair).
///
/// Transactions: the unchanged case is read-only and opens no transaction (RIR's chain stays closed for downstream strategy-B components).
/// Only a real change goes through <c>UpdateDocument</c> (RIR's chain), where the factory uses a SubTransaction. If the chain is already open
/// (the Stairs component wrote earlier in this solve) the document is regenerated first so a stair rebuilt in the same solve reports its railings.
/// Note: the first real change opens RIR's chain, so a Stairs (Runs) component that solves later in the same pass (another item, a downstream one) must
/// use its fallback C that solve and appears one solve later.
/// </summary>
public class AddStairsRailing : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("C93D5A7E-18B4-4E6F-8A20-7F1B3C6D4E58");
    protected override System.Drawing.Bitmap Icon => Icons.Get("StairsRailing") ?? Icons.Get("SlopedRailing");

    public override GH_Exposure Exposure => GH_Exposure.primary;

    public AddStairsRailing() : base
    (
        name: "DID Stairs Railing RIR",
        nickname: "S-Rail",
        description: "Adds native railings on both sides of a by-component Stairs. The kit owns the railing set of the stairs: when the position or the set changes, " +
                     "all railings of that stairs are deleted and made again, so manual edits of those railings, extra railings drawn by hand on the same stairs and a hand " +
                     "retype are lost. A change of Type only retypes the railings (same ids). The first real change opens Revit's transaction chain, so a Stairs (Runs) that solves later in the same pass appears one solve later.",
        category: "DID",
        subCategory: "Arsitektur"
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
                Description = "Document of the stairs. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new RirParams.GraphicalElement
            {
                Name = _Stairs_,
                NickName = "S",
                Description = "Stairs to put the railings on (the Stairs output of DID Stairs (Runs) RIR). Empty or deleted gives no railings and changes nothing"
            }
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "Type",
                NickName = "T",
                Description = "Railing type. Empty uses the document's default railing type",
                Optional = true,
                SelectedBuiltInCategory = ARDB.BuiltInCategory.OST_StairsRailing
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            PositionParam(), ParamRelevance.Occasional
        ),
    };

    static Param_Integer PositionParam()
    {
        var param = new Param_Integer
        {
            Name = "Position",
            NickName = "P",
            Description = "Where the railings stand on the stairs: Treads or Stringer. Empty means Treads",
            Optional = true
        };
        param.AddNamedValue("Treads", (int) RailingPlacementPosition.Treads);
        param.AddNamedValue("Stringer", (int) RailingPlacementPosition.Stringer);
        return param;
    }

    protected override ParamDefinition[] Outputs => outputs;
    static readonly ParamDefinition[] outputs =
    {
        new ParamDefinition
        (
            new RirParams.GraphicalElement
            {
                Name = _Railings_,
                NickName = "R",
                Description = "Railings of the stairs",
                Access = GH_ParamAccess.list
            }
        ),
    };

    const string _Stairs_ = "Stairs";
    const string _Railings_ = "Railings";

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        Message = string.Empty;
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;
        var document = doc.Value;

        // Missing, empty or deleted stairs (also: not made yet because the Stairs component deferred it): message, empty output, nothing touched.
        if (!GhInputs.TryGet<RirTypes.Element>(this, DA, _Stairs_, out var goo) || goo.Value is not { IsValidObject: true } element)
        {
            Message = total > 0 ? RailingsText(total) : "no stairs";
            return;
        }
        if (element is not Stairs stairs)
            throw new RuntimeException("Stairs must be a Stairs element.");
        if (!stairs.Document.IsEquivalent(document))
            throw new RuntimeException("The stairs belongs to another document.");

        // Railing type: given, or the document default.
        ARDB.ElementId typeId;
        if (GhInputs.TryGet<RirTypes.ElementType>(this, DA, "Type", out var given))
        {
            if (given.Value is not RailingType railingType)
                throw new RuntimeException($"Type '{given.Nomen}' is not a railing type.");
            typeId = railingType.Id;
        }
        else
        {
            typeId = SlopedRailingFactory.DefaultRailingTypeId(document);
            if (typeId == ARDB.ElementId.InvalidElementId)
                throw new RuntimeException("The document has no railing type. Load a railing family first.");
        }

        var position = RailingPlacementPosition.Treads;
        if (GhInputs.TryGet(this, DA, "Position", out int userPosition))
        {
            if (!Enum.IsDefined(typeof(RailingPlacementPosition), userPosition) || (RailingPlacementPosition) userPosition == RailingPlacementPosition.Undefined)
                throw new RuntimeException($"Position must be {(int) RailingPlacementPosition.Treads} ({RailingPlacementPosition.Treads}) or {(int) RailingPlacementPosition.Stringer} ({RailingPlacementPosition.Stringer}).");
            position = (RailingPlacementPosition) userPosition;
        }
        else
        {
            var pi = Params.IndexOfInputParam("Position");
            if (pi >= 0 && Params.Input[pi].VolatileDataCount > 0)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "Position is not a number, Treads is used.");
        }

        // A stairs rebuilt earlier in this same solve lives in RIR's open chain: regenerate so its railings read right.
        if (document.IsModifiable)
        {
            try { document.Regenerate(); } catch (Exception) { /* a failed regenerate must not hide the railings; the factory reads what is there */ }
        }

        IReadOnlyList<Railing> railings = Array.Empty<Railing>();
        try
        {
            if (StairsRailingFactory.IsUpToDate(document, stairs, typeId, position))
            {
                railings = StairsRailingFactory.Existing(document, stairs);   // read-only: no transaction opened
            }
            else
            {
                UpdateDocument(document, () =>
                {
                    try { railings = StairsRailingFactory.Update(document, stairs, typeId, position); }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException) { throw new RuntimeException(e.Message); }
                });
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            throw new RuntimeException(e.Message);
        }

        DA.SetDataList(_Railings_, railings);
        total += railings.Count;
        Message = RailingsText(total);
    }

    static string RailingsText(int n) => n == 1 ? "1 railing" : $"{n} railings";

    int total;   // railings over all iterations of this solve

    protected override void BeforeSolveInstance()
    {
        total = 0;
        base.BeforeSolveInstance();
    }
}
