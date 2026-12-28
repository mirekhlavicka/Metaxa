// Experiments for the paper. Writes CSV files to paper/data and mesh files to paper/data/meshes.
//   dotnet run -c Release --project paper/scripts/Experiments            (all experiments)
//   dotnet run -c Release --project paper/scripts/Experiments -- cases   (only some: cases, phases, ablation,
//                                                                       alpha, scaling, expressions, meshes, refine,
//                                                                       refineconv, reveal, sdf, figmeshes, adapt, fem,
//                                                                       gallery, galleryrefine, rescue, femscrew (in fem),
//                                                                       angles, anglesweep, wedges, heatconv, heatpeak,
//                                                                       heatfigure, femrefine: not in "all")
// Times are wall-clock times of the .NET JIT build on the machine it runs on (not WebAssembly).
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Metaxa.FEM;
using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;
using Metaxa.Meshing.Sdf;
using Metaxa.Meshing.Tests;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

string dataDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../data"));
Directory.CreateDirectory(Path.Combine(dataDir, "meshes"));
var only = new HashSet<string>(args, StringComparer.OrdinalIgnoreCase);
bool Run(string name) => only.Count == 0 || only.Contains(name);
Console.WriteLine($"data: {dataDir}");

string examplesDir = Path.GetFullPath(Path.Combine(dataDir, "../../Metaxa.Web/wwwroot/examples"));
if (only.Contains("angles"))
    await AnglesExperiment.RunAsync(dataDir, examplesDir, Cases.All.Select(c => (c.Name, c.Constraints, c.Divisions, c.XMin, c.XMax)));
if (only.Contains("anglesweep"))
    await AnglesExperiment.SweepAsync(dataDir, examplesDir,
        ["Three cylinders cut by a star", "Cube with three crossing bores (not)", "Pipe tee", "Sphere cut by two planes",
         "Ellipsoid with a slanted bore (refine)", "Sphere cut by a curved surface, with a rod"],
        [0.5, 0.75, 1, 1.5, 2]);
if (only.Contains("wedges"))
    await AnglesExperiment.WedgesAsync(dataDir, [5, 7.5, 10, 12.5, 15, 20, 25, 30, 40, 50, 60, 75, 90, 120, 150, 210, 270, 330], [16, 32]);
if (only.Contains("heatconv")) await HeatExperiments.ConvergenceAsync(dataDir);
if (only.Contains("heatpeak")) await HeatExperiments.PeakAsync(dataDir);
if (only.Contains("heatfigure")) await HeatExperiments.FigureAsync(dataDir, WriteMesh);
if (only.Contains("femrefine")) await HeatExperiments.RefineAsync(dataDir);
if (only.Count > 0 && only.All(n => n is "angles" or "anglesweep" or "wedges" or "heatconv" or "heatpeak" or "heatfigure" or "femrefine")) { Console.WriteLine("done"); return; }

// Warm up the JIT (tiered compilation) on every domain in both modes, so no timed case is penalised
for (int w = 0; w < 2; w++)
    foreach (var c in Cases.All.Concat(Cases.Gallery)) { await Build(c, false); await Build(c, true); }

if (Run("cases")) await CasesExperiment(Cases.All, "cases.csv", false);
if (Run("gallery")) await CasesExperiment(Cases.Gallery, "gallery.csv", true);
if (Run("phases")) await PhasesExperiment();
if (Run("ablation")) await AblationExperiment();
if (Run("alpha")) await AlphaExperiment();
if (Run("alpha2")) await Alpha2Experiment();
if (Run("scaling")) await ScalingExperiment();
if (Run("expressions")) ExpressionsExperiment();
if (Run("meshes")) await MeshesExperiment();
if (Run("refine")) await RefineExperiment();
if (Run("rescue")) await RescueExperiment();
if (Run("galleryrefine")) await GalleryRefineExperiment();
if (Run("refineconv")) await RefineConvergenceExperiment();
if (Run("reveal")) await RevealExperiment();
if (Run("sdf")) await SdfExperiment();
if (Run("figmeshes")) await FigureMeshesExperiment();
if (Run("adapt")) await AdaptExperiment();
if (Run("fem") || Run("femconv") || Run("femdomains") || Run("femadapt"))
    await FemExperiment(Run("fem") || Run("femconv"), Run("fem") || Run("femdomains"), Run("fem") || Run("femadapt"));
if (Run("fem") || Run("femscrew")) await FemScrewExperiment();
Console.WriteLine("done");

// ---------------------------------------------------------------------------------------------- experiments

// E1: every test domain (or gallery example), fast and quality mode: statistics, volume error, distance from the
// surfaces, time. Without an exact volume and with `reference`, the volume is compared with a finer mesh of the same
// box (about 3x the divisions per axis, at most about 600k cells; quality mode); ref_factor says how much finer.
async Task CasesExperiment(Case[] list, string file, bool reference)
{
    var csv = new Csv("case", "mode", "n", "leaves", "vertices", "tets", "bfaces", "curve_vertices", "corner_vertices",
        "min_q", "mean_q", "q_below_03", "min_dih", "max_dih", "dih_below10", "dih_above165",
        "min_tri_q", "mean_tri_q", "min_tri_angle", "tri_below20", "tri_below30",
        "exact_volume", "volume_error", "max_surface_distance",
        "background_tets", "pruned", "snapped", "cut_points", "repair_splits",
        "flips23", "flips32", "edge_removals", "boundary_flips", "collapses", "ms", "ref_factor", "genus", "pieces");
    foreach (var c0 in list)
    {
        var c = c0;
        double refFactor = double.NaN;
        if (reference && double.IsNaN(c.Exact))
        {
            var b = Settings(c, true);
            double cells = (double)b.DivisionsX * b.DivisionsY * b.DivisionsZ;
            refFactor = Math.Min(3, Math.Cbrt(600_000 / cells));
            var fine = b with
            {
                DivisionsX = (int)Math.Round(b.DivisionsX * refFactor), DivisionsY = (int)Math.Round(b.DivisionsY * refFactor),
                DivisionsZ = (int)Math.Round(b.DivisionsZ * refFactor),
            };
            c = c with { Exact = MeshChecks.Volume(await TetMesher.BuildAsync(fine)) };
            Console.WriteLine($"{file}: {c.Name} reference volume {c.Exact:G6} at {refFactor:F2}x");
        }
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
            var topo = SurfaceTopology.OfBoundary(m);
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
                st.Flips23, st.Flips32, st.EdgeRemovals, st.BoundaryFlips, st.Collapses, times[1], refFactor, topo.Genus, topo.Components);
            Console.WriteLine($"{file}: {c.Name} {(quality ? "quality" : "fast")} {st.Tetrahedra} tets, min q {st.MinQuality:F3}, {times[1]:F0} ms");
        }
    }
    csv.Save(Path.Combine(dataDir, file));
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
    foreach (var c in Cases.Figures.Concat(Cases.Gallery))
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

