using System;
using System.Collections.Generic;
using System.Linq;
using DID.RirKit.Core;
using DID.RirKit.GH.Support;
using DID.RirKit.Revit;
using Grasshopper.Kernel;
using Rhino.Geometry;
using RhinoInside.Revit.Convert.Geometry;
using RhinoInside.Revit.GH.Components;
using RhinoInside.Revit.GH.ElementTracking;
using RhinoInside.Revit.GH.Exceptions;
using ARDB = Autodesk.Revit.DB;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;
using RirTypes = RhinoInside.Revit.GH.Types;

namespace DID.RirKit.GH.Components;

/// <summary>
/// Shared solve of the bolt and anchor components: one DirectShape fastener per point through steel plates
/// made by DID Steel Plate RIR (bolts also take plates made by DID Curved Steel Plate RIR). An unchanged signature keeps the element.
/// </summary>
public abstract class AddSteelFastenerBase : ElementTrackerComponent
{
    protected AddSteelFastenerBase(string name, string nickname, string description) :
        base(name, nickname, description, "DID", "Struktur")
    { }

    protected abstract SteelKind Kind { get; }
    protected abstract string OutputName { get; }

    /// <summary>Name of the input that carries the host plate(s).</summary>
    protected abstract string HostInputName { get; }

    /// <summary>Default diameter in millimetres.</summary>
    protected abstract double DefaultDiameterMm { get; }

    /// <summary>Default length in millimetres (anchors only).</summary>
    protected virtual double DefaultLengthMm => 0;

