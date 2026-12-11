// Experiments for the paper. Writes CSV files to paper/data and mesh files to paper/data/meshes.
//   dotnet run -c Release --project paper/scripts/Experiments            (all experiments)
//   dotnet run -c Release --project paper/scripts/Experiments -- cases   (only some: cases, phases, ablation,
//                                                                       alpha, scaling, expressions, meshes)
// Times are wall-clock times of the .NET JIT build on the machine it runs on (not WebAssembly).
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;
using Metaxa.Meshing.Tests;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

string dataDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../data"));
Directory.CreateDirectory(Path.Combine(dataDir, "meshes"));
var only = new HashSet<string>(args, StringComparer.OrdinalIgnoreCase);
bool Run(string name) => only.Count == 0 || only.Contains(name);
Console.WriteLine($"data: {dataDir}");

// Warm up the JIT (tiered compilation) on every domain in both modes, so no timed case is penalised
for (int w = 0; w < 2; w++)
    foreach (var c in Cases.All) { await Build(c, false); await Build(c, true); }

if (Run("cases")) await CasesExperiment();
if (Run("phases")) await PhasesExperiment();
if (Run("ablation")) await AblationExperiment();
if (Run("alpha")) await AlphaExperiment();
if (Run("alpha2")) await Alpha2Experiment();
if (Run("scaling")) await ScalingExperiment();
if (Run("expressions")) ExpressionsExperiment();
if (Run("meshes")) await MeshesExperiment();
Console.WriteLine("done");

// ---------------------------------------------------------------------------------------------- experiments

