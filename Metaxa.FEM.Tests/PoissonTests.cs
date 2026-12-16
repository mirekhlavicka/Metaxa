using CSparse.Double.Factorization;
using CSparse.Storage;
using Metaxa.FEM;
using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;
using Metaxa.Meshing.Tests;
using Xunit.Abstractions;

namespace Metaxa.FEM.Tests;

public class PoissonTests(ITestOutputHelper output)
{
    private static Task<TetMesh> Mesh(string constraints, int divisions, bool quality = false) =>
        TetMesher.BuildAsync(new MeshSettings
        {
            Constraints = constraints,
            DivisionsX = divisions, DivisionsY = divisions, DivisionsZ = divisions,
            QualityMesh = quality,
        });

    private static IEnumerable<string> Labels(TetMesh m) => m.SurfaceLabels.Where(l => l != null).Select(l => l!);

    private static List<BoundaryCondition> All(TetMesh m, BoundaryKind kind, string value, double alpha = 1) =>
        Labels(m).Select(l => new BoundaryCondition { Surface = l, Kind = kind, Value = value, Alpha = alpha }).ToList();

    private static double MaxError(TetMesh m, double[] u, Function3 exact)
    {
        double e = 0;
        for (int v = 0; v < m.VertexCount; v++) e = Math.Max(e, Math.Abs(u[v] - exact(m.X[v], m.Y[v], m.Z[v])));
        return e;
    }

    // ---- patch tests: a linear u is reproduced exactly

    private const string Linear = "1 + 2*x - y + 3*z";
    private static double LinearU(double x, double y, double z) => 1 + 2 * x - y + 3 * z;

    [Theory]
    [InlineData("", false)]
    [InlineData("x*x+y*y+z*z < 0.81", false)]
    [InlineData("x*x+y*y+z*z < 0.81 and x*x+y*y > 0.04", true)]
    public async Task A_linear_function_is_reproduced_with_Dirichlet_conditions(string constraints, bool quality)
    {
        var m = await Mesh(constraints, 10, quality);
        var s = await PoissonSolver.SolveAsync(m, new PoissonProblem { Source = "0", Conditions = All(m, BoundaryKind.Dirichlet, Linear) });
        Assert.True(s.Converged);
        Assert.False(s.PureNeumann);
        Assert.True(MaxError(m, s.U, LinearU) < 1e-8, $"{MaxError(m, s.U, LinearU)}");
    }

    [Fact]
    public async Task A_linear_function_is_reproduced_with_Neumann_and_Robin_conditions_on_plane_faces()
    {
        // the whole box: x faces Dirichlet, y faces Neumann (k ∂u/∂n = k·(∓1)), z faces Robin with α = 2
        var m = await Mesh("", 8);
        const double k = 1.5, alpha = 2;   // in the formulas below as 1.5 and 2 (no culture-dependent formatting)
        var conditions = new List<BoundaryCondition>
        {
            new() { Surface = "x = -1", Kind = BoundaryKind.Dirichlet, Value = Linear },
            new() { Surface = "x = 1", Kind = BoundaryKind.Dirichlet, Value = Linear },
            new() { Surface = "y = -1", Kind = BoundaryKind.Neumann, Value = "1.5" },          // ∂u/∂n = -∂u/∂y = 1
            new() { Surface = "y = 1", Kind = BoundaryKind.Neumann, Value = "-1.5" },
            new() { Surface = "z = -1", Kind = BoundaryKind.Robin, Value = $"-4.5 + 2*({Linear})", Alpha = alpha },
            new() { Surface = "z = 1", Kind = BoundaryKind.Robin, Value = $"4.5 + 2*({Linear})", Alpha = alpha },
        };
        var s = await PoissonSolver.SolveAsync(m, new PoissonProblem { Conductivity = k, Conditions = conditions });
        Assert.Empty(s.UnmatchedSurfaces);
        Assert.True(MaxError(m, s.U, LinearU) < 1e-8, $"{MaxError(m, s.U, LinearU)}");
    }

    // ---- convergence with a manufactured solution u = sin(x) e^y cos(z), −Δu = u

