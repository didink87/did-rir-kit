using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using DID.RirKit.Core;

namespace DID.RirKit.Revit;

/// <summary>Input of a sloped railing. Feet, absolute Z.</summary>
public sealed record SlopedRailingSpec(
    IReadOnlyList<XYZ> Center, bool Closed, double HalfWidth,
    ElementId RailingTypeId, ElementId HostTypeId, ElementId LevelId, string Signature);

/// <summary>
/// Revit refuses railings on non-horizontal paths, so a thin floor strip along the path is shaped to
/// the path's Z and a flat railing is hosted on it, which makes the railing follow the slope.
/// </summary>
public static class SlopedRailingFactory
{
    public const string HostComment = "DID Sloped Railing host";

    public static ElementId DefaultRailingTypeId(Document doc)
    {
        var id = doc.GetDefaultElementTypeId(ElementTypeGroup.StairsRailingType);
        if (id != ElementId.InvalidElementId && doc.GetElement(id) is RailingType) return id;
        var first = new FilteredElementCollector(doc).OfClass(typeof(RailingType)).Cast<RailingType>()
            .OrderBy(t => t.Name, StringComparer.Ordinal).FirstOrDefault();
        return first?.Id ?? ElementId.InvalidElementId;
    }

    public static ElementId ThinnestFloorTypeId(Document doc)
    {
        var best = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>()
            .Where(t => !t.IsFoundationSlab)
            .OrderBy(t => t.GetCompoundStructure()?.GetWidth() ?? double.MaxValue)
            .ThenBy(t => t.Name, StringComparer.Ordinal)
            .FirstOrDefault();
        return best?.Id ?? ElementId.InvalidElementId;
    }

    public static string? Validate(Document doc, SlopedRailingSpec spec)
    {
        var pts = spec.Center.Select(p => new Vec3(p.X, p.Y, p.Z)).ToList();
        var segs = new List<PathSeg>();
        for (var i = 0; i + 1 < pts.Count; i++) segs.Add(Seg(pts[i], pts[i + 1]));
        if (spec.Closed && pts.Count > 2) segs.Add(Seg(pts[pts.Count - 1], pts[0]));
        var app = doc.Application;
        return RailPath.Validate(segs, app.VertexTolerance, app.ShortCurveTolerance, app.AngleTolerance);
    }

    private static PathSeg Seg(Vec3 a, Vec3 b) => new(SegKind.Line, a, (a + b) * 0.5, b);

    public static Floor CreateHost(Document doc, SlopedRailingSpec spec)
    {
        var message = Validate(doc, spec);
        if (message is not null) throw new ArgumentException(message);

        var level = (Level)doc.GetElement(spec.LevelId);
        var center = spec.Center.Select(p => new Vec3(p.X, p.Y, p.Z)).ToList();
        var (left, right) = StripMath.Edges(center, spec.HalfWidth, spec.Closed);
        var minZ = spec.Center.Min(p => p.Z);

        var loops = new List<CurveLoop>();
        if (spec.Closed)
        {
            loops.Add(LoopOf(left, minZ));
            loops.Add(LoopOf(right, minZ));
        }
        else
        {
            var pts = new List<Vec3>(left);
            for (var i = right.Length - 1; i >= 0; i--) pts.Add(right[i]);
            loops.Add(LoopOf(pts, minZ));
        }

        var floor = Floor.Create(doc, loops, spec.HostTypeId, spec.LevelId);
        floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM)?.Set(minZ - level.Elevation);
        floor.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(HostComment);
        doc.Regenerate();

        floor.GetSlabShapeEditor().Enable();
        doc.Regenerate();
        var editor = floor.GetSlabShapeEditor(); // the editor from before Enable() reads no vertices

        var edgePoints = left.Concat(right).ToList();
        var tol = doc.Application.VertexTolerance * 10;
        foreach (SlabShapeVertex v in editor.SlabShapeVertices)
        {
            var p = v.Position;
            var match = edgePoints
                .Select(e => (E: e, D: Math.Sqrt((e.X - p.X) * (e.X - p.X) + (e.Y - p.Y) * (e.Y - p.Y))))
                .OrderBy(x => x.D).First();
            if (match.D > tol) throw new InvalidOperationException("Host vertex has no matching strip point.");
            editor.ModifySubElement(v, match.E.Z - minZ);
        }
        doc.Regenerate();
        return floor;
    }

    public static Railing CreateRailing(Document doc, SlopedRailingSpec spec, Floor host)
    {
        var level = (Level)doc.GetElement(spec.LevelId);
        var railing = Railing.Create(doc, PathLoop(spec, level), spec.RailingTypeId, spec.LevelId);
        railing.get_Parameter(BuiltInParameter.STAIRS_RAILING_HEIGHT_OFFSET)?.Set(0.0);
        railing.HostId = host.Id;
        RailingSource.Write(railing, spec.Signature);
        doc.Regenerate();
        return railing;
    }

    public static void Rehost(Railing railing, SlopedRailingSpec spec, Floor host)
    {
        var doc = railing.Document;
        var level = (Level)doc.GetElement(spec.LevelId);
        if (railing.GetTypeId() != spec.RailingTypeId) railing.ChangeTypeId(spec.RailingTypeId);
        // The base level parameter is read-only while the railing is hosted, so only touch it on change.
        var levelParam = railing.get_Parameter(BuiltInParameter.STAIRS_RAILING_BASE_LEVEL_PARAM);
        if (levelParam is not null && levelParam.AsElementId() != spec.LevelId)
        {
            railing.HostId = ElementId.InvalidElementId;
            levelParam.Set(spec.LevelId);
        }
        railing.SetPath(PathLoop(spec, level));
        railing.HostId = host.Id;
        RailingSource.Write(railing, spec.Signature);
        doc.Regenerate();
    }

    private static CurveLoop PathLoop(SlopedRailingSpec spec, Level level)
    {
        var pts = spec.Center.Select(p => new XYZ(p.X, p.Y, level.Elevation)).ToList();
        var loop = new CurveLoop();
        for (var i = 0; i + 1 < pts.Count; i++) loop.Append(Line.CreateBound(pts[i], pts[i + 1]));
        if (spec.Closed && pts.Count > 2) loop.Append(Line.CreateBound(pts[pts.Count - 1], pts[0]));
        return loop;
    }

    // Closed polygon loop at constant Z.
    private static CurveLoop LoopOf(IReadOnlyList<Vec3> pts, double z)
    {
        var loop = new CurveLoop();
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            loop.Append(Line.CreateBound(new XYZ(a.X, a.Y, z), new XYZ(b.X, b.Y, z)));
        }
        return loop;
    }
}
