using System.Diagnostics;
using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;

namespace Metaxa.FEM;

/// <summary>
/// Linear (P1) finite elements for −∇·(k ∇u) = f on a <see cref="TetMesh"/>.
///  - The unknowns are the vertices that are not on a Dirichlet surface (a vertex on any Dirichlet surface takes the
///    value of the lowest-numbered one); Dirichlet values are eliminated into the right side.
///  - Stiffness exact (constant gradients); the load ∫f φ by the 4-point rule of degree 2 on each tetrahedron, boundary data
///    ∫g φ by the 3-point rule of degree 2 on each boundary triangle; the Robin term α∫uφ exactly (mass matrix A/12 (1 + δ)).
///  - Boundary faces without a surface (at an undefined region) and surfaces without a condition are Neumann 0.
///  - Pure Neumann: the discrete right side is made compatible (its mean subtracted), one vertex is pinned, and u is
///    shifted to a zero mean (∫u = 0) afterwards.
/// </summary>
public static class PoissonSolver
{
    public static async Task<PoissonSolution> SolveAsync(TetMesh mesh, PoissonProblem problem, SolverSettings? settings = null,
        MeshProgress? progress = null, CancellationToken ct = default)
    {
        settings ??= new SolverSettings();
        if (!(problem.Conductivity > 0) || double.IsInfinity(problem.Conductivity))
            throw new ArgumentException("The conductivity k must be a positive number.");
        var watch = Stopwatch.StartNew();

        int nv = mesh.VertexCount;
        var meshes = mesh.Settings.Meshes;
        var f = Compile(problem.Source, "The right side f", meshes);

        // ---- conditions per surface id
        var kind = new BoundaryKind[64];
        var value = new Function3?[64];
        var alpha = new double[64];
        var unmatched = new List<string>();
        foreach (var bc in problem.Conditions)
        {
            if (bc.Kind == BoundaryKind.Robin && !(bc.Alpha >= 0 && double.IsFinite(bc.Alpha)))
                throw new ArgumentException($"Surface {bc.Surface}: α must be a number ≥ 0.");
            var g = Compile(bc.Value, $"Surface {bc.Surface}", meshes);
            string key = Normalize(bc.Surface);
            bool found = false;
            for (int s = 0; s < 64; s++)
            {
                if (mesh.SurfaceLabels[s] is not { } label || Normalize(label) != key) continue;
                kind[s] = bc.Kind; value[s] = g; alpha[s] = bc.Alpha;
                found = true;
            }
            if (!found) unmatched.Add(bc.Surface);
        }

        ulong dirichletMask = 0;
        for (int s = 0; s < 64; s++) if (kind[s] == BoundaryKind.Dirichlet && value[s] != null) dirichletMask |= 1UL << s;
        bool hasRobin = false;
        for (int f2 = 0; f2 < mesh.BoundaryFaceCount; f2++)
        {
            int s = mesh.FaceSurface[f2];
            if (s >= 0 && kind[s] == BoundaryKind.Robin && value[s] != null) { hasRobin = true; break; }
        }

        // ---- Dirichlet values and the unknowns
        var u = new double[nv];
        var dof = new int[nv];
        int n = 0;
        bool anyDirichlet = false;
        for (int v = 0; v < nv; v++)
        {
            ulong d = mesh.VertexFlags[v] & dirichletMask;
            if (d != 0)
            {
                int s = System.Numerics.BitOperations.TrailingZeroCount(d);
                u[v] = value[s]!(mesh.X[v], mesh.Y[v], mesh.Z[v]);
                if (!double.IsFinite(u[v])) throw new ArgumentException($"Surface {mesh.SurfaceLabels[s]}: the value is not a number at ({mesh.X[v]:G4}, {mesh.Y[v]:G4}, {mesh.Z[v]:G4}).");
                dof[v] = -1;
                anyDirichlet = true;
            }
            else dof[v] = n++;
        }
        bool pureNeumann = !anyDirichlet && !hasRobin;
        int pinned = -1;
        if (pureNeumann && n > 0)
        {
            // pin the last unknown (renumbered below); u there is 0 before the shift to a zero mean
            for (int v = nv - 1; v >= 0; v--) if (dof[v] >= 0) { pinned = v; break; }
        }

        // ---- pattern (and ordering) over all vertices, so the pure Neumann right side can be formed before the pin
        var tets = mesh.Tetrahedra;
        var edges = new List<long>(tets.Length * 3 / 2);
        for (int t = 0; t < tets.Length; t += 4)
            for (int i = 0; i < 4; i++)
                for (int j = i + 1; j < 4; j++)
                {
                    int a = tets[t + i], b = tets[t + j];
                    if (a > b) (a, b) = (b, a);
                    edges.Add(((long)a << 32) | (uint)b);
                }
        // duplicates are removed by FromEdges
        var full = SparseMatrix.FromEdges(nv, edges);
        edges = null;

        var rhs = new double[nv];
        double k = problem.Conductivity;
        double[] gx = new double[4], gy = new double[4], gz = new double[4];
        double absSum = 0;

        // ---- tetrahedra: stiffness and load
        const double qa = 0.5854101966249685, qb = 0.1381966011250105;
        for (int t = 0; t < tets.Length; t += 4)
        {
            int p0 = tets[t], p1 = tets[t + 1], p2 = tets[t + 2], p3 = tets[t + 3];
            double x0 = mesh.X[p0], y0 = mesh.Y[p0], z0 = mesh.Z[p0];
            double e1x = mesh.X[p1] - x0, e1y = mesh.Y[p1] - y0, e1z = mesh.Z[p1] - z0;
            double e2x = mesh.X[p2] - x0, e2y = mesh.Y[p2] - y0, e2z = mesh.Z[p2] - z0;
            double e3x = mesh.X[p3] - x0, e3y = mesh.Y[p3] - y0, e3z = mesh.Z[p3] - z0;
            // gradients of the barycentric coordinates: ∇λ1 = (e2 × e3) / det, ...
            double c1x = e2y * e3z - e2z * e3y, c1y = e2z * e3x - e2x * e3z, c1z = e2x * e3y - e2y * e3x;
            double c2x = e3y * e1z - e3z * e1y, c2y = e3z * e1x - e3x * e1z, c2z = e3x * e1y - e3y * e1x;
            double c3x = e1y * e2z - e1z * e2y, c3y = e1z * e2x - e1x * e2z, c3z = e1x * e2y - e1y * e2x;
            double det = e1x * c1x + e1y * c1y + e1z * c1z;
            if (!(det > 0)) throw new InvalidOperationException($"Tetrahedron {t / 4} is degenerate or inverted.");
            double vol = det / 6;
            gx[1] = c1x / det; gy[1] = c1y / det; gz[1] = c1z / det;
            gx[2] = c2x / det; gy[2] = c2y / det; gz[2] = c2z / det;
            gx[3] = c3x / det; gy[3] = c3y / det; gz[3] = c3z / det;
            gx[0] = -gx[1] - gx[2] - gx[3]; gy[0] = -gy[1] - gy[2] - gy[3]; gz[0] = -gz[1] - gz[2] - gz[3];

            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    full.Add(tets[t + i], tets[t + j], k * vol * (gx[i] * gx[j] + gy[i] * gy[j] + gz[i] * gz[j]));

            // load: 4 points, point q has barycentric qa at vertex q and qb at the others
            for (int q = 0; q < 4; q++)
            {
                double px = x0 + qb * (e1x + e2x + e3x), py = y0 + qb * (e1y + e2y + e3y), pz = z0 + qb * (e1z + e2z + e3z);
                double w = qa - qb;
                if (q == 1) { px += w * e1x; py += w * e1y; pz += w * e1z; }
                else if (q == 2) { px += w * e2x; py += w * e2y; pz += w * e2z; }
                else if (q == 3) { px += w * e3x; py += w * e3y; pz += w * e3z; }
                double fv = f(px, py, pz);
                if (!double.IsFinite(fv)) throw new ArgumentException($"The right side f is not a number at ({px:G4}, {py:G4}, {pz:G4}).");
                double wf = vol / 4 * fv;
                absSum += Math.Abs(wf);
                for (int i = 0; i < 4; i++) rhs[tets[t + i]] += wf * (i == q ? qa : qb);
            }

            if ((t / 4) % 20000 == 19999)
            {
                ct.ThrowIfCancellationRequested();
                if (progress != null) await progress("Assembling", (double)t / tets.Length);
            }
        }

        // ---- boundary faces: Neumann and Robin
        var faces = mesh.BoundaryFaces;
        for (int fi = 0; fi < mesh.BoundaryFaceCount; fi++)
        {
            int s = mesh.FaceSurface[fi];
            if (s < 0 || value[s] is not { } g || kind[s] == BoundaryKind.Dirichlet) continue;
            int a = faces[fi * 3], b = faces[fi * 3 + 1], c = faces[fi * 3 + 2];
            double abx = mesh.X[b] - mesh.X[a], aby = mesh.Y[b] - mesh.Y[a], abz = mesh.Z[b] - mesh.Z[a];
            double acx = mesh.X[c] - mesh.X[a], acy = mesh.Y[c] - mesh.Y[a], acz = mesh.Z[c] - mesh.Z[a];
            double nx = aby * acz - abz * acy, ny = abz * acx - abx * acz, nz = abx * acy - aby * acx;
            double area = 0.5 * Math.Sqrt(nx * nx + ny * ny + nz * nz);
            int[] vs = [a, b, c];
            for (int q = 0; q < 3; q++)
            {
                // point with barycentric 2/3 at vertex q, 1/6 at the others
                double px = 0, py = 0, pz = 0;
                for (int i = 0; i < 3; i++)
                {
                    double l = i == q ? 2.0 / 3 : 1.0 / 6;
                    px += l * mesh.X[vs[i]]; py += l * mesh.Y[vs[i]]; pz += l * mesh.Z[vs[i]];
                }
                double gv = g(px, py, pz);
                if (!double.IsFinite(gv)) throw new ArgumentException($"Surface {mesh.SurfaceLabels[s]}: the value is not a number at ({px:G4}, {py:G4}, {pz:G4}).");
                double wg = area / 3 * gv;
                absSum += Math.Abs(wg);
                for (int i = 0; i < 3; i++) rhs[vs[i]] += wg * (i == q ? 2.0 / 3 : 1.0 / 6);
            }
            if (kind[s] == BoundaryKind.Robin && alpha[s] > 0)
            {
                double m = alpha[s] * area / 12;
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                        full.Add(vs[i], vs[j], i == j ? 2 * m : m);
            }
        }

        // ---- pure Neumann: compatibility
        double mismatch = 0;
        if (pureNeumann)
        {
            double sum = 0;
            for (int v = 0; v < nv; v++) sum += rhs[v];
            mismatch = absSum > 0 ? sum / absSum : 0;
            double mean = sum / nv;
            for (int v = 0; v < nv; v++) rhs[v] -= mean;
            if (pinned >= 0) { dof[pinned] = -1; u[pinned] = 0; n--; for (int v = pinned + 1; v < nv; v++) if (dof[v] >= 0) dof[v]--; }
        }

        // ---- the reduced system over the unknowns
        var unknownOf = new int[n];   // vertex of each unknown
        for (int v = 0; v < nv; v++) if (dof[v] >= 0) unknownOf[dof[v]] = v;

        var reducedEdges = new List<long>();
        for (int v = 0; v < nv; v++)
        {
            if (dof[v] < 0) continue;
            for (int p = full.RowStart[v]; p < full.RowStart[v + 1]; p++)
            {
                int w = full.Columns[p];
                if (w > v && dof[w] >= 0) reducedEdges.Add(((long)dof[v] << 32) | (uint)dof[w]);
            }
        }
        var pattern = SparseMatrix.FromEdges(n, reducedEdges);
        if (settings.Reorder && n > 0)
        {
            var perm = Ordering.ReverseCuthillMcKee(n, pattern.RowStart, pattern.Columns);
            for (int v = 0; v < nv; v++) if (dof[v] >= 0) dof[v] = perm[dof[v]];
            for (int i = 0; i < reducedEdges.Count; i++)
            {
                long e = reducedEdges[i];
                int a = perm[(int)(e >> 32)], b = perm[(int)(e & 0xffffffff)];
                if (a > b) (a, b) = (b, a);
                reducedEdges[i] = ((long)a << 32) | (uint)b;
            }
            pattern = SparseMatrix.FromEdges(n, reducedEdges);
            for (int v = 0; v < nv; v++) if (dof[v] >= 0) unknownOf[dof[v]] = v;
        }

        var a2 = pattern;
        var b2 = new double[n];
        for (int v = 0; v < nv; v++)
        {
            int i = dof[v];
            if (i < 0) continue;
            double bi = rhs[v];
            for (int p = full.RowStart[v]; p < full.RowStart[v + 1]; p++)
            {
                int w = full.Columns[p];
                int j = dof[w];
                if (j >= 0) a2.Add(i, j, full.Values[p]);
                else bi -= full.Values[p] * u[w];
            }
            b2[i] = bi;
        }
        double assemblyMs = watch.Elapsed.TotalMilliseconds;

        // ---- solve
        if (progress != null) await progress("Solving", 0);
        IPreconditioner m2 = settings.Preconditioner switch
        {
            Preconditioner.None => new IdentityPreconditioner(),
            Preconditioner.Jacobi => new JacobiPreconditioner(a2),
            _ => new IncompleteCholesky(a2),
        };
        var x = new double[n];
        if (settings.DirectSolver != null)
        {
            x = settings.DirectSolver(a2, b2);
            for (int i = 0; i < n; i++) u[unknownOf[i]] = x[i];
        }
        var result = settings.DirectSolver != null ? new CgResult(0, 0, true) : await ConjugateGradient.SolveAsync(a2, b2, x, m2, settings.Tolerance, settings.MaxIterations, progress, ct);
        if (settings.DirectSolver == null)
            for (int i = 0; i < n; i++) u[unknownOf[i]] = x[i];

        if (pureNeumann)
        {
            // zero mean: ∫u = Σ_t vol_t · (mean of its vertex values)
            double integral = 0, volume = 0;
            for (int t = 0; t < tets.Length; t += 4)
            {
                double vol = TetVolume(mesh, tets[t], tets[t + 1], tets[t + 2], tets[t + 3]);
                integral += vol * (u[tets[t]] + u[tets[t + 1]] + u[tets[t + 2]] + u[tets[t + 3]]) / 4;
                volume += vol;
            }
            double c = integral / volume;
            for (int v = 0; v < nv; v++) u[v] -= c;
        }

        return new PoissonSolution
        {
            U = u,
            Unknowns = n,
            NonZeros = a2.NonZeros,
            Iterations = result.Iterations,
            RelativeResidual = result.RelativeResidual,
            Converged = result.Converged,
            PureNeumann = pureNeumann,
            CompatibilityMismatch = mismatch,
            UnmatchedSurfaces = unmatched,
            AssemblyMilliseconds = assemblyMs,
            SolveMilliseconds = watch.Elapsed.TotalMilliseconds - assemblyMs,
        };
    }

    internal static double TetVolume(TetMesh mesh, int a, int b, int c, int d) =>
        Geometry.Volume6(mesh.X[a], mesh.Y[a], mesh.Z[a], mesh.X[b], mesh.Y[b], mesh.Z[b],
                         mesh.X[c], mesh.Y[c], mesh.Z[c], mesh.X[d], mesh.Y[d], mesh.Z[d]) / 6;

    /// <summary>Spaces removed, lower case: "x*x + y*y = 1" matches "x*x+y*y=1".</summary>
    public static string Normalize(string label) =>
        string.Concat(label.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();

    private static Function3 Compile(string formula, string what, IReadOnlyDictionary<string, Metaxa.Meshing.Sdf.TriangleMeshDistance>? meshes)
    {
        if (string.IsNullOrWhiteSpace(formula)) throw new ArgumentException($"{what}: enter a formula.");
        try
        {
            return ExpressionCompiler.Compile(formula, meshes);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException($"{what}: {ex.Message}");
        }
    }
}
