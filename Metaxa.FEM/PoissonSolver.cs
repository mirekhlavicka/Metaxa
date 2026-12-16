using System.Diagnostics;
using System.Numerics;
using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;

namespace Metaxa.FEM;

/// <summary>
/// Finite elements for −∇·(k ∇u) = f on a <see cref="TetMesh"/>, linear (P1) or quadratic (P2, see <see cref="Elements"/>).
///  - Nodes: the vertices, and for P2 the edge midpoints. A node on a Dirichlet surface takes its value (vertices: any
///    Dirichlet surface in their flags, the lowest-numbered one; P2 edge nodes: edges of Dirichlet boundary faces) and is
///    eliminated into the right side.
///  - P1: stiffness exact (constant gradients); load ∫f φ by the 4-point rule of degree 2; boundary data ∫g φ by the 3-point
///    rule of degree 2 on each boundary triangle; the Robin term α∫uφ exactly (mass matrix A/12 (1 + δ)).
///  - P2: on every tetrahedron the isoparametric map from its 10 nodes (affine when the edges are straight) with Keast's
///    11-point rule (degree 4) for the stiffness and the load; boundary triangles with their 6 nodes and the 6-point rule
///    of degree 4 for the data and the Robin term. P2Curved moves the midpoint of each boundary edge onto the exact surface
///    (an edge between two surfaces onto their curve) with <see cref="TetMesher.Projector"/>.
///  - Boundary faces without a surface (at an undefined region) and surfaces without a condition are Neumann 0.
///  - Pure Neumann: the discrete right side is made compatible (its mean over the nodes subtracted), the last unknown is
///    pinned, and u is shifted to a zero mean (∫u = 0) afterwards.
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

        // ---- nodes: the vertices, and for P2 the edge midpoints
        bool p2 = settings.Elements != Elements.P1;
        var space = p2 ? EdgeSpace.Build(mesh, settings.Elements == Elements.P2Curved) : null;
        int ne = space?.Count ?? 0;
        int nn = nv + ne;
        double NodeX(int i) => i < nv ? mesh.X[i] : space!.X[i - nv];
        double NodeY(int i) => i < nv ? mesh.Y[i] : space!.Y[i - nv];
        double NodeZ(int i) => i < nv ? mesh.Z[i] : space!.Z[i - nv];

        // ---- Dirichlet values
        var u = new double[nn];
        var isDirichlet = new bool[nn];
        bool anyDirichlet = false;
        for (int v = 0; v < nv; v++)
        {
            ulong d = mesh.VertexFlags[v] & dirichletMask;
            if (d == 0) continue;
            int s = BitOperations.TrailingZeroCount(d);
            u[v] = DirichletValue(value[s]!, s, mesh.X[v], mesh.Y[v], mesh.Z[v]);
            isDirichlet[v] = true;
            anyDirichlet = true;
        }
        if (space is not null && dirichletMask != 0)
        {
            var surfaceOfNode = new int[ne];
            Array.Fill(surfaceOfNode, int.MaxValue);
            for (int fi = 0; fi < mesh.BoundaryFaceCount; fi++)
            {
                int s = mesh.FaceSurface[fi];
                if (s < 0 || (dirichletMask & (1UL << s)) == 0) continue;
                for (int c = 0; c < 3; c++)
                {
                    int e = space.FaceEdges[fi * 3 + c];
                    if (s >= surfaceOfNode[e]) continue;
                    surfaceOfNode[e] = s;
                    u[nv + e] = DirichletValue(value[s]!, s, space.X[e], space.Y[e], space.Z[e]);
                    isDirichlet[nv + e] = true;
                }
            }
        }
        double DirichletValue(Function3 g, int s, double x, double y, double z)
        {
            double r = g(x, y, z);
            if (!double.IsFinite(r)) throw new ArgumentException($"Surface {mesh.SurfaceLabels[s]}: the value is not a number at ({x:G4}, {y:G4}, {z:G4}).");
            return r;
        }

        bool pureNeumann = !anyDirichlet && !hasRobin;

        // ---- pattern over all nodes (so the pure Neumann right side can be formed before the pin)
        var tets = mesh.Tetrahedra;
        int nt = mesh.TetrahedronCount;
        int perTet = p2 ? 10 : 4;
        var tetNodes = new int[perTet];
        void Nodes(int t, int[] into)
        {
            for (int i = 0; i < 4; i++) into[i] = tets[t * 4 + i];
            if (p2) for (int c = 0; c < 6; c++) into[4 + c] = nv + space!.TetEdges[t * 6 + c];
        }
        var pairs = new List<long>(nt * perTet * (perTet - 1) / 2);
        for (int t = 0; t < nt; t++)
        {
            Nodes(t, tetNodes);
            for (int i = 0; i < perTet; i++)
                for (int j = i + 1; j < perTet; j++)
                {
                    int a = tetNodes[i], b = tetNodes[j];
                    if (a > b) (a, b) = (b, a);
                    pairs.Add(((long)a << 32) | (uint)b);
                }
        }
        var full = SparseMatrix.FromEdges(nn, pairs);     // duplicates are removed
        pairs = null;

        var rhs = new double[nn];
        var mass = new double[nn];        // ∫ φ_i, for the mean of u
        double k = problem.Conductivity;
        double absSum = 0;
        int inverted = 0;

        // ---- tetrahedra: stiffness and load
        if (!p2)
        {
            var gx = new double[4]; var gy = new double[4]; var gz = new double[4];
            const double qa = 0.5854101966249685, qb = 0.1381966011250105;
            for (int t4 = 0; t4 < tets.Length; t4 += 4)
            {
                int p0 = tets[t4], p1 = tets[t4 + 1], p2v = tets[t4 + 2], p3 = tets[t4 + 3];
                double x0 = mesh.X[p0], y0 = mesh.Y[p0], z0 = mesh.Z[p0];
                double e1x = mesh.X[p1] - x0, e1y = mesh.Y[p1] - y0, e1z = mesh.Z[p1] - z0;
                double e2x = mesh.X[p2v] - x0, e2y = mesh.Y[p2v] - y0, e2z = mesh.Z[p2v] - z0;
                double e3x = mesh.X[p3] - x0, e3y = mesh.Y[p3] - y0, e3z = mesh.Z[p3] - z0;
                // gradients of the barycentric coordinates: ∇λ1 = (e2 × e3) / det, ...
                double c1x = e2y * e3z - e2z * e3y, c1y = e2z * e3x - e2x * e3z, c1z = e2x * e3y - e2y * e3x;
                double c2x = e3y * e1z - e3z * e1y, c2y = e3z * e1x - e3x * e1z, c2z = e3x * e1y - e3y * e1x;
                double c3x = e1y * e2z - e1z * e2y, c3y = e1z * e2x - e1x * e2z, c3z = e1x * e2y - e1y * e2x;
                double det = e1x * c1x + e1y * c1y + e1z * c1z;
                if (!(det > 0)) throw new InvalidOperationException($"Tetrahedron {t4 / 4} is degenerate or inverted.");
                double vol = det / 6;
                gx[1] = c1x / det; gy[1] = c1y / det; gz[1] = c1z / det;
                gx[2] = c2x / det; gy[2] = c2y / det; gz[2] = c2z / det;
                gx[3] = c3x / det; gy[3] = c3y / det; gz[3] = c3z / det;
                gx[0] = -gx[1] - gx[2] - gx[3]; gy[0] = -gy[1] - gy[2] - gy[3]; gz[0] = -gz[1] - gz[2] - gz[3];

                for (int i = 0; i < 4; i++)
                {
                    mass[tets[t4 + i]] += vol / 4;
                    for (int j = 0; j < 4; j++)
                        full.Add(tets[t4 + i], tets[t4 + j], k * vol * (gx[i] * gx[j] + gy[i] * gy[j] + gz[i] * gz[j]));
                }

                // load: 4 points, point q has barycentric qa at vertex q and qb at the others
                for (int q = 0; q < 4; q++)
                {
                    double px = x0 + qb * (e1x + e2x + e3x), py = y0 + qb * (e1y + e2y + e3y), pz = z0 + qb * (e1z + e2z + e3z);
                    double w = qa - qb;
                    if (q == 1) { px += w * e1x; py += w * e1y; pz += w * e1z; }
                    else if (q == 2) { px += w * e2x; py += w * e2y; pz += w * e2z; }
                    else if (q == 3) { px += w * e3x; py += w * e3y; pz += w * e3z; }
                    double fv = SourceAt(px, py, pz);
                    double wf = vol / 4 * fv;
                    absSum += Math.Abs(wf);
                    for (int i = 0; i < 4; i++) rhs[tets[t4 + i]] += wf * (i == q ? qa : qb);
                }

                if ((t4 / 4) % 20000 == 19999)
                {
                    ct.ThrowIfCancellationRequested();
                    if (progress != null) await progress("Assembling", (double)t4 / tets.Length);
                }
            }
        }
        else
        {
            var px = new double[10]; var py = new double[10]; var pz = new double[10];
            var sn = new double[10]; var dxi = new double[10]; var deta = new double[10]; var dzeta = new double[10];
            var gx = new double[10]; var gy = new double[10]; var gz = new double[10];
            var ke = new double[100]; var fe = new double[10];
            var rule = P2Element.Tet11;
            for (int t = 0; t < nt; t++)
            {
                Nodes(t, tetNodes);
                for (int i = 0; i < 10; i++) { px[i] = NodeX(tetNodes[i]); py[i] = NodeY(tetNodes[i]); pz[i] = NodeZ(tetNodes[i]); }
                Array.Clear(ke); Array.Clear(fe);
                bool bad = false;
                foreach (var q in rule)
                {
                    P2Element.TetShape(q.L0, q.L1, q.L2, q.L3, sn, dxi, deta, dzeta);
                    double det = P2Element.TetMap(px, py, pz, dxi, deta, dzeta, gx, gy, gz);
                    if (!(det > 0)) bad = true;
                    double w = q.W * det / 6;
                    double x = 0, y = 0, z = 0;
                    for (int i = 0; i < 10; i++) { x += sn[i] * px[i]; y += sn[i] * py[i]; z += sn[i] * pz[i]; }
                    double wf = w * SourceAt(x, y, z);
                    absSum += Math.Abs(wf);
                    for (int i = 0; i < 10; i++)
                    {
                        fe[i] += wf * sn[i];
                        mass[tetNodes[i]] += w * sn[i];
                        double wk = w * k;
                        for (int j = i; j < 10; j++) ke[i * 10 + j] += wk * (gx[i] * gx[j] + gy[i] * gy[j] + gz[i] * gz[j]);
                    }
                }
                if (bad) inverted++;
                for (int i = 0; i < 10; i++)
                {
                    rhs[tetNodes[i]] += fe[i];
                    for (int j = i; j < 10; j++)
                    {
                        full.Add(tetNodes[i], tetNodes[j], ke[i * 10 + j]);
                        if (j != i) full.Add(tetNodes[j], tetNodes[i], ke[i * 10 + j]);
                    }
                }
                if (t % 10000 == 9999)
                {
                    ct.ThrowIfCancellationRequested();
                    if (progress != null) await progress("Assembling", (double)t / nt);
                }
            }
            if (inverted > 0)
                throw new InvalidOperationException($"{inverted} curved tetrahedra are inverted (the boundary bends too much for their size): refine the mesh, or use straight P2.");
        }
        double SourceAt(double x, double y, double z)
        {
            double r = f(x, y, z);
            if (!double.IsFinite(r)) throw new ArgumentException($"The right side f is not a number at ({x:G4}, {y:G4}, {z:G4}).");
            return r;
        }

        // ---- boundary faces: Neumann and Robin
        var faces = mesh.BoundaryFaces;
        var fn = new int[p2 ? 6 : 3];
        var tpx = new double[6]; var tpy = new double[6]; var tpz = new double[6];
        var tn = new double[6]; var tds = new double[6]; var tdt = new double[6];
        for (int fi = 0; fi < mesh.BoundaryFaceCount; fi++)
        {
            int s = mesh.FaceSurface[fi];
            if (s < 0 || value[s] is not { } g || kind[s] == BoundaryKind.Dirichlet) continue;
            int a = faces[fi * 3], b = faces[fi * 3 + 1], c = faces[fi * 3 + 2];
            double robin = kind[s] == BoundaryKind.Robin ? alpha[s] : 0;
            if (!p2)
            {
                double abx = mesh.X[b] - mesh.X[a], aby = mesh.Y[b] - mesh.Y[a], abz = mesh.Z[b] - mesh.Z[a];
                double acx = mesh.X[c] - mesh.X[a], acy = mesh.Y[c] - mesh.Y[a], acz = mesh.Z[c] - mesh.Z[a];
                double nx = aby * acz - abz * acy, ny = abz * acx - abx * acz, nz = abx * acy - aby * acx;
                double area = 0.5 * Math.Sqrt(nx * nx + ny * ny + nz * nz);
                fn[0] = a; fn[1] = b; fn[2] = c;
                for (int q = 0; q < 3; q++)
                {
                    // point with barycentric 2/3 at vertex q, 1/6 at the others
                    double qx = 0, qy = 0, qz = 0;
                    for (int i = 0; i < 3; i++)
                    {
                        double l = i == q ? 2.0 / 3 : 1.0 / 6;
                        qx += l * mesh.X[fn[i]]; qy += l * mesh.Y[fn[i]]; qz += l * mesh.Z[fn[i]];
                    }
                    double wg = area / 3 * BoundaryValue(g, s, qx, qy, qz);
                    absSum += Math.Abs(wg);
                    for (int i = 0; i < 3; i++) rhs[fn[i]] += wg * (i == q ? 2.0 / 3 : 1.0 / 6);
                }
                if (robin > 0)
                {
                    double m = robin * area / 12;
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                            full.Add(fn[i], fn[j], i == j ? 2 * m : m);
                }
            }
            else
            {
                fn[0] = a; fn[1] = b; fn[2] = c;
                for (int kk = 0; kk < 3; kk++) fn[3 + kk] = nv + space!.FaceEdges[fi * 3 + kk];
                for (int i = 0; i < 6; i++) { tpx[i] = NodeX(fn[i]); tpy[i] = NodeY(fn[i]); tpz[i] = NodeZ(fn[i]); }
                foreach (var q in P2Element.Tri6)
                {
                    P2Element.TriShape(q.L0, q.L1, q.L2, tn, tds, tdt);
                    double x = 0, y = 0, z = 0, sx = 0, sy = 0, sz = 0, ux = 0, uy = 0, uz = 0;
                    for (int i = 0; i < 6; i++)
                    {
                        x += tn[i] * tpx[i]; y += tn[i] * tpy[i]; z += tn[i] * tpz[i];
                        sx += tds[i] * tpx[i]; sy += tds[i] * tpy[i]; sz += tds[i] * tpz[i];
                        ux += tdt[i] * tpx[i]; uy += tdt[i] * tpy[i]; uz += tdt[i] * tpz[i];
                    }
                    double cx = sy * uz - sz * uy, cy = sz * ux - sx * uz, cz = sx * uy - sy * ux;
                    double w = q.W * 0.5 * Math.Sqrt(cx * cx + cy * cy + cz * cz);
                    double wg = w * BoundaryValue(g, s, x, y, z);
                    absSum += Math.Abs(wg);
                    for (int i = 0; i < 6; i++)
                    {
                        rhs[fn[i]] += wg * tn[i];
                        if (robin > 0)
                            for (int j = 0; j < 6; j++) full.Add(fn[i], fn[j], robin * w * tn[i] * tn[j]);
                    }
                }
            }
        }
        double BoundaryValue(Function3 g, int s, double x, double y, double z)
        {
            double r = g(x, y, z);
            if (!double.IsFinite(r)) throw new ArgumentException($"Surface {mesh.SurfaceLabels[s]}: the value is not a number at ({x:G4}, {y:G4}, {z:G4}).");
            return r;
        }

        // ---- pure Neumann: compatibility, and the pinned node
        double mismatch = 0;
        int pinned = -1;
        if (pureNeumann)
        {
            double sum = 0;
            for (int i = 0; i < nn; i++) sum += rhs[i];
            mismatch = absSum > 0 ? sum / absSum : 0;
            double mean = sum / nn;
            for (int i = 0; i < nn; i++) rhs[i] -= mean;
            if (nn > 0) { pinned = nn - 1; isDirichlet[pinned] = true; u[pinned] = 0; }
        }

        // ---- the reduced system over the unknowns
        var dof = new int[nn];
        int n = 0;
        for (int i = 0; i < nn; i++) dof[i] = isDirichlet[i] ? -1 : n++;
        var unknownOf = new int[n];
        for (int i = 0; i < nn; i++) if (dof[i] >= 0) unknownOf[dof[i]] = i;

        var reducedEdges = new List<long>();
        for (int i = 0; i < nn; i++)
        {
            if (dof[i] < 0) continue;
            for (int p = full.RowStart[i]; p < full.RowStart[i + 1]; p++)
            {
                int w = full.Columns[p];
                if (w > i && dof[w] >= 0) reducedEdges.Add(((long)dof[i] << 32) | (uint)dof[w]);
            }
        }
        var pattern = SparseMatrix.FromEdges(n, reducedEdges);
        if (settings.Reorder && n > 0)
        {
            var perm = Ordering.ReverseCuthillMcKee(n, pattern.RowStart, pattern.Columns);
            for (int i = 0; i < nn; i++) if (dof[i] >= 0) dof[i] = perm[dof[i]];
            for (int i = 0; i < reducedEdges.Count; i++)
            {
                long e = reducedEdges[i];
                int a = perm[(int)(e >> 32)], b = perm[(int)(e & 0xffffffff)];
                if (a > b) (a, b) = (b, a);
                reducedEdges[i] = ((long)a << 32) | (uint)b;
            }
            pattern = SparseMatrix.FromEdges(n, reducedEdges);
            for (int i = 0; i < nn; i++) if (dof[i] >= 0) unknownOf[dof[i]] = i;
        }

        var a2 = pattern;
        var b2 = new double[n];
        for (int i = 0; i < nn; i++)
        {
            int r = dof[i];
            if (r < 0) continue;
            double bi = rhs[i];
            for (int p = full.RowStart[i]; p < full.RowStart[i + 1]; p++)
            {
                int w = full.Columns[p];
                int c = dof[w];
                if (c >= 0) a2.Add(r, c, full.Values[p]);
                else bi -= full.Values[p] * u[w];
            }
            b2[r] = bi;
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
        double[] x2;
        CgResult result;
        if (settings.DirectSolver != null)
        {
            x2 = settings.DirectSolver(a2, b2);
            result = new CgResult(0, 0, true);
        }
        else
        {
            x2 = new double[n];
            result = await ConjugateGradient.SolveAsync(a2, b2, x2, m2, settings.Tolerance, settings.MaxIterations, progress, ct);
        }
        for (int i = 0; i < n; i++) u[unknownOf[i]] = x2[i];

        if (pureNeumann)
        {
            // zero mean: ∫u = Σ u_i ∫φ_i
            double integral = 0, volume = 0;
            for (int i = 0; i < nn; i++) { integral += mass[i] * u[i]; volume += mass[i]; }
            double c = integral / volume;
            for (int i = 0; i < nn; i++) u[i] -= c;
        }

        return new PoissonSolution
        {
            U = u[..nv],
            Elements = settings.Elements,
            Edges = space?.Ends ?? [],
            EdgeX = space?.X ?? [],
            EdgeY = space?.Y ?? [],
            EdgeZ = space?.Z ?? [],
            EdgeU = p2 ? u[nv..] : [],
            TetEdges = space?.TetEdges ?? [],
            CurvedEdges = space?.Curved ?? 0,
            StraightenedEdges = space?.Straightened ?? 0,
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

/// <summary>
/// The edges of a mesh as P2 nodes: their ends, the 6 edges of each tetrahedron and the 3 of each boundary face (in
/// <see cref="P2Element.TetEdges"/> / <see cref="P2Element.TriEdges"/> order), and the midpoint positions, moved onto the
/// exact surface (or the curve between two surfaces) for edges of the boundary when curved.
/// </summary>
internal sealed class EdgeSpace
{
    public required int Count { get; init; }
    public required int[] Ends { get; init; }
    public required int[] TetEdges { get; init; }
    public required int[] FaceEdges { get; init; }
    public required double[] X { get; init; }
    public required double[] Y { get; init; }
    public required double[] Z { get; init; }
    public int Curved { get; init; }
    public int Straightened { get; init; }

    /// <summary>The smallest det J of a curved tetrahedron allowed, as a fraction of its straight one.</summary>
    public const double MinJacobian = 0.1;

    public static EdgeSpace Build(TetMesh mesh, bool curved)
    {
        var tets = mesh.Tetrahedra;
        int nt = mesh.TetrahedronCount;
        var index = new Dictionary<long, int>(nt * 2, EdgeKeyComparer.Instance);
        var ends = new List<int>(nt * 3);
        int Edge(int a, int b)
        {
            long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            if (!index.TryGetValue(key, out int e))
            {
                e = ends.Count / 2;
                index[key] = e;
                ends.Add(Math.Min(a, b)); ends.Add(Math.Max(a, b));
            }
            return e;
        }
        var tetEdges = new int[nt * 6];
        for (int t = 0; t < nt; t++)
            for (int k = 0; k < 6; k++)
            {
                var (i, j) = P2Element.TetEdges[k];
                tetEdges[t * 6 + k] = Edge(tets[t * 4 + i], tets[t * 4 + j]);
            }
        var faces = mesh.BoundaryFaces;
        var faceEdges = new int[mesh.BoundaryFaceCount * 3];
        for (int fi = 0; fi < mesh.BoundaryFaceCount; fi++)
            for (int k = 0; k < 3; k++)
            {
                var (i, j) = P2Element.TriEdges[k];
                faceEdges[fi * 3 + k] = Edge(faces[fi * 3 + i], faces[fi * 3 + j]);
            }

        int ne = ends.Count / 2;
        var x = new double[ne]; var y = new double[ne]; var z = new double[ne];
        for (int e = 0; e < ne; e++)
        {
            int a = ends[2 * e], b = ends[2 * e + 1];
            x[e] = 0.5 * (mesh.X[a] + mesh.X[b]); y[e] = 0.5 * (mesh.Y[a] + mesh.Y[b]); z[e] = 0.5 * (mesh.Z[a] + mesh.Z[b]);
        }

        int moved = 0;
        if (curved)
        {
            // the surfaces of the boundary faces at each boundary edge: one = a surface edge, two = a curve edge
            var mask = new ulong[ne];
            for (int fi = 0; fi < mesh.BoundaryFaceCount; fi++)
            {
                int s = mesh.FaceSurface[fi];
                if (s < 0) continue;
                for (int k = 0; k < 3; k++) mask[faceEdges[fi * 3 + k]] |= 1UL << s;
            }
            var projector = new TetMesher.Projector(mesh);
            for (int e = 0; e < ne; e++)
            {
                if (mask[e] == 0 || BitOperations.PopCount(mask[e]) > 2) continue;
                int a = ends[2 * e], b = ends[2 * e + 1];
                double len = Math.Sqrt((mesh.X[b] - mesh.X[a]) * (mesh.X[b] - mesh.X[a]) + (mesh.Y[b] - mesh.Y[a]) * (mesh.Y[b] - mesh.Y[a])
                                       + (mesh.Z[b] - mesh.Z[a]) * (mesh.Z[b] - mesh.Z[a]));
                double px = x[e], py = y[e], pz = z[e];
                if (!projector.Project(mask[e], ref px, ref py, ref pz)) continue;
                double d = Math.Sqrt((px - x[e]) * (px - x[e]) + (py - y[e]) * (py - y[e]) + (pz - z[e]) * (pz - z[e]));
                if (d > 0.5 * len) continue;          // not the nearby point of the surface: keep it straight
                if (d > 1e-12 * len) moved++;
                x[e] = px; y[e] = py; z[e] = pz;
            }
        }
        int straightened = 0;
        if (moved > 0)
        {
            // a curved tetrahedron must stay valid: det J above a fraction of the straight one at the quadrature points,
            // the vertices and the edge midpoints; otherwise its curved edges are made straight again (repeat, since that
            // changes the neighbours too)
            var check = new List<P2Element.Point>(P2Element.Tet11);
            check.Add(new(0, 1, 0, 0, 0)); check.Add(new(0, 0, 1, 0, 0)); check.Add(new(0, 0, 0, 1, 0)); check.Add(new(0, 0, 0, 0, 1));
            foreach (var (i, j) in P2Element.TetEdges)
            {
                var l = new double[4]; l[i] = l[j] = 0.5;
                check.Add(new(0, l[0], l[1], l[2], l[3]));
            }
            var px = new double[10]; var py = new double[10]; var pz = new double[10];
            var n = new double[10]; var dxi = new double[10]; var deta = new double[10]; var dzeta = new double[10];
            var gx = new double[10]; var gy = new double[10]; var gz = new double[10];
            var bent = new bool[ne];
            for (int e = 0; e < ne; e++)
            {
                int a = ends[2 * e], b = ends[2 * e + 1];
                bent[e] = x[e] != 0.5 * (mesh.X[a] + mesh.X[b]) || y[e] != 0.5 * (mesh.Y[a] + mesh.Y[b]) || z[e] != 0.5 * (mesh.Z[a] + mesh.Z[b]);
            }
            for (bool changed = true; changed;)
            {
                changed = false;
                for (int t = 0; t < nt; t++)
                {
                    bool any = false;
                    for (int k = 0; k < 6; k++) any |= bent[tetEdges[t * 6 + k]];
                    if (!any) continue;
                    for (int i = 0; i < 4; i++) { int v = tets[t * 4 + i]; px[i] = mesh.X[v]; py[i] = mesh.Y[v]; pz[i] = mesh.Z[v]; }
                    for (int k = 0; k < 6; k++) { int e = tetEdges[t * 6 + k]; px[4 + k] = x[e]; py[4 + k] = y[e]; pz[4 + k] = z[e]; }
                    double affine = Geometry.Volume6(px[0], py[0], pz[0], px[1], py[1], pz[1], px[2], py[2], pz[2], px[3], py[3], pz[3]);
                    bool ok = true;
                    foreach (var q in check)
                    {
                        P2Element.TetShape(q.L0, q.L1, q.L2, q.L3, n, dxi, deta, dzeta);
                        if (!(P2Element.TetMap(px, py, pz, dxi, deta, dzeta, gx, gy, gz) > MinJacobian * affine)) { ok = false; break; }
                    }
                    if (ok) continue;
                    for (int k = 0; k < 6; k++)
                    {
                        int e = tetEdges[t * 6 + k];
                        if (!bent[e]) continue;
                        int a = ends[2 * e], b = ends[2 * e + 1];
                        x[e] = 0.5 * (mesh.X[a] + mesh.X[b]); y[e] = 0.5 * (mesh.Y[a] + mesh.Y[b]); z[e] = 0.5 * (mesh.Z[a] + mesh.Z[b]);
                        bent[e] = false;
                        straightened++;
                        changed = true;
                    }
                }
            }
        }
        return new EdgeSpace { Count = ne, Ends = [.. ends], TetEdges = tetEdges, FaceEdges = faceEdges, X = x, Y = y, Z = z, Curved = moved - straightened, Straightened = straightened };
    }
}

/// <summary>Hashing for edge keys ((long)a &lt;&lt; 32 | b): the default long hash a ^ b collides massively for them.</summary>
internal sealed class EdgeKeyComparer : IEqualityComparer<long>
{
    public static readonly EdgeKeyComparer Instance = new();
    public bool Equals(long a, long b) => a == b;
    public int GetHashCode(long key) => (int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> 32);
}