    private const string U = "sin(x)*exp(y)*cos(z)";
    private static double Ux(double x, double y, double z) => Math.Sin(x) * Math.Exp(y) * Math.Cos(z);
    private static double Dx(double x, double y, double z) => Math.Cos(x) * Math.Exp(y) * Math.Cos(z);
    private static double Dy(double x, double y, double z) => Math.Sin(x) * Math.Exp(y) * Math.Cos(z);
    private static double Dz(double x, double y, double z) => -Math.Sin(x) * Math.Exp(y) * Math.Sin(z);
    private const string Gx = "cos(x)*exp(y)*cos(z)", Gy = "sin(x)*exp(y)*cos(z)", Gz = "-sin(x)*exp(y)*sin(z)";

    public static TheoryData<string> ConvergenceCases => new() { "sphere Dirichlet", "sphere Neumann", "sphere Robin", "cylinder mixed" };

    private static (string Constraints, Func<TetMesh, List<BoundaryCondition>> Conditions) Convergence(string name) => name switch
    {
        "sphere Dirichlet" => ("x*x+y*y+z*z < 0.81", m => All(m, BoundaryKind.Dirichlet, U)),
        // ∂u/∂n with n = (x, y, z)/0.9; Neumann alone fixes u only up to a constant, so the half z < 0 is Dirichlet
        "sphere Neumann" => ("x*x+y*y+z*z < 0.81 and z > -0.3", m =>
        [
            new() { Surface = Labels(m).Single(l => l.Contains("x*x")), Kind = BoundaryKind.Neumann, Value = $"(x*{Gx} + y*{Gy} + z*{Gz})/0.9" },
            new() { Surface = Labels(m).Single(l => !l.Contains("x*x")), Kind = BoundaryKind.Dirichlet, Value = U },
        ]),
        "sphere Robin" => ("x*x+y*y+z*z < 0.81", m => All(m, BoundaryKind.Robin, $"(x*{Gx} + y*{Gy} + z*{Gz})/0.9 + 3*{U}", 3)),
        // Dirichlet ends, Neumann side n = (x, y, 0)/r
        "cylinder mixed" => ("x*x+y*y < 0.64 and abs(z) < 0.7", m => Labels(m).Select(l => l.Contains("x*x")
            ? new BoundaryCondition { Surface = l, Kind = BoundaryKind.Neumann, Value = $"(x*{Gx} + y*{Gy})/sqrt(x*x+y*y)" }
            : new BoundaryCondition { Surface = l, Kind = BoundaryKind.Dirichlet, Value = U }).ToList()),
        _ => throw new ArgumentException(name),
    };

    [Theory]
    [MemberData(nameof(ConvergenceCases))]
    public async Task Manufactured_solution_converges_at_the_P1_rates(string name)
    {
        var (constraints, conditions) = Convergence(name);
        var rows = new List<(int Div, int N, double L2, double H1, int It)>();
        foreach (int div in new[] { 8, 16, 32 })
        {
            var m = await Mesh(constraints, div);
            var s = await PoissonSolver.SolveAsync(m, new PoissonProblem { Source = U, Conditions = conditions(m) });
            Assert.True(s.Converged);
            Assert.Empty(s.UnmatchedSurfaces);
            rows.Add((div, s.Unknowns, ErrorNorms.L2(m, s.U, Ux), ErrorNorms.H1Semi(m, s.U, Dx, Dy, Dz), s.Iterations));
        }
        foreach (var r in rows) output.WriteLine($"{name} {r.Div,3}: unknowns {r.N,7}  L2 {r.L2:E3}  H1 {r.H1:E3}  CG {r.It}");
        for (int i = 1; i < rows.Count; i++)
        {
            double l2Rate = Math.Log2(rows[i - 1].L2 / rows[i].L2), h1Rate = Math.Log2(rows[i - 1].H1 / rows[i].H1);
            output.WriteLine($"  rates L2 {l2Rate:F2}  H1 {h1Rate:F2}");
            Assert.True(l2Rate > 1.7, $"L2 rate {l2Rate}");
            Assert.True(h1Rate > 0.85, $"H1 rate {h1Rate}");
        }
    }

    // ---- pure Neumann: cos(πx)cos(πy)cos(πz) on the box, ∂u/∂n = 0, −Δu = 3π²u (mean zero)

