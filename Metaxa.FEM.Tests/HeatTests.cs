using Metaxa.FEM;
using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;
using Xunit.Abstractions;

namespace Metaxa.FEM.Tests;

public class HeatTests(ITestOutputHelper output)
{
    private const string Ball = "x*x+y*y+z*z < 0.81";

    private static Task<TetMesh> Mesh(string constraints, int divisions) =>
        TetMesher.BuildAsync(new MeshSettings
        {
            CheckEachStage = true,
            Constraints = constraints,
            DivisionsX = divisions, DivisionsY = divisions, DivisionsZ = divisions,
        });

    private static List<BoundaryCondition> All(TetMesh m, BoundaryKind kind, string value, double alpha = 1) =>
        m.SurfaceLabels.Where(l => l != null).Select(l => new BoundaryCondition { Surface = l!, Kind = kind, Value = value, Alpha = alpha }).ToList();

    private static double MaxError(Discretization fem, double[] u, Function3 exact)
        => Enumerable.Range(0, fem.NodeCount).Max(i => Math.Abs(u[i] - exact(fem.NodeX(i), fem.NodeY(i), fem.NodeZ(i))));

    /// <summary>∫u with the finite element function.</summary>
    private static async Task<double> Integral(TetMesh m, double[] u, Elements elements = Elements.P1)
    {
        var ones = new double[u.Length];
        await new Discretization(m, elements).AssembleVolumeAsync(1, null, null, null, null, ones);
        return ones.Zip(u, (a, b) => a * b).Sum();
    }

    /// <summary>
    /// The whole box with every kind of condition for u = a(t) + b(t) (x - 2y + z), k = 1.5: x faces Dirichlet, y faces
    /// Neumann, z faces Robin with α = 2. Formulas of a and b.
    /// </summary>
    private static List<BoundaryCondition> LinearInSpace(string a, string b)
    {
        string u = $"({a} + ({b})*(x - 2*y + z))";
        return
        [
            new() { Surface = "x = -1", Kind = BoundaryKind.Dirichlet, Value = u },
            new() { Surface = "x = 1", Kind = BoundaryKind.Dirichlet, Value = u },
            new() { Surface = "y = -1", Kind = BoundaryKind.Neumann, Value = $"3*({b})" },
            new() { Surface = "y = 1", Kind = BoundaryKind.Neumann, Value = $"-3*({b})" },
            new() { Surface = "z = -1", Kind = BoundaryKind.Robin, Value = $"-1.5*({b}) + 2*{u}", Alpha = 2 },
            new() { Surface = "z = 1", Kind = BoundaryKind.Robin, Value = $"1.5*({b}) + 2*{u}", Alpha = 2 },
        ];
    }

