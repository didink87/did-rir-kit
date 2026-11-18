using System;
using System.Collections.Generic;
using System.Linq;
using DID.RirKit.Core;
using DID.RirKit.GH.Support;
using DID.RirKit.Revit;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using RhinoInside.Revit.GH.Components;
using RhinoInside.Revit.GH.ElementTracking;
using RhinoInside.Revit.GH.Exceptions;
using ARDB = Autodesk.Revit.DB;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;
using RirTypes = RhinoInside.Revit.GH.Types;

namespace DID.RirKit.GH.Components;

/// <summary>
/// Shared solve for Add Pipe Connection and Add Duct Connection: one network per solve, one tracked
/// fitting per joint. The derived component declares its inputs, which curve class it joins and the
/// fitting category its Lateral/Wye Fitting inputs must come from.
/// </summary>
public abstract class MepConnectionComponent : ElementTrackerComponent
{
    protected MepConnectionComponent(string name, string nickname, string description) :
        base(name, nickname, description, "RI Tools", "MEP")
    { }

    /// <summary>Name of the tree input that holds the curves ("Pipes", "Ducts").</summary>
    protected abstract string CurvesInputName { get; }
    /// <summary>Singular word for messages ("pipe", "duct").</summary>
    protected abstract string CurveNoun { get; }
    protected abstract Type CurveClass { get; }
    protected abstract ARDB.BuiltInCategory FittingCategory { get; }

    const string _Connections_ = "Connections";
    const string _Details_ = "Details";

    protected override ParamDefinition[] Outputs => outputs;
    static readonly ParamDefinition[] outputs =
    {
        new ParamDefinition
        (
            new RirParams.FamilyInstance
            {
                Name = _Connections_,
                NickName = "C",
                Description = "Main fitting of each joint. Null at open ends and where no fitting could be made",
                Access = GH_ParamAccess.list
            }
        ),
        new ParamDefinition
        (
            new Param_String
            {
                Name = _Details_,
                NickName = "D",
                Description = "One line per joint, aligned with Connections",
                Access = GH_ParamAccess.list
            }
        ),
    };

