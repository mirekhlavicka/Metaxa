using Metaxa.Meshing.Expressions;

namespace Metaxa.Meshing;

// Adaptation of a finished mesh to a given function g(x, y, z): see AdaptSettings. The interpolation error of every
// tetrahedron is measured at its centroid (and optionally its 6 edge midpoints); marked tetrahedra get their longest
// edge split with the curvature refinement's bisection (longest-edge propagation, new boundary vertices projected onto
// the exact surfaces), then the quality stage works around the new vertices. Collapses are off while adapting: they
// would remove the vertices just added.
public static partial class TetMesher
{
    /// <summary>
    /// Refines a mesh made by <see cref="BuildAsync"/> (or by an earlier refinement or adaptation) where the function in
    /// <paramref name="adapt"/> is not well approximated by linear interpolation (see <see cref="AdaptSettings"/>).
    /// Returns a new mesh; the given one is not changed.
    /// </summary>
    public static async Task<TetMesh> AdaptAsync(TetMesh mesh, AdaptSettings adapt, MeshProgress? progress = null, CancellationToken ct = default)
    {
        adapt.Validate();
        var s = mesh.Settings;
        var g = CompileFunction(adapt.Function, s);
        var domain = string.IsNullOrWhiteSpace(s.Constraints) ? null : DomainExpression.Parse(s.Constraints, s.Meshes);
        var builder = new Builder(domain, s, progress, ct);
        return await builder.AdaptAsync(mesh, adapt, g);
    }

    /// <summary>
    /// How well linear interpolation on the mesh approximates the function: its range, the largest error relative to it,
    /// and how many tetrahedra an adaptation round would refine now. Does not change the mesh.
    /// </summary>
    public static async Task<AdaptReport> MeasureAdaptationAsync(TetMesh mesh, AdaptSettings adapt, MeshProgress? progress = null, CancellationToken ct = default)
    {
        adapt.Validate();
        var s = mesh.Settings;
        var g = CompileFunction(adapt.Function, s);
        var builder = new Builder(null, s, progress, ct);
        var err = new double[mesh.TetrahedronCount];
        var (min, max, undefined) = await builder.InterpolationErrorAsync(mesh.X, mesh.Y, mesh.Z, mesh.Tetrahedra, g, adapt.Midpoints, err, "Measuring the error");
        double range = max - min, minEdge = adapt.MinEdgeFraction * builder.CellSize, worst = 0;
        int marked = 0;
        for (int t = 0; t < err.Length; t++)
        {
            if (double.IsNaN(err[t])) continue;
            worst = Math.Max(worst, err[t]);
            if (err[t] > adapt.Tolerance * range && Builder.LongestEdge(mesh.X, mesh.Y, mesh.Z, mesh.Tetrahedra, t).Length > minEdge) marked++;
        }
        for (int t = 0; t < err.Length; t++) err[t] = range > 0 ? err[t] / range : double.IsNaN(err[t]) ? double.NaN : 0;
        return new AdaptReport(undefined == err.Length ? double.NaN : min, undefined == err.Length ? double.NaN : max,
            range > 0 ? worst / range : 0, marked, err.Length, undefined, err);
    }

    /// <summary>The function at every vertex of the mesh (NaN where it is undefined).</summary>
    public static double[] EvaluateFunction(TetMesh mesh, string formula)
    {
        var g = CompileFunction(formula, mesh.Settings);
        var values = new double[mesh.VertexCount];
        for (int v = 0; v < values.Length; v++) values[v] = g(mesh.X[v], mesh.Y[v], mesh.Z[v]);
        return values;
    }

    /// <summary>Compiles g with the domain's meshes; a bad formula becomes an <see cref="ArgumentException"/>.</summary>
    private static Function3 CompileFunction(string formula, MeshSettings s)
    {
        if (string.IsNullOrWhiteSpace(formula)) throw new ArgumentException("Enter the function g(x, y, z).");
        try
        {
            return ExpressionCompiler.Compile(formula, s.Meshes);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException($"The function g: {ex.Message}");
        }
    }

    private sealed partial class Builder
    {
        public double CellSize => _h;

        /// <summary>The longest edge of tetrahedron t: its ends and length.</summary>
        public static (int A, int C, double Length) LongestEdge(double[] x, double[] y, double[] z, int[] tets, int t)
        {
            int bestA = -1, bestC = -1;
            double best = -1;
            for (int e = 0; e < 6; e++)
            {
                int a = tets[t * 4 + EdgeA[e]], c = tets[t * 4 + EdgeB[e]];
                double dx = x[c] - x[a], dy = y[c] - y[a], dz = z[c] - z[a];
                double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (len > best) { best = len; bestA = a; bestC = c; }
            }
            return (bestA, bestC, best);
        }


        public async Task<TetMesh> AdaptAsync(TetMesh mesh, AdaptSettings a, Function3 g)
        {
            var fixedVertex = new bool[mesh.VertexCount];
            for (int f = 0; f < mesh.FaceSurface.Length; f++)
                if (mesh.FaceSurface[f] < 0)
                    for (int i = 0; i < 3; i++) fixedVertex[mesh.BoundaryFaces[f * 3 + i]] = true;

            var stage = new QualityStage(this, (double[])mesh.X.Clone(), (double[])mesh.Y.Clone(), (double[])mesh.Z.Clone(),
                (ulong[])mesh.VertexFlags.Clone(), fixedVertex, (int[])mesh.Tetrahedra.Clone());
            await stage.AdaptAsync(a, g);
            return await ToMeshAsync(mesh, stage, null);
        }