    [Fact]
    public async Task Pure_Neumann_problem_is_solved_up_to_the_mean()
    {
        double Exact(double x, double y, double z) => Math.Cos(Math.PI * x) * Math.Cos(Math.PI * y) * Math.Cos(Math.PI * z);
        var errors = new List<double>();
        foreach (int div in new[] { 8, 16 })
        {
            var m = await Mesh("", div);
            var s = await PoissonSolver.SolveAsync(m, new PoissonProblem { Source = "3*pi*pi*cos(pi*x)*cos(pi*y)*cos(pi*z)" });
            Assert.True(s.PureNeumann);
            Assert.True(s.Converged);
            Assert.True(Math.Abs(s.CompatibilityMismatch) < 1e-4, $"{s.CompatibilityMismatch}");
            errors.Add(ErrorNorms.L2(m, s.U, Exact));
        }
        output.WriteLine($"L2 {errors[0]:E3} → {errors[1]:E3}");
        Assert.True(errors[1] < errors[0] / 3.2);
    }

    [Fact]
    public async Task Incompatible_pure_Neumann_data_is_reported()
    {
        var m = await Mesh("x*x+y*y+z*z < 0.81", 8);
        var s = await PoissonSolver.SolveAsync(m, new PoissonProblem { Source = "1" });
        Assert.True(s.PureNeumann);
        Assert.True(s.CompatibilityMismatch > 0.99, $"{s.CompatibilityMismatch}");   // f = 1, g = 0: all of it
        // f = 1 balanced by an outflow g = -|Ω| / |∂Ω| = -0.3 on the sphere (k ∂u/∂n = g)
        var s2 = await PoissonSolver.SolveAsync(m, new PoissonProblem { Source = "1", Conditions = All(m, BoundaryKind.Neumann, "-0.3") });
        Assert.True(Math.Abs(s2.CompatibilityMismatch) < 0.02, $"{s2.CompatibilityMismatch}");   // only the polyhedral volume / area
        Assert.True(s2.Converged);
    }

    // ---- the solver

    [Fact]
    public async Task Preconditioners_and_a_direct_solver_agree()
    {
        var m = await Mesh("x*x+y*y+z*z < 0.81 and x*x+y*y > 0.04", 12);
        var problem = new PoissonProblem { Source = U, Conditions = All(m, BoundaryKind.Dirichlet, U) };
        var direct = await PoissonSolver.SolveAsync(m, problem, new SolverSettings
        {
            DirectSolver = (a, b) =>
            {
                var csc = SparseMatrix2Csc(a);
                var chol = SparseCholesky.Create(csc, CSparse.ColumnOrdering.MinimumDegreeAtPlusA);
                var x = new double[b.Length];
                chol.Solve(b, x);
                return x;
            },
        });
        foreach (var p in new[] { Preconditioner.None, Preconditioner.Jacobi, Preconditioner.IncompleteCholesky })
            foreach (bool reorder in new[] { false, true })
            {
                var s = await PoissonSolver.SolveAsync(m, problem, new SolverSettings { Preconditioner = p, Reorder = reorder, Tolerance = 1e-12 });
                double diff = s.U.Zip(direct.U, (a, b) => Math.Abs(a - b)).Max();
                output.WriteLine($"{p,-18} reorder {reorder,-5}: CG {s.Iterations,4}, max difference {diff:E2}");
                Assert.True(s.Converged);
                Assert.True(diff < 1e-9, $"{p} {reorder}: {diff}");
            }
    }

    private static CompressedColumnStorage<double> SparseMatrix2Csc(SparseMatrix a)
    {
        // symmetric: the CSR arrays are also the CSC arrays
        var c = new CSparse.Double.SparseMatrix(a.N, a.N, a.Values.Length);
        Array.Copy(a.RowStart, c.ColumnPointers, a.N + 1);
        Array.Copy(a.Columns, c.RowIndices, a.Columns.Length);
        Array.Copy(a.Values, c.Values, a.Values.Length);
        return c;
    }

