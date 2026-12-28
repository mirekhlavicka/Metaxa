// The heat equation on the meshes, and curvature refinement seen by a finite element solution. Modes (not in "all"):
//   heatconv    heatconv.csv    L2 / H1 errors at t = 1 of P1, straight and curved P2 on the meshes as built
//               heattime.csv    order in time with curved P2 on a fixed mesh (against a run with very small steps)
//   heatpeak    heatpeak.csv    a hot spot on the sphere spreading out, mesh adapted to u0: projected / midpoint vertices
//   heatfigure  heatfigure.csv  the web application's quartic example: mesh and u at several times for the figure
//   femrefine   femrefine.csv   Poisson before and after curvature refinement, against finer lattices
// Independent runs go in parallel (errors do not depend on it), so no times are recorded.
using System.Collections.Concurrent;
using System.Globalization;
using Metaxa.FEM;
using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;

static class HeatExperiments
{
    const int Workers = 6;
    static readonly Elements[] All3 = [Elements.P1, Elements.P2Straight, Elements.P2Curved];

    const string S = "sin(x)*exp(y)*cos(z)", Sx = "cos(x)*exp(y)*cos(z)", Sy = "sin(x)*exp(y)*cos(z)", Sz = "(-sin(x)*exp(y)*sin(z))";
    static double U(double x, double y, double z) => Math.Sin(x) * Math.Exp(y) * Math.Cos(z);
    static double Ux(double x, double y, double z) => Math.Cos(x) * Math.Exp(y) * Math.Cos(z);
    static double Uz(double x, double y, double z) => -Math.Sin(x) * Math.Exp(y) * Math.Sin(z);

    /// <summary>A function w(x) with its Laplacian and gradient, and its conditions per surface (values for w itself).</summary>
    sealed record Problem(string Name, string Constraints, string W, string Laplacian, Func<string, BoundaryCondition> Condition,
        Function3 F, Function3 Dx, Function3 Dy, Function3 Dz);

    static BoundaryCondition D(string l, string v) => new() { Surface = l, Kind = BoundaryKind.Dirichlet, Value = v };
    static BoundaryCondition N(string l, string v) => new() { Surface = l, Kind = BoundaryKind.Neumann, Value = v };
    static BoundaryCondition R(string l, string flux, string w, double a) =>
        new() { Surface = l, Kind = BoundaryKind.Robin, Alpha = a, Value = $"{flux} + {a.ToString("R", CultureInfo.InvariantCulture)}*{w}" };

    const string SphereFlux = $"(x*{Sx} + y*{Sy} + z*{Sz})/0.9";
    const string BoreW = "((0.64-x*x-y*y-z*z)*(x*x+y*y-0.04))";

    static readonly Problem Bubble = new("sphere, zero Dirichlet", "x*x+y*y+z*z < 0.81", "((0.81-x*x-y*y-z*z)*exp(x))",
        "(exp(x)*((0.81-x*x-y*y-z*z)-4*x-6))", l => D(l, "0"),
        (x, y, z) => (0.81 - x * x - y * y - z * z) * Math.Exp(x),
        (x, y, z) => Math.Exp(x) * (0.81 - x * x - y * y - z * z - 2 * x),
        (x, y, z) => -2 * y * Math.Exp(x), (x, y, z) => -2 * z * Math.Exp(x));
    static readonly Problem Cut = new("sphere cut by a plane, Neumann", "x*x+y*y+z*z < 0.81 and z > -0.3", S, $"(-{S})",
        l => l.Contains("x*x") ? N(l, SphereFlux) : D(l, S), U, Ux, U, Uz);
    static readonly Problem Robin = new("sphere, Robin", "x*x+y*y+z*z < 0.81", S, $"(-{S})", l => R(l, SphereFlux, S, 3), U, Ux, U, Uz);
    static readonly Problem Bore = new("sphere with a bore, zero Dirichlet", "x*x+y*y+z*z < 0.64 and x*x+y*y > 0.04", BoreW,
        "((x*x+y*y-0.04)*(-6) - 8*(x*x+y*y) + 4*(0.64-x*x-y*y-z*z))", l => D(l, "0"),
        (x, y, z) => (0.64 - x * x - y * y - z * z) * (x * x + y * y - 0.04),
        (x, y, z) => -2 * x * (x * x + y * y - 0.04) + (0.64 - x * x - y * y - z * z) * 2 * x,
        (x, y, z) => -2 * y * (x * x + y * y - 0.04) + (0.64 - x * x - y * y - z * z) * 2 * y,
        (x, y, z) => -2 * z * (x * x + y * y - 0.04));
    // for femrefine: flux through strongly curved surfaces
    static readonly Problem BoreFlux = new("sphere with a bore, flux through the bore", "x*x+y*y+z*z < 0.64 and x*x+y*y > 0.04", S, $"(-{S})",
        l => l.Contains("z*z") ? D(l, S) : N(l, $"(-(x*{Sx} + y*{Sy})/0.2)"), U, Ux, U, Uz);
    static readonly Problem Torus = new("torus, Robin", "(sqrt(x*x+y*y)-0.7)**2 + z*z < 0.04", S, $"(-{S})",
        l => R(l, $"((1-0.7/sqrt(x*x+y*y))*(x*{Sx} + y*{Sy}) + z*{Sz})/0.2", S, 1), U, Ux, U, Uz);

