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

    protected override void RegisterInputParams(GH_InputParamManager manager) =>
        manager.AddCurveParameter(_Curves_, "C", "Straight curves, polylines or polycurves made of straight segments", GH_ParamAccess.list);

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

        var pieces = SegmentSplitter.SplitAtTouchingEndpoints(segments, tolerance, minLength);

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

        IEnumerable<Curve> parts = curve is PolyCurve poly ? poly.DuplicateSegments() : new[] { curve };
        if (curve is not PolyCurve && curve.TryGetPolyline(out Polyline polyline) && polyline.Count > 2)
            parts = polyline.GetSegments().Select(s => (Curve) new LineCurve(s));

        foreach (var part in parts)
        {
            if (!Conversions.TryGetLine(part, tolerance, out var line)) return false;
            lines.Add(line);
        }

        return lines.Count > 0;
    }
}
