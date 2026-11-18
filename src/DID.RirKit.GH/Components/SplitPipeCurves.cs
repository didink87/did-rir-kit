using System;
using System.Collections.Generic;
using System.Linq;
using DID.RirKit.Core;
using DID.RirKit.GH.Support;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Types;
using Rhino.Geometry;
using RhinoInside.Revit.GH.Components;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;

namespace DID.RirKit.GH.Components;

/// <summary>
/// Breaks curves into straight pieces that meet end to end, so every pipe segment has a junction only at its ends.
/// Does not touch the Revit document.
/// </summary>
public class SplitPipeCurves : Component
{
    public override Guid ComponentGuid => new("FF0307E5-BE5C-479F-A8A0-354C6379D0BB");
    protected override System.Drawing.Bitmap Icon => Icons.Get("SplitPipeCurves");

    public SplitPipeCurves() : base
    (
        name: "Split Pipe Curves",
        nickname: "SplitPC",
        description: "Explodes polylines into straight segments and splits every segment at the points where another curve's end touches it, so each piece can become one pipe",
        category: "RI Tools",
        subCategory: "MEP"
    )
    { }

    const string _Curves_ = "Curves";
    const string _SplitAtTouch_ = "Split At Touch";
    const string _SplitAtTouchDescription = "True (default) also splits every segment where another curve's end touches it. False only breaks polylines and polycurves into segments";

    protected override void RegisterInputParams(GH_InputParamManager manager)
    {
        manager.AddCurveParameter(_Curves_, "C", "Straight curves, polylines or polycurves made of straight segments", GH_ParamAccess.list);
        AddSplitAtTouchInput(manager);
    }

    static void AddSplitAtTouchInput(GH_InputParamManager manager)
    {
        var index = manager.AddBooleanParameter(_SplitAtTouch_, "S", _SplitAtTouchDescription, GH_ParamAccess.item, true);
        manager[index].Optional = true;
    }

    /// <summary>
    /// A definition saved before Split At Touch existed has one input. It still loads: the missing input
    /// is added at the end with the default (true), which gives the old behaviour.
    /// </summary>
    public override bool Read(GH_IO.Serialization.GH_IReader reader)
    {
        var ok = base.Read(reader);
        if (Params.IndexOfInputParam(_SplitAtTouch_) < 0)
        {
            var param = new Param_Boolean
            {
                Name = _SplitAtTouch_,
                NickName = "S",
                Description = _SplitAtTouchDescription,
                Access = GH_ParamAccess.item,
                Optional = true
            };
            param.SetPersistentData(true);
            Params.RegisterInputParam(param);
            Params.OnParametersChanged();
        }
        return ok;
    }

    protected override void RegisterOutputParams(GH_OutputParamManager manager) =>
        manager.AddCurveParameter(_Curves_, "C", "Pieces of each input curve. One branch {iteration; index} per input curve, in input order", GH_ParamAccess.tree);

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetCurrentDocument(this, out var doc)) return;
        if (!GhInputs.TryGetList(this, DA, _Curves_, out List<Curve> curves)) return;

        var tolerance = Rhino.RhinoDoc.ActiveDoc?.ModelAbsoluteTolerance ?? Tolerances.Vertex(doc.Value);
        var minLength = Tolerances.ShortCurve(doc.Value);

        // Every straight segment of every curve, tagged with the index of the curve it came from.
        var segments = new List<Segment3>();
        var owners = new List<int>();
        for (int i = 0; i < curves.Count; ++i)
        {
            if (!TryExplode(curves[i], tolerance, out var lines))
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Curve {i} is not straight and was skipped. Pipes must be straight segments.");
                continue;
            }

            foreach (var line in lines)
            {
                segments.Add(new Segment3(line.From.ToVec3(), line.To.ToVec3()));
                owners.Add(i);
            }
        }

        // Empty (or missing) Split At Touch = true, the behaviour before the input existed.
        bool splitAtTouch = !GhInputs.TryGet(this, DA, _SplitAtTouch_, out bool touch) || touch;

        // False: only the polyline/polycurve pieces, each curve's segments left as they are.
        IReadOnlyList<IReadOnlyList<Segment3>> pieces = splitAtTouch
            ? SegmentSplitter.SplitAtTouchingEndpoints(segments, tolerance, minLength)
            : segments.Select(segment => (IReadOnlyList<Segment3>) new[] { segment }).ToList();

        var tree = new GH_Structure<GH_Curve>();
        for (int i = 0; i < curves.Count; ++i)
            tree.EnsurePath(new GH_Path(DA.Iteration, i));

        int count = 0;
        for (int s = 0; s < pieces.Count; ++s)
        {
            var path = new GH_Path(DA.Iteration, owners[s]);
            foreach (var piece in pieces[s])
            {
                tree.Append(new GH_Curve(new LineCurve(piece.A.ToPoint3d(), piece.B.ToPoint3d())), path);
                ++count;
            }
        }

        DA.SetDataTree(0, tree);
        Message = $"{curves.Count} curves → {count} segments";
    }

    /// <summary>The straight segments of <paramref name="curve"/>; false when it is null, invalid or has a non-straight segment.</summary>
    static bool TryExplode(Curve? curve, double tolerance, out List<Line> lines)
    {
        lines = new List<Line>();
        if (curve is null || !curve.IsValid) return false;

        if (!CollectLines(curve, tolerance, lines, 0)) return false;

        return lines.Count > 0;
    }

    /// <summary>Appends the straight segments of <paramref name="curve"/>; handles polylines, joined polylines and nested polycurves.</summary>
    static bool CollectLines(Curve curve, double tolerance, List<Line> lines, int depth)
    {
        if (curve is null || !curve.IsValid || depth > 8) return false;

        if (curve.TryGetPolyline(out Polyline polyline) && polyline.Count > 1)
        {
            foreach (var segment in polyline.GetSegments())
            {
                if (!segment.IsValid || segment.Length <= tolerance) return false;
                lines.Add(segment);
            }
            return true;
        }

        if (curve is PolyCurve poly)
        {
            var nestedFree = (PolyCurve) poly.DuplicateCurve();
            nestedFree.RemoveNesting();
            foreach (var part in nestedFree.DuplicateSegments())
                if (!CollectLines(part, tolerance, lines, depth + 1)) return false;
            return true;
        }

        if (!Conversions.TryGetLine(curve, tolerance, out var line)) return false;
        lines.Add(line);
        return true;
    }
}
