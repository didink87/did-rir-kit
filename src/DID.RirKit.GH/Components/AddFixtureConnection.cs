using System;
using System.Collections.Generic;
using System.Linq;
using DID.RirKit.GH.Support;
using DID.RirKit.Revit;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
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
/// Revit's "Connect Into" for one fixture per iteration: from each piping connector a drop, an armover and a
/// tap into the nearest branch pipe of the same system classification. Each iteration owns a fixed set of
/// tracked positions: MaxConnectors slots × (drop, arm) under Pipes and × (elbow, tap) under Fittings.
/// </summary>
public class AddFixtureConnection : ElementTrackerComponent
{
    public override Guid ComponentGuid => new("228C50F4-3ED0-415E-AFE6-1AE7A010A548");
    protected override System.Drawing.Bitmap Icon => Icons.Get("FixtureConnection");

    public AddFixtureConnection() : base
    (
        name: "Add Fixture Connection",
        nickname: "FixCon",
        description: "Connects each piping connector of a fixture (sprinkler, plumbing fixture, equipment) to the nearest pipe of the same system classification: a drop out of the connector, an armover and a tap. The branch pipe is never split or moved",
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
                Description = "Document of the fixture and pipes. Empty uses the active Revit document",
                Optional = true
            }, ParamRelevance.Occasional
        ),
        new ParamDefinition
        (
            // FamilyInstance, not HostObject: RIR's HostObject parameter only accepts ARDB.HostObject (walls,
            // pipes, ...), and sprinklers or plumbing fixtures are family instances.
            new RirParams.FamilyInstance
            {
                Name = "Fixture",
                NickName = "F",
                Description = "Family instance with pipe connectors (sprinkler, plumbing fixture, mechanical equipment, pipe accessory)",
                Access = GH_ParamAccess.item
            }
        ),
        new ParamDefinition
        (
            new RirParams.HostObject
            {
                Name = "Pipes",
                NickName = "P",
                Description = "Branch pipes the fixture may connect to. Each connector picks the nearest pipe of its own system classification",
                Access = GH_ParamAccess.list
            }
        ),
        new ParamDefinition
        (
            new RirParams.ElementType
            {
                Name = "Pipe Type",
                NickName = "PT",
                Description = "Pipe type of the drop and armover. Empty uses the type of the branch pipe",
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
                Description = "Armover diameter in Rhino model units. Empty uses the fixture connector size. The drop always takes the connector size",
                Optional = true
            }, ParamRelevance.Primary
        ),
        new ParamDefinition
        (
            new Param_Number
            {
                Name = "Max Distance",
                NickName = "MD",
                Description = "Longest armover in Rhino model units. Pipes farther away are ignored. Default 2 m",
                Optional = true
            }, ParamRelevance.Primary
        ),
    };

    protected override ParamDefinition[] Outputs => outputs;
    static readonly ParamDefinition[] outputs =
    {
        new ParamDefinition
        (
            new RirParams.HostObject
            {
                Name = _Pipes_,
                NickName = "P",
                Description = "Drops and armovers of this fixture",
                Access = GH_ParamAccess.list
            }
        ),
        new ParamDefinition
        (
            new RirParams.FamilyInstance
            {
                Name = _Fittings_,
                NickName = "C",
                Description = "Elbows and taps of this fixture",
                Access = GH_ParamAccess.list
            }
        ),
        new ParamDefinition
        (
            new Param_String
            {
                Name = _Detail_,
                NickName = "D",
                Description = "One line per fixture connector: what connected, what failed and why",
                Access = GH_ParamAccess.list
            }
        ),
    };

    const string _Pipes_ = "Pipes";
    const string _Fittings_ = "Fittings";
    const string _Detail_ = "Detail";

    const double DefaultMaxDistanceFeet = 2.0 / 0.3048; // 2 m

    int connectedCount, failedCount;

    // Across the iterations of one solve: pipes written back and the document, for the release in AfterSolveInstance.
    readonly HashSet<ARDB.ElementId> writtenPipes = new();
    readonly HashSet<ARDB.ElementId> writtenFittings = new();
    ARDB.Document? solvedDocument;

    // Next stream position per document: each iteration owns 2 × MaxConnectors positions in each output.
    readonly List<(ARDB.Document Document, int Next)> streamPositions = new();
    bool trackingMismatchReported;

    protected override void BeforeSolveInstance()
    {
        streamPositions.Clear();
        indexMaps.Clear();
        trackingMismatchReported = false;
        connectedCount = 0;
        failedCount = 0;
        writtenPipes.Clear();
        writtenFittings.Clear();
        solvedDocument = null;
        base.BeforeSolveInstance();
    }

    protected override void AfterSolveInstance()
    {
        // Before base: the tracking streams and the transaction chain are still open here, and this also runs
        // when no iteration did (a wired Fixture or Pipes input with no data is never optional in RIR's ZUI).
        ReleaseDroppedDrops();
        indexMaps.Clear();
        base.AfterSolveInstance();
        Message = $"{connectedCount} connected / {failedCount} failed";
    }

    protected override void TrySolveInstance(IGH_DataAccess DA)
    {
        if (!RirParams.Document.TryGetDocumentOrCurrent(this, DA, "Document", out var docGoo) || !docGoo.IsValid) return;
        var doc = docGoo.Value;
        solvedDocument = doc;

        // Inputs are read without throwing: an exception before the tracked positions are read and written
        // would shift every later iteration's positions. Errors are thrown inside UpdateDocument instead.
        var hasFixture = GhInputs.TryGet<RirTypes.Element>(this, DA, "Fixture", out var fixtureGoo) && fixtureGoo.Value is not null;
        var fixture = hasFixture ? fixtureGoo!.Value as ARDB.FamilyInstance : null;
        var error = InputError(DA, doc, hasFixture, fixtureGoo, fixture, out var pipeTypeId, out var armDiameter, out var maxDistance);

        GhInputs.TryGetList<RirTypes.Element>(this, DA, "Pipes", out var pipeGoos);
        var branches = ValidPipes(pipeGoos, doc);

        var pipes = new List<ARDB.Plumbing.Pipe>();
        var fittings = new List<ARDB.FamilyInstance>();
        var details = new List<string>();

        UpdateDocument(doc, () =>
        {
            // RIR's element stream has one cursor per output: Read moves to the next position and the Write after
            // it stores at that same position (ElementStream.Read / ElementEnumerator.Current in RhinoInside.Revit 1.35).
            // So positions are read and written strictly in pairs (see WriteSlots). Connect needs every previous
            // element first, so they are looked up beforehand by their stored stream index.
            // Layout per iteration, per output: slot i owns positions base + 2i (drop / elbow) and base + 2i + 1 (arm / tap).
            int baseIndex = NextBase(doc);
            var previousPipes = Peek<ARDB.Plumbing.Pipe>(_Pipes_, doc, baseIndex);
            var previousFittings = Peek<ARDB.FamilyInstance>(_Fittings_, doc, baseIndex);
            var previous = new FixtureSlot?[FixtureConnector.MaxConnectors];
            for (int i = 0; i < previous.Length; i++)
                previous[i] = new FixtureSlot(previousPipes[2 * i], previousPipes[2 * i + 1], previousFittings[2 * i], previousFittings[2 * i + 1]);

            // On an input error or an unexpected exception the previous elements are written back, as ReconstructElement does.
            var next = previous.ToArray();
            try
            {
                if (!TrackedIndex.IsAvailable)
                    throw new RuntimeException("This Rhino.Inside.Revit build is not supported by Add Fixture Connection (tracked element index not found). Elements are left unchanged.");
                if (error is not null) throw new RuntimeException(error);

                if (!hasFixture)
                {
                    // No fixture: every slot is cleared and tracking deletes what it held.
                    next = new FixtureSlot?[FixtureConnector.MaxConnectors];
                }
                else
                {
                    // Every pipe this component tracked in the previous solve, at any position: a connector joined to
                    // one of them that is not this slot's drop is ours (the list was reordered), not foreign.
                    var owned = new HashSet<ARDB.ElementId>(IndexMap<ARDB.Plumbing.Pipe>(_Pipes_, doc).Values.Where(e => e.IsValidObject).Select(e => e.Id));
                    var result = FixtureConnector.Connect(doc, fixture!, branches, pipeTypeId, armDiameter, maxDistance, previous, owned);
                    next = new FixtureSlot?[FixtureConnector.MaxConnectors];
                    for (int i = 0; i < result.Slots.Count && i < next.Length; i++) next[i] = result.Slots[i];
                    Report(fixture!, result, details);
                }

                ReleaseClearedDrops(previous, next);
            }
            finally
            {
                WriteSlots(doc, previous, next, pipes, fittings);
            }
        });

        DA.SetDataList(_Pipes_, pipes);
        DA.SetDataList(_Fittings_, fittings);
        DA.SetDataList(_Detail_, details);
    }

    const int PositionsPerIteration = 2 * FixtureConnector.MaxConnectors;

    /// <summary>First stream position of this iteration in <paramref name="doc"/>; reserves the iteration's positions.</summary>
    int NextBase(ARDB.Document doc)
    {
        for (int i = 0; i < streamPositions.Count; i++)
        {
            if (!streamPositions[i].Document.Equals(doc)) continue;
            var current = streamPositions[i].Next;
            streamPositions[i] = (doc, current + PositionsPerIteration);
            return current;
        }
        streamPositions.Add((doc, PositionsPerIteration));
        return 0;
    }

    /// <summary>
    /// The elements the previous solve wrote at positions <paramref name="baseIndex"/> .. + PositionsPerIteration - 1
    /// of output <paramref name="name"/>, by their stored stream index. Empty slots are null. Nothing is read from
    /// the stream, so its cursor does not move. The index map is built once per document and output per solve.
    /// </summary>
    T?[] Peek<T>(string name, ARDB.Document doc, int baseIndex) where T : ARDB.Element
    {
        var map = IndexMap<T>(name, doc);
        var result = new T?[PositionsPerIteration];
        for (int offset = 0; offset < result.Length; offset++)
            if (map.TryGetValue(baseIndex + offset, out var element)) result[offset] = Alive(element as T);
        return result;
    }

    // Stored stream index → element, per document and output, built on first use in a solve. Elements are taken
    // as the stream opened them (the previous solve's layout); validity is checked when a slot is sliced out.
    readonly List<(ARDB.Document Document, string Name, Dictionary<int, ARDB.Element> Map)> indexMaps = new();

    Dictionary<int, ARDB.Element> IndexMap<T>(string name, ARDB.Document doc) where T : ARDB.Element
    {
        foreach (var entry in indexMaps)
            if (entry.Name == name && entry.Document.Equals(doc)) return entry.Map;

        var map = new Dictionary<int, ARDB.Element>();
        foreach (var element in Params.TrackedElements<T>(name, doc))
            if (element is { IsValidObject: true } && TrackedIndex.TryGet(element, out var index)) map[index] = element;
        indexMaps.Add((doc, name, map));
        return map;
    }

    /// <summary>
    /// One Read then one Write per position, in position order, for both outputs. When the tracked index is not
    /// available every position is written back with what Read returned, so nothing is deleted.
    /// </summary>
    void WriteSlots(ARDB.Document doc, FixtureSlot?[] previous, FixtureSlot?[] next,
        List<ARDB.Plumbing.Pipe> pipes, List<ARDB.FamilyInstance> fittings)
    {
        bool keep = !TrackedIndex.IsAvailable;
        for (int i = 0; i < next.Length; i++)
        {
            var slot = next[i];
            var prev = previous[i];
            var drop = Pair(_Pipes_, doc, prev?.Drop, Alive(slot?.Drop), keep);
            var arm = Pair(_Pipes_, doc, prev?.Arm, Alive(slot?.Arm), keep);
            var elbow = Pair(_Fittings_, doc, prev?.Elbow, Alive(slot?.Elbow), keep);
            var tap = Pair(_Fittings_, doc, prev?.Tap, Alive(slot?.Tap), keep);

            foreach (var p in new[] { drop, arm }) if (p is not null) { writtenPipes.Add(p.Id); pipes.Add(p); }
            foreach (var f in new[] { elbow, tap }) if (f is not null) { writtenFittings.Add(f.Id); fittings.Add(f); }
        }
    }

    /// <summary>Reads the next position of <paramref name="name"/>, then writes <paramref name="value"/> at that same position.</summary>
    T? Pair<T>(string name, ARDB.Document doc, T? peeked, T? value, bool keep) where T : ARDB.Element
    {
        Params.ReadTrackedElement(name, doc, out T? read);
        if (keep) value = Alive(read);
        else if (!Equals(read?.Id, Alive(peeked)?.Id) && !trackingMismatchReported)
        {
            // Diagnostic only: the index lookup and the stream disagree about this position.
            trackingMismatchReported = true;
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Tracked {name} position does not match its stored index (read {read?.Id}, expected {peeked?.Id}).");
        }
        Params.WriteTrackedElement(name, doc, value!);
        return value;
    }

    /// <summary>Null when the inputs are usable; otherwise the message for the RuntimeException. Never throws.</summary>
    string? InputError(IGH_DataAccess DA, ARDB.Document doc, bool hasFixture, RirTypes.Element? fixtureGoo, ARDB.FamilyInstance? fixture,
        out ARDB.ElementId? pipeTypeId, out double? armDiameter, out double maxDistance)
    {
        pipeTypeId = null;
        armDiameter = null;
        maxDistance = DefaultMaxDistanceFeet;

        if (hasFixture)
        {
            if (fixture is null || fixture.MEPModel?.ConnectorManager is null)
                return $"Fixture '{fixtureGoo?.Nomen}' is not a family instance with MEP connectors.";
            // A fitting is not a fixture: the release code walks fitting chains from the drop's start, and from a
            // fitting it would reach and delete the user's own fittings.
            if (fixture.MEPModel is ARDB.Mechanical.MechanicalFitting ||
                fixture.Category?.BuiltInCategory is ARDB.BuiltInCategory.OST_PipeFitting or ARDB.BuiltInCategory.OST_DuctFitting)
                return $"Fixture '{fixtureGoo?.Nomen}' is a pipe or duct fitting. Connect a fixture (sprinkler, plumbing fixture, equipment), not a fitting.";
            if (!fixture.Document.Equals(doc))
                return "Fixture belongs to another document. Connect 'Document' to choose the target document.";
        }

        ARDB.Plumbing.PipeType? pipeType = null;
        if (GhInputs.TryGet<RirTypes.ElementType>(this, DA, "Pipe Type", out var pipeTypeGoo))
        {
            pipeType = pipeTypeGoo.Value as ARDB.Plumbing.PipeType;
            if (pipeType is null) return $"Pipe Type '{pipeTypeGoo.Nomen}' is not a pipe type.";
            pipeTypeId = pipeType.Id;
        }

        // Diameter and Max Distance: Rhino model units -> feet.
        if (GhInputs.TryGet(this, DA, "Diameter", out double d))
        {
            if (!(d > 0.0)) return "Diameter must be greater than zero.";
            armDiameter = GeometryEncoder.ToInternalLength(d);
            if (pipeType is not null && PipeFactory.CheckDiameter(pipeType, armDiameter.Value) is string warning)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, warning);
        }

        // Default 2 m, expressed in model units like a value typed by the user, then back to feet.
        var md = GhInputs.TryGet(this, DA, "Max Distance", out double m) ? m : GeometryDecoder.ToModelLength(DefaultMaxDistanceFeet);
        if (!(md > 0.0)) return "Max Distance must be greater than zero.";
        maxDistance = GeometryEncoder.ToInternalLength(md);
        return null;
    }

    /// <summary>Counts connected and failed connectors and raises a warning per failure, prefixed with the fixture id.</summary>
    void Report(ARDB.FamilyInstance fixture, FixtureResult result, List<string> details)
    {
        details.AddRange(result.Details);

        // Connect puts fixture-level lines first, then one line per slot.
        int lead = result.Details.Count - result.Slots.Count;
        for (int i = 0; i < result.Details.Count; i++)
        {
            var line = result.Details[i];
            if (i < lead)
            {
                if (result.Slots.Count == 0) failedCount++; // no piping connector at all
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Fixture {fixture.Id} · {line}");
                continue;
            }
            if (line.Contains(": connected to pipe")) connectedCount++;
            else if (line.EndsWith(": already connected")) AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, $"Fixture {fixture.Id} · {line}");
            else
            {
                failedCount++;
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Fixture {fixture.Id} · {line}");
            }
        }
    }

    /// <summary>
    /// A slot whose drop is being dropped: delete the pipe fittings at the drop's fixture end first (a size
    /// transition is not tracked, so RIR would leave it on the fixture when it deletes the drop).
    /// </summary>
    static void ReleaseClearedDrops(FixtureSlot?[] previous, FixtureSlot?[] next)
    {
        for (int i = 0; i < previous.Length; i++)
        {
            var old = Alive(previous[i]?.Drop);
            if (old is null) continue;
            if (Alive(next[i]?.Drop)?.Id == old.Id) continue;
            FittingChain.DeleteAt(old, 0);
        }
    }

    /// <summary>
    /// After every position was written: pipes tracked by the previous solve that were not written back (their
    /// fixture left the input, or an input became empty). RIR's tracking deletes only the pipe itself; delete the
    /// untracked fittings at its start (a drop's transition) first. Fittings written this solve are never touched.
    /// </summary>
    void ReleaseDroppedDrops()
    {
        var doc = solvedDocument ?? (RirParams.Document.TryGetCurrentDocument(this, out var current) ? current.Value : null);
        if (doc is null || !doc.IsValidObject) return;

        try
        {
            var dropped = Params.TrackedElements<ARDB.Plumbing.Pipe>(_Pipes_, doc)
                .Where(p => p is { IsValidObject: true } && !writtenPipes.Contains(p.Id)).ToList();
            if (dropped.Count == 0) return;

            UpdateDocument(doc, () =>
            {
                foreach (var pipe in dropped)
                {
                    if (!pipe.IsValidObject) continue;
                    var ids = FittingChain.At(pipe, 0).Where(f => f.IsValidObject && !writtenFittings.Contains(f.Id)).Select(f => f.Id).ToList();
                    if (ids.Count > 0) doc.Delete(ids);
                }
            });
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Fittings no longer used could not be released: {e.Message}");
        }
    }

    /// <summary>Pipes of <paramref name="doc"/> in input order, each once; rejects are counted in one warning per kind.</summary>
    List<ARDB.Plumbing.Pipe> ValidPipes(IReadOnlyList<RirTypes.Element> goos, ARDB.Document doc)
    {
        var r = MepCurveFilter.Filter<ARDB.Plumbing.Pipe>(goos.Select(g => g?.Value), doc);
        if (r.Invalid > 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"{r.Invalid} item{(r.Invalid == 1 ? " is" : "s are")} not a pipe and {(r.Invalid == 1 ? "was" : "were")} ignored.");
        if (r.OtherDocument > 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"{r.OtherDocument} pipe{(r.OtherDocument == 1 ? " belongs" : "s belong")} to another document and {(r.OtherDocument == 1 ? "was" : "were")} ignored. Connect 'Document' to choose the target document.");
        return r.Valid;
    }

    static T? Alive<T>(T? element) where T : ARDB.Element => element is { IsValidObject: true } ? element : null;
}
