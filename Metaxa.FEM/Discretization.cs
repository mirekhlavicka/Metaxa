using System.Numerics;
using Metaxa.Meshing;
using Metaxa.Meshing.Expressions;
using Metaxa.Meshing.Sdf;

namespace Metaxa.FEM;

/// <summary>
/// The boundary conditions of a problem on a mesh, by surface id: kind, compiled value and α. With a clock the values may
/// use t (<see cref="UsesTime"/> tells which do); without one t is an error.
/// </summary>
internal sealed class BoundaryData
{
    private readonly TetMesh _mesh;

    public BoundaryKind[] Kind { get; } = new BoundaryKind[64];
    public Function3?[] Value { get; } = new Function3?[64];
    public double[] Alpha { get; } = new double[64];
    public bool[] UsesTime { get; } = new bool[64];

    /// <summary>Surface labels named in the conditions that the mesh does not have.</summary>
    public List<string> Unmatched { get; } = [];

    /// <summary>The surfaces with a Dirichlet condition, a bit each (as <see cref="TetMesh.VertexFlags"/>).</summary>
    public ulong DirichletMask { get; }

    /// <summary>A boundary face lies on a surface with a Robin condition.</summary>
    public bool HasRobin { get; }

    public BoundaryData(TetMesh mesh, IReadOnlyList<BoundaryCondition> conditions, FormulaClock? clock = null)
    {
        _mesh = mesh;
        foreach (var bc in conditions)
        {
            if (bc.Kind == BoundaryKind.Robin && !(bc.Alpha >= 0 && double.IsFinite(bc.Alpha)))
                throw new ArgumentException($"Surface {bc.Surface}: α must be a number ≥ 0.");
            var g = Compile(bc.Value, $"Surface {bc.Surface}", mesh.Settings.Meshes, clock);
            string key = PoissonSolver.Normalize(bc.Surface);
            bool found = false;
            for (int s = 0; s < 64; s++)
            {
                if (mesh.SurfaceLabels[s] is not { } label || PoissonSolver.Normalize(label) != key) continue;
                Kind[s] = bc.Kind; Value[s] = g.F; Alpha[s] = bc.Alpha; UsesTime[s] = g.UsesTime;
                found = true;
            }
            if (!found) Unmatched.Add(bc.Surface);
        }
        for (int s = 0; s < 64; s++) if (Kind[s] == BoundaryKind.Dirichlet && Value[s] != null) DirichletMask |= 1UL << s;
        for (int fi = 0; fi < mesh.BoundaryFaceCount && !HasRobin; fi++)
        {
            int s = mesh.FaceSurface[fi];
            HasRobin = s >= 0 && Kind[s] == BoundaryKind.Robin && Value[s] != null;
        }
    }

    /// <summary>The value of the surface's condition at a point (at the clock's time).</summary>
    public double ValueAt(int s, double x, double y, double z)
    {
        double r = Value[s]!(x, y, z);
        if (!double.IsFinite(r)) throw new ArgumentException($"Surface {_mesh.SurfaceLabels[s]}: the value is not a number at ({x:G4}, {y:G4}, {z:G4}).");
        return r;
    }

    /// <summary>Compiles a formula of the problem; errors are <see cref="ArgumentException"/>s that begin with <paramref name="what"/>.</summary>
    public static TimeFunction Compile(string formula, string what, IReadOnlyDictionary<string, TriangleMeshDistance>? meshes, FormulaClock? clock = null)
    {
        if (string.IsNullOrWhiteSpace(formula)) throw new ArgumentException($"{what}: enter a formula.");
        try
        {
            return clock is null ? new TimeFunction(ExpressionCompiler.Compile(formula, meshes), false)
                : ExpressionCompiler.CompileInTime(formula, clock, meshes);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException($"{what}: {ex.Message}");
        }
    }
}