    [Theory]
    [InlineData(Elements.P1)]
    [InlineData(Elements.P2Straight)]
    public async Task A_solution_linear_in_space_and_time_is_reproduced(Elements elements)
    {
        // u = 1 + (2 + 3t)(x - 2y + z), c = 0.7: f = c ∂u/∂t; starts at t = 0.5
        var m = await Mesh("", 6);
        var s = await HeatSolver.SolveAsync(m, new HeatProblem
        {
            Capacity = 0.7, Conductivity = 1.5,
            Initial = "1 + 3.5*(x - 2*y + z)",
            Source = "0.7*3*(x - 2*y + z)",
            Conditions = LinearInSpace("1", "2 + 3*t"),
        }, new HeatSettings { StartTime = 0.5, EndTime = 2, Frames = 5, StepsPerFrame = 2, Elements = elements });

        Assert.Empty(s.UnmatchedSurfaces);
        Assert.True(s.IsComplete);
        Assert.Equal((6, 10), (s.FrameCount, s.Steps));
        var fem = new Discretization(m, elements);
        for (int k = 0; k <= 5; k++)
        {
            double t = 0.5 + 0.3 * k;
            Assert.Equal(t, s.Time(k), 1e-12);
            double error = MaxError(fem, [.. s.Frame(k).Select(v => (double)v)], (x, y, z) => 1 + (2 + 3 * t) * (x - 2 * y + z));
            Assert.True(error < 1e-5, $"frame {k}: {error}");                   // frames are single precision
        }
        Assert.True(MaxError(fem, s.Last, (x, y, z) => 1 + 8 * (x - 2 * y + z)) < 1e-6);
        Assert.Equal(s.Range(5).Max, s.Last.Max());
        Assert.Equal((Enumerable.Range(0, s.ReadyFrames).Min(k => s.Range(k).Min), Enumerable.Range(0, s.ReadyFrames).Max(k => s.Range(k).Max)), s.TotalRange);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_error_in_time_is_of_second_order(bool factorInTime)
    {
        // linear in space, so all of the error comes from the time steps: u = sin(5t)(x - 2y + z) or cos(4t) + (x - 2y + z).
        // The largest error over all frames: at a single time it can pass through zero.
        var m = await Mesh("", 6);
        var (a, b, source) = factorInTime ? ("0", "sin(5*t)", "5*cos(5*t)*(x - 2*y + z)") : ("cos(4*t)", "1", "-4*sin(4*t)");
        double Exact(double t, double x, double y, double z)
            => factorInTime ? Math.Sin(5 * t) * (x - 2 * y + z) : Math.Cos(4 * t) + (x - 2 * y + z);
        var problem = new HeatProblem
        {
            Conductivity = 1.5, Source = source,
            Initial = factorInTime ? "0" : "1 + (x - 2*y + z)", Conditions = LinearInSpace(a, b),
        };
        var errors = new List<double>();
        foreach (int steps in new[] { 20, 40, 80, 160 })
        {
            double error = 0;
            await HeatSolver.SolveAsync(m, problem, new HeatSettings { Frames = 10, StepsPerFrame = steps / 10, Tolerance = 1e-11 }, s =>
            {
                double t = s.Time(s.ReadyFrames - 1);
                error = Math.Max(error, MaxError(new Discretization(m, Elements.P1), s.Last, (x, y, z) => Exact(t, x, y, z)));
                return ValueTask.CompletedTask;
            });
            errors.Add(error);
        }
        output.WriteLine(string.Join("  ", errors.Select(e => e.ToString("E2"))));
        for (int i = 1; i < errors.Count; i++)
        {
            double rate = Math.Log2(errors[i - 1] / errors[i]);
            output.WriteLine($"  rate {rate:F2}");
            Assert.True(rate > 1.9, $"rate {rate}");
        }
    }

    [Theory]
    [InlineData("Dirichlet")]
    [InlineData("Neumann")]
    [InlineData("Robin")]
    public async Task The_error_in_space_is_of_second_order(string kind)
    {
        // u = cos(2t) sin(x) e^y cos(z) on the ball: Δu = -u, so f = -2 sin(2t) S + cos(2t) S; ∂u/∂n with n = (x, y, z) / 0.9
        const string S = "sin(x)*exp(y)*cos(z)";
        const string flux = "cos(2*t)*(x*cos(x)*exp(y)*cos(z) + y*sin(x)*exp(y)*cos(z) - z*sin(x)*exp(y)*sin(z))/0.9";
        var errors = new List<double>();
        foreach (int div in new[] { 6, 12, 24 })
        {
            var m = await Mesh(Ball, div);
            var s = await HeatSolver.SolveAsync(m, new HeatProblem
            {
                Initial = S,
                Source = $"(cos(2*t) - 2*sin(2*t))*{S}",
                Conditions = kind switch
                {
                    "Dirichlet" => All(m, BoundaryKind.Dirichlet, $"cos(2*t)*{S}"),
                    "Neumann" => All(m, BoundaryKind.Neumann, flux),
                    _ => All(m, BoundaryKind.Robin, $"{flux} + 3*cos(2*t)*{S}", 3),
                },
            }, new HeatSettings { Frames = 5, StepsPerFrame = 20 });
            errors.Add(ErrorNorms.L2(m, s.Last, (x, y, z) => Math.Cos(2) * Math.Sin(x) * Math.Exp(y) * Math.Cos(z)));
            output.WriteLine($"{kind} {div}: L2 {errors[^1]:E2}, {s.Unknowns} unknowns, {(double)s.Iterations / s.Steps:F1} CG / step");
        }
        for (int i = 1; i < errors.Count; i++)
        {
            double rate = Math.Log2(errors[i - 1] / errors[i]);
            output.WriteLine($"  rate {rate:F2}");
            Assert.True(rate > 1.7, $"rate {rate}");
        }
    }

    [Fact]
    public async Task Curved_P2_pays_off_on_a_curved_boundary()
    {
        // u = (1 + t) (0.81 - r²) e^x in the ball r < 0.9, zero on its surface: the data are known only on the true
        // surface, so straight edges leave an error of the geometry. Linear in t: no error of the time steps
        const string w = "(0.81 - x*x - y*y - z*z)*exp(x)", laplacian = "exp(x)*((0.81 - x*x - y*y - z*z) - 4*x - 6)";
        double t = 1.5;
        Function3 exact = (x, y, z) => t * (0.81 - x * x - y * y - z * z) * Math.Exp(x);
        async Task<double> Error(int divisions, Elements elements)
        {
            var m = await Mesh(Ball, divisions);
            var s = await HeatSolver.SolveAsync(m, new HeatProblem { Initial = w, Source = $"{w} - (1 + t)*{laplacian}", Conditions = All(m, BoundaryKind.Dirichlet, "0") },
                new HeatSettings { EndTime = 0.5, Frames = 10, Elements = elements, Tolerance = 1e-11 });
            Assert.Equal(elements == Elements.P2Curved, s.CurvedEdges > 0);
            Assert.Equal(m.VertexCount + s.EdgeX.Length, s.Frame(10).Length);
            // at the vertices, which all three have in common (root mean square)
            return Math.Sqrt(Enumerable.Range(0, m.VertexCount).Average(i => Math.Pow(s.Last[i] - exact(m.X[i], m.Y[i], m.Z[i]), 2)));
        }
        double p1 = await Error(12, Elements.P1), straight = await Error(12, Elements.P2Straight), curved = await Error(12, Elements.P2Curved);
        double coarse = await Error(6, Elements.P2Curved);
        Assert.True(curved < 0.05 * straight && curved < 0.05 * p1, $"P1 {p1:E2}, straight {straight:E2}, curved {curved:E2}");
        Assert.True(Math.Log2(coarse / curved) > 2.7, $"{coarse:E2} -> {curved:E2}");
    }

    [Fact]
    public async Task A_cosine_in_an_insulated_box_decays_at_its_rate()
    {
        // the slowest modes of the box [-1, 1]³: u = sin(πx/2), decay rate k π² / (4c); no source, nothing depends on t
        var m = await Mesh("", 16);
        var s = await HeatSolver.SolveAsync(m, new HeatProblem { Capacity = 2, Conductivity = 3, Initial = "sin(pi*x/2)" },
            new HeatSettings { EndTime = 0.4, Frames = 40 });
        double exact = Math.Exp(-3 * Math.PI * Math.PI / 8 * 0.4);
        Assert.Equal(exact, s.Range(40).Max, 0.01 * exact);
        Assert.Equal(-exact, s.Range(40).Min, 0.01 * exact);
    }

    [Fact]
    public async Task With_constant_data_it_settles_to_the_Poisson_solution()
    {
        var m = await Mesh("x*x+y*y < 0.64 and abs(z) < 0.7", 12);
        List<BoundaryCondition> conditions = [.. m.SurfaceLabels.Where(l => l != null).Select((l, i) => new BoundaryCondition
        {
            Surface = l!, Kind = (BoundaryKind)(i % 3), Value = i % 3 == 1 ? "x + z" : "0.5", Alpha = 2,
        })];
        var poisson = await PoissonSolver.SolveAsync(m, new PoissonProblem { Conductivity = 2, Source = "3*exp(x)", Conditions = conditions });
        var s = await HeatSolver.SolveAsync(m, new HeatProblem { Capacity = 5, Conductivity = 2, Source = "3*exp(x)", Initial = "10*y", Conditions = conditions },
            new HeatSettings { EndTime = 400, Frames = 10, StepsPerFrame = 10, Tolerance = 1e-11 });
        Assert.False(poisson.PureNeumann);
        double difference = s.Last.Zip(poisson.U, (a, b) => Math.Abs(a - b)).Max();
        Assert.True(difference < 1e-7, $"{difference}");
    }

    [Theory]
    [InlineData("0", "0", 0)]
    [InlineData("3", "0", 3)]                      // d/dt ∫c u = ∫f = 3 V
    [InlineData("6*t", "0", 3)]                    // ∫6t dt over [0, 1]
    [InlineData("0", "2 - 4*t", 0)]                // flux in and out again
    public async Task Heat_is_conserved(string source, string flux, double addedPerVolume)
    {
        var m = await Mesh(Ball, 10);
        const string peak = "exp(-20*((x - 0.3)**2 + y*y + z*z))";
        var s = await HeatSolver.SolveAsync(m, new HeatProblem { Capacity = 2, Initial = peak, Source = source, Conditions = All(m, BoundaryKind.Neumann, flux) },
            new HeatSettings { Frames = 20, StepsPerFrame = 2, Tolerance = 1e-11 });
        double start = await Integral(m, [.. s.Frame(0).Select(v => (double)v)]), end = await Integral(m, s.Last), volume = await Integral(m, [.. s.Last.Select(_ => 1.0)]);
        Assert.Equal(2 * start + addedPerVolume * volume, 2 * end, 1e-6);
    }

    [Fact]
    public async Task Adapting_to_the_initial_value_pays_off_at_all_times()
    {
        // a narrow peak spreading out: u = q^(-3/2) exp(-60 r²/q), q = 1 + 240 t; the mesh is adapted to t = 0 only
        const string r2 = "((x-0.3)**2 + (y+0.2)**2 + (z-0.1)**2)";
        const string initial = $"exp(-60*{r2})", exact = $"(1+240*t)**(-1.5)*exp(-60*{r2}/(1+240*t))";
        var plain = await Mesh(Ball, 16);
        var adapted = await TetMesher.AdaptAsync(plain, new AdaptSettings { Function = initial, Tolerance = 0.005, MinEdgeFraction = 0.125 });
        Assert.True(adapted.VertexCount < 2 * plain.VertexCount);

        var before = await Errors(plain);
        var after = await Errors(adapted);
        for (int k = 1; k <= 20; k++) Assert.True(after[k] < 0.5 * before[k], $"frame {k}: {before[k]:P1} → {after[k]:P1}");

        // the largest error at the vertices relative to the peak at that time, per frame
        async Task<double[]> Errors(TetMesh m)
        {
            var s = await HeatSolver.SolveAsync(m, new HeatProblem { Initial = initial, Conditions = All(m, BoundaryKind.Dirichlet, exact) },
                new HeatSettings { EndTime = 0.02, Frames = 20, StepsPerFrame = 5 });
            return [.. Enumerable.Range(0, 21).Select(k =>
            {
                double q = 1 + 240 * s.Time(k);
                return Enumerable.Range(0, m.VertexCount).Max(i => Math.Abs(s.Frame(k)[i] * Math.Pow(q, 1.5)
                    - Math.Exp(-60 * (Math.Pow(m.X[i] - 0.3, 2) + Math.Pow(m.Y[i] + 0.2, 2) + Math.Pow(m.Z[i] - 0.1, 2)) / q)));
            })];
        }
    }

    [Fact]
    public async Task A_start_that_does_not_match_the_boundary_does_not_oscillate()
    {
        // u0 = 1, u = 0 on the boundary, on a mesh with very small tetrahedra (an explicit method would need thousands of steps)
        var m = await TetMesher.AdaptAsync(await Mesh(Ball, 10), new AdaptSettings { Function = "exp(-60*((x-0.4)**2 + (y+0.4)**2 + (z-0.3)**2))", Tolerance = 0.01 });
        var s = await HeatSolver.SolveAsync(m, new HeatProblem { Initial = "1", Conditions = All(m, BoundaryKind.Dirichlet, "0") },
            new HeatSettings { EndTime = 0.2, Frames = 20 });
        Assert.Equal((0.0, 1.0), s.Range(0));                    // the boundary value from the start
        for (int k = 1; k <= 20; k++)
        {
            var (min, max) = s.Range(k);
            Assert.True(min > -0.02 && max < s.Range(k - 1).Max + (k < 3 ? 0.05 : 0), $"frame {k}: {min} … {max}");
        }
        Assert.True(s.Range(20).Max < 0.25);
    }

    [Fact]
    public async Task Data_that_only_mention_t_give_the_same_solution()
    {
        // the paths for data with and without t: f = 2 and g = x in both forms
        var m = await Mesh(Ball + " and z < 0.4", 8);
        async Task<double[]> Last(string f, string g, BoundaryKind first)
        {
            var conditions = m.SurfaceLabels.Where(l => l != null)
                .Select((l, i) => new BoundaryCondition { Surface = l!, Kind = i == 0 ? first : BoundaryKind.Robin, Value = g }).ToList();
            return (await HeatSolver.SolveAsync(m, new HeatProblem { Source = f, Conditions = conditions }, new HeatSettings { Frames = 10, Tolerance = 1e-12 })).Last;
        }
        foreach (var kind in Enum.GetValues<BoundaryKind>())
        {
            var (a, b) = (await Last("2", "x", kind), await Last("2 + 0*t", "x + 0*t", kind));
            Assert.True(a.Zip(b, (p, q) => Math.Abs(p - q)).Max() < 1e-9);
        }
    }

    [Fact]
    public async Task Frames_are_handed_out_while_solving_and_kept_when_cancelled()
    {
        var m = await Mesh(Ball, 8);
        using var cts = new CancellationTokenSource();
        HeatSolution? kept = null;
        var ready = new List<int>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HeatSolver.SolveAsync(m, new HeatProblem { Initial = "x" }, new HeatSettings { Frames = 50 },
            s =>
            {
                kept = s;
                ready.Add(s.ReadyFrames);
                if (s.ReadyFrames == 4) cts.Cancel();
                return ValueTask.CompletedTask;
            }, null, cts.Token));
        Assert.Equal([1, 2, 3, 4], ready);
        Assert.False(kept!.IsComplete);
        Assert.Equal(m.VertexCount, kept.Frame(3).Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => kept.Frame(4));
    }

    [Fact]
    public async Task Bad_input_is_reported()
    {
        var m = await Mesh(Ball, 6);
        async Task Bad(string text, HeatProblem p, HeatSettings? s = null)
            => Assert.Contains(text, (await Assert.ThrowsAsync<ArgumentException>(() => HeatSolver.SolveAsync(m, p, s))).Message);
        await Bad("conductivity", new() { Conductivity = 0 });
        await Bad("capacity", new() { Capacity = double.NaN });
        await Bad("initial value u0", new() { Initial = "x +" });
        await Bad("'t' is not allowed", new() { Initial = "x + t" });
        await Bad("initial value u0 is not a number", new() { Initial = "sqrt(x)" });
        await Bad("source f is not a number", new() { Source = "sqrt(0.5 - t)" });
        await Bad("is not a number", new() { Conditions = All(m, BoundaryKind.Dirichlet, "1/(t - t)") });
        await Bad("end time", new(), new() { EndTime = 0 });
        await Bad("1 frame", new(), new() { Frames = 0 });
        await Bad("1 step", new(), new() { StepsPerFrame = 0 });
    }
}