    /// <summary>Document and the curves tree, then Taps, Lateral Fitting and Wye Fitting at the end.</summary>
    protected static ParamDefinition[] BuildInputs(string curvesName, string curvesNick, string documentDescription,
                                                   string curvesDescription, ARDB.BuiltInCategory fittingCategory, string noun) => new[]
    {
        new ParamDefinition
        (
            new RirParams.Document
            {
                Name = "Document",
                NickName = "DOC",
                Description = documentDescription,
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new RirParams.HostObject
            {
                Name = curvesName,
                NickName = curvesNick,
                Description = curvesDescription,
                // Tree: Split Pipe Curves → Add Pipe/Duct gives one branch per curve, and a tee joins curves of
                // different branches, so every branch must be solved together in one iteration.
                Access = GH_ParamAccess.tree
            }, ParamRelevance.Binding
        ),
        new ParamDefinition
        (
            new Param_Boolean
            {
                Name = "Taps",
                NickName = "T",
                Description = $"True lets a {noun} that ends on the side of another {noun} join it with a tap. Default false",
                Optional = true,
                Access = GH_ParamAccess.item
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "Lateral Fitting",
                NickName = "LF",
                Description = "Fitting family for lateral joints. Empty picks one automatically",
                Optional = true,
                SelectedBuiltInCategory = fittingCategory
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "Wye Fitting",
                NickName = "WF",
                Description = "Fitting family for wye joints. Empty picks one automatically",
                Optional = true,
                SelectedBuiltInCategory = fittingCategory
            }, ParamRelevance.Occasional
        ),
    };

    readonly List<Joint> solvedJoints = new();

    // Across the iterations of one solve: fittings written back, every valid input curve, the document.
    readonly HashSet<ARDB.ElementId> writtenFittings = new();
    readonly List<ARDB.MEPCurve> solvedPipes = new();
    ARDB.Document? solvedDocument;
    bool useTaps;
    JoinOptions? joinOptions;

    /// <summary>
    /// GH stores each parameter's access in the file, so a definition saved when the curves were a list input
    /// would load as a list again and solve each branch separately. The curves input is always a tree input.
    /// </summary>
    public override bool Read(GH_IO.Serialization.GH_IReader reader)
    {
        var ok = base.Read(reader);
        var index = Params.IndexOfInputParam(CurvesInputName);
        if (index >= 0) Params.Input[index].Access = GH_ParamAccess.tree;
        return ok;
    }

    protected override void BeforeSolveInstance()
    {
        solvedJoints.Clear();
        writtenFittings.Clear();
        solvedPipes.Clear();
        solvedDocument = null;
        base.BeforeSolveInstance();
    }

    protected override void AfterSolveInstance()
    {
        // Before base: the tracking streams and the transaction chain are still open here, and this also
        // runs when no iteration did (a wired curves input with no data is never optional in RIR's ZUI).
        ReleaseDroppedFittings();
        base.AfterSolveInstance();
        Message = JointClassifier.Summarize(solvedJoints);
    }

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var docGoo) || !docGoo.IsValid) return;
        var doc = docGoo.Value;
        solvedDocument = doc;

        // Empty Taps = false, empty fitting = automatic. A family of the wrong category fails with a message.
        useTaps = GhInputs.TryGet(this, DA, "Taps", out bool taps) && taps;
        joinOptions = new JoinOptions(FittingFrom("Lateral Fitting", DA), FittingFrom("Wye Fitting", DA));

        // One network per solve: every branch of the curves tree, flattened in path order.
        GhInputs.TryGetFlatTree<RirTypes.Element>(this, DA, CurvesInputName, out var goos);
        var pipes = ValidCurves(goos, doc);
        solvedPipes.AddRange(pipes);

        var fittings = new List<ARDB.FamilyInstance?>();
        var details = new List<string>();

        if (pipes.Count > 0)
            UpdateDocument(doc, () => JoinAll(doc, pipes, fittings, details));

        DA.SetDataList(_Connections_, fittings);
        DA.SetDataList(_Details_, details);
    }

    /// <summary>
    /// After every position was written: the fittings tracked by the previous solve that were not written
    /// back (their joint is gone, or the input is empty). RIR's tracking deletes only the fitting itself;
    /// release its reducers with it, then put the curve ends they trimmed back to their source points.
    /// Fittings written this solve are never touched.
    /// </summary>
    void ReleaseDroppedFittings()
    {
        var doc = solvedDocument ?? (RirParams.Document.TryGetCurrentDocument(this, out var current) ? current.Value : null);
        if (doc is null || !doc.IsValidObject) return;

        try
        {
            var dropped = Params.TrackedElements<ARDB.FamilyInstance>(_Connections_, doc)
                .Where(f => f is { IsValidObject: true } && !writtenFittings.Contains(f.Id)).ToList();
            var alive = solvedPipes.Where(p => p.IsValidObject).ToList();
            if (dropped.Count == 0 && alive.Count == 0) return;

            UpdateDocument(doc, () =>
            {
                int released = 0;
                foreach (var old in dropped)
                    released += PipeJoiner.ReleasePrevious(old, writtenFittings);

                if (alive.Count == 0) return;
                doc.Regenerate();
                if (PipeJoiner.RestoreTrimmedFreeEnds(alive, doc.Application.VertexTolerance) > 0 || released > 0)
                    doc.Regenerate();
            });
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Fittings no longer used could not be released: {e.Message}");
        }
    }

    /// <summary>Restore → Regenerate → CollectEnds → Classify → Join per joint, one tracked position per joint that is not an open end.</summary>
    void JoinAll(ARDB.Document doc, List<ARDB.MEPCurve> pipes, List<ARDB.FamilyInstance?> fittings, List<string> details)
    {
        // Restore reads connectors, so curves made or moved upstream must be regenerated first.
        doc.Regenerate();
        PipeJoiner.RestoreTrimmedFreeEnds(pipes, doc.Application.VertexTolerance);
        doc.Regenerate();

        // CollectEnds works in feet, so the classifier tolerance is in feet too. Bodies (for taps) only when asked.
        var ends = PipeJoiner.CollectEnds(pipes);
        var joints = JointClassifier.Classify(ends, doc.Application.VertexTolerance * 10, Tolerances.Angle,
            useTaps ? PipeJoiner.CollectBodies(pipes) : null);
        solvedJoints.AddRange(joints);

        int unsupported = 0;
        foreach (var joint in joints)
        {
            // Open ends own no tracked position; Join only describes them and touches nothing.
            if (joint.Kind == JointKind.OpenEnd)
            {
                fittings.Add(null);
                details.Add(PipeJoiner.Join(doc, joint, pipes, null, null, joinOptions).Detail);
                continue;
            }
            if (joint.Kind == JointKind.Unsupported) unsupported++;

            // Joints come in a deterministic spatial order. Each joint that is not an open end owns
            // exactly one tracked position: one read, then one write, on every path.
            Params.ReadTrackedElement(_Connections_, doc, out ARDB.FamilyInstance? previous);

            // On an unexpected exception the previous fitting is written back, as ReconstructElement does.
            var fitting = previous;
            try
            {
                // Join releases a previous fitting it does not keep, with its reducers.
                var result = PipeJoiner.Join(doc, joint, pipes, previous, writtenFittings, joinOptions);
                fitting = result.Fitting;
                fittings.Add(result.Fitting);
                details.Add(result.Detail);
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                // Routing preflight and New*Fitting failures: this joint gets no fitting, the others carry on.
                fitting = null;
                var detail = $"{PipeJoiner.Describe(joint)} · failed: {e.Message}";
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, detail);
                fittings.Add(null);
                details.Add(detail);
            }
            finally
            {
                if (fitting is { IsValidObject: false }) fitting = null;
                if (fitting is not null) writtenFittings.Add(fitting.Id);
                Params.WriteTrackedElement(_Connections_, doc, fitting!);
            }
        }

        if (unsupported > 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"{unsupported} joint{(unsupported == 1 ? " is" : "s are")} not supported and got no fitting. See Details.");
    }

    /// <summary>
    /// Curves of <paramref name="doc"/> in input order, each once. Nulls, wrong kinds, curves of another
    /// document and repeats are dropped with one warning per kind giving the count.
    /// </summary>
    List<ARDB.MEPCurve> ValidCurves(IReadOnlyList<RirTypes.Element> goos, ARDB.Document doc)
    {
        var items = goos.Select(g => g?.Value).ToList();
        List<ARDB.MEPCurve> curves;
        int invalid, otherDocument, repeated;
        if (CurveClass == typeof(ARDB.Mechanical.Duct))
        {
            var r = MepCurveFilter.Filter<ARDB.Mechanical.Duct>(items, doc);
            curves = r.Valid.Cast<ARDB.MEPCurve>().ToList();
            (invalid, otherDocument, repeated) = (r.Invalid, r.OtherDocument, r.Repeated);
        }
        else
        {
            var r = MepCurveFilter.Filter<ARDB.Plumbing.Pipe>(items, doc);
            curves = r.Valid.Cast<ARDB.MEPCurve>().ToList();
            (invalid, otherDocument, repeated) = (r.Invalid, r.OtherDocument, r.Repeated);
        }

        var noun = CurveNoun;
        if (invalid > 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"{invalid} item{(invalid == 1 ? " is" : "s are")} not a {noun} and {(invalid == 1 ? "was" : "were")} ignored.");
        if (otherDocument > 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"{otherDocument} {noun}{(otherDocument == 1 ? " belongs" : "s belong")} to another document and {(otherDocument == 1 ? "was" : "were")} ignored. Connect 'Document' to choose the target document.");
        if (repeated > 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, $"{repeated} {noun}{(repeated == 1 ? " appears" : "s appear")} more than once; each {noun} is used once.");
        return curves;
    }

    /// <summary>The family on a fitting input; null when the input is empty. Throws when it is not a fitting of this component's category.</summary>
    ARDB.FamilySymbol? FittingFrom(string name, IGH_DataAccess DA)
    {
        if (!GhInputs.TryGet<RirTypes.ElementType>(this, DA, name, out var goo)) return null;
        if (goo.Value is ARDB.FamilySymbol symbol && symbol.Category?.BuiltInCategory == FittingCategory) return symbol;
        var kind = FittingCategory == ARDB.BuiltInCategory.OST_DuctFitting ? "duct" : "pipe";
        throw new RuntimeException($"{name} '{goo.Nomen}' is not a {kind} fitting family.");
    }
}
