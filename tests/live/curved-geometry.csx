// Live tests of CurvedPlateGeometry / CurvedPlatePayload. In-memory geometry only: nothing is added to the
// Rhino document, no Grasshopper, no Revit API. C# 9, run with mcp__rhino__run_csharp (paste the whole file).
//
// 1. Create a throwaway project in an empty folder OUTSIDE the repo, <tmp>\h.csproj (<repo> = this worktree):
//      <Project Sdk="Microsoft.NET.Sdk">
//        <PropertyGroup><TargetFramework>net8.0</TargetFramework><Nullable>enable</Nullable><LangVersion>12</LangVersion>
//          <EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>
//        <ItemGroup>
//          <Compile Include="<repo>\src\DID.RirKit.Core\*.cs" />
//          <Compile Include="<repo>\src\DID.RirKit.GH\Support\CurvedPlate*.cs" />
//          <Reference Include="RhinoCommon"><HintPath>C:\Program Files\Rhino 8\System\RhinoCommon.dll</HintPath><Private>false</Private></Reference>
//        </ItemGroup>
//      </Project>
// 2. dotnet build <tmp>\h.csproj -c Release -o <tmp>\out -p:AssemblyName=DIDCurved_<timestamp>   (new name on every rebuild)
// 3. Set dllPath below to the built DLL. only = "" runs everything, otherwise tests whose name starts with it.

var dllPath = @"<tmp>\out\DIDCurved_<timestamp>.dll";
var only = "";

var rir = System.AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "RhinoInside.Revit");
var asm = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(rir)
    .LoadFromStream(new System.IO.MemoryStream(System.IO.File.ReadAllBytes(dllPath)));
var geo = asm.GetType("DID.RirKit.GH.Support.CurvedPlateGeometry", true);
var pay = asm.GetType("DID.RirKit.GH.Support.CurvedPlatePayload", true);
if (geo.GetMethod("Build").GetParameters()[0].ParameterType != typeof(Rhino.Geometry.Brep))
    throw new Exception("Harness: the loaded DLL binds a different RhinoCommon.");

const double Tol = 0.001;   // cm
const double CmToFeet = 1.0 / 30.48;
var none = new List<Rhino.Geometry.Plane>();
var d18 = new List<double> { 1.8 };

