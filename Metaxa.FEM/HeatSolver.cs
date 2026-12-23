using System.Diagnostics;
using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;

namespace Metaxa.FEM;

/// <summary>
/// The heat equation c ∂u/∂t = ∇·(k ∇u) + f with finite elements in space (the matrices of <see cref="PoissonSolver"/> and
/// the consistent mass matrix M) and BDF2 with a fixed step τ in time:
///     (c M + 2/3 τ K) u₊ = c M (4 u − u₋) / 3 + 2/3 τ F(t₊).
///  - Implicit: the step is chosen for accuracy, not by the smallest tetrahedron (explicit Euler needs τ ~ h², thousands of
///    steps on an adapted mesh). L-stable: a jump between u0 and the boundary values is damped, it does not oscillate on.
///  - One matrix for all steps, so one incomplete Cholesky factorization; conjugate gradients start from 2 u − u₋.
///  - The first step has no u₋: it is one step of the 2-stage, L-stable SDIRK method of order 2 (γ = 1 − 1/√2), with a matrix
///    of its own.
///  - Dirichlet nodes start with their value at the start time, also where u0 differs.
///  - Data without t are evaluated once. A source with t is evaluated at the nodes at each step and multiplied by M (its
///    interpolant is integrated exactly); that is about 20 times fewer evaluations than the quadrature of the Poisson
///    solver needs, with the same order of accuracy.
/// </summary>
public static class HeatSolver
{
    /// <param name="frameReady">Called after each new frame (the first time with frame 0, before any step). Exceptions and
    /// cancellation leave the frames handed out so far usable.</param>
    public static async Task<HeatSolution> SolveAsync(TetMesh mesh, HeatProblem problem, HeatSettings? settings = null,
        Func<HeatSolution, ValueTask>? frameReady = null, MeshProgress? progress = null, CancellationToken ct = default)
    {
        settings ??= new HeatSettings();
        settings.Validate();
        if (!(problem.Conductivity > 0) || double.IsInfinity(problem.Conductivity))
            throw new ArgumentException("The conductivity k must be a positive number.");
        if (!(problem.Capacity > 0) || double.IsInfinity(problem.Capacity))
            throw new ArgumentException("The heat capacity c must be a positive number.");
        var watch = Stopwatch.StartNew();

        // ---- the data
        var clock = new FormulaClock { Time = settings.StartTime };
        var meshes = mesh.Settings.Meshes;
        var initial = BoundaryData.Compile(problem.Initial, "The initial value u0", meshes).F;
        var source = BoundaryData.Compile(problem.Source, "The source f", meshes, clock);
        var data = new BoundaryData(mesh, problem.Conditions, clock);
        var fem = new Discretization(mesh, settings.Elements);
        int nn = fem.NodeCount;

        var dirichletSurface = fem.DirichletSurfaces(data);
        var isDirichlet = new bool[nn];
        var dirichletNodes = new List<int>();
        bool movingDirichlet = false, movingFlux = false;
        for (int i = 0; i < nn; i++)
        {
            if (dirichletSurface[i] < 0) continue;
            isDirichlet[i] = true;
            dirichletNodes.Add(i);
            movingDirichlet |= data.UsesTime[dirichletSurface[i]];
        }
        var constantFlux = new bool[64];
        for (int s = 0; s < 64; s++)
        {
            constantFlux[s] = !data.UsesTime[s];
            movingFlux |= data.UsesTime[s] && data.Value[s] is not null && data.Kind[s] != BoundaryKind.Dirichlet;
        }

        void SetDirichlet(double[] u)
        {
            foreach (int i in dirichletNodes) u[i] = data.ValueAt(dirichletSurface[i], fem.NodeX(i), fem.NodeY(i), fem.NodeZ(i));
        }

        var u = new double[nn];
        for (int i = 0; i < nn; i++)
        {
            u[i] = initial(fem.NodeX(i), fem.NodeY(i), fem.NodeZ(i));
            if (!double.IsFinite(u[i]) && !isDirichlet[i])
                throw new ArgumentException($"The initial value u0 is not a number at ({fem.NodeX(i):G4}, {fem.NodeY(i):G4}, {fem.NodeZ(i):G4}).");
        }
        SetDirichlet(u);

        // ---- matrices over all nodes: K with the Robin terms, M scaled by c; the part of the load that does not change
        var stiffness = fem.NewMatrix();
        var mass = fem.NewMatrix();
        var constantLoad = new double[nn];
        await fem.AssembleVolumeAsync(problem.Conductivity, stiffness, mass, source.UsesTime ? null : constantLoad, source.F, null, progress, ct);
        fem.AddBoundary(data, stiffness, constantLoad, constantFlux);

        // f at the nodes is multiplied by M before M gets its factor c: M f = (c M)(f / c)
        for (int k = 0; k < mass.Values.Length; k++) mass.Values[k] *= problem.Capacity;
        var unknowns = new Unknowns(stiffness, isDirichlet, reorder: true);
        int n = unknowns.Count;
        double tau = (settings.EndTime - settings.StartTime) / ((double)settings.Frames * settings.StepsPerFrame);

        var solution = new HeatSolution(settings)
        {
            Unknowns = n,
            NonZeros = unknowns.NonZeros,
            UnmatchedSurfaces = data.Unmatched,
            EdgeX = fem.Space?.X ?? [],
            EdgeY = fem.Space?.Y ?? [],
            EdgeZ = fem.Space?.Z ?? [],
            TetEdges = fem.Space?.TetEdges ?? [],
            CurvedEdges = fem.Space?.Curved ?? 0,
            StraightenedEdges = fem.Space?.Straightened ?? 0,
        };

        var rhs = new double[nn];
        var state = new double[nn];
        var nodal = new double[nn];
        var b = new double[n];
        var x = new double[n];
        var work = new double[4][];
        for (int i = 0; i < 4; i++) work[i] = new double[n];

        // c M + step K, ready to solve: with the Dirichlet values moved to the right side (once if they do not change)
        (SparseMatrix Full, SparseMatrix Reduced, IPreconditioner M, double[] Moved) System(double step)
        {
            var full = fem.NewMatrix();
            for (int k = 0; k < full.Values.Length; k++) full.Values[k] = mass.Values[k] + step * stiffness.Values[k];
            var reduced = unknowns.Reduce(full);
            var moved = new double[n];
            unknowns.Prescribed(full, u, moved);
            return (full, reduced, settings.Preconditioner switch
            {
                Preconditioner.None => new IdentityPreconditioner(),
                Preconditioner.Jacobi => new JacobiPreconditioner(reduced),
                _ => new IncompleteCholesky(reduced),
            }, moved);
        }

        // Solves (c M + step K) next = c M state + step F(time); next holds the start of the iteration
        async Task Solve((SparseMatrix Full, SparseMatrix Reduced, IPreconditioner M, double[] Moved) system, double step, double time, double[] next)
        {
            clock.Time = time;
            if (source.UsesTime)
                for (int i = 0; i < nn; i++)
                {
                    double f = source.F(fem.NodeX(i), fem.NodeY(i), fem.NodeZ(i));
                    if (!double.IsFinite(f))
                        throw new ArgumentException($"The source f is not a number at ({fem.NodeX(i):G4}, {fem.NodeY(i):G4}, {fem.NodeZ(i):G4}), t = {time:G4}.");
                    state[i] += step * f / problem.Capacity;
                }
            mass.Multiply(state, rhs);
            for (int i = 0; i < nn; i++) rhs[i] += step * constantLoad[i];
            if (movingFlux)
            {
                Array.Clear(nodal);
                fem.AddBoundary(data, null, nodal, data.UsesTime);
                for (int i = 0; i < nn; i++) rhs[i] += step * nodal[i];
            }
            SetDirichlet(next);
            if (movingDirichlet) unknowns.Prescribed(system.Full, next, system.Moved);
            for (int r = 0; r < n; r++)
            {
                b[r] = rhs[unknowns.Node[r]] - system.Moved[r];
                x[r] = next[unknowns.Node[r]];
            }
            var result = await ConjugateGradient.SolveAsync(system.Reduced, b, x, system.M, settings.Tolerance, settings.MaxIterations, null, ct, work);
            if (!result.Converged)
                throw new InvalidOperationException($"The linear solver did not converge at t = {time:G4} (relative residual {result.RelativeResidual:E1} after {result.Iterations} iterations).");
            solution.Iterations += result.Iterations;
            for (int r = 0; r < n; r++) next[unknowns.Node[r]] = x[r];
        }

        const double third2 = 2.0 / 3;
        double gamma = 1 - Math.Sqrt(0.5);
        var start = System(gamma * tau);
        var main = System(third2 * tau);
        solution.AssemblyMilliseconds = watch.Elapsed.TotalMilliseconds;
        solution.Add(u);
        if (frameReady != null) await frameReady(solution);

        // ---- time steps
        var before = new double[nn];
        var after = new double[nn];
        long total = (long)settings.Frames * settings.StepsPerFrame, step = 0;
        var solving = new Stopwatch();
        for (int frame = 1; frame <= settings.Frames; frame++)
        {
            for (int s = 0; s < settings.StepsPerFrame; s++)
            {
                ct.ThrowIfCancellationRequested();
                solving.Start();
                double from = settings.StartTime + step * tau, to = settings.StartTime + (step + 1) * tau;
                if (step == 0)
                {
                    // U₁ = u + γτ F₁,  u₊ = u + (1 − γ)τ F₁ + γτ F₂  with  τ F₁ = (U₁ − u) / γ
                    Array.Copy(u, state, nn);
                    Array.Copy(u, after, nn);
                    await Solve(start, gamma * tau, from + gamma * tau, after);
                    for (int i = 0; i < nn; i++) state[i] = u[i] + (1 - gamma) / gamma * (after[i] - u[i]);
                    await Solve(start, gamma * tau, to, after);
                    start = default;          // its matrices are not needed any more
                }
                else
                {
                    for (int i = 0; i < nn; i++)
                    {
                        state[i] = (4 * u[i] - before[i]) / 3;
                        after[i] = 2 * u[i] - before[i];
                    }
                    await Solve(main, third2 * tau, to, after);
                }
                (before, u, after) = (u, after, before);
                step++;
                solution.Steps++;
                solving.Stop();
                solution.SolveMilliseconds = solving.Elapsed.TotalMilliseconds;
                if (progress != null) await progress("Time stepping", (double)step / total);
            }
            solution.Add(u);
            if (frameReady != null) await frameReady(solution);
        }
        return solution;
    }
}