// E1: every test domain, fast and quality mode: statistics, volume error, distance from the surfaces, time
async Task CasesExperiment()
{
    var csv = new Csv("case", "mode", "n", "leaves", "vertices", "tets", "bfaces", "curve_vertices", "corner_vertices",
        "min_q", "mean_q", "q_below_03", "min_dih", "max_dih", "dih_below10", "dih_above165",
        "min_tri_q", "mean_tri_q", "min_tri_angle", "tri_below20", "tri_below30",
        "exact_volume", "volume_error", "max_surface_distance",
        "background_tets", "pruned", "snapped", "cut_points", "repair_splits",
        "flips23", "flips32", "edge_removals", "boundary_flips", "collapses", "ms");
    foreach (var c in Cases.All)
    {
        foreach (bool quality in new[] { false, true })
        {
            var times = new List<double>();
            TetMesh m = null!;
            for (int r = 0; r < 3; r++)
            {
                var sw = Stopwatch.StartNew();
                m = await Build(c, quality);
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            var st = m.Statistics;
            var s = Settings(c, quality);
            double volume = MeshChecks.Volume(m);
            double volErr = double.IsNaN(c.Exact) ? double.NaN : Math.Abs(volume - c.Exact) / c.Exact;
            int leaves = string.IsNullOrWhiteSpace(c.Constraints) ? 0 : DomainExpression.Parse(c.Constraints).LeafCount;
            csv.Row(c.Name, quality ? "quality" : "fast", c.Divisions, leaves, st.Vertices, st.Tetrahedra, st.BoundaryFaces,
                st.EdgeVertices, st.CornerVertices, st.MinQuality, st.MeanQuality, st.BelowQuality03,
                st.MinDihedralDegrees, st.MaxDihedralDegrees, st.DihedralBelow10, st.DihedralAbove165,
                st.MinBoundaryTriangleQuality, st.MeanBoundaryTriangleQuality, st.MinBoundaryAngleDegrees,
                st.BoundaryAngleBelow20, st.BoundaryAngleBelow30,
                c.Exact, volErr, MeshChecks.MaxSurfaceDistance(m, s),
                12L * s.DivisionsX * s.DivisionsY * s.DivisionsZ, st.PrunedTetrahedra, st.Snapped, st.CutPoints, st.RepairSplits,
                st.Flips23, st.Flips32, st.EdgeRemovals, st.BoundaryFlips, st.Collapses, times[1]);
            Console.WriteLine($"cases: {c.Name} {(quality ? "quality" : "fast")} {st.Tetrahedra} tets, min q {st.MinQuality:F3}, {times[1]:F0} ms");
        }
    }
    csv.Save(Path.Combine(dataDir, "cases.csv"));
}

// E2: time per phase (from the progress callback), fast and quality mode
async Task PhasesExperiment()
{
    var csv = new Csv("case", "mode", "phase", "ms");
    foreach (var c in Cases.All)
    {
        foreach (bool quality in new[] { false, true })
        {
            var acc = new Dictionary<string, double>();
            var sw = Stopwatch.StartNew();
            string current = "setup";
            double last = 0;
            ValueTask Progress(string phase, double fraction)
            {
                double now = sw.Elapsed.TotalMilliseconds;
                acc[current] = acc.GetValueOrDefault(current) + now - last;
                last = now;
                current = PhaseGroup(phase);
                return ValueTask.CompletedTask;
            }
            await TetMesher.BuildAsync(Settings(c, quality), Progress);
            acc[current] = acc.GetValueOrDefault(current) + sw.Elapsed.TotalMilliseconds - last;
            foreach (var (phase, ms) in acc) csv.Row(c.Name, quality ? "quality" : "fast", phase, ms);
        }
        Console.WriteLine($"phases: {c.Name}");
    }
    csv.Save(Path.Combine(dataDir, "phases.csv"));
}

static string PhaseGroup(string phase)
{
    if (phase.StartsWith("Cutting")) return "cutting";
    if (phase.StartsWith("Background") || phase.StartsWith("Evaluating") || phase.Contains("apriori")) return "lattice";
    if (phase.StartsWith("Inside") || phase.StartsWith("Boundary")) return "classification";
    if (phase.StartsWith("Placing")) return "placement";
    if (phase.StartsWith("Smoothing")) return "smoothing";
    if (phase.StartsWith("Flips")) return "flips";
    return "other";
}

// E3: what each improvement stage contributes (fast and quality mode)
async Task AblationExperiment()
{
    var csv = new Csv("case", "mode", "variant", "vertices", "tets", "min_q", "mean_q", "min_dih", "max_dih",
        "dih_below10", "dih_above165", "min_tri_angle", "tri_below30", "volume_error", "ms");
    var variants = new (string Name, int Smooth, int Flips)[] { ("placement", 0, 0), ("smoothing", 6, 0), ("full", 6, 3) };
    foreach (var c in Cases.All)
    {
        foreach (bool quality in new[] { false, true })
        {
            foreach (var (name, smooth, flips) in variants)
            {
                var s = Settings(c, quality) with { SmoothingPasses = smooth, FlipRounds = flips };
                var sw = Stopwatch.StartNew();
                var m = await TetMesher.BuildAsync(s);
                double ms = sw.Elapsed.TotalMilliseconds;
                var st = m.Statistics;
                double volErr = double.IsNaN(c.Exact) ? double.NaN : Math.Abs(MeshChecks.Volume(m) - c.Exact) / c.Exact;
                csv.Row(c.Name, quality ? "quality" : "fast", name, st.Vertices, st.Tetrahedra, st.MinQuality, st.MeanQuality,
                    st.MinDihedralDegrees, st.MaxDihedralDegrees, st.DihedralBelow10, st.DihedralAbove165,
                    st.MinBoundaryAngleDegrees, st.BoundaryAngleBelow30, volErr, ms);
            }
        }
        Console.WriteLine($"ablation: {c.Name}");
    }
    csv.Save(Path.Combine(dataDir, "ablation.csv"));
}

// E4: the snapping threshold alpha, with and without the improvement stage (fast mode)
async Task AlphaExperiment()
{
    var csv = new Csv("case", "alpha", "variant", "vertices", "tets", "min_q", "mean_q", "min_dih", "max_dih",
        "dih_below10", "dih_above165", "min_tri_angle", "tri_below30", "snapped", "ms");
    double[] alphas = [0.0, 0.15, 0.2, 0.25, 0.3, 0.35, 0.4, 0.45];
    foreach (var c in Cases.All)
    {
        foreach (double alpha in alphas)
        {
            foreach (bool improve in new[] { false, true })
            {
                var s = Settings(c, false) with { SnapFraction = alpha };
                if (!improve) s = s with { SmoothingPasses = 0, FlipRounds = 0 };
                var sw = Stopwatch.StartNew();
                var m = await TetMesher.BuildAsync(s);
                double ms = sw.Elapsed.TotalMilliseconds;
                var st = m.Statistics;
                csv.Row(c.Name, alpha, improve ? "full" : "placement", st.Vertices, st.Tetrahedra, st.MinQuality, st.MeanQuality,
                    st.MinDihedralDegrees, st.MaxDihedralDegrees, st.DihedralBelow10, st.DihedralAbove165,
                    st.MinBoundaryAngleDegrees, st.BoundaryAngleBelow30, st.Snapped, ms);
            }
        }
        Console.WriteLine($"alpha: {c.Name}");
    }
    csv.Save(Path.Combine(dataDir, "alpha.csv"));
}

// E4b: the snapping threshold in detail: both modes, volume error, finer steps, several resolutions
async Task Alpha2Experiment()
{
    var csv = new Csv("case", "n", "mode", "alpha", "vertices", "tets", "min_q", "mean_q", "q_below_06", "min_dih", "max_dih",
        "min_tri_angle", "tri_below30", "mean_tri_q", "volume_error", "ms");
    double[] alphas = [0.25, 0.3, 0.325, 0.35, 0.375, 0.4, 0.425, 0.45, 0.49];
    var runs = new List<Case>(Cases.All);
    var gyroid = Cases.All.Single(k => k.Name == "gyroid");
    var sphere = Cases.All.Single(k => k.Name == "sphere");
    var union = Cases.All.Single(k => k.Name == "union cut by a plane");
    foreach (int n in new[] { 24, 40, 48 }) runs.Add(gyroid with { Divisions = n });
    foreach (int n in new[] { 24, 32 }) { runs.Add(sphere with { Divisions = n }); runs.Add(union with { Divisions = n }); }
    foreach (var c in runs)
    {
        foreach (bool quality in new[] { false, true })
        {
            foreach (double alpha in alphas)
            {
                var s = Settings(c, quality) with { SnapFraction = alpha };
                var sw = Stopwatch.StartNew();
                var m = await TetMesher.BuildAsync(s);
                double ms = sw.Elapsed.TotalMilliseconds;
                var st = m.Statistics;
                int below06 = 0;
                for (int t = 0; t < m.TetrahedronCount; t++) if (m.Quality(t) < 0.6) below06++;
                double volErr = double.IsNaN(c.Exact) ? double.NaN : Math.Abs(MeshChecks.Volume(m) - c.Exact) / c.Exact;
                csv.Row(c.Name, c.Divisions, quality ? "quality" : "fast", alpha, st.Vertices, st.Tetrahedra, st.MinQuality,
                    st.MeanQuality, below06, st.MinDihedralDegrees, st.MaxDihedralDegrees, st.MinBoundaryAngleDegrees,
                    st.BoundaryAngleBelow30, st.MeanBoundaryTriangleQuality, volErr, ms);
            }
        }
        Console.WriteLine($"alpha2: {c.Name} n={c.Divisions}");
    }
    csv.Save(Path.Combine(dataDir, "alpha2.csv"));
}

// E5: time and size against the lattice resolution
async Task ScalingExperiment()
{
    var csv = new Csv("case", "mode", "n", "vertices", "tets", "bfaces", "min_q", "mean_q", "min_dih", "volume_error", "ms");
    var scaled = new (string Case, int[] Ns)[]
    {
        ("sphere", [8, 12, 16, 24, 32, 48, 64]),
        ("torus", [8, 12, 16, 24, 32, 48, 64]),
        ("union cut by a plane", [8, 12, 16, 24, 32, 48, 64]),
        ("gyroid", [16, 24, 32, 48]),
    };
    foreach (var (name, ns) in scaled)
    {
        var c0 = Cases.All.Single(k => k.Name == name);
        foreach (int n in ns)
        {
            foreach (bool quality in new[] { false, true })
            {
                var c = c0 with { Divisions = n };
                var sw = Stopwatch.StartNew();
                var m = await Build(c, quality);
                double ms = sw.Elapsed.TotalMilliseconds;
                var st = m.Statistics;
                double volErr = double.IsNaN(c.Exact) ? double.NaN : Math.Abs(MeshChecks.Volume(m) - c.Exact) / c.Exact;
                csv.Row(name, quality ? "quality" : "fast", n, st.Vertices, st.Tetrahedra, st.BoundaryFaces, st.MinQuality,
                    st.MeanQuality, st.MinDihedralDegrees, volErr, ms);
                Console.WriteLine($"scaling: {name} n={n} {(quality ? "quality" : "fast")} {st.Tetrahedra} tets {ms:F0} ms");
            }
        }
    }
    csv.Save(Path.Combine(dataDir, "scaling.csv"));
}

// E6: compiled leaf functions against NCalc's own evaluation
void ExpressionsExperiment()
{
    var csv = new Csv("formula", "compiled_ns", "ncalc_ns", "ratio");
    string[] formulas =
    [
        "x*x+y*y+z*z - 0.81",
        "pow(sqrt(x*x+y*y)-0.6, 2) + z*z - 0.0625",
        "sin(4*x)*cos(4*y)+sin(4*y)*cos(4*z)+sin(4*z)*cos(4*x)",
        "sqrt(x*x+y*y) - 0.8*(0.8-z)",
    ];
    var rnd = new Random(1);
    const int nPoints = 1000;
    var px = new double[nPoints]; var py = new double[nPoints]; var pz = new double[nPoints];
    for (int i = 0; i < nPoints; i++) { px[i] = rnd.NextDouble() * 2 - 1; py[i] = rnd.NextDouble() * 2 - 1; pz[i] = rnd.NextDouble() * 2 - 1; }

    foreach (string f in formulas)
    {
        var compiled = ExpressionCompiler.Compile(f);
        double sink = 0;
        for (int i = 0; i < nPoints; i++) sink += compiled(px[i], py[i], pz[i]);   // warm-up
        const int compiledReps = 2000;
        var sw = Stopwatch.StartNew();
        for (int r = 0; r < compiledReps; r++)
            for (int i = 0; i < nPoints; i++) sink += compiled(px[i], py[i], pz[i]);
        double compiledNs = sw.Elapsed.TotalNanoseconds / (compiledReps * nPoints);

        var e = new NCalc.Expression(f, NCalc.ExpressionOptions.IgnoreCaseAtBuiltInFunctions);
        e.Parameters["x"] = 0.0; e.Parameters["y"] = 0.0; e.Parameters["z"] = 0.0;
        for (int i = 0; i < nPoints; i++) { e.Parameters["x"] = px[i]; e.Parameters["y"] = py[i]; e.Parameters["z"] = pz[i]; sink += Convert.ToDouble(e.Evaluate()); }
        const int ncalcReps = 50;
        sw.Restart();
        for (int r = 0; r < ncalcReps; r++)
            for (int i = 0; i < nPoints; i++)
            {
                e.Parameters["x"] = px[i]; e.Parameters["y"] = py[i]; e.Parameters["z"] = pz[i];
                sink += Convert.ToDouble(e.Evaluate());
            }
        double ncalcNs = sw.Elapsed.TotalNanoseconds / (ncalcReps * nPoints);
        csv.Row(f, compiledNs, ncalcNs, ncalcNs / compiledNs);
        Console.WriteLine($"expressions: {f}: {compiledNs:F1} ns vs {ncalcNs:F0} ns ({ncalcNs / compiledNs:F0}x) {(sink == 42 ? "" : "")}");
    }
    csv.Save(Path.Combine(dataDir, "expressions.csv"));
}

// E7: meshes for the figures (vertices with flags, tetrahedra with quality, boundary faces with surface)
async Task MeshesExperiment()
{
    foreach (var c in Cases.Figures)
    {
        foreach (bool quality in new[] { false, true })
        {
            var m = await Build(c, quality);
            string file = Path.Combine(dataDir, "meshes", $"{Slug(c.Name)}-{(quality ? "quality" : "fast")}.txt");
            WriteMesh(m, c, file);
            Console.WriteLine($"meshes: {file} ({m.TetrahedronCount} tets)");
        }
    }
}

// ---------------------------------------------------------------------------------------------- helpers

static MeshSettings Settings(Case c, bool quality) => new()
{
    XMin = c.XMin, XMax = c.XMax,
    DivisionsX = c.Divisions, DivisionsY = c.Divisions, DivisionsZ = c.Divisions,
    Constraints = c.Constraints,
    QualityMesh = quality,
};

static Task<TetMesh> Build(Case c, bool quality) => TetMesher.BuildAsync(Settings(c, quality));

static string Slug(string name) => string.Join("-", name.ToLowerInvariant().Split(' ', ',', '(', ')').Where(p => p.Length > 0));

static void WriteMesh(TetMesh m, Case c, string file)
{
    var sb = new StringBuilder();
    sb.AppendLine($"# {c.Name}: {c.Constraints.Replace('\n', ' ')}");
    sb.AppendLine("# sections: vertices (x y z flags), tetrahedra (a b c d meanratio mindihedral maxdihedral), faces (a b c surface), labels (surface text)");
    sb.AppendLine($"vertices {m.VertexCount}");
    for (int v = 0; v < m.VertexCount; v++) sb.AppendLine($"{m.X[v]:R} {m.Y[v]:R} {m.Z[v]:R} {m.VertexFlags[v]}");
    sb.AppendLine($"tetrahedra {m.TetrahedronCount}");
    var t = m.Tetrahedra;
    for (int i = 0; i < m.TetrahedronCount; i++)
    {
        int a = t[i * 4], b = t[i * 4 + 1], cc = t[i * 4 + 2], d = t[i * 4 + 3];
        var (lo, hi) = DihedralRange(m, a, b, cc, d);
        sb.AppendLine($"{a} {b} {cc} {d} {m.Quality(i):F5} {lo:F3} {hi:F3}");
    }
    sb.AppendLine($"faces {m.BoundaryFaceCount}");
    for (int f = 0; f < m.BoundaryFaceCount; f++)
        sb.AppendLine($"{m.BoundaryFaces[f * 3]} {m.BoundaryFaces[f * 3 + 1]} {m.BoundaryFaces[f * 3 + 2]} {m.FaceSurface[f]}");
    var labels = m.SurfaceLabels.Select((l, i) => (l, i)).Where(p => p.l is not null).ToList();
    sb.AppendLine($"labels {labels.Count}");
    foreach (var (l, i) in labels) sb.AppendLine($"{i} {l!.Replace('\n', ' ')}");
    File.WriteAllText(file, sb.ToString());
}

static (double Lo, double Hi) DihedralRange(TetMesh m, int a, int b, int c, int d)
{
    int[] v = [a, b, c, d];
    int[] ea = [0, 0, 0, 1, 1, 2], eb = [1, 2, 3, 2, 3, 3];
    double lo = 180, hi = 0;
    for (int e = 0; e < 6; e++)
    {
        int p = v[ea[e]], q = v[eb[e]], r = v[ea[5 - e]], s = v[eb[5 - e]];
        double ang = Geometry.Dihedral(m.X[p], m.Y[p], m.Z[p], m.X[q], m.Y[q], m.Z[q], m.X[r], m.Y[r], m.Z[r], m.X[s], m.Y[s], m.Z[s]) * 180 / Math.PI;
        lo = Math.Min(lo, ang); hi = Math.Max(hi, ang);
    }
    return (lo, hi);
}

// ---------------------------------------------------------------------------------------------- data

/// <summary>A test domain; Exact = exact volume (NaN if unknown).</summary>
record Case(string Name, string Constraints, int Divisions, double Exact = double.NaN, double XMin = -1, double XMax = 1);

static class Cases
{
    private const double SphereVolume = 4.0 / 3 * Math.PI * 0.216;
    private const double Lens = Math.PI * (4 * 0.6 + 0.7) * (2 * 0.6 - 0.7) * (2 * 0.6 - 0.7) / 12;

    /// <summary>The domains of Metaxa.Meshing.Tests (MeshTests.Cases), same order and resolution.</summary>
    public static readonly Case[] All =
    [
        new("sphere", "x*x+y*y+z*z < 0.81", 16, 4.0 / 3 * Math.PI * 0.729),
        new("cylinder", "x*x+y*y < 0.64 and abs(z) < 0.7", 20, Math.PI * 0.64 * 1.4),
        new("cube minus sphere", "x*x+y*y+z*z > 0.49", 16, 8 - 4.0 / 3 * Math.PI * 0.343),
        new("torus", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.0625", 24, 2 * Math.PI * Math.PI * 0.6 * 0.0625),
        new("sphere cut by two planes", "x*x+y*y+z*z < 0.81 and z < 0.3 and x < 0.4", 20),
        new("plane through nodes", "z < 0", 16, 4),
        new("sphere clipped by box", "x*x+y*y+z*z < 1.44", 16),
        new("undefined region", "sqrt(x+0.5) < 1 and x*x+y*y+z*z < 0.9", 16),
        new("thin shell", "x*x+y*y+z*z < 0.81 and x*x+y*y+z*z > 0.64", 24, 4.0 / 3 * Math.PI * (0.729 - 0.512)),
        new("cone", "sqrt(x*x+y*y) < 0.8*(0.8-z) and z > -0.6", 24),
        new("anisotropic cells", "x*x/4+y*y+z*z < 0.81", 16, XMin: -2, XMax: 2),
        new("whole box", "", 6, 8),
        new("gyroid", "abs(sin(4*x)*cos(4*y)+sin(4*y)*cos(4*z)+sin(4*z)*cos(4*x)) < 0.4", 32),
        new("cube from max and abs", "max(abs(x), abs(y), abs(z)) < 0.55", 16, 1.1 * 1.1 * 1.1),
        new("union of two spheres", "(x-0.35)**2+y*y+z*z < 0.36 or (x+0.35)**2+y*y+z*z < 0.36", 20, 2 * SphereVolume - Lens),
        new("intersection of two spheres", "(x-0.35)**2+y*y+z*z < 0.36 and (x+0.35)**2+y*y+z*z < 0.36", 24, Lens),
        new("union cut by a plane", "((x-0.35)**2+y*y+z*z < 0.36 or (x+0.35)**2+y*y+z*z < 0.36) and z < 0.2", 20),
    ];

    /// <summary>Domains drawn in the figures (examples of the web application).</summary>
    public static readonly Case[] Figures =
    [
        new("union cut by a plane", "((x-0.35)**2+y*y+z*z < 0.36 or (x+0.35)**2+y*y+z*z < 0.36) and z < 0.2", 20),
        new("cube with a spherical hole", "max(abs(x), abs(y), abs(z)) < 0.6 and x*x + y*y + z*z > 0.5", 20),
        new("pipe tee", "(y*y + z*z < 0.16 and abs(x) < 0.9) or (x*x + y*y < 0.16 and z > 0 and z < 0.9)", 24),
        new("bracket with a hole", "((x < -0.2 or z < -0.4) and (x + 0.6)**2 + (z - 0.3)**2 > 0.05) and abs(y) < 0.5 and x > -0.9 and z > -0.9 and x < 0.9 and z < 0.7", 24),
        new("sphere with a curved cut and a rod", "(x**2 + y**2 + z**2 < 1 && x + y < z**2) || (x**2 + z**2 < 0.25)", 24),
        new("torus", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.0625", 24),
        new("gyroid", "abs(sin(4*x)*cos(4*y)+sin(4*y)*cos(4*z)+sin(4*z)*cos(4*x)) < 0.4", 24),
    ];
}

/// <summary>A small CSV writer (invariant culture, round-trip doubles).</summary>
sealed class Csv(params string[] header)
{
    private readonly StringBuilder _sb = new(string.Join(",", header) + "\n");

    public void Row(params object[] values)
    {
        _sb.AppendLine(string.Join(",", values.Select(v => v switch
        {
            double d => double.IsNaN(d) ? "" : d.ToString("G6", CultureInfo.InvariantCulture),
            string s => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s,
            _ => Convert.ToString(v, CultureInfo.InvariantCulture),
        })));
    }

    public void Save(string path) => File.WriteAllText(path, _sb.ToString());
}