/// <summary>
/// The finite element space on a mesh and its integrals, shared by the solvers: nodes (the vertices, for P2 also the edge
/// midpoints), Dirichlet nodes, stiffness and mass matrix, load vector, boundary terms. The rules are described in
/// <see cref="PoissonSolver"/>.
/// </summary>
internal sealed class Discretization
{
    public TetMesh Mesh { get; }
    public bool P2 { get; }

    /// <summary>P2: the edge nodes, numbered after the vertices.</summary>
    public EdgeSpace? Space { get; }
    public int NodeCount { get; }

    /// <summary>Σ |contributions| to the load vectors so far (∫|f| + ∫|g|), the scale for the compatibility of pure Neumann data.</summary>
    public double LoadMagnitude { get; private set; }

    private readonly int _perTet;
    private SparseMatrix? _pattern;

    public Discretization(TetMesh mesh, Elements elements)
    {
        Mesh = mesh;
        P2 = elements != Elements.P1;
        Space = P2 ? EdgeSpace.Build(mesh, elements == Elements.P2Curved) : null;
        NodeCount = mesh.VertexCount + (Space?.Count ?? 0);
        _perTet = P2 ? 10 : 4;
    }

    public double NodeX(int i) => i < Mesh.VertexCount ? Mesh.X[i] : Space!.X[i - Mesh.VertexCount];
    public double NodeY(int i) => i < Mesh.VertexCount ? Mesh.Y[i] : Space!.Y[i - Mesh.VertexCount];
    public double NodeZ(int i) => i < Mesh.VertexCount ? Mesh.Z[i] : Space!.Z[i - Mesh.VertexCount];

    /// <summary>The node ids of tetrahedron t: 4 vertices, for P2 also its 6 edges.</summary>
    private void Nodes(int t, int[] into)
    {
        for (int i = 0; i < 4; i++) into[i] = Mesh.Tetrahedra[t * 4 + i];
        if (P2) for (int c = 0; c < 6; c++) into[4 + c] = Mesh.VertexCount + Space!.TetEdges[t * 6 + c];
    }

    /// <summary>A zero matrix over all nodes; all of them share one pattern.</summary>
    public SparseMatrix NewMatrix()
    {
        _pattern ??= BuildPattern();
        return new SparseMatrix(NodeCount, _pattern.RowStart, _pattern.Columns);
    }

    private SparseMatrix BuildPattern()
    {
        int nt = Mesh.TetrahedronCount;
        var tetNodes = new int[_perTet];
        var pairs = new List<long>(nt * _perTet * (_perTet - 1) / 2);
        for (int t = 0; t < nt; t++)
        {
            Nodes(t, tetNodes);
            for (int i = 0; i < _perTet; i++)
                for (int j = i + 1; j < _perTet; j++)
                {
                    int a = tetNodes[i], b = tetNodes[j];
                    if (a > b) (a, b) = (b, a);
                    pairs.Add(((long)a << 32) | (uint)b);
                }
        }
        return SparseMatrix.FromEdges(NodeCount, pairs);     // duplicates are removed
    }

    /// <summary>
    /// The surface whose Dirichlet value each node takes, or −1: for a vertex the lowest-numbered Dirichlet surface in its
    /// flags, for a P2 edge node that of the Dirichlet boundary faces at the edge.
    /// </summary>
    public int[] DirichletSurfaces(BoundaryData data)
    {
        int nv = Mesh.VertexCount;
        var surface = new int[NodeCount];
        Array.Fill(surface, -1);
        if (data.DirichletMask == 0) return surface;
        for (int v = 0; v < nv; v++)
        {
            ulong d = Mesh.VertexFlags[v] & data.DirichletMask;
            if (d != 0) surface[v] = BitOperations.TrailingZeroCount(d);
        }
        if (Space is null) return surface;
        for (int fi = 0; fi < Mesh.BoundaryFaceCount; fi++)
        {
            int s = Mesh.FaceSurface[fi];
            if (s < 0 || (data.DirichletMask & (1UL << s)) == 0) continue;
            for (int c = 0; c < 3; c++)
            {
                ref int at = ref surface[nv + Space.FaceEdges[fi * 3 + c]];
                if (at < 0 || s < at) at = s;
            }
        }
        return surface;
    }

