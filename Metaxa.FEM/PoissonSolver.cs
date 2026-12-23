using System.Diagnostics;
using System.Numerics;
using Metaxa.Meshing;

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
        var f = BoundaryData.Compile(problem.Source, "The right side f", mesh.Settings.Meshes).F;
        var data = new BoundaryData(mesh, problem.Conditions);
        var fem = new Discretization(mesh, settings.Elements);
        var space = fem.Space;
        int nn = fem.NodeCount;

        // ---- Dirichlet values
        var u = new double[nn];
        var isDirichlet = new bool[nn];
        var dirichletSurface = fem.DirichletSurfaces(data);
        bool anyDirichlet = false;
        for (int i = 0; i < nn; i++)
        {
            if (dirichletSurface[i] < 0) continue;
            u[i] = data.ValueAt(dirichletSurface[i], fem.NodeX(i), fem.NodeY(i), fem.NodeZ(i));
            isDirichlet[i] = true;
            anyDirichlet = true;
        }
        bool pureNeumann = !anyDirichlet && !data.HasRobin;

        // ---- matrix and right side over all nodes (so the pure Neumann right side can be formed before the pin)
        var full = fem.NewMatrix();
        var rhs = new double[nn];
        var mass = new double[nn];        // ∫ φ_i, for the mean of u
        await fem.AssembleVolumeAsync(problem.Conductivity, full, null, rhs, f, mass, progress, ct);
        fem.AddBoundary(data, full, rhs);

        // ---- pure Neumann: compatibility, and the pinned node
        double mismatch = 0;
        int pinned = -1;
        if (pureNeumann)
        {
            double sum = 0;
            for (int i = 0; i < nn; i++) sum += rhs[i];
            mismatch = fem.LoadMagnitude > 0 ? sum / fem.LoadMagnitude : 0;
            double mean = sum / nn;
            for (int i = 0; i < nn; i++) rhs[i] -= mean;
            if (nn > 0) { pinned = nn - 1; isDirichlet[pinned] = true; u[pinned] = 0; }
        }

        // ---- the reduced system over the unknowns
        var unknowns = new Unknowns(full, isDirichlet, settings.Reorder);
        int n = unknowns.Count;
        var a2 = unknowns.Reduce(full);
        var b2 = new double[n];
        unknowns.RightSide(full, rhs, u, b2);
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
        for (int i = 0; i < n; i++) u[unknowns.Node[i]] = x2[i];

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
            EdgeU = fem.P2 ? u[nv..] : [],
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
            UnmatchedSurfaces = data.Unmatched,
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