        /// <summary>
        /// The interpolation error of every tetrahedron into <paramref name="err"/>: |g(centroid) − mean of the vertex values|,
        /// and with <paramref name="midpoints"/> the largest |g(m) − (g(a) + g(b)) / 2| of its edges too (midpoint values
        /// computed once per edge); NaN where g is undefined at one of these points. Returns the range of g over all points
        /// evaluated and the number of tetrahedra with NaN.
        /// </summary>
        public async Task<(double Min, double Max, int Undefined)> InterpolationErrorAsync(double[] x, double[] y, double[] z, int[] tets,
            Function3 g, bool midpoints, double[] err, string phase)
        {
            int nv = x.Length, nt = tets.Length / 4, undefined = 0;
            double min = double.PositiveInfinity, max = double.NegativeInfinity;
            void See(double v)
            {
                if (v < min) min = v;
                if (v > max) max = v;
            }
            var gv = new double[nv];
            for (int v = 0; v < nv; v++)
            {
                gv[v] = g(x[v], y[v], z[v]);
                if (double.IsFinite(gv[v])) See(gv[v]);
            }
            var mid = midpoints ? new Dictionary<long, double>(nt, PairKey.Comparer) : null;
            for (int t = 0; t < nt; t++)
            {
                if ((t & 16383) == 0) await ReportAsync(phase, (double)t / nt);
                int a = tets[t * 4], b = tets[t * 4 + 1], c = tets[t * 4 + 2], d = tets[t * 4 + 3];
                double mean = 0.25 * (gv[a] + gv[b] + gv[c] + gv[d]);
                double gc = g(0.25 * (x[a] + x[b] + x[c] + x[d]), 0.25 * (y[a] + y[b] + y[c] + y[d]), 0.25 * (z[a] + z[b] + z[c] + z[d]));
                if (!double.IsFinite(mean) || !double.IsFinite(gc)) { err[t] = double.NaN; undefined++; continue; }
                See(gc);
                double e = Math.Abs(gc - mean);
                if (mid is not null)
                {
                    for (int k = 0; k < 6; k++)
                    {
                        int p = tets[t * 4 + EdgeA[k]], q = tets[t * 4 + EdgeB[k]];
                        long key = PairKey.Edge(p, q);
                        if (!mid.TryGetValue(key, out double gm))
                        {
                            gm = g(0.5 * (x[p] + x[q]), 0.5 * (y[p] + y[q]), 0.5 * (z[p] + z[q]));
                            mid[key] = gm;
                            if (double.IsFinite(gm)) See(gm);
                        }
                        e = Math.Max(e, Math.Abs(gm - 0.5 * (gv[p] + gv[q])));
                    }
                    if (!double.IsFinite(e)) { err[t] = double.NaN; undefined++; continue; }
                }
                err[t] = e;
            }
            return (min, max, undefined);
        }

        private sealed partial class QualityStage
        {
            /// <summary>Set during adaptation: collapses are off (they would remove the new vertices).</summary>
            private bool _adapting;

            /// <summary>New boundary vertices go onto the exact surfaces; off: they stay at the edge midpoint, fixed.</summary>
            private bool _projectNew = true;

            public async Task AdaptAsync(AdaptSettings a, Function3 g)
            {
                _adapting = true;
                _projectNew = a.ProjectBoundary;
                // the boundary approximation stays protected during the quality stage as in a refinement (default tolerance)
                _refine = new RefineSettings { MinEdgeFraction = a.MinEdgeFraction };
                _minEdge = a.MinEdgeFraction * b._h;
                try
                {
                    for (int round = 0; round < a.Rounds; round++)
                    {
                        string phase = $"Adaptation (round {round + 1})";
                        var marked = await MarkForFunctionAsync(a, g, phase);
                        if (marked.Count == 0 || x.Length >= a.MaxVertices) break;

                        int start = x.Length;
                        InitDynamic();
                        _nvUsed = start;
                        for (int i = 0; i < marked.Count && _nvUsed < a.MaxVertices; i++)
                        {
                            if ((i & 255) == 0) await b.ReportAsync(phase, (double)i / marked.Count);
                            var (p, q) = marked[i];
                            if (EdgeExists(p, q)) RefineEdge(p, q, 0);
                        }
                        if (!await ImproveAfterSplitsAsync(start)) break;
                    }
                }
                finally
                {
                    _refine = null;
                    _adapting = false;
                    _projectNew = true;
                }
            }

            /// <summary>
            /// The longest edges of the tetrahedra whose interpolation error is above the tolerance (and whose longest edge
            /// is above the smallest), each edge once, the largest error first (ties by edge key, so the order is fixed).
            /// </summary>
            private async Task<List<(int A, int C)>> MarkForFunctionAsync(AdaptSettings a, Function3 g, string phase)
            {
                int nt = _tets.Length / 4;
                var err = new double[nt];
                var (min, max, _) = await b.InterpolationErrorAsync(x, y, z, _tets, g, a.Midpoints, err, phase);
                double limit = a.Tolerance * (max - min);
                var edges = new Dictionary<long, double>(PairKey.Comparer);
                if (!(limit > 0)) return [];
                for (int t = 0; t < nt; t++)
                {
                    if (!(err[t] > limit)) continue;
                    var (p, q, len) = LongestEdge(x, y, z, _tets, t);
                    if (len <= _minEdge) continue;
                    long key = PairKey.Edge(p, q);
                    if (!edges.TryGetValue(key, out double e) || err[t] > e) edges[key] = err[t];
                }
                var list = edges.ToList();
                list.Sort((u, v) => u.Value != v.Value ? v.Value.CompareTo(u.Value) : u.Key.CompareTo(v.Key));
                return list.ConvertAll(kv => EdgeEnds(kv.Key));
            }
        }
    }
}