    [Fact]
    public void Incomplete_Cholesky_is_exact_on_a_tridiagonal_matrix()
    {
        // no fill-in: IC(0) = Cholesky, so one application solves the system
        int n = 50;
        var edges = new List<long>();
        for (int i = 0; i + 1 < n; i++) edges.Add(((long)i << 32) | (uint)(i + 1));
        var a = SparseMatrix.FromEdges(n, edges);
        for (int i = 0; i < n; i++)
        {
            a.Add(i, i, 2.5);
            if (i + 1 < n) { a.Add(i, i + 1, -1); a.Add(i + 1, i, -1); }
        }
        var ic = new IncompleteCholesky(a);
        Assert.Equal(0, ic.Shift);
        var b = Enumerable.Range(0, n).Select(i => Math.Sin(i)).ToArray();
        var x = new double[n];
        ic.Apply(b, x);
        var ax = new double[n];
        a.Multiply(x, ax);
        Assert.True(ax.Zip(b, (p, q) => Math.Abs(p - q)).Max() < 1e-12);
    }

    [Fact]
    public void Reverse_Cuthill_McKee_is_a_permutation_and_narrows_the_band()
    {
        // a 20 × 20 grid numbered badly (by a scramble)
        int side = 20, n = side * side;
        var scramble = Enumerable.Range(0, n).OrderBy(i => (i * 7919) % n).ToArray();
        var edges = new List<long>();
        for (int i = 0; i < side; i++)
            for (int j = 0; j < side; j++)
            {
                int v = scramble[i * side + j];
                if (j + 1 < side) Add(v, scramble[i * side + j + 1]);
                if (i + 1 < side) Add(v, scramble[(i + 1) * side + j]);
            }
        void Add(int a, int b) => edges.Add(((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b));
        var m = SparseMatrix.FromEdges(n, edges);
        var perm = Ordering.ReverseCuthillMcKee(n, m.RowStart, m.Columns);
        Assert.Equal(Enumerable.Range(0, n), perm.OrderBy(p => p));
        int band = edges.Max(e => Math.Abs(perm[(int)(e >> 32)] - perm[(int)(e & 0xffffffff)]));
        int before = edges.Max(e => Math.Abs((int)(e >> 32) - (int)(e & 0xffffffff)));
        output.WriteLine($"bandwidth {before} → {band}");
        Assert.True(band <= side + 1, $"{band}");
    }

    // ---- all test domains of the mesher, both modes

    public static TheoryData<string, bool> Domains() => MeshTests.CasesAndModes();

    [Theory]
    [MemberData(nameof(Domains))]
    public async Task The_mesher_test_domains_solve_well(string name, bool quality)
    {
        // u = e^x sin y + z², −Δu = −2; Dirichlet on every surface
        var c = MeshTests.Cases.Single(k => k.Name == name);
        var m = await TetMesher.BuildAsync(new MeshSettings
        {
            XMin = c.XMin, XMax = c.XMax,
            DivisionsX = c.Divisions, DivisionsY = c.Divisions, DivisionsZ = c.Divisions,
            Constraints = c.Constraints,
            QualityMesh = quality,
        });
        double Exact(double x, double y, double z) => Math.Exp(x) * Math.Sin(y) + z * z;
        var s = await PoissonSolver.SolveAsync(m, new PoissonProblem
        {
            Source = "-2",
            Conditions = All(m, BoundaryKind.Dirichlet, "exp(x)*sin(y) + z*z"),
        });
        Assert.True(s.Converged);
        double l2 = ErrorNorms.L2(m, s.U, Exact);
        double volume = 0;
        for (int t = 0; t < m.TetrahedronCount; t++)
            volume += PoissonSolver.TetVolume(m, m.Tetrahedra[4 * t], m.Tetrahedra[4 * t + 1], m.Tetrahedra[4 * t + 2], m.Tetrahedra[4 * t + 3]);
        double relative = l2 / Math.Sqrt(volume);
        output.WriteLine($"{name} ({(quality ? "quality" : "fast")}): unknowns {s.Unknowns}, CG {s.Iterations}, " +
                         $"L2 / sqrt(vol) {relative:E2}, assembly {s.AssemblyMilliseconds:F0} ms, solve {s.SolveMilliseconds:F0} ms");
        Assert.True(s.Iterations < 150, $"{s.Iterations}");
        // faces at an undefined region are Neumann 0, which u does not satisfy; the whole box has only 6 divisions
        if (!c.HasNaNRegion) Assert.True(relative < (c.Divisions < 10 ? 2e-2 : 5e-3), $"{relative}");
    }

    // ---- input

    [Fact]
    public async Task Bad_input_is_reported()
    {
        var m = await Mesh("x*x+y*y+z*z < 0.81", 6);
        await Assert.ThrowsAsync<ArgumentException>(() => PoissonSolver.SolveAsync(m, new PoissonProblem { Source = "x +" }));
        await Assert.ThrowsAsync<ArgumentException>(() => PoissonSolver.SolveAsync(m, new PoissonProblem { Conductivity = 0 }));
        await Assert.ThrowsAsync<ArgumentException>(() => PoissonSolver.SolveAsync(m, new PoissonProblem
        {
            Conditions = [new BoundaryCondition { Surface = "x*x+y*y+z*z = 0.81", Kind = BoundaryKind.Dirichlet, Value = "sqrt(-1)" }],
        }));
        var s = await PoissonSolver.SolveAsync(m, new PoissonProblem
        {
            Conditions = [new BoundaryCondition { Surface = "z = 5", Kind = BoundaryKind.Dirichlet }],
        });
        Assert.Equal(["z = 5"], s.UnmatchedSurfaces);
        output.WriteLine(string.Join(" | ", Labels(m)));
    }

    [Fact]
    public async Task Solving_can_be_cancelled()
    {
        var m = await Mesh("x*x+y*y+z*z < 0.81", 16);
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PoissonSolver.SolveAsync(m,
            new PoissonProblem { Source = "1", Conditions = All(m, BoundaryKind.Dirichlet, "0") },
            new SolverSettings { Preconditioner = Preconditioner.None },
            (_, _) => { cts.Cancel(); return ValueTask.CompletedTask; }, cts.Token));
    }
    // ---- adapting to the data: new boundary vertices on the exact surface against at the edge midpoints