// ---- reflection helpers
object Call(Type type, string name, params object[] args)
{
    try { return type.GetMethod(name).Invoke(null, args); }
    catch (System.Reflection.TargetInvocationException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
}
object Prop(object o, string name) => o.GetType().GetProperty(name).GetValue(o);
(Rhino.Geometry.Brep Solid, Rhino.Geometry.Brep Unholed, Rhino.Geometry.Brep Base) Build(
    Rhino.Geometry.Brep s, double t, int j = 0, bool flip = false, List<Rhino.Geometry.Plane> holes = null, List<double> ds = null)
{
    var r = Call(geo, "Build", s, t, j, flip, holes ?? none, ds ?? d18, Tol);
    return ((Rhino.Geometry.Brep)Prop(r, "Solid"), (Rhino.Geometry.Brep)Prop(r, "Unholed"), (Rhino.Geometry.Brep)Prop(r, "Base"));
}
string Sig(Rhino.Geometry.Brep s, double t = 1, int j = 0, bool flip = false, List<Rhino.Geometry.Plane> holes = null, List<double> ds = null, long mat = 0)
    => (string)Call(geo, "Signature", s, t, j, flip, holes ?? none, ds ?? d18, mat, Tol);
(double From, double To) Span(Rhino.Geometry.Brep b, Rhino.Geometry.Point3d p, Rhino.Geometry.Vector3d a)
{
    var r = Call(geo, "Span", b, p, a, 1e-5);
    return ((double)Prop(r, "From"), (double)Prop(r, "To"));
}
Rhino.Geometry.Vector3d Normal(Rhino.Geometry.Brep b, Rhino.Geometry.Point3d p) => (Rhino.Geometry.Vector3d)Call(geo, "NormalNear", b, p);

// ---- assertions
void True(bool ok, string what) { if (!ok) throw new Exception(what); }
void Near(double actual, double expected, double eps, string what) => True(Math.Abs(actual - expected) <= eps, $"{what}: {actual} expected {expected} +-{eps}");
string Fails(Action a, string contains)
{
    try { a(); }
    catch (ArgumentException e) { True(e.Message.Contains(contains), $"message '{e.Message}' lacks '{contains}'"); return e.Message; }
    throw new Exception($"no ArgumentException ({contains})");
}
double Volume(Rhino.Geometry.Brep b) => Rhino.Geometry.VolumeMassProperties.Compute(b).Volume;
double Area(Rhino.Geometry.Brep b) => Rhino.Geometry.AreaMassProperties.Compute(b).Area;
void Solid(Rhino.Geometry.Brep b, string what)
{
    True(b.IsValid, what + " invalid");
    True(b.IsSolid, what + " not solid");
    True(b.SolidOrientation == Rhino.Geometry.BrepSolidOrientation.Outward, what + " not outward");
}
void SameBox(Rhino.Geometry.Brep a, Rhino.Geometry.Brep b, string what)
{
    var x = a.GetBoundingBox(true); var y = b.GetBoundingBox(true);
    True(x.Min.DistanceTo(y.Min) < 0.01 && x.Max.DistanceTo(y.Max) < 0.01, $"{what}: {x.Min} {x.Max} vs {y.Min} {y.Max}");
}

// ---- surfaces (cm)
Rhino.Geometry.Point3d P(double x, double y, double z) => new Rhino.Geometry.Point3d(x, y, z);
Rhino.Geometry.Plane Hole(Rhino.Geometry.Point3d o, Rhino.Geometry.Vector3d z) => new Rhino.Geometry.Plane(o, z);
Rhino.Geometry.Vector3d V(double x, double y, double z) => new Rhino.Geometry.Vector3d(x, y, z);
Rhino.Geometry.Brep Flat() => Rhino.Geometry.NurbsSurface.CreateFromCorners(P(0, 0, 0), P(100, 0, 0), P(100, 60, 0), P(0, 60, 0)).ToBrep();
Rhino.Geometry.Brep Cyl(double fromDeg, double toDeg)   // radius 40 about the Y axis, angles in the XZ plane from +X towards +Z, 60 long
{
    Rhino.Geometry.Point3d At(double deg) => P(40 * Math.Cos(deg * Math.PI / 180), 0, 40 * Math.Sin(deg * Math.PI / 180));
    var arc = new Rhino.Geometry.Arc(At(fromDeg), At((fromDeg + toDeg) / 2), At(toDeg));
    return Rhino.Geometry.Surface.CreateExtrusion(new Rhino.Geometry.ArcCurve(arc), V(0, 60, 0)).ToBrep();
}
Rhino.Geometry.Brep Arch() => Cyl(30, 150);      // oriented normal points away from the axis (convex side)
Rhino.Geometry.Brep Trough() => Cyl(210, 330);   // oriented normal points to the axis (concave side)
Rhino.Geometry.Brep Grid(int n, double size, Func<double, double, double> z)
{
    var pts = new List<Rhino.Geometry.Point3d>();
    for (var i = 0; i < n; i++)
        for (var k = 0; k < n; k++)
        {
            double x = -size / 2 + size * i / (n - 1), y = -size / 2 + size * k / (n - 1);
            pts.Add(P(x, y, z(x, y)));
        }
    return Rhino.Geometry.NurbsSurface.CreateThroughPoints(pts, n, n, 3, 3, false, false).ToBrep();
}
Rhino.Geometry.Brep Saddle() => Grid(6, 60, (x, y) => (x * x - y * y) / 200);
Rhino.Geometry.Brep Wavy() => Grid(8, 60, (x, y) => 2.5 * Math.Sin(x / 10) * Math.Cos(y / 12));
Rhino.Geometry.Brep Trimmed(double radius = 8)   // saddle with a round opening
{
    var s = Saddle();
    var circle = new Rhino.Geometry.Circle(new Rhino.Geometry.Plane(P(0, 0, 50), V(0, 0, 1)), radius).ToNurbsCurve();
    var on = Rhino.Geometry.Curve.ProjectToBrep(circle, s, V(0, 0, -1), Tol);
    var split = s.Faces[0].Split(on, Tol);
    var face = split.Faces.OrderByDescending(f => f.Loops.Count).First();
    var result = face.DuplicateFace(false);
    True(result.Faces[0].Loops.Count == 2, "trimmed fixture has no opening");
    return result;
}

// ---- tests
var tests = new List<(string Name, Action Run)>
{
    ("G1", () =>
    {
        var zs = new[] { (0, false, 0.0, 1.0), (1, false, -0.5, 0.5), (2, false, -1.0, 0.0), (0, true, -1.0, 0.0), (2, true, 0.0, 1.0) };
        foreach (var (j, flip, lo, hi) in zs)
        {
            var r = Build(Flat(), 1, j, flip);
            Solid(r.Solid, $"J{j}"); Solid(r.Unholed, $"J{j} unholed");
            Near(Volume(r.Solid), 6000, 6, "volume");
            var box = r.Solid.GetBoundingBox(true);
            Near(box.Min.Z, lo, 0.01, $"J{j} flip {flip} zmin"); Near(box.Max.Z, hi, 0.01, $"J{j} flip {flip} zmax");
            Near(Normal(r.Base, P(50, 30, 0)).Z, flip ? -1 : 1, 1e-6, "base normal");
            True(r.Base.Faces.Count == 1 && !r.Base.IsSolid, "base is the surface");
        }
        Fails(() => Build(Flat(), 0), "Thickness");
        Fails(() => Build(Flat(), 1, 3), "Justification");
    }),
    ("G2", () =>
    {
        foreach (var (name, s) in new[] { ("arch", Arch()), ("trough", Trough()), ("saddle", Saddle()), ("wavy", Wavy()), ("trimmed", Trimmed()) })
            for (var j = 0; j <= 2; j++)
            {
                var r = Build(s, 1, j);
                Solid(r.Solid, $"{name} J{j}");
                Near(Volume(r.Solid), Area(s), Area(s) * 0.04, $"{name} J{j} volume");
                // the plate lies on the requested side of the input surface
                var m = r.Base.Faces[0];
                var u = m.Domain(0).ParameterAt(0.8); var v = m.Domain(1).ParameterAt(0.8);
                var q = m.PointAt(u, v); var n = Normal(r.Base, q);
                True(n.Z > 0, $"{name} normal not up");
                var inside = j == 0 ? 0.5 : j == 1 ? 0.0 : -0.5;
                True(r.Solid.IsPointInside(q + n * inside, Tol, true), $"{name} J{j} expected material missing");
                if (j == 1) True(r.Solid.IsPointInside(q + n * 0.4, Tol, true) && r.Solid.IsPointInside(q - n * 0.4, Tol, true) && !r.Solid.IsPointInside(q + n * 0.7, Tol, true), $"{name} not centred");
                else True(!r.Solid.IsPointInside(q - n * inside, Tol, true), $"{name} J{j} material on the wrong side");
            }
        // a joined polysurface (shallow folded roof) thickens into one solid
        var left = Rhino.Geometry.NurbsSurface.CreateFromCorners(P(0, 0, 0), P(30, 0, 8), P(30, 40, 8), P(0, 40, 0)).ToBrep();
        var right = Rhino.Geometry.NurbsSurface.CreateFromCorners(P(30, 0, 8), P(60, 0, 0), P(60, 40, 0), P(30, 40, 8)).ToBrep();
        var roof = Rhino.Geometry.Brep.JoinBreps(new[] { left, right }, Tol)[0];
        for (var j = 0; j <= 2; j++)
        {
            try { var r = Build(roof, 1, j); Solid(r.Solid, $"roof J{j}"); Near(Volume(r.Solid), Area(roof), Area(roof) * 0.04, $"roof J{j} volume"); Console.WriteLine($"  roof J{j} ok"); }
            catch (ArgumentException e) when (j > 0) { Console.WriteLine($"  roof J{j} refused: {e.Message}"); }
        }
    }),
    ("N1", () =>
    {
        foreach (var (name, make) in new (string, Func<Rhino.Geometry.Brep>)[] { ("flat", Flat), ("arch", Arch), ("saddle", Saddle), ("trimmed", () => Trimmed()) })
        {
            var a = make(); var b = a.DuplicateBrep(); b.Flip();
            var reversed = b.Faces[0].OrientationIsReversed;
            True(reversed != a.Faces[0].OrientationIsReversed, "fixture not reversed");
            for (var j = 0; j <= 2; j++) SameBox(Build(a, 1, j).Solid, Build(b, 1, j).Solid, $"{name} J{j}");
            SameBox(Build(a, 1, 0, true).Solid, Build(b, 1, 0, true).Solid, name + " flipped");
            True(b.Faces[0].OrientationIsReversed == reversed, "input mutated");
        }
    }),
    ("H1", () =>
    {
        var holes = new List<Rhino.Geometry.Plane> { Hole(P(20, 20, 10), V(0, 0, 1)), Hole(P(50, 30, -4), V(0, 0, -1)), Hole(P(80, 40, 0), V(0, 0, 1)) };
        var r = Build(Flat(), 1, 0, false, holes);
        Solid(r.Solid, "holed");
        var one = Math.PI * 0.81;
        Near(Volume(r.Unholed) - Volume(r.Solid), 3 * one, 0.05, "three holes");
        Near(Volume(r.Unholed), 6000, 6, "unholed volume");
        foreach (var j in new[] { 1, 2 }) { var x = Build(Flat(), 1, j, false, holes, new List<double> { 1.8, 1.8, 1.8 }); Near(Volume(x.Unholed) - Volume(x.Solid), 3 * one, 0.05, $"J{j}"); }
        foreach (var deg in new[] { 60.0, 74.0 })   // steep holes must still go right through
        {
            var a = deg * Math.PI / 180;
            var x = Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(50, 30, 0), V(Math.Sin(a), 0, Math.Cos(a))) });
            Near(Volume(x.Unholed) - Volume(x.Solid), one / Math.Cos(a), one / Math.Cos(a) * 0.01, $"tilt {deg}");
        }
        foreach (var s in new[] { Saddle(), Wavy() })
            for (var j = 0; j <= 2; j++)
            {
                var x = Build(s, 1, j, false, new List<Rhino.Geometry.Plane> { Hole(P(12, 9, 30), V(0, 0, 1)) });
                Solid(x.Solid, "curved hole");
                var removed = Volume(x.Unholed) - Volume(x.Solid);
                True(removed > one * 0.95 && removed < one * 1.2, $"curved hole removed {removed}");
            }
        Fails(() => Build(Flat(), 1, 0, false, holes, new List<double> { 1.8, 1.8 }), "Hole Diameter");
        Fails(() => Build(Flat(), 1, 0, false, holes, new List<double>()), "Hole Diameter");
        Fails(() => Build(Flat(), 1, 0, false, holes, new List<double> { 1.8, 0, 1.8 }), "Hole 1");
        Fails(() => Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { holes[0], Hole(P(0.5, 30, 0), V(0, 0, 1)) }), "Hole 1");
        Fails(() => Build(Trimmed(), 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(8.5, 0, 30), V(0, 0, 1)) }), "Hole 0");
        // a tilted hole reaches further than its radius: 70 degrees, 2 from the edge, would notch it
        var tilt = 70 * Math.PI / 180;
        foreach (var j in new[] { 0, 1, 2 })
            Fails(() => Build(Flat(), 1, j, false, new List<Rhino.Geometry.Plane> { Hole(P(2, 30, 0), V(Math.Sin(tilt), 0, Math.Cos(tilt))) }), "Hole 0");
        Solid(Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(2, 30, 0), V(0, 0, 1)) }).Solid, "vertical hole 2 from the edge");
        Solid(Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(6, 30, 0), V(Math.Sin(tilt), 0, Math.Cos(tilt))) }).Solid, "tilted hole 6 from the edge");
    }),
    ("H2", () =>
    {
        Fails(() => Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(50, 30, 0), V(1, 0, 0)) }), "Hole 0");   // axis in the surface
        Fails(() => Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(50, 30, 5), V(1, 0, 0)) }), "Hole 0");   // axis parallel above it
        var a = 80 * Math.PI / 180;
        var m = Fails(() => Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(50, 30, 0), V(Math.Sin(a), 0, Math.Cos(a))) }), "Hole 0");
        True(m.Contains("75"), "angle message: " + m);
    }),
    ("H3", () =>
    {
        Fails(() => Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(500, 500, 0), V(0, 0, 1)) }), "Hole 0");
        Fails(() => Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { Rhino.Geometry.Plane.Unset }), "Hole 0");
    }),
    ("H4", () =>
    {
        var s = Cyl(-45, 225);
        var r = Build(s, 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(60, 30, 0), V(1, 0, 0)) });
        Solid(r.Solid, "270 holed");
        True(r.Solid.Faces.Count == r.Unholed.Faces.Count + 1, $"faces {r.Unholed.Faces.Count} -> {r.Solid.Faces.Count}");
        True(!r.Solid.IsPointInside(P(40.5, 30, 0), Tol, true), "near wall not holed");
        True(r.Solid.IsPointInside(P(-40.5, 30, 0), Tol, true), "far wall holed");
        Near(Volume(r.Unholed) - Volume(r.Solid), Math.PI * 0.81, 0.05, "one wall only");
        // Span on the same folded plate takes the wall nearest to the point
        var near = Span(r.Unholed, P(60, 30, 0), V(1, 0, 0));
        Near(near.From, -20, 0.001, "near from"); Near(near.To, -19, 0.001, "near to");
        var far = Span(r.Unholed, P(-60, 30, 0), V(1, 0, 0));
        Near(far.From, 19, 0.001, "far from"); Near(far.To, 20, 0.001, "far to");
        var within = Span(r.Unholed, P(40.25, 30, 0), V(1, 0, 0));
        Near(within.From, -0.25, 0.001, "within from"); Near(within.To, 0.75, 0.001, "within to");
    }),
    ("T1", () =>
    {
        Fails(() => Build(Trough(), 60), "radius");               // grows 60 into a concave radius of 40
        Fails(() => Build(Arch(), 60, 2), "radius");              // same from the top face of the arch
        Fails(() => Build(Trough(), 60, 1), "radius");
        Fails(() => Build(Trough(), 40), "radius");
        Solid(Build(Trough(), 30).Solid, "trough 30");
        Solid(Build(Arch(), 60, 0).Solid, "arch grows outwards");  // no concave side on the way
        Fails(() => Build(Arch(), 41, 0, true), "radius");         // flipped: grows towards the axis
    }),
    ("P1", () =>
    {
        var r = Build(Flat(), 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(50, 30, 0), V(0, 0, 1)) });
        var before = r.Unholed.GetBoundingBox(true);
        var text = (string)Call(pay, "Serialize", r.Unholed, r.Base, CmToFeet);
        True(r.Unholed.GetBoundingBox(true).Max.DistanceTo(before.Max) < 1e-9, "Serialize mutated its input");
        var parsed = Call(pay, "Parse", text);
        var t = parsed.GetType();
        var unholed = (Rhino.Geometry.Brep)t.GetField("Item1").GetValue(parsed);
        var baseF = (Rhino.Geometry.Brep)t.GetField("Item2").GetValue(parsed);
        Solid(unholed, "parsed");
        var p = P(50, 30, -10); p *= CmToFeet;
        var span = Span(unholed, p, V(0, 0, 1));                   // through the hole position: the unholed solid is hit
        Near(span.To - span.From, CmToFeet, 1e-6, "thickness ft");
        Near(span.From, 10 * CmToFeet, 1e-6, "from ft");
        var down = Span(unholed, p, V(0, 0, -1));
        Near(down.From, -11 * CmToFeet, 1e-6, "reverse from"); Near(down.To, -10 * CmToFeet, 1e-6, "reverse to");
        Near(Normal(baseF, p).Z, 1, 1e-6, "parsed normal");
        var flipped = Build(Flat(), 1, 0, true);
        var q = Call(pay, "Parse", Call(pay, "Serialize", flipped.Unholed, flipped.Base, CmToFeet));
        Near(Normal((Rhino.Geometry.Brep)q.GetType().GetField("Item2").GetValue(q), p).Z, -1, 1e-6, "flip survives payload");
        var miss = P(500, 500, 0); miss *= CmToFeet;
        var m = Fails(() => Span(unholed, miss, V(0, 0, 1)), "misses");
        True(m == "The fastener axis misses the curved plate.", m);
        Fails(() => Call(pay, "Parse", "garbage"), "payload");
        var w = Build(Wavy(), 1);
        Console.WriteLine("  wavy payload chars " + ((string)Call(pay, "Serialize", w.Unholed, w.Base, CmToFeet)).Length);
    }),
    ("S1", () =>
    {
        var s = Saddle();
        var a = Sig(s);
        True(a.StartsWith("cplate|") && a.Length == 7 + 64, a);
        True(a == Sig(s.DuplicateBrep()) && a == Sig(Saddle()), "duplicate differs");
        var moved = s.Faces[0].UnderlyingSurface().ToNurbsSurface();
        var cp = moved.Points.GetControlPoint(2, 3); var loc = cp.Location; loc.Z += 1;
        True(moved.Points.SetPoint(2, 3, loc), "move");
        True(a != Sig(moved.ToBrep()), "moved control point not seen");
        True(Sig(Trimmed(8)) == Sig(Trimmed(8)), "trimmed unstable");
        True(Sig(Trimmed(8)) != Sig(Trimmed(9)) && Sig(Trimmed(8)) != a, "trim not seen");
        var holes = new List<Rhino.Geometry.Plane> { Hole(P(1, 1, 0), V(0, 0, 1)) };
        var h = Sig(s, 1, 0, false, holes);
        True(h != a, "holes");
        True(h != Sig(s, 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(2, 1, 0), V(0, 0, 1)) }), "hole origin");
        True(h != Sig(s, 1, 0, false, new List<Rhino.Geometry.Plane> { Hole(P(1, 1, 0), V(0, 0.1, 1)) }), "hole axis");
        True(h != Sig(s, 1, 0, false, holes, new List<double> { 2 }), "diameter");
        True(a != Sig(s, 2) && a != Sig(s, 1, 1) && a != Sig(s, 1, 0, true) && a != Sig(s, 1, 0, false, null, null, 5), "numbers");
        var r = s.DuplicateBrep(); r.Flip();
        True(a != Sig(r), "face orientation");
        True(a == Sig(s, 1 + 1e-5), "noise below tolerance");
    }),
};

var pass = 0; var total = 0;
var watch = System.Diagnostics.Stopwatch.StartNew();
foreach (var (name, run) in tests)
{
    if (!name.StartsWith(only)) continue;
    total++;
    try { run(); pass++; Console.WriteLine("PASS " + name); }
    catch (Exception e) { Console.WriteLine($"FAIL {name}: {e.GetType().Name}: {e.Message}"); }
}
Console.WriteLine($"TOTAL {total} PASS {pass} FAIL {total - pass}  ({watch.ElapsedMilliseconds} ms)");