    /// <summary>
    /// Adds the integrals over the tetrahedra to those of the outputs that are given: stiffness ∫k ∇φi·∇φj, mass ∫φi φj,
    /// load ∫f φi and integrals ∫φi.
    /// </summary>
    public async Task AssembleVolumeAsync(double k, SparseMatrix? stiffness, SparseMatrix? mass, double[]? load, Function3? f, double[]? integrals,
        MeshProgress? progress = null, CancellationToken ct = default)
    {
        var tets = Mesh.Tetrahedra;
        int nt = Mesh.TetrahedronCount;
        var tetNodes = new int[_perTet];
        if (!P2)
        {
            var gx = new double[4]; var gy = new double[4]; var gz = new double[4];
            const double qa = 0.5854101966249685, qb = 0.1381966011250105;
            for (int t4 = 0; t4 < tets.Length; t4 += 4)
            {
                int p0 = tets[t4], p1 = tets[t4 + 1], p2v = tets[t4 + 2], p3 = tets[t4 + 3];
                double x0 = Mesh.X[p0], y0 = Mesh.Y[p0], z0 = Mesh.Z[p0];
                double e1x = Mesh.X[p1] - x0, e1y = Mesh.Y[p1] - y0, e1z = Mesh.Z[p1] - z0;
                double e2x = Mesh.X[p2v] - x0, e2y = Mesh.Y[p2v] - y0, e2z = Mesh.Z[p2v] - z0;
                double e3x = Mesh.X[p3] - x0, e3y = Mesh.Y[p3] - y0, e3z = Mesh.Z[p3] - z0;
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
                    if (integrals is not null) integrals[tets[t4 + i]] += vol / 4;
                    for (int j = 0; j < 4; j++)
                    {
                        stiffness?.Add(tets[t4 + i], tets[t4 + j], k * vol * (gx[i] * gx[j] + gy[i] * gy[j] + gz[i] * gz[j]));
                        mass?.Add(tets[t4 + i], tets[t4 + j], i == j ? vol / 10 : vol / 20);
                    }
                }

                // load: 4 points, point q has barycentric qa at vertex q and qb at the others
                for (int q = 0; q < 4 && load is not null; q++)
                {
                    double px = x0 + qb * (e1x + e2x + e3x), py = y0 + qb * (e1y + e2y + e3y), pz = z0 + qb * (e1z + e2z + e3z);
                    double w = qa - qb;
                    if (q == 1) { px += w * e1x; py += w * e1y; pz += w * e1z; }
                    else if (q == 2) { px += w * e2x; py += w * e2y; pz += w * e2z; }
                    else if (q == 3) { px += w * e3x; py += w * e3y; pz += w * e3z; }
                    double fv = SourceAt(px, py, pz);
                    double wf = vol / 4 * fv;
                    LoadMagnitude += Math.Abs(wf);
                    for (int i = 0; i < 4; i++) load[tets[t4 + i]] += wf * (i == q ? qa : qb);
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
            var ke = new double[100]; var me = new double[100]; var fe = new double[10];
            int inverted = 0;
            var rule = P2Element.Tet11;
            for (int t = 0; t < nt; t++)
            {
                Nodes(t, tetNodes);
                for (int i = 0; i < 10; i++) { px[i] = NodeX(tetNodes[i]); py[i] = NodeY(tetNodes[i]); pz[i] = NodeZ(tetNodes[i]); }
                Array.Clear(ke); Array.Clear(me); Array.Clear(fe);
                bool bad = false;
                foreach (var q in rule)
                {
                    P2Element.TetShape(q.L0, q.L1, q.L2, q.L3, sn, dxi, deta, dzeta);
                    double det = P2Element.TetMap(px, py, pz, dxi, deta, dzeta, gx, gy, gz);
                    if (!(det > 0)) bad = true;
                    double w = q.W * det / 6;
                    double x = 0, y = 0, z = 0;
                    for (int i = 0; i < 10; i++) { x += sn[i] * px[i]; y += sn[i] * py[i]; z += sn[i] * pz[i]; }
                    double wf = load is null ? 0 : w * SourceAt(x, y, z);
                    LoadMagnitude += Math.Abs(wf);
                    for (int i = 0; i < 10; i++)
                    {
                        fe[i] += wf * sn[i];
                        if (integrals is not null) integrals[tetNodes[i]] += w * sn[i];
                        double wk = w * k;
                        if (stiffness is not null)
                            for (int j = i; j < 10; j++) ke[i * 10 + j] += wk * (gx[i] * gx[j] + gy[i] * gy[j] + gz[i] * gz[j]);
                        if (mass is not null)
                            for (int j = i; j < 10; j++) me[i * 10 + j] += w * sn[i] * sn[j];
                    }
                }
                if (bad) inverted++;
                for (int i = 0; i < 10; i++)
                {
                    if (load is not null) load[tetNodes[i]] += fe[i];
                    for (int j = i; j < 10; j++)
                    {
                        stiffness?.Add(tetNodes[i], tetNodes[j], ke[i * 10 + j]);
                        mass?.Add(tetNodes[i], tetNodes[j], me[i * 10 + j]);
                        if (j == i) continue;
                        stiffness?.Add(tetNodes[j], tetNodes[i], ke[i * 10 + j]);
                        mass?.Add(tetNodes[j], tetNodes[i], me[i * 10 + j]);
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
            double r = f!(x, y, z);
            if (!double.IsFinite(r)) throw new ArgumentException($"The right side f is not a number at ({x:G4}, {y:G4}, {z:G4}).");
            return r;
        }
    }

    /// <summary>
    /// Adds the boundary terms of the Neumann and Robin surfaces: ∫g φi to the load, α∫φi φj (Robin) to the matrix if one is
    /// given (without it only the load, e.g. of data that changed in time). With <paramref name="loadOf"/> the load is added
    /// for those surfaces only.
    /// </summary>
    public void AddBoundary(BoundaryData data, SparseMatrix? matrix, double[] load, bool[]? loadOf = null)
    {
        int nv = Mesh.VertexCount;
        var faces = Mesh.BoundaryFaces;
        var fn = new int[P2 ? 6 : 3];
        var tpx = new double[6]; var tpy = new double[6]; var tpz = new double[6];
        var tn = new double[6]; var tds = new double[6]; var tdt = new double[6];
        for (int fi = 0; fi < Mesh.BoundaryFaceCount; fi++)
        {
            int s = Mesh.FaceSurface[fi];
            if (s < 0 || data.Value[s] is null || data.Kind[s] == BoundaryKind.Dirichlet) continue;
            int a = faces[fi * 3], b = faces[fi * 3 + 1], c = faces[fi * 3 + 2];
            double robin = matrix is not null && data.Kind[s] == BoundaryKind.Robin ? data.Alpha[s] : 0;
            bool withLoad = loadOf is null || loadOf[s];
            if (!withLoad && robin == 0) continue;
            if (!P2)
            {
                double abx = Mesh.X[b] - Mesh.X[a], aby = Mesh.Y[b] - Mesh.Y[a], abz = Mesh.Z[b] - Mesh.Z[a];
                double acx = Mesh.X[c] - Mesh.X[a], acy = Mesh.Y[c] - Mesh.Y[a], acz = Mesh.Z[c] - Mesh.Z[a];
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
                        qx += l * Mesh.X[fn[i]]; qy += l * Mesh.Y[fn[i]]; qz += l * Mesh.Z[fn[i]];
                    }
                    double wg = !withLoad ? 0 : area / 3 * data.ValueAt(s, qx, qy, qz);
                    LoadMagnitude += Math.Abs(wg);
                    for (int i = 0; i < 3; i++) load[fn[i]] += wg * (i == q ? 2.0 / 3 : 1.0 / 6);
                }
                if (robin > 0)
                {
                    double m = robin * area / 12;
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                            matrix!.Add(fn[i], fn[j], i == j ? 2 * m : m);
                }
            }
            else
            {
                fn[0] = a; fn[1] = b; fn[2] = c;
                for (int kk = 0; kk < 3; kk++) fn[3 + kk] = nv + Space!.FaceEdges[fi * 3 + kk];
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
                    double wg = !withLoad ? 0 : w * data.ValueAt(s, x, y, z);
                    LoadMagnitude += Math.Abs(wg);
                    for (int i = 0; i < 6; i++)
                    {
                        load[fn[i]] += wg * tn[i];
                        if (robin > 0)
                            for (int j = 0; j < 6; j++) matrix!.Add(fn[i], fn[j], robin * w * tn[i] * tn[j]);
                    }
                }
            }
        }
    }
}

/// <summary>
/// The unknowns of a problem: the nodes without a prescribed value, renumbered (reverse Cuthill–McKee), and the reduction
/// of matrices and right sides over all nodes to them.
/// </summary>
internal sealed class Unknowns
{
    private readonly SparseMatrix _pattern;