    static Task<TetMesh> Mesh(string constraints, int n) => TetMesher.BuildAsync(new MeshSettings
        { Constraints = constraints, DivisionsX = n, DivisionsY = n, DivisionsZ = n });

    static List<BoundaryCondition> Conditions(Problem p, TetMesh m, string factor = "1") =>
        [.. m.SurfaceLabels.Where(l => l != null).Select(l => p.Condition(l!)).Select(c => c with { Value = $"{factor}*({c.Value})" })];

    /// <summary>The last values of a run as a function on the (curved) elements, for the error norms.</summary>
    static PoissonSolution Last(TetMesh m, HeatSolution s) => new()
    {
        U = s.Last[..m.VertexCount], EdgeU = s.Last[m.VertexCount..], Elements = s.Settings.Elements,
        EdgeX = s.EdgeX, EdgeY = s.EdgeY, EdgeZ = s.EdgeZ, TetEdges = s.TetEdges, Unknowns = s.Unknowns,
    };

    static async Task<HeatSolution> Solve(TetMesh m, HeatProblem p, HeatSettings s)
    {
        var r = await HeatSolver.SolveAsync(m, p, s);
        return r.UnmatchedSurfaces.Count == 0 ? r : throw new InvalidOperationException("unmatched surface");
    }

    static async Task<object[][]> InParallel<T>(IEnumerable<T> jobs, Func<T, Task<object[]>> run)
    {
        var list = jobs.ToList();
        var rows = new object[list.Count][];
        await Parallel.ForEachAsync(Enumerable.Range(0, list.Count).Reverse(), new ParallelOptions { MaxDegreeOfParallelism = Workers },
            async (i, _) => { rows[i] = await run(list[i]); Console.WriteLine(string.Join("  ", rows[i])); });
        return rows;
    }

    static void Save(string file, string[] header, IEnumerable<object[]> rows)
    {
        var csv = new Csv(header);
        foreach (var r in rows) csv.Row(r);
        csv.Save(file);
    }