    /// <summary>Builds the shape from the placement (lengths in feet) and returns it with the signature kind and length-or-grip value.</summary>
    protected abstract (IList<ARDB.GeometryObject> Shape, double LengthOrGrip, string SignatureKind) Build(FastenerFrame frame, double grip, double diameter, double length, ARDB.ElementId materialId);

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var doc) || !doc.IsValid) return;

        var document = doc.Value;

        ReconstructElement<ARDB.Element>
        (
            document, OutputName, old =>
            {
                var hosts = ReadHosts(DA, out var skippedHosts);
                if (hosts.Count == 0) return null!;
                if (!GhInputs.TryGet<Point3d>(this, DA, "Point", out var point)) return null!;

                var plates = new List<HostPlate>();
                if (skippedHosts > 0)
                    AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"{skippedHosts} plate(s) in Connect are empty or deleted and were skipped.");
                foreach (var host in hosts)
                    plates.Add(ReadPlate(host, plates.Count));

                var diameter = GhInputs.TryGet(this, DA, "Diameter", out double d) ? d : GeometryDecoder.ToModelLength(DefaultDiameterMm / 304.8);
                if (!(diameter > 0))
                    throw new RuntimeException("Diameter must be greater than zero.");

                var length = 0.0;
                if (Kind == SteelKind.Anchor)
                {
                    length = GhInputs.TryGet(this, DA, "Length", out double l) ? l : GeometryDecoder.ToModelLength(DefaultLengthMm / 304.8);
                    if (!(length > 0))
                        throw new RuntimeException("Length must be greater than zero.");
                }

                var materialId = ARDB.ElementId.InvalidElementId;
                if (GhInputs.TryGet<RirTypes.Material>(this, DA, "Material", out var material) && material.IsValid)
                    materialId = material.Value.Id;

                // Rhino model units -> feet
                var p = new Vec3
                (
                    GeometryEncoder.ToInternalLength(point.X),
                    GeometryEncoder.ToInternalLength(point.Y),
                    GeometryEncoder.ToInternalLength(point.Z)
                );
                Vec3? axis = null;
                if (GhInputs.TryGet<Vector3d>(this, DA, "Direction", out var direction) && direction.IsValid && direction.Length > 0)
                    axis = new Vec3(direction.X, direction.Y, direction.Z);

                var diameterFeet = GeometryEncoder.ToInternalLength(diameter);
                var lengthFeet = GeometryEncoder.ToInternalLength(length);
                var tol = document.Application.VertexTolerance;
                try { SteelShapes.ValidateFastenerDiameter(diameterFeet, document.Application.ShortCurveTolerance); }
                catch (ArgumentException e) { throw new RuntimeException(e.Message); }

                FastenerFrame frame;
                IList<ARDB.GeometryObject> shape;
                double sigLength;
                double? sigGrip = null;
                string kind;
                try
                {
                    double grip;
                    (frame, grip) = plates.Any(h => h.Curved is not null) ?
                        ThroughCurvedPlates(p, axis, plates, tol) :
                        FastenerPlacement.ThroughPlates(p, axis, plates.Select(h => h.Flat!).ToList(), tol);
                    (shape, sigLength, kind) = Build(frame, grip, diameterFeet, lengthFeet, materialId);
                    if (Kind == SteelKind.Anchor) sigGrip = grip;
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
                {
                    throw new RuntimeException(e.Message);
                }

                var signature = SteelSignature.Fastener(kind, frame, diameterFeet, sigLength, materialId.Value, tol, sigGrip);
                var typeName = SteelDirectShape.TypeName(Kind, diameterFeet * 304.8, lengthFeet * 304.8);
                Message = typeName;

                ARDB.Element fastener;
                if (SteelDirectShape.IsUnchanged(old, signature))
                {
                    fastener = old;
                }
                else
                {
                    try { fastener = SteelDirectShape.CreateOrUpdate(document, old, Kind, shape, typeName, signature, string.Empty); }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
                    {
                        throw new RuntimeException(e.Message);
                    }
                }

                DA.SetData(OutputName, fastener);
                return fastener;
            }
        );
    }

    /// <summary>One plate of Connect or Host: exactly one of the two is set. <c>Curved</c> is in feet.</summary>
    private readonly record struct HostPlate(PlateRecord? Flat, (Brep Unholed, Brep Base)? Curved);

    private HostPlate ReadPlate(ARDB.Element host, int index)
    {
        // The curved payload first: a curved plate also carries the flat source, with an empty plate record.
        if (CurvedPlateSource.TryRead(host, out var payload))
        {
            if (Kind == SteelKind.Anchor)
                throw new RuntimeException("Anchors do not support curved plates yet.");
            try { return new HostPlate(null, CurvedPlatePayload.Parse(payload)); }
            catch (ArgumentException e)
            {
                throw new RuntimeException($"Plate {index}: {e.Message} Recreate it with DID Curved Steel Plate RIR.");
            }
        }

        if (!SteelSource.TryReadPlate(host, out var plate))
            throw new RuntimeException(Kind == SteelKind.Anchor ?
                "Host must be a plate made by DID Steel Plate RIR." :
                "Host must be a plate made by DID Steel Plate RIR or DID Curved Steel Plate RIR.");
        return new HostPlate(plate, null);
    }

    /// <summary>
    /// <see cref="FastenerPlacement.ThroughPlates"/> for a list with at least one curved plate. Everything is in feet, and
    /// every span, flat or curved, is measured from <paramref name="point"/> along the same unit axis.
    /// </summary>
    private static (FastenerFrame Frame, double Grip) ThroughCurvedPlates(Vec3 point, Vec3? axis, IReadOnlyList<HostPlate> plates, double tol)
    {
        var origin = point.ToPoint3d();
        var direction = axis ?? (plates[0].Curved is { } first ?
            CurvedPlateGeometry.NormalNear(first.Base, origin).ToVec3() :
            plates[0].Flat!.Outline.Normal);
        var a = direction.Unit();
        if (a == Vec3.Zero) throw new ArgumentException("The fastener axis has zero length.");

        var spans = new AxisSpan[plates.Count];
        for (var i = 0; i < plates.Count; i++)
        {
            if (plates[i].Curved is { } curved)
            {
                try { spans[i] = CurvedPlateGeometry.Span(curved.Unholed, origin, new Vector3d(a.X, a.Y, a.Z), tol); }
                catch (ArgumentException e) { throw new ArgumentException($"Plate {i}: {e.Message}"); }
            }
            else
                spans[i] = FastenerPlacement.SpanThroughPlate(point, a, plates[i].Flat!, i, tol);
        }

        // Frame normalises the axis itself: passing the raw direction gives the same unit axis as the spans.
        return FastenerSpans.Frame(point, direction, spans);
    }

    private List<ARDB.Element> ReadHosts(IGH_DataAccess DA, out int skipped)
    {
        skipped = 0;
        var hosts = new List<ARDB.Element>();
        if (Kind == SteelKind.Bolt)
        {
            if (GhInputs.TryGetList<RirTypes.GraphicalElement>(this, DA, HostInputName, out var list))
            {
                hosts.AddRange(list.Where(h => h is not null && h.IsValid).Select(h => h.Value));
                skipped = list.Count - hosts.Count;
            }
        }
        else if (GhInputs.TryGet<RirTypes.GraphicalElement>(this, DA, HostInputName, out var single) && single.IsValid)
        {
            hosts.Add(single.Value);
        }
        return hosts;
    }
}