    public int Count { get; }
    public long NonZeros => _pattern.NonZeros;

    /// <summary>The unknown of each node, or −1 if its value is prescribed; and the node of each unknown.</summary>
    public int[] Of { get; }
    public int[] Node { get; }

    /// <param name="full">A matrix over all nodes (only its pattern is used).</param>
    public Unknowns(SparseMatrix full, bool[] prescribed, bool reorder)
    {
        int nn = full.N;
        var dof = Of = new int[nn];
        int n = 0;
        for (int i = 0; i < nn; i++) dof[i] = prescribed[i] ? -1 : n++;
        Count = n;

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
        if (reorder && n > 0)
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
        }
        _pattern = pattern;
        Node = new int[n];
        for (int i = 0; i < nn; i++) if (dof[i] >= 0) Node[dof[i]] = i;
    }

    /// <summary>The rows and columns of the unknowns.</summary>
    public SparseMatrix Reduce(SparseMatrix full)
    {
        var a = new SparseMatrix(Count, _pattern.RowStart, _pattern.Columns);
        for (int i = 0; i < Of.Length; i++)
        {
            int r = Of[i];
            if (r < 0) continue;
            for (int p = full.RowStart[i]; p < full.RowStart[i + 1]; p++)
            {
                int c = Of[full.Columns[p]];
                if (c >= 0) a.Add(r, c, full.Values[p]);
            }
        }
        return a;
    }

    /// <summary>b = the unknowns' part of rhs − A u with the prescribed values in u (the other values of u are ignored).</summary>
    public void RightSide(SparseMatrix full, double[] rhs, double[] u, double[] b)
    {
        for (int r = 0; r < Count; r++)
        {
            int i = Node[r];
            double bi = rhs[i];
            for (int p = full.RowStart[i]; p < full.RowStart[i + 1]; p++)
            {
                int w = full.Columns[p];
                if (Of[w] < 0) bi -= full.Values[p] * u[w];
            }
            b[r] = bi;
        }
    }

    /// <summary>b = the unknowns' part of A u with only the prescribed values in u.</summary>
    public void Prescribed(SparseMatrix full, double[] u, double[] b)
    {
        for (int r = 0; r < Count; r++)
        {
            int i = Node[r];
            double s = 0;
            for (int p = full.RowStart[i]; p < full.RowStart[i + 1]; p++)
            {
                int w = full.Columns[p];
                if (Of[w] < 0) s += full.Values[p] * u[w];
            }
            b[r] = s;
        }
    }
}