    [Theory]
    [InlineData("sphere Dirichlet")]
    [InlineData("sphere Neumann")]
    [InlineData("sphere Robin")]
    [InlineData("cylinder mixed")]
    public async Task Adapting_with_projected_boundary_vertices_beats_midpoints(string name)
    {
        var (constraints, conditions) = Convergence(name);
        var coarse = await Mesh(constraints, 8);
        var rows = new List<string>();
        double? projectedL2 = null, midpointL2 = null;
        var c0 = conditions(coarse);
        var s0 = await PoissonSolver.SolveAsync(coarse, new PoissonProblem { Source = U, Conditions = c0 });
        rows.Add($"coarse: vertices {coarse.VertexCount}, L2 {ErrorNorms.L2(coarse, s0.U, Ux):E3}, H1 {ErrorNorms.H1Semi(coarse, s0.U, Dx, Dy, Dz):E3}");
        foreach (bool project in new[] { true, false })
        {
            var surfaceFunctions = new Dictionary<int, string>();
            foreach (var bc in c0)
                for (int sid = 0; sid < 64; sid++)
                    if (coarse.SurfaceLabels[sid] == bc.Surface) surfaceFunctions[sid] = bc.Value;
            var adapted = await TetMesher.AdaptAsync(coarse, new AdaptSettings
            {
                Function = U, SurfaceFunctions = surfaceFunctions, Tolerance = 0.002, Rounds = 4, MinEdgeFraction = 0.125,
                ProjectBoundary = project,
            });
            var s = await PoissonSolver.SolveAsync(adapted, new PoissonProblem { Source = U, Conditions = conditions(adapted) });
            Assert.True(s.Converged);
            double l2 = ErrorNorms.L2(adapted, s.U, Ux), h1 = ErrorNorms.H1Semi(adapted, s.U, Dx, Dy, Dz);
            rows.Add($"{(project ? "projected" : "midpoints")}: vertices {adapted.VertexCount}, L2 {l2:E3}, H1 {h1:E3}, " +
                     $"worst tet {adapted.Statistics.MinQuality:F2}");
            if (project) projectedL2 = l2; else midpointL2 = l2;
        }
        foreach (var r in rows) output.WriteLine($"{name} {r}");
        // Dirichlet values are imposed at the vertices either way: about equal. A flux through the curved sphere (Neumann,
        // Robin) needs its true area and normals: there the projected vertices win clearly.
        Assert.True(projectedL2 <= midpointL2 * 1.01, $"projected {projectedL2} midpoints {midpointL2}");
        if (name is "sphere Neumann" or "sphere Robin") Assert.True(projectedL2 < 0.95 * midpointL2, $"projected {projectedL2} midpoints {midpointL2}");
    }
}
