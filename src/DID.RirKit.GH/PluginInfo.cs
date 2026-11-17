using System;
using Grasshopper.Kernel;

namespace DID.RirKit.GH;

public class PluginInfo : GH_AssemblyInfo
{
    public override string Name => "DID RIR Kit";
    public override string Description => "Rhino.Inside.Revit toolkit by DID.";
    public override Guid Id => new("2E7F04CD-2D3C-4D3E-84F9-A29C2AE8EB0D");
    public override string AuthorName => "DID";
    public override string AuthorContact => "";
}
