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
using ARDB = Autodesk.Revit.DB;
using GhInputs = DID.RirKit.GH.Support.Inputs;
using RirParams = RhinoInside.Revit.GH.Parameters;
using RirTypes = RhinoInside.Revit.GH.Types;

namespace DID.RirKit.GH.Components;

public class AddPipeConnection : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("933B9801-18A5-49F2-A041-0D4BACF00175");
    protected override System.Drawing.Bitmap Icon => Icons.Get("PipeConnection");

    public AddPipeConnection() : base
    (
        name: "Add Pipe Connection",
        nickname: "PipeConn",
        description: "Adds a fitting wherever the given pipes meet: elbow, tee, cross, transition or union. A fitting that already connects a joint exactly is kept",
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
                Description = "Document the pipes belong to. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            new RirParams.HostObject
            {
                Name = "Pipes",
                NickName = "P",
                Description = "Pipes to connect. All branches form one network: pipe ends that meet at one point form one joint",
                // Tree: Split Pipe Curves → Add Pipe gives one branch per curve, and a tee joins pipes of
                // different branches, so every branch must be solved together in one iteration.
                Access = GH_ParamAccess.tree
            }, ParamRelevance.Binding
        ),
    };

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

    const string _Connections_ = "Connections";
    const string _Details_ = "Details";

    readonly List<Joint> solvedJoints = new();

    // Across the iterations of one solve: fittings written back, every valid input pipe, the document.
    readonly HashSet<ARDB.ElementId> writtenFittings = new();
    readonly List<ARDB.Plumbing.Pipe> solvedPipes = new();
    ARDB.Document? solvedDocument;

    /// <summary>
    /// GH stores each parameter's access in the file, so a definition saved when Pipes was a list input
    /// would load as a list again and solve each branch separately. Pipes is always a tree input.
    /// </summary>
    public override bool Read(GH_IO.Serialization.GH_IReader reader)
    {
        var ok = base.Read(reader);
        var index = Params.IndexOfInputParam("Pipes");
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
        // runs when no iteration did (a wired Pipes input with no data is never optional in RIR's ZUI).
        ReleaseDroppedFittings();
        base.AfterSolveInstance();
        Message = JointClassifier.Summarize(solvedJoints);
    }

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var docGoo) || !docGoo.IsValid) return;
        var doc = docGoo.Value;
        solvedDocument = doc;

        // One network per solve: every branch of the Pipes tree, flattened in path order.
        GhInputs.TryGetFlatTree<RirTypes.Element>(this, DA, "Pipes", out var goos);
        var pipes = ValidPipes(goos, doc);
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
    /// release its reducers with it, then put the pipe ends they trimmed back to their source points.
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
    void JoinAll(ARDB.Document doc, List<ARDB.Plumbing.Pipe> pipes, List<ARDB.FamilyInstance?> fittings, List<string> details)
    {
        // Restore reads connectors, so pipes made or moved upstream must be regenerated first.
        doc.Regenerate();
        PipeJoiner.RestoreTrimmedFreeEnds(pipes, doc.Application.VertexTolerance);
        doc.Regenerate();

        // CollectEnds works in feet, so the classifier tolerance is in feet too.
        var ends = PipeJoiner.CollectEnds(pipes);
        var joints = JointClassifier.Classify(ends, doc.Application.VertexTolerance * 10, Tolerances.Angle);
        solvedJoints.AddRange(joints);

        int unsupported = 0;
        foreach (var joint in joints)
        {
            // Open ends own no tracked position; Join only describes them and touches nothing.
            if (joint.Kind == JointKind.OpenEnd)
            {
                fittings.Add(null);
                details.Add(PipeJoiner.Join(doc, joint, pipes, null).Detail);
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
                var result = PipeJoiner.Join(doc, joint, pipes, previous, writtenFittings);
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
    /// Pipes of <paramref name="doc"/> in input order, each once. Nulls, non-pipes, pipes of another
    /// document and repeats are dropped with one warning per kind giving the count.
    /// </summary>
    List<ARDB.Plumbing.Pipe> ValidPipes(IReadOnlyList<RirTypes.Element> goos, ARDB.Document doc)
    {
        var pipes = new List<ARDB.Plumbing.Pipe>(goos.Count);
        var seen = new HashSet<ARDB.ElementId>();
        int invalid = 0, otherDocument = 0, repeated = 0;
        foreach (var goo in goos)
        {
            if (goo?.Value is not ARDB.Plumbing.Pipe { IsValidObject: true } pipe) { invalid++; continue; }
            if (!pipe.Document.Equals(doc)) { otherDocument++; continue; }
            if (!seen.Add(pipe.Id)) { repeated++; continue; }
            pipes.Add(pipe);
        }

        if (invalid > 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"{invalid} item{(invalid == 1 ? " is" : "s are")} not a pipe and {(invalid == 1 ? "was" : "were")} ignored.");
        if (otherDocument > 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"{otherDocument} pipe{(otherDocument == 1 ? " belongs" : "s belong")} to another document and {(otherDocument == 1 ? "was" : "were")} ignored. Connect 'Document' to choose the target document.");
        if (repeated > 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, $"{repeated} pipe{(repeated == 1 ? " appears" : "s appear")} more than once; each pipe is used once.");
        return pipes;
    }
}