// E8: curvature refinement of the refinement examples (and torus, gyroid): before and after, both modes
async Task RefineExperiment()
{
    var csv = new Csv("case", "mode", "stage", "vertices", "tets", "bfaces", "min_q", "mean_q", "min_dih", "max_dih",
        "min_tri_angle", "tri_below30", "mean_tri_q", "max_surface_dev", "max_curve_dev", "edges_above", "edges_measured",
        "volume_error", "splits", "max_surface_distance", "ms");
    var refine = new RefineSettings { Tolerance = 0.02, Rounds = 3 };
    foreach (var c in Cases.Refinement)
    {
        foreach (bool quality in new[] { false, true })
        {
            var mesh = await Build(c, quality);
            var dev = await TetMesher.MeasureDeviationAsync(mesh, refine);
            Row(csv, c, quality, "build", mesh, dev, 0, mesh.Statistics.Milliseconds);
            var times = new List<double>();
            TetMesh refined = mesh;
            for (int r = 0; r < 3; r++)
            {
                var sw = Stopwatch.StartNew();
                refined = await TetMesher.RefineAsync(mesh, refine);
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            var dev2 = await TetMesher.MeasureDeviationAsync(refined, refine);
            Row(csv, c, quality, "refined", refined, dev2, refined.Statistics.RefineSplits, times[1]);
            Console.WriteLine($"refine: {c.Name} {(quality ? "quality" : "fast")} {mesh.VertexCount} -> {refined.VertexCount} vertices, {times[1]:F0} ms");
        }
    }
    csv.Save(Path.Combine(dataDir, "refine.csv"));

    static void Row(Csv csv, Case c, bool quality, string stage, TetMesh m, DeviationReport d, int splits, double ms)
    {
        var st = m.Statistics;
        double volErr = double.IsNaN(c.Exact) ? double.NaN : (MeshChecks.Volume(m) - c.Exact) / c.Exact;
        csv.Row(c.Name, quality ? "quality" : "fast", stage, st.Vertices, st.Tetrahedra, st.BoundaryFaces, st.MinQuality,
            st.MeanQuality, st.MinDihedralDegrees, st.MaxDihedralDegrees, st.MinBoundaryAngleDegrees, st.BoundaryAngleBelow30,
            st.MeanBoundaryTriangleQuality, d.MaxSurface, d.MaxCurve, d.EdgesAboveTolerance, d.EdgesMeasured, volErr, splits,
            MeshChecks.MaxSurfaceDistance(m, m.Settings), ms);
    }
}

// E8b: the rescue rule of the refinement, on curves that bend tighter than a cell (default refinement settings, as in
// the web application): before and after, both modes, with the curve deviation left at the tight bends
async Task RescueExperiment()
{
    var csv = new Csv("case", "mode", "stage", "vertices", "tets", "min_q", "mean_q", "min_dih", "max_dih", "min_tri_angle",
        "max_surface_dev", "max_curve_dev", "edges_above", "edges_measured", "ms");
    var refine = new RefineSettings();
    foreach (var c in Cases.Rescue)
    {
        foreach (bool quality in new[] { false, true })
        {
            var mesh = await Build(c, quality);
            var dev = await TetMesher.MeasureDeviationAsync(mesh, refine);
            var sw = Stopwatch.StartNew();
            var refined = await TetMesher.RefineAsync(mesh, refine);
            double ms = sw.Elapsed.TotalMilliseconds;
            var dev2 = await TetMesher.MeasureDeviationAsync(refined, refine);
            foreach (var (stage, m, d, t) in new[] { ("build", mesh, dev, mesh.Statistics.Milliseconds), ("refined", refined, dev2, ms) })
            {
                var st = m.Statistics;
                csv.Row(c.Name, quality ? "quality" : "fast", stage, st.Vertices, st.Tetrahedra, st.MinQuality, st.MeanQuality,
                    st.MinDihedralDegrees, st.MaxDihedralDegrees, st.MinBoundaryAngleDegrees, d.MaxSurface, d.MaxCurve,
                    d.EdgesAboveTolerance, d.EdgesMeasured, t);
            }
            Console.WriteLine($"rescue: {c.Name} {(quality ? "quality" : "fast")}: worst {mesh.Statistics.MinQuality:F3} -> {refined.Statistics.MinQuality:F3}, " +
                $"curve dev {dev.MaxCurve:F3} -> {dev2.MaxCurve:F3}");
        }
    }
    csv.Save(Path.Combine(dataDir, "rescue.csv"));
}

// E8c: the first three gallery examples (figure panels a-c) refined with the default settings of the web application,
// quality mode: meshes for the figure and the numbers before and after
async Task GalleryRefineExperiment()
{
    var csv = new Csv("case", "stage", "vertices", "tets", "min_q", "min_dih", "max_dih", "min_tri_angle",
        "max_surface_dev", "max_curve_dev", "edges_above", "edges_measured", "max_surface_distance", "ms");
    var refine = new RefineSettings();
    foreach (var c in Cases.Gallery.Take(3))
    {
        var mesh = await Build(c, true);
        var sw = Stopwatch.StartNew();
        var refined = await TetMesher.RefineAsync(mesh, refine);
        double ms = sw.Elapsed.TotalMilliseconds;
        foreach (var (stage, m, t) in new[] { ("build", mesh, mesh.Statistics.Milliseconds), ("refined", refined, ms) })
        {
            var d = await TetMesher.MeasureDeviationAsync(m, refine);
            var st = m.Statistics;
            csv.Row(c.Name, stage, st.Vertices, st.Tetrahedra, st.MinQuality, st.MinDihedralDegrees, st.MaxDihedralDegrees,
                st.MinBoundaryAngleDegrees, d.MaxSurface, d.MaxCurve, d.EdgesAboveTolerance, d.EdgesMeasured,
                MeshChecks.MaxSurfaceDistance(m, m.Settings), t);
        }
        WriteMesh(refined, c, Path.Combine(dataDir, "meshes", $"{Slug(c.Name)}-quality-refined.txt"));
        Console.WriteLine($"galleryrefine: {c.Name}: {mesh.VertexCount} -> {refined.VertexCount} vertices, worst {refined.Statistics.MinQuality:F3}, {ms:F0} ms");
    }
    csv.Save(Path.Combine(dataDir, "galleryrefine.csv"));
}

// E9: refinement against uniform lattices: chord deviation and volume error against the number of vertices
async Task RefineConvergenceExperiment()
{
    var csv = new Csv("case", "method", "parameter", "vertices", "bfaces", "max_surface_dev", "max_curve_dev",
        "volume_error", "min_q", "min_tri_angle", "ms");
    var cases = new[] { Cases.Refinement.Single(k => k.Name == "half thin ring"), Cases.All.Single(k => k.Name == "torus") };
    var probe = new RefineSettings { Tolerance = 0.02 };
    foreach (var c in cases)
    {
        foreach (int n in new[] { 12, 16, 20, 24, 32, 40, 48, 64 })
        {
            var m = await Build(c with { Divisions = n }, false);
            var d = await TetMesher.MeasureDeviationAsync(m, probe);
            csv.Row(c.Name, "uniform", n, m.VertexCount, m.BoundaryFaceCount, d.MaxSurface, d.MaxCurve,
                (MeshChecks.Volume(m) - c.Exact) / c.Exact, m.Statistics.MinQuality, m.Statistics.MinBoundaryAngleDegrees, m.Statistics.Milliseconds);
        }
        var coarse = await Build(c, false);
        foreach (double tol in new[] { 0.08, 0.04, 0.02, 0.01, 0.005 })
        {
            var r = await TetMesher.RefineAsync(coarse, new RefineSettings { Tolerance = tol, Rounds = 6, MinEdgeFraction = 0.05 });
            var d = await TetMesher.MeasureDeviationAsync(r, probe);
            csv.Row(c.Name, "refined", tol, r.VertexCount, r.BoundaryFaceCount, d.MaxSurface, d.MaxCurve,
                (MeshChecks.Volume(r) - c.Exact) / c.Exact, r.Statistics.MinQuality, r.Statistics.MinBoundaryAngleDegrees,
                coarse.Statistics.Milliseconds + r.Statistics.RefineMilliseconds);
            Console.WriteLine($"refineconv: {c.Name} tol {tol}: {r.VertexCount} vertices");
        }
    }
    csv.Save(Path.Combine(dataDir, "refineconv.csv"));
}

// E10: revealing small features: without, with, with curvature
async Task RevealExperiment()
{
    var csv = new Csv("case", "variant", "vertices", "tets", "volume", "exact", "volume_error", "min_q", "mean_q",
        "min_tri_angle", "candidates", "confirmed", "bent", "splits", "evaluations", "reveal_ms", "ms");
    foreach (var c0 in Cases.Reveal)
    {
        var c = c0;
        if (c.Example != null && double.IsNaN(c.Exact))
        {
            // reference: three times the divisions, with reveal and the curvature criterion (the example's halvings)
            var b = Settings(c, true);
            var fine = b with { DivisionsX = 3 * b.DivisionsX, DivisionsY = 3 * b.DivisionsY, DivisionsZ = 3 * b.DivisionsZ,
                RevealSmallFeatures = true, RevealCurvature = true };
            c = c with { Exact = MeshChecks.Volume(await TetMesher.BuildAsync(fine)) };
            Console.WriteLine($"reveal: {c.Name} reference volume {c.Exact:G6}");
        }
        foreach (var (variant, reveal, curvature) in new[] { ("off", false, false), ("reveal", true, false), ("curvature", true, true) })
        {
            var s = Settings(c, false) with { RevealSmallFeatures = reveal, RevealCurvature = curvature };
            var times = new List<double>();
            TetMesh m = null!;
            try
            {
                for (int r = 0; r < 3; r++) { var sw = Stopwatch.StartNew(); m = await TetMesher.BuildAsync(s); times.Add(sw.Elapsed.TotalMilliseconds); }
            }
            catch (InvalidOperationException)
            {
                // the feature was not seen at all: an empty domain
                csv.Row(c.Name, variant, 0, 0, 0.0, c.Exact, -1.0, double.NaN, double.NaN, double.NaN, 0, 0, 0, 0, 0, 0.0, 0.0);
                continue;
            }
            times.Sort();
            var st = m.Statistics;
            double vol = MeshChecks.Volume(m);
            csv.Row(c.Name, variant, st.Vertices, st.Tetrahedra, vol, c.Exact, double.IsNaN(c.Exact) ? double.NaN : (vol - c.Exact) / c.Exact,
                st.MinQuality, st.MeanQuality, st.MinBoundaryAngleDegrees, st.RevealCandidates, st.RevealConfirmed, st.RevealBent,
                st.RevealSplits, st.RevealEvaluations, st.RevealMilliseconds, times[1]);
        }
        Console.WriteLine($"reveal: {c.Name}");
    }
    csv.Save(Path.Combine(dataDir, "reveal.csv"));
}

// E11: sdf leaves: triangle meshes against the analytic surfaces they approximate, the far-vertex bound, a scanned model
async Task SdfExperiment()
{
    var csv = new Csv("case", "triangles", "n", "variant", "vertices", "tets", "volume", "exact", "volume_error",
        "min_q", "min_dih", "max_dih", "min_tri_angle", "far_skipped", "queries", "max_surface_distance", "ms");
    var sphere = new TriangleMeshDistance(TriangleMeshes.Sphere(0.8, 5).Vertices, TriangleMeshes.Sphere(0.8, 5).Triangles);
    var torusMesh = TriangleMeshes.Torus(0.6, 0.25, 256, 96);
    var torus = new TriangleMeshDistance(torusMesh.Vertices, torusMesh.Triangles);
    var bunnyMesh = Stl.Read(File.ReadAllBytes(Path.Combine(dataDir, "../../Metaxa.Web/wwwroot/meshes/bunny.stl"))).FitToCube();
    var bunny = new TriangleMeshDistance(bunnyMesh.Vertices, bunnyMesh.Triangles);
    var meshes = new Dictionary<string, TriangleMeshDistance>(StringComparer.OrdinalIgnoreCase)
        { ["ball"] = sphere, ["ring"] = torus, ["bunny"] = bunny };
    double bunnyVolume = MeshVolume(bunnyMesh);
    var runs = new (string Name, string Formula, int Triangles, double Exact, double Box)[]
    {
        ("sphere, analytic", "x*x+y*y+z*z < 0.64", 0, 4.0 / 3 * Math.PI * 0.512, 1),
        ("sphere, sdf", "sdf(ball) < 0", sphere.TriangleCount, MeshVolume(TriangleMeshes.Sphere(0.8, 5)), 1),
        ("sphere, sdf, no bound", "sdf(ball) + 0*x < 0", sphere.TriangleCount, MeshVolume(TriangleMeshes.Sphere(0.8, 5)), 1),
        ("torus, analytic", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.0625", 0, 2 * Math.PI * Math.PI * 0.6 * 0.0625, 1),
        ("torus, sdf", "sdf(ring) < 0", torus.TriangleCount, MeshVolume(torusMesh), 1),
        ("bunny", "sdf(bunny) < 0", bunny.TriangleCount, bunnyVolume, 1.05),
        ("bunny, no bound", "sdf(bunny) + 0*x < 0", bunny.TriangleCount, bunnyVolume, 1.05),
        ("bunny cut by a sphere and a plane", "sdf(bunny) < 0 and x*x+y*y+z*z > 0.25 and z > -0.6", bunny.TriangleCount, double.NaN, 1.05),
        ("two moved bunnies", "sdf(bunny, x - 0.3, y, z) < 0 or sdf(bunny, cos(0.8)*x - sin(0.8)*y + 0.3, sin(0.8)*x + cos(0.8)*y, z) < 0", bunny.TriangleCount, double.NaN, 1.4),
    };
    foreach (var r in runs)
    {
        foreach (int n in new[] { 16, 32 })
        {
            foreach (bool quality in new[] { false, true })
            {
                var s = new MeshSettings
                {
                    XMin = -r.Box, XMax = r.Box, YMin = -r.Box, YMax = r.Box, ZMin = -r.Box, ZMax = r.Box,
                    DivisionsX = n, DivisionsY = n, DivisionsZ = n, Constraints = r.Formula, Meshes = meshes, QualityMesh = quality,
                };
                await TetMesher.BuildAsync(s);     // warm-up
                var times = new List<double>();
                TetMesh m = null!;
                long q0 = sphere.Queries + torus.Queries + bunny.Queries, queries = 0;
                for (int i = 0; i < 3; i++)
                {
                    long before = sphere.Queries + torus.Queries + bunny.Queries;
                    var sw = Stopwatch.StartNew();
                    m = await TetMesher.BuildAsync(s);
                    times.Add(sw.Elapsed.TotalMilliseconds);
                    queries = sphere.Queries + torus.Queries + bunny.Queries - before;
                }
                times.Sort();
                var st = m.Statistics;
                double vol = MeshChecks.Volume(m);
                csv.Row(r.Name, r.Triangles, n, quality ? "quality" : "fast", st.Vertices, st.Tetrahedra, vol, r.Exact,
                    double.IsNaN(r.Exact) ? double.NaN : (vol - r.Exact) / r.Exact, st.MinQuality, st.MinDihedralDegrees,
                    st.MaxDihedralDegrees, st.MinBoundaryAngleDegrees, st.FarSkipped, queries, MeshChecks.MaxSurfaceDistance(m, s), times[1]);
            }
        }
        Console.WriteLine($"sdf: {r.Name}");
    }
    csv.Save(Path.Combine(dataDir, "sdf.csv"));

    static double MeshVolume(TriangleMesh t)
    {
        double v = 0;
        var p = t.Vertices;
        for (int i = 0; i < t.Triangles.Length; i += 3)
        {
            int a = t.Triangles[i] * 3, b = t.Triangles[i + 1] * 3, c = t.Triangles[i + 2] * 3;
            v += p[a] * (p[b + 1] * p[c + 2] - p[b + 2] * p[c + 1]) - p[a + 1] * (p[b] * p[c + 2] - p[b + 2] * p[c])
               + p[a + 2] * (p[b] * p[c + 1] - p[b + 1] * p[c]);
        }
        return Math.Abs(v) / 6;
    }
}

// E12: meshes for the figures of the new sections (refinement detail, reveal, sdf)
async Task FigureMeshesExperiment()
{
    var refine = new RefineSettings { Tolerance = 0.02, Rounds = 3 };
    foreach (var name in new[] { "ring cut by a sphere", "half thin ring", "cylinder with a wavy top" })
    {
        var c = Cases.Refinement.Single(k => k.Name == name);
        var m = await Build(c, false);
        WriteMesh(m, c, Path.Combine(dataDir, "meshes", $"{Slug(c.Name)}-build.txt"));
        var r = await TetMesher.RefineAsync(m, refine);
        WriteMesh(r, c, Path.Combine(dataDir, "meshes", $"{Slug(c.Name)}-refined.txt"));
        Console.WriteLine($"figmeshes: {name} {m.VertexCount} -> {r.VertexCount}");
    }
    foreach (var c in Cases.Reveal.Where(k => k.Name is "ball with a small ball" or "thin plate with a thin rod"))
    {
        foreach (bool reveal in new[] { false, true })
        {
            TetMesh m;
            try { m = await TetMesher.BuildAsync(Settings(c, true) with { RevealSmallFeatures = reveal }); }
            catch (InvalidOperationException) { continue; }        // not seen at all without reveal
            WriteMesh(m, c, Path.Combine(dataDir, "meshes", $"{Slug(c.Name)}-{(reveal ? "reveal" : "off")}.txt"));
        }
    }
    var bunnyMesh = Stl.Read(File.ReadAllBytes(Path.Combine(dataDir, "../../Metaxa.Web/wwwroot/meshes/bunny.stl"))).FitToCube();
    var meshes = new Dictionary<string, TriangleMeshDistance>(StringComparer.OrdinalIgnoreCase)
        { ["bunny"] = new TriangleMeshDistance(bunnyMesh.Vertices, bunnyMesh.Triangles) };
    var bc = new Case("bunny cut by a sphere and a plane", "sdf(bunny) < 0 and x*x+y*y+z*z > 0.25 and z > -0.6", 32, double.NaN, -1.05, 1.05);
    var bm = await TetMesher.BuildAsync(new MeshSettings
    {
        XMin = -1.05, XMax = 1.05, YMin = -1.05, YMax = 1.05, ZMin = -1.05, ZMax = 1.05, DivisionsX = 32, DivisionsY = 32, DivisionsZ = 32,
        Constraints = bc.Constraints, Meshes = meshes, QualityMesh = true,
    });
    WriteMesh(bm, bc, Path.Combine(dataDir, "meshes", "bunny-cut-quality.txt"));
}

// E13: adaptation to a function g: new boundary vertices projected onto the exact surfaces (the default) against
// placement at the edge midpoints (on the old facets). The domains and functions are the web application's examples of
// the "Adaptation to a function" menu (fast mode, the example's tolerance, default rounds and limits).
async Task AdaptExperiment()
{
    var csv = new Csv("case", "variant", "n", "tolerance", "vertices", "tets", "new_surface_vertices", "new_curve_vertices",
        "max_error", "marked", "min_q", "mean_q", "min_dih", "max_dih", "min_tri_angle", "volume", "exact", "volume_error",
        "max_vertex_distance", "max_face_distance", "mean_face_distance", "max_new_face_distance", "mean_new_face_distance",
        "new_faces", "max_surface_dev", "max_curve_dev", "splits", "rounds", "ms");
    var probe = new RefineSettings { Tolerance = 0.02 };
    foreach (var c in AdaptCases.All)
    {
        var s = Settings(new Case(c.Name, c.Constraints, c.Divisions), false);
        var built = await TetMesher.BuildAsync(s);
        var settings = new AdaptSettings { Function = c.Function, Tolerance = c.Tolerance };
        await TetMesher.AdaptAsync(built, settings);                     // warm-up
        var variants = new List<(string Name, TetMesh Mesh, double Ms)> { ("built", built, built.Statistics.Milliseconds) };
        foreach (bool project in new[] { true, false })
        {
            var sw = Stopwatch.StartNew();
            var a = await TetMesher.AdaptAsync(built, settings with { ProjectBoundary = project });
            variants.Add((project ? "projected" : "midpoint", a, sw.Elapsed.TotalMilliseconds));
        }
        foreach (var (name, m, ms) in variants)
        {
            var report = await TetMesher.MeasureAdaptationAsync(m, settings);
            var dev = await TetMesher.MeasureDeviationAsync(m, probe);
            var st = m.Statistics;
            int newSurface = 0, newCurve = 0;
            for (int v = built.VertexCount; v < m.VertexCount; v++)
            {
                int bits = System.Numerics.BitOperations.PopCount(m.VertexFlags[v]);
                if (bits == 1) newSurface++;
                else if (bits >= 2) newCurve++;
            }
            var fd = FaceDistances(m, built.VertexCount);
            double vol = MeshChecks.Volume(m);
            csv.Row(c.Name, name, c.Divisions, c.Tolerance, st.Vertices, st.Tetrahedra, newSurface, newCurve,
                report.MaxError, report.Marked, st.MinQuality, st.MeanQuality, st.MinDihedralDegrees, st.MaxDihedralDegrees,
                st.MinBoundaryAngleDegrees, vol, c.Exact, double.IsNaN(c.Exact) ? double.NaN : (vol - c.Exact) / c.Exact,
                MeshChecks.MaxSurfaceDistance(m, s), fd.Max, fd.Mean, fd.MaxNew, fd.MeanNew, fd.NewFaces,
                dev.MaxSurface, dev.MaxCurve, st.AdaptSplits, st.AdaptRounds, ms);
            Console.WriteLine($"adapt: {c.Name} {name}: {m.VertexCount} vertices, error {report.MaxError:F4}, " +
                $"new faces max dist {fd.MaxNew:E2}, {ms:F0} ms");
        }
        if (c.Figure)
        {
            foreach (var (name, m, _) in variants)
            {
                string file = Path.Combine(dataDir, "meshes", $"{Slug(c.Name)}-adapt-{name}.txt");
                WriteMesh(m, new Case(c.Name, c.Constraints, c.Divisions), file);
                File.WriteAllLines(Path.ChangeExtension(file, ".g.txt"),
                    TetMesher.EvaluateFunction(m, c.Function).Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
            }
        }
    }
    csv.Save(Path.Combine(dataDir, "adapt.csv"));

    // Convergence on the half ball: smaller tolerances, distance of the boundary from the exact surface where the peak is
    // (faces whose centroid has g >= 0.1 of the largest vertex value), projected against midpoint placement
    var conv = new Csv("case", "variant", "tolerance", "vertices", "boundary_vertices_region", "max_error", "min_q",
        "max_region_distance", "mean_region_distance", "max_vertex_distance", "volume_error", "ms");
    var hb = AdaptCases.All[0];
    var hs = Settings(new Case(hb.Name, hb.Constraints, hb.Divisions), false);
    var hbuilt = await TetMesher.BuildAsync(hs);
    var gf = ExpressionCompiler.Compile(hb.Function);
    foreach (double tol in new[] { 0.016, 0.008, 0.004, 0.002, 0.001, 0.0005 })
    {
        foreach (bool project in new[] { true, false })
        {
            var a = new AdaptSettings { Function = hb.Function, Tolerance = tol, Rounds = 12, MinEdgeFraction = 1.0 / 64, ProjectBoundary = project };
            var sw = Stopwatch.StartNew();
            var m = await TetMesher.AdaptAsync(hbuilt, a);
            double ms = sw.Elapsed.TotalMilliseconds;
            double gmax = 0;
            for (int v = 0; v < m.VertexCount; v++) gmax = Math.Max(gmax, gf(m.X[v], m.Y[v], m.Z[v]));
            var fd = FaceDistances(m, int.MaxValue, (x, y, z) => gf(x, y, z) >= 0.1 * gmax);
            var regionVertices = new HashSet<int>();
            for (int i = 0; i < m.BoundaryFaceCount; i++)
            {
                int p0 = m.BoundaryFaces[i * 3], p1 = m.BoundaryFaces[i * 3 + 1], p2 = m.BoundaryFaces[i * 3 + 2];
                if (gf((m.X[p0] + m.X[p1] + m.X[p2]) / 3, (m.Y[p0] + m.Y[p1] + m.Y[p2]) / 3, (m.Z[p0] + m.Z[p1] + m.Z[p2]) / 3) >= 0.1 * gmax)
                { regionVertices.Add(p0); regionVertices.Add(p1); regionVertices.Add(p2); }
            }
            var report = await TetMesher.MeasureAdaptationAsync(m, a);
            conv.Row(hb.Name, project ? "projected" : "midpoint", tol, m.VertexCount, regionVertices.Count, report.MaxError,
                m.Statistics.MinQuality, fd.Max, fd.Mean, MeshChecks.MaxSurfaceDistance(m, hs),
                (MeshChecks.Volume(m) - hb.Exact) / hb.Exact, ms);
            Console.WriteLine($"adaptconv: tol {tol} {(project ? "projected" : "midpoint")}: {m.VertexCount} vertices, region {regionVertices.Count}, " +
                $"mean dist {fd.Mean:E2}, error {report.MaxError:F4}");
        }
    }
    conv.Save(Path.Combine(dataDir, "adaptconv.csv"));
}

// FEM (Metaxa.FEM): Poisson problems with manufactured solutions on meshes of the mesher.
//  femconv.csv:    P1, straight P2 and curved P2 under uniform refinement of the lattice (4 cases)
//  femdomains.csv: P1 and curved P2 on every test and refinement domain, both modes (u = e^x sin y + z^2, Dirichlet)
//  femadapt.csv:   adaptation to the data (f and boundary values) with projected new boundary vertices against
//                  vertices at edge midpoints, a tolerance sweep, P1 (and curved P2 on the same adapted meshes)
async Task FemExperiment(bool doConv, bool doDomains, bool doAdapt)
{
    const string U = "sin(x)*exp(y)*cos(z)";
    const string Gx = "cos(x)*exp(y)*cos(z)", Gy = "sin(x)*exp(y)*cos(z)", Gz = "-sin(x)*exp(y)*sin(z)";
    static double Ux(double x, double y, double z) => Math.Sin(x) * Math.Exp(y) * Math.Cos(z);
    static double Dx(double x, double y, double z) => Math.Cos(x) * Math.Exp(y) * Math.Cos(z);
    static double Dy(double x, double y, double z) => Math.Sin(x) * Math.Exp(y) * Math.Cos(z);
    static double Dz(double x, double y, double z) => -Math.Sin(x) * Math.Exp(y) * Math.Sin(z);
    static IEnumerable<string> Labels(TetMesh m) => m.SurfaceLabels.Where(l => l != null).Select(l => l!);
    static List<BoundaryCondition> All(TetMesh m, BoundaryKind kind, string value, double alpha = 1) =>
        Labels(m).Select(l => new BoundaryCondition { Surface = l, Kind = kind, Value = value, Alpha = alpha }).ToList();

    // the cases: domain, source, conditions, exact solution and gradient
    var bubble = (Source: "exp(x)*(6 + 4*x - (0.81 - x*x - y*y - z*z))",
        U: (Function3)((x, y, z) => (0.81 - x * x - y * y - z * z) * Math.Exp(x)),
        Dx: (Function3)((x, y, z) => Math.Exp(x) * (0.81 - x * x - y * y - z * z - 2 * x)),
        Dy: (Function3)((x, y, z) => -2 * y * Math.Exp(x)),
        Dz: (Function3)((x, y, z) => -2 * z * Math.Exp(x)));
    var cases = new (string Name, string Constraints, string Source, Func<TetMesh, List<BoundaryCondition>> Conditions,
        Function3 U, Function3 Dx, Function3 Dy, Function3 Dz)[]
    {
        ("sphere, zero Dirichlet", "x*x+y*y+z*z < 0.81", bubble.Source, m => All(m, BoundaryKind.Dirichlet, "0"),
            bubble.U, bubble.Dx, bubble.Dy, bubble.Dz),
        ("sphere cut by a plane, Neumann", "x*x+y*y+z*z < 0.81 and z > -0.3", U, m =>
        [
            new() { Surface = Labels(m).Single(l => l.Contains("x*x")), Kind = BoundaryKind.Neumann, Value = $"(x*{Gx} + y*{Gy} + z*{Gz})/0.9" },
            new() { Surface = Labels(m).Single(l => !l.Contains("x*x")), Kind = BoundaryKind.Dirichlet, Value = U },
        ], Ux, Dx, Dy, Dz),
        ("sphere, Robin", "x*x+y*y+z*z < 0.81", U, m => All(m, BoundaryKind.Robin, $"(x*{Gx} + y*{Gy} + z*{Gz})/0.9 + 3*{U}", 3),
            Ux, Dx, Dy, Dz),
        ("cylinder, mixed", "x*x+y*y < 0.64 and abs(z) < 0.7", U, m => Labels(m).Select(l => l.Contains("x*x")
            ? new BoundaryCondition { Surface = l, Kind = BoundaryKind.Neumann, Value = $"(x*{Gx} + y*{Gy})/sqrt(x*x+y*y)" }
            : new BoundaryCondition { Surface = l, Kind = BoundaryKind.Dirichlet, Value = U }).ToList(), Ux, Dx, Dy, Dz),
        // u = (0.64 - r^2)(x^2 + y^2 - 0.04): zero on the sphere and on the bore, a sharp circle at each rim
        ("sphere with a bore, zero Dirichlet", "x*x+y*y+z*z < 0.64 and x*x+y*y > 0.04",
            "-((x*x+y*y-0.04)*(-6) + 2*(-2*x)*(2*x) + 2*(-2*y)*(2*y) + (0.64-x*x-y*y-z*z)*4)",
            m => All(m, BoundaryKind.Dirichlet, "0"),
            (x, y, z) => (0.64 - x * x - y * y - z * z) * (x * x + y * y - 0.04),
            (x, y, z) => -2 * x * (x * x + y * y - 0.04) + (0.64 - x * x - y * y - z * z) * 2 * x,
            (x, y, z) => -2 * y * (x * x + y * y - 0.04) + (0.64 - x * x - y * y - z * z) * 2 * y,
            (x, y, z) => -2 * z * (x * x + y * y - 0.04)),
    };

    if (doConv) {
    var conv = new Csv("case", "elements", "n", "vertices", "tets", "min_q", "min_dih", "max_dih", "unknowns", "nonzeros",
        "l2", "h1", "iterations", "curved", "straightened", "assembly_ms", "solve_ms");
    foreach (var c in cases)
    {
        foreach (int div in new[] { 4, 8, 16, 32 })
        {
            var m = await TetMesher.BuildAsync(new MeshSettings { Constraints = c.Constraints, DivisionsX = div, DivisionsY = div, DivisionsZ = div });
            var st = m.Statistics;
            foreach (var el in new[] { Elements.P1, Elements.P2Straight, Elements.P2Curved })
            {
                var s = await PoissonSolver.SolveAsync(m, new PoissonProblem { Source = c.Source, Conditions = c.Conditions(m) }, new SolverSettings { Elements = el });
                if (!s.Converged || s.UnmatchedSurfaces.Count > 0) throw new InvalidOperationException($"{c.Name} {el} {div}");
                double l2 = ErrorNorms.L2(m, s, c.U), h1 = ErrorNorms.H1Semi(m, s, c.Dx, c.Dy, c.Dz);
                conv.Row(c.Name, el.ToString(), div, m.VertexCount, m.TetrahedronCount, st.MinQuality, st.MinDihedralDegrees,
                    st.MaxDihedralDegrees, s.Unknowns, s.NonZeros, l2, h1, s.Iterations, s.CurvedEdges, s.StraightenedEdges,
                    s.AssemblyMilliseconds, s.SolveMilliseconds);
                Console.WriteLine($"femconv: {c.Name} {el} {div}: unknowns {s.Unknowns}, L2 {l2:E3}, H1 {h1:E3}, CG {s.Iterations}");
            }
        }
    }
    conv.Save(Path.Combine(dataDir, "femconv.csv"));
    }

    // every domain, both modes: u = e^x sin y + z^2, Dirichlet on every surface (faces at an undefined region: Neumann 0,
    // which u does not satisfy: that domain is reported, not compared)
    if (doDomains) {
    var dom = new Csv("case", "mode", "n", "vertices", "min_q", "min_dih", "max_dih", "p1_unknowns", "p1_iterations", "p1_l2_rel",
        "p1_ms", "p2_unknowns", "p2_iterations", "p2_l2_rel", "p2_curved", "p2_straightened", "p2_ms");
    static double Ex(double x, double y, double z) => Math.Exp(x) * Math.Sin(y) + z * z;
    foreach (var c in Cases.All.Concat(Cases.Refinement.Where(r => r.Name is not ("torus" or "gyroid"))).Concat(Cases.Gallery))
    {
        foreach (bool quality in new[] { false, true })
        {
            var m = await Build(c, quality);
            var st = m.Statistics;
            var problem = new PoissonProblem { Source = "-2", Conditions = All(m, BoundaryKind.Dirichlet, "exp(x)*sin(y) + z*z") };
            double vol = Math.Sqrt(MeshChecks.Volume(m));
            var s1 = await PoissonSolver.SolveAsync(m, problem);
            var s2 = await PoissonSolver.SolveAsync(m, problem, new SolverSettings { Elements = Elements.P2Curved });
            double e1 = ErrorNorms.L2(m, s1.U, Ex) / vol, e2 = ErrorNorms.L2(m, s2, Ex) / vol;
            dom.Row(c.Name, quality ? "quality" : "fast", c.Divisions, m.VertexCount, st.MinQuality, st.MinDihedralDegrees, st.MaxDihedralDegrees,
                s1.Unknowns, s1.Iterations, e1, s1.AssemblyMilliseconds + s1.SolveMilliseconds,
                s2.Unknowns, s2.Iterations, e2, s2.CurvedEdges, s2.StraightenedEdges, s2.AssemblyMilliseconds + s2.SolveMilliseconds);
            Console.WriteLine($"femdomains: {c.Name} {(quality ? "quality" : "fast")}: P1 CG {s1.Iterations} {e1:E2}, P2 CG {s2.Iterations} {e2:E2}, straightened {s2.StraightenedEdges}");
        }
    }
    dom.Save(Path.Combine(dataDir, "femdomains.csv"));
    }
    if (!doAdapt) return;

    // adaptation to the data, projected against midpoints, tolerance sweep (coarse mesh of 8 divisions, smallest edge h/16)
    var ad = new Csv("case", "variant", "tolerance", "vertices", "boundary_vertices", "min_q", "p1_l2", "p1_h1", "p2_l2", "p2_h1",
        "p2s_l2", "p2s_h1", "p1_iterations", "adapt_ms");
    foreach (var c in cases.Where(k => k.Source == U))
    {
        var coarse = await TetMesher.BuildAsync(new MeshSettings { Constraints = c.Constraints, DivisionsX = 8, DivisionsY = 8, DivisionsZ = 8 });
        var c0 = c.Conditions(coarse);
        var surfaceFunctions = new Dictionary<int, string>();
        foreach (var bc in c0)
            for (int sid = 0; sid < 64; sid++)
                if (coarse.SurfaceLabels[sid] == bc.Surface) surfaceFunctions[sid] = bc.Value;
        async Task Row(string variant, double tol, TetMesh m, double ms)
        {
            var problem = new PoissonProblem { Source = U, Conditions = c.Conditions(m) };
            var s1 = await PoissonSolver.SolveAsync(m, problem);
            var s2 = await PoissonSolver.SolveAsync(m, problem, new SolverSettings { Elements = Elements.P2Curved });
            var s3 = await PoissonSolver.SolveAsync(m, problem, new SolverSettings { Elements = Elements.P2Straight });
            int nb = 0;
            for (int v = 0; v < m.VertexCount; v++) if (m.VertexFlags[v] != 0) nb++;
            double l1 = ErrorNorms.L2(m, s1.U, Ux), h1 = ErrorNorms.H1Semi(m, s1.U, Dx, Dy, Dz);
            double l2 = ErrorNorms.L2(m, s2, Ux), h2 = ErrorNorms.H1Semi(m, s2, Dx, Dy, Dz);
            double l3 = ErrorNorms.L2(m, s3, Ux), h3 = ErrorNorms.H1Semi(m, s3, Dx, Dy, Dz);
            ad.Row(c.Name, variant, tol, m.VertexCount, nb, m.Statistics.MinQuality, l1, h1, l2, h2, l3, h3, s1.Iterations, ms);
            Console.WriteLine($"femadapt: {c.Name} {variant} {tol}: {m.VertexCount} vertices, P1 L2 {l1:E3}, P2 L2 {l2:E3}");
        }
        await Row("coarse", double.NaN, coarse, 0);
        foreach (double tol in new[] { 0.008, 0.004, 0.002, 0.001, 0.0005 })
            foreach (bool project in new[] { true, false })
            {
                var sw = Stopwatch.StartNew();
                var adapted = await TetMesher.AdaptAsync(coarse, new AdaptSettings
                {
                    Function = U, SurfaceFunctions = surfaceFunctions, Tolerance = tol, Rounds = 8, MinEdgeFraction = 1.0 / 16,
                    ProjectBoundary = project,
                });
                await Row(project ? "projected" : "midpoint", tol, adapted, sw.Elapsed.TotalMilliseconds);
            }
    }
    ad.Save(Path.Combine(dataDir, "femadapt.csv"));
}

// FEM on the example "Screw on a pipe" (the web application's Poisson example, its own settings): P1 and curved P2 on the
// built mesh, then adaptation to the boundary data (each condition's value on its surface; the example's tolerance,
// default rounds and limits), solved again. No exact solution: the table reports sizes, iterations and the range of u;
// the meshes and the vertex values of u go to data/meshes for the figure.
async Task FemScrewExperiment()
{
    const string name = "Screw on a pipe: hot fluid in the bore, cold casing with a band heater (Poisson)";
    var c = Examples.Case(name, "screw on a pipe");
    var problem = Examples.Poisson(name);
    double tol = Examples.Json(name).GetProperty("adaptTolerance").GetDouble();
    var csv = new Csv("stage", "elements", "vertices", "tets", "min_q", "min_dih", "max_dih", "min_tri_angle", "genus",
        "unknowns", "nonzeros", "iterations", "u_min", "u_max", "curved", "straightened", "unmatched", "boundary_error",
        "marked_triangles", "new_surface_vertices", "new_curve_vertices", "assembly_ms", "solve_ms", "ms");
    var sw = Stopwatch.StartNew();
    var built = await Build(c, c.Quality);
    double buildMs = sw.Elapsed.TotalMilliseconds;
    static string Key(string l) => string.Concat(l.Where(ch => !char.IsWhiteSpace(ch))).ToLowerInvariant();
    var surfaceFunctions = new Dictionary<int, string>();
    foreach (var bc in problem.Conditions)
        for (int sid = 0; sid < 64; sid++)
            if (built.SurfaceLabels[sid] is { } l && Key(l) == Key(bc.Surface)) surfaceFunctions[sid] = bc.Value;
    var adapt = new AdaptSettings { SurfaceFunctions = surfaceFunctions, Tolerance = tol };
    sw.Restart();
    var adapted = await TetMesher.AdaptAsync(built, adapt);
    double adaptMs = sw.Elapsed.TotalMilliseconds;
    foreach (var (stage, m, ms) in new[] { ("built", built, buildMs), ("adapted", adapted, adaptMs) })
    {
        var report = await TetMesher.MeasureAdaptationAsync(m, adapt);
        int newSurface = 0, newCurve = 0;
        if (m != built)
            for (int v = built.VertexCount; v < m.VertexCount; v++)
            {
                int bits = System.Numerics.BitOperations.PopCount(m.VertexFlags[v]);
                if (bits == 1) newSurface++; else if (bits >= 2) newCurve++;
            }
        var st = m.Statistics;
        foreach (var el in new[] { Elements.P1, Elements.P2Curved })
        {
            var s = await PoissonSolver.SolveAsync(m, problem, new SolverSettings { Elements = el });
            if (!s.Converged) throw new InvalidOperationException($"screw {stage} {el}");
            double lo = s.U.Min(), hi = s.U.Max();
            if (el == Elements.P2Curved && s.EdgeU.Length > 0) { lo = Math.Min(lo, s.EdgeU.Min()); hi = Math.Max(hi, s.EdgeU.Max()); }
            csv.Row(stage, el.ToString(), m.VertexCount, m.TetrahedronCount, st.MinQuality, st.MinDihedralDegrees, st.MaxDihedralDegrees,
                st.MinBoundaryAngleDegrees, SurfaceTopology.OfBoundary(m).Genus, s.Unknowns, s.NonZeros, s.Iterations, lo, hi,
                s.CurvedEdges, s.StraightenedEdges, s.UnmatchedSurfaces.Count, report.MaxSurfaceError, report.MarkedTriangles,
                newSurface, newCurve, s.AssemblyMilliseconds, s.SolveMilliseconds, ms);
            Console.WriteLine($"femscrew: {stage} {el}: {m.VertexCount} vertices, unknowns {s.Unknowns}, CG {s.Iterations}, u {lo:F3}..{hi:F3}, " +
                $"boundary error {report.MaxSurfaceError:F4}, marked {report.MarkedTriangles}, unmatched {s.UnmatchedSurfaces.Count}");
            if (el == Elements.P1)
            {
                string file = Path.Combine(dataDir, "meshes", $"screw-on-a-pipe-{stage}.txt");
                WriteMesh(m, c, file);
                File.WriteAllLines(Path.ChangeExtension(file, ".u.txt"), s.U.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
            }
        }
    }
    csv.Save(Path.Combine(dataDir, "femscrew.csv"));
}

// Distance of each boundary face's centroid from the exact surface of the face (first order: |g|/|grad g|, central
// differences): maximum and area-weighted mean over all faces with a surface, and over the faces with a vertex id at
// or above firstNew (vertices added by the adaptation; it never renumbers, as it makes no collapses); only faces whose
// centroid satisfies `where`, if given.
static (double Max, double Mean, double MaxNew, double MeanNew, int NewFaces) FaceDistances(TetMesh m, int firstNew,
    Func<double, double, double, bool>? where = null)
{
    var s = m.Settings;
    var dom = string.IsNullOrWhiteSpace(s.Constraints) ? null : DomainExpression.Parse(s.Constraints, s.Meshes);
    double max = 0, sum = 0, area = 0, maxNew = 0, sumNew = 0, areaNew = 0, h = 1e-6;
    int newFaces = 0;
    var f = m.BoundaryFaces;
    for (int i = 0; i < m.BoundaryFaceCount; i++)
    {
        int k = m.FaceSurface[i];
        if (k < 0) continue;
        int a = f[i * 3], b = f[i * 3 + 1], c = f[i * 3 + 2];
        double x = (m.X[a] + m.X[b] + m.X[c]) / 3, y = (m.Y[a] + m.Y[b] + m.Y[c]) / 3, z = (m.Z[a] + m.Z[b] + m.Z[c]) / 3;
        if (where is not null && !where(x, y, z)) continue;
        double d = k switch
        {
            TetMesh.BoxXMin => Math.Abs(x - s.XMin), TetMesh.BoxXMax => Math.Abs(x - s.XMax),
            TetMesh.BoxYMin => Math.Abs(y - s.YMin), TetMesh.BoxYMax => Math.Abs(y - s.YMax),
            TetMesh.BoxZMin => Math.Abs(z - s.ZMin), TetMesh.BoxZMax => Math.Abs(z - s.ZMax),
            _ => Math.Abs(dom!.EvaluateLeaf(k, x, y, z)) / Math.Sqrt(
                Math.Pow((dom.EvaluateLeaf(k, x + h, y, z) - dom.EvaluateLeaf(k, x - h, y, z)) / (2 * h), 2) +
                Math.Pow((dom.EvaluateLeaf(k, x, y + h, z) - dom.EvaluateLeaf(k, x, y - h, z)) / (2 * h), 2) +
                Math.Pow((dom.EvaluateLeaf(k, x, y, z + h) - dom.EvaluateLeaf(k, x, y, z - h)) / (2 * h), 2)),
        };
        double ux = m.X[b] - m.X[a], uy = m.Y[b] - m.Y[a], uz = m.Z[b] - m.Z[a];
        double vx = m.X[c] - m.X[a], vy = m.Y[c] - m.Y[a], vz = m.Z[c] - m.Z[a];
        double ar = 0.5 * Math.Sqrt(Math.Pow(uy * vz - uz * vy, 2) + Math.Pow(uz * vx - ux * vz, 2) + Math.Pow(ux * vy - uy * vx, 2));
        max = Math.Max(max, d); sum += d * ar; area += ar;
        if (a >= firstNew || b >= firstNew || c >= firstNew)
        {
            maxNew = Math.Max(maxNew, d); sumNew += d * ar; areaNew += ar; newFaces++;
        }
    }
    return (max, area > 0 ? sum / area : 0, maxNew, areaNew > 0 ? sumNew / areaNew : double.NaN, newFaces);
}

// ---------------------------------------------------------------------------------------------- helpers

static MeshSettings Settings(Case c, bool quality) => c.Base != null ? c.Base with { QualityMesh = quality } : new()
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
record Case(string Name, string Constraints, int Divisions, double Exact = double.NaN, double XMin = -1, double XMax = 1)
{
    /// <summary>The web application's example this case was read from (null: a test-suite domain).</summary>
    public string? Example { get; init; }
    /// <summary>The example's settings (box, divisions per axis, reveal); null: cube [XMin, XMax]^3 with Divisions.</summary>
    public MeshSettings? Base { get; init; }
    /// <summary>The example's own quality flag.</summary>
    public bool Quality { get; init; }
}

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

    /// <summary>Refinement examples of the test suite (MeshTests.Cases, marked "refine" in the UI) plus torus and gyroid.</summary>
    public static readonly Case[] Refinement =
    [
        new("plate with a small hole", "abs(x) < 0.8 and abs(y) < 0.8 and abs(z) < 0.15 and x*x+y*y > 0.02", 16, (2.56 - Math.PI * 0.02) * 0.3),
        new("cube with crossing holes", "max(abs(x), abs(y), abs(z)) < 0.6 and y*y+z*z > 0.04 and x*x+z*z > 0.02", 16),
        new("pipe with a side hole", "x*x+y*y < 0.36 and x*x+y*y > 0.25 and abs(z) < 0.7 and y*y+z*z > 0.02", 24),
        new("half thin ring", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.0144 and x < 0", 20, Math.PI * Math.PI * 0.6 * 0.0144),
        new("ring cut by a sphere", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.04 and (x-0.6)**2+y*y+z*z > 0.16", 20),
        new("sphere with a bore", "x*x+y*y+z*z < 0.64 and x*x+y*y > 0.04", 16, 4.0 / 3 * Math.PI * Math.Pow(0.6, 1.5)),
        new("ellipsoid with a slanted bore", "x*x/0.64+y*y/0.25+z*z/0.36 < 1 and (x-z)**2/2+y*y > 0.03", 20),
        new("cylinder with a wavy top", "x*x+y*y < 0.49 and z > -0.6 and z < 0.3+0.2*sin(4*x)*cos(4*y)", 20),
        Examples.Case("Ball with a wavy cut and a ball on top (refine)", "wavy ball with a ball on top"),
        Examples.Case("Enzensberger star with three bores (refine)", "Enzensberger star with bores"),
        Examples.Case("Quartic with tetrahedral symmetry and three bores (refine)", "quartic with three bores"),
        Examples.Case("Torus with eight rings threaded on it (refine)", "torus with eight rings"),
        Examples.Case("Torus with sixteen curved tunnels (refine)", "torus with sixteen tunnels"),
        new("torus", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.0625", 24, 2 * Math.PI * Math.PI * 0.6 * 0.0625),
        new("gyroid", "abs(sin(4*x)*cos(4*y)+sin(4*y)*cos(4*z)+sin(4*z)*cos(4*x)) < 0.4", 32),
    ];

    /// <summary>Non-quadric examples of the web application (general menu), with the example's own box and resolution.
    /// Exact volume only for the helical pipe (every plane z = c cuts it in the same annulus: Cavalieri).</summary>
    public static readonly Case[] Gallery =
    [
        Examples.Case("Half heart on three legs, with a superball hole", "half heart on three legs"),
        Examples.Case("Heart cut flat, with a paraboloid spike", "heart with a spike"),
        Examples.Case("Superball with a bore and a ring of small superballs", "superballs"),
        Examples.Case("Three cylinders cut by a star", "three cylinders cut by a star"),
        Examples.Case("Schwarz P-like surface in a ball, cut by a plane", "Schwarz P in a ball"),
        Examples.Case("Tetrahedral frame: four balls joined by rods", "tetrahedral frame"),
        Examples.Case("Pipe winding along a helix", "helical pipe", Math.PI * (0.85 - 0.3) * 6),
        Examples.Case("Torus with sixteen meridian grooves", "torus with sixteen grooves"),
        Examples.Case("Cube with three crossing bores (not)", "cube with three bores (not)"),
    ];

    /// <summary>Curves bending tighter than a cell: the refinement's rescue rule (default refinement settings).</summary>
    public static readonly Case[] Rescue =
    [
        Examples.Case("Sixteen rings around a circle (heavy)", "sixteen rings"),
        Examples.Case("Torus with sixteen meridian grooves", "torus with sixteen grooves"),
    ];

    private static double Ball(double r) => 4.0 / 3 * Math.PI * r * r * r;

    /// <summary>Lens of two balls (radii R, r, centres d apart).</summary>
    private static double Lens2(double R, double r, double d)
        => Math.PI * Math.Pow(R + r - d, 2) * (d * d + 2 * d * r - 3 * r * r + 2 * d * R + 6 * r * R - 3 * R * R) / (12 * d);

    private static readonly double BumpDistance = Math.Sqrt(0.62 * 0.62 + 0.55 * 0.55 + 0.58 * 0.58);

    /// <summary>Small features (RevealTests and the UI examples marked "reveal"), 16 divisions.</summary>
    public static readonly Case[] Reveal =
    [
        new("hidden ball", "x*x+y*y+z*z < 0.3 or (x-0.62)**2+(y-0.55)**2+(z-0.58)**2 < 0.0016", 16, Ball(Math.Sqrt(0.3)) + Ball(0.04)),
        new("ball with a small ball", "x*x+y*y+z*z < 0.98 or (x-0.62)**2+(y-0.55)**2+(z-0.58)**2 < 0.0016", 16,
            Ball(Math.Sqrt(0.98)) + Ball(0.04) - Lens2(Math.Sqrt(0.98), 0.04, BumpDistance)),
        new("tiny balls", "(x-0.33)**2+(y-0.21)**2+(z-0.17)**2 < 0.0025 or (x+0.41)**2+(y-0.37)**2+(z+0.29)**2 < 0.0016", 16, Ball(0.05) + Ball(0.04)),
        new("thin plate with a thin rod", "((z-0.03)**2 < 0.000625 and abs(x) < 0.7 and abs(y) < 0.7) or ((x-0.03)**2+(y-0.02)**2 < 0.0009 and abs(z) < 0.7)", 16,
            1.4 * 1.4 * 0.05 + Math.PI * 0.0009 * (1.4 - 0.05)),
        new("half thin ring", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.0144 and x < 0", 20, Math.PI * Math.PI * 0.6 * 0.0144),
        new("plate with a small hole", "abs(x) < 0.8 and abs(y) < 0.8 and abs(z) < 0.15 and x*x+y*y > 0.02", 16, (2.56 - Math.PI * 0.02) * 0.3),
        new("sphere", "x*x+y*y+z*z < 0.81", 16, Ball(0.9)),
        new("gyroid", "abs(sin(4*x)*cos(4*y)+sin(4*y)*cos(4*z)+sin(4*z)*cos(4*x)) < 0.4", 32),
        Examples.Case("Two bumpy spheres (reveal)", "two bumpy spheres"),
    ];

    /// <summary>Domains drawn in the figures (examples of the web application).</summary>
    public static readonly Case[] Figures =
    [
        new("union cut by a plane", "((x-0.35)**2+y*y+z*z < 0.36 or (x+0.35)**2+y*y+z*z < 0.36) and z < 0.2", 20),
        Examples.Case("Cube with three crossing bores (not)", "cube with three bores (not)"),
        new("pipe tee", "(y*y + z*z < 0.16 and abs(x) < 0.9) or (x*x + y*y < 0.16 and z > 0 and z < 0.9)", 24),
        new("bracket with a hole", "((x < -0.2 or z < -0.4) and (x + 0.6)**2 + (z - 0.3)**2 > 0.05) and abs(y) < 0.5 and x > -0.9 and z > -0.9 and x < 0.9 and z < 0.7", 24),
        new("sphere with a curved cut and a rod", "(x**2 + y**2 + z**2 < 1 && x + y < z**2) || (x**2 + z**2 < 0.25)", 24),
        new("torus", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.0625", 24),
        new("gyroid", "abs(sin(4*x)*cos(4*y)+sin(4*y)*cos(4*z)+sin(4*z)*cos(4*x)) < 0.4", 24),
    ];
}

/// <summary>A domain with a function g for the adaptation (Metaxa.Web Examples, menu "Adaptation to a function").</summary>
record AdaptCase(string Name, string Constraints, int Divisions, string Function, double Tolerance, double Exact = double.NaN,
    bool Figure = false);

static class AdaptCases
{
    private static readonly double EqualLens = Math.PI * (4 * Math.Sqrt(0.3) + 0.7) * Math.Pow(2 * Math.Sqrt(0.3) - 0.7, 2) / 12;

    public static readonly AdaptCase[] All =
    [
        new("half ball, peak at its sharp edge", "x*x + y*y + z*z < 0.8 and x < 0", 16,
            "exp(-40*(x**2 + (y + 1)**2 + z*z))", 0.002, 2.0 / 3 * Math.PI * Math.Pow(0.8, 1.5), Figure: true),
        new("ellipsoid, boundary layer", "x*x/0.64 + y*y/0.25 + z*z/0.36 < 1", 16,
            "exp(4*(x*x/0.64 + y*y/0.25 + z*z/0.36 - 1) + 1.5*x)", 0.01, 4.0 / 3 * Math.PI * 0.8 * 0.5 * 0.6),
        new("cylinder with a wavy top, layer under the top", "x*x + y*y < 0.49 and z > -0.6 and z < 0.3 + 0.2*sin(4*x)*cos(4*y)", 20,
            "exp(12*(z - 0.3 - 0.2*sin(4*x)*cos(4*y)))", 0.01, Math.PI * 0.49 * 0.9),
        new("pipe tee, layer along the joint", "(y*y + z*z < 0.16 and abs(x) < 0.9) or (x*x + y*y < 0.16 and z > 0 and z < 0.9)", 24,
            "exp(-200*((y*y + z*z - 0.16)**2 + (x*x + y*y - 0.16)**2))", 0.015),
        new("sphere with a bore, layer along the rims", "x*x + y*y + z*z < 0.64 and x*x + y*y > 0.04", 20,
            "exp(-300*(((x*x + y*y + z*z - 0.64)/1.6)**2 + ((x*x + y*y - 0.04)/0.4)**2))", 0.01, 4.0 / 3 * Math.PI * Math.Pow(0.6, 1.5)),
        new("ellipsoid with a slanted bore, layer at the bore", "x*x/0.64 + y*y/0.25 + z*z/0.36 < 1 and (x - z)**2/2 + y*y > 0.03", 20,
            "exp(-60*((x - z)**2/2 + y*y - 0.03))", 0.01),
        new("sphere cut by a curved surface, layer along the edge", "x**2 + y**2 + z**2 < 1 && x + y < z**2", 20,
            "exp(-30*((x*x + y*y + z*z - 1)**2/4 + (x + y - z*z)**2/2))", 0.01),
        new("two balls, front through the neck", "(x - 0.35)**2 + y*y + z*z < 0.3 or (x + 0.35)**2 + y*y + z*z < 0.3", 20,
            "tanh(20*x)", 0.01, 2 * 4.0 / 3 * Math.PI * Math.Pow(0.3, 1.5) - EqualLens),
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