    public static async Task ConvergenceAsync(string dataDir)
    {
        // u = e^-t w(x): c = k = 1, f = -e^-t (w + Laplacian w), t from 0 to 1
        static HeatProblem Decay(Problem p, TetMesh m) => new()
        {
            Initial = p.W, Source = $"-exp(-t)*({p.W} + {p.Laplacian})", Conditions = Conditions(p, m, "exp(-t)"),
        };
        double e1 = Math.Exp(-1);
        var jobs = new List<(Problem P, int N, Elements E, int Steps, TetMesh M)>();
        foreach (int n in new[] { 4, 8, 16, 32 })
            foreach (var p in new[] { Bubble, Cut, Robin, Bore })
            {
                var m = await Mesh(p.Constraints, n);
                foreach (var e in All3) jobs.Add((p, n, e, 200, m));
                if (n >= 16) jobs.Add((p, n, Elements.P2Curved, 100, m));        // is the error of the time steps small?
            }
        Save(Path.Combine(dataDir, "heatconv.csv"),
            ["case", "elements", "n", "steps", "vertices", "unknowns", "l2", "h1", "cg_per_step", "curved", "straightened"],
            await InParallel(jobs, async j =>
            {
                var s = await Solve(j.M, Decay(j.P, j.M), new HeatSettings { Frames = 1, StepsPerFrame = j.Steps, Elements = j.E, Tolerance = 1e-11 });
                var u = Last(j.M, s);
                return [j.P.Name, j.E.ToString(), j.N, j.Steps, j.M.VertexCount, s.Unknowns,
                    ErrorNorms.L2(j.M, u, (x, y, z) => e1 * j.P.F(x, y, z)),
                    ErrorNorms.H1Semi(j.M, u, (x, y, z) => e1 * j.P.Dx(x, y, z), (x, y, z) => e1 * j.P.Dy(x, y, z), (x, y, z) => e1 * j.P.Dz(x, y, z)),
                    (double)s.Iterations / s.Steps, s.CurvedEdges, s.StraightenedEdges];
            }));

        // order in time: u = cos(5t) w on the cut sphere, 8 cells, curved P2; largest nodal difference over ten times from
        // the run with 2 560 steps (so the error of the elements drops out)
        var mesh = await Mesh(Cut.Constraints, 8);
        var problem = new HeatProblem
        {
            Initial = Cut.W, Source = $"-5*sin(5*t)*{Cut.W} - cos(5*t)*{Cut.Laplacian}", Conditions = Conditions(Cut, mesh, "cos(5*t)"),
        };
        var frames = new ConcurrentDictionary<int, List<double[]>>();
        int[] steps = [20, 40, 80, 160, 320, 2560];
        await Parallel.ForEachAsync(steps, new ParallelOptions { MaxDegreeOfParallelism = Workers }, async (n, _) =>
        {
            var kept = frames[n] = [];
            await HeatSolver.SolveAsync(mesh, problem, new HeatSettings { Frames = 10, StepsPerFrame = n / 10, Elements = Elements.P2Curved, Tolerance = 1e-12 },
                s => { kept.Add(s.Last); return ValueTask.CompletedTask; });
        });
        Save(Path.Combine(dataDir, "heattime.csv"), ["steps", "max_error"], steps[..^1].Select(n => new object[]
            { n, frames[n].Zip(frames[2560], (a, b) => a.Zip(b, (p, q) => Math.Abs(p - q)).Max()).Max() }));
        foreach (int n in steps[..^1]) Console.WriteLine($"heattime {n}: {frames[n].Zip(frames[2560], (a, b) => a.Zip(b, (p, q) => Math.Abs(p - q)).Max()).Max():E3}");
    }

    public static async Task PeakAsync(string dataDir)
    {
        // u = q^(-3/2) exp(-40 |x - p|^2 / q), q = 1 + 160 t: solves the heat equation without a source; p on the sphere r = 0.9;
        // its exact flux through the sphere is the Neumann condition. The mesh is adapted to t = 0 only.
        const double A = 40;
        double d = 0.9 / Math.Sqrt(3);
        string ds = d.ToString("R", CultureInfo.InvariantCulture);
        string r2 = $"((x-{ds})**2+(y+{ds})**2+(z-{ds})**2)", u0 = $"exp(-40*{r2})", q = "(1+160*t)";
        string flux = $"-80/{q}*((x-{ds})*x+(y+{ds})*y+(z-{ds})*z)/0.9*{q}**(-1.5)*exp(-40*{r2}/{q})";
        const string ball = "x*x+y*y+z*z < 0.81";
        var coarse = await Mesh(ball, 8);
        var meshes = new List<(string Variant, double Tol, TetMesh M)> { ("lattice 8", double.NaN, coarse), ("lattice 16", double.NaN, await Mesh(ball, 16)), ("lattice 32", double.NaN, await Mesh(ball, 32)) };
        foreach (double tol in new[] { 0.01, 0.0025, 0.0006 })
            foreach (bool project in new[] { true, false })
                meshes.Add((project ? "projected" : "midpoint", tol, await TetMesher.AdaptAsync(coarse, new AdaptSettings
                    { Function = u0, Tolerance = tol, Rounds = 8, ProjectBoundary = project })));
        var jobs = from m in meshes from e in All3 from T in new[] { 0.005, 0.05 }
                   where m.Variant != "lattice 32" || e == Elements.P1 select (m.Variant, m.Tol, m.M, E: e, T);
        Save(Path.Combine(dataDir, "heatpeak.csv"), ["variant", "tolerance", "vertices", "elements", "unknowns", "t", "relative_l2", "straightened"],
            await InParallel(jobs, async j =>
            {
                double Q = 1 + 160 * j.T;
                Function3 exact = (x, y, z) => Math.Pow(Q, -1.5) * Math.Exp(-A * ((x - d) * (x - d) + (y + d) * (y + d) + (z - d) * (z - d)) / Q);
                var s = await Solve(j.M, new HeatProblem { Initial = u0, Conditions = [.. j.M.SurfaceLabels.Where(l => l != null).Select(l => N(l!, flux))] },
                    new HeatSettings { EndTime = j.T, Frames = 1, StepsPerFrame = 100, Elements = j.E, Tolerance = 1e-10 });
                var u = Last(j.M, s);
                var zero = u with { U = new double[u.U.Length], EdgeU = new double[u.EdgeU.Length] };
                return [j.Variant, j.Tol, j.M.VertexCount, j.E.ToString(), s.Unknowns, j.T, ErrorNorms.L2(j.M, u, exact) / ErrorNorms.L2(j.M, zero, exact), s.StraightenedEdges];
            }));
    }

    public static async Task RefineAsync(string dataDir)
    {
        // Poisson with known u: the mesh as built, refined by curvature (tolerances), and finer lattices
        var jobs = new List<(Problem P, string Variant, double Tol, TetMesh M, Elements E)>();
        foreach (var p in new[] { Bore, BoreFlux, Torus, Cut })
        {
            var built = await Mesh(p.Constraints, 12);
            var meshes = new List<(string, double, TetMesh)> { ("lattice 12", double.NaN, built) };
            foreach (int n in new[] { 16, 20, 24, 32 }) meshes.Add(($"lattice {n}", double.NaN, await Mesh(p.Constraints, n)));
            foreach (double tol in new[] { 0.03, 0.02, 0.01 })
                meshes.Add(("refined", tol, await TetMesher.RefineAsync(built, new RefineSettings { Tolerance = tol, Rounds = 4, MinEdgeFraction = 0.125 })));
            foreach (var (v, tol, m) in meshes) foreach (var e in All3) jobs.Add((p, v, tol, m, e));
        }
        Save(Path.Combine(dataDir, "femrefine.csv"), ["case", "variant", "tolerance", "vertices", "min_q", "elements", "unknowns", "l2", "h1", "straightened"],
            await InParallel(jobs, async j =>
            {
                var s = await PoissonSolver.SolveAsync(j.M, new PoissonProblem { Source = $"-{j.P.Laplacian}", Conditions = Conditions(j.P, j.M) }, new SolverSettings { Elements = j.E });
                if (!s.Converged || s.UnmatchedSurfaces.Count > 0) throw new InvalidOperationException(j.P.Name);
                return [j.P.Name, j.Variant, j.Tol, j.M.VertexCount, j.M.Statistics.MinQuality, j.E.ToString(), s.Unknowns,
                    ErrorNorms.L2(j.M, s, j.P.F), ErrorNorms.H1Semi(j.M, s, j.P.Dx, j.P.Dy, j.P.Dz), s.StraightenedEdges];
            }));
    }

    public static async Task FigureAsync(string dataDir, Action<TetMesh, Case, string> writeMesh)
    {
        const string name = "Quartic with three bores: heat spreading from lobe to lobe, curved P2 elements (heat)";
        var c = Examples.Case(name, "quartic heat");
        var (problem, settings) = Examples.Heat(name);
        settings = settings with { EndTime = 15, Frames = 150, StepsPerFrame = 5 };      // longer than the example: the necks are slow
        var m = await TetMesher.RefineAsync(await TetMesher.BuildAsync(c.Base! with { QualityMesh = c.Quality }), new RefineSettings());
        var s = await Solve(m, problem, settings);
        string file = Path.Combine(dataDir, "meshes", "quartic-heat.txt");
        writeMesh(m, c, file);
        var rows = new List<object[]>();
        for (int k = 0; k < s.FrameCount; k++)
        {
            rows.Add([k, s.Time(k), s.Range(k).Min, s.Range(k).Max, m.VertexCount, s.Unknowns, s.Steps, (double)s.Iterations / s.Steps, s.CurvedEdges, s.StraightenedEdges]);
            if (k is 0 or 3 or 30 or 150) File.WriteAllLines(Path.ChangeExtension(file, $".u{k}.txt"), s.Frame(k)[..m.VertexCount].Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
        }
        Save(Path.Combine(dataDir, "heatfigure.csv"), ["frame", "t", "u_min", "u_max", "vertices", "unknowns", "steps", "cg_per_step", "curved", "straightened"], rows);
        Console.WriteLine($"heatfigure: {string.Join("  ", rows[^1])}");
    }
}
