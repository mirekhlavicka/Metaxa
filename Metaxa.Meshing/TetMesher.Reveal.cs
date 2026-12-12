using System.Diagnostics;

namespace Metaxa.Meshing;

public static partial class TetMesher
{
    private sealed partial class Builder
    {
        // ------------------------------------------------------------------ revealing small features (a priori)
        //
        // A surface smaller than a cell can lie inside a background tetrahedron with all 4 vertices on one side of it
        // (a small ball, a plate thinner than a cell): the cut never sees it. With MeshSettings.RevealSmallFeatures such
        // tetrahedra are found before pruning and refined by bisection of the longest edge.
        //  - Candidate: a leaf has the same sign at the vertices, the answer of the tree would depend on it if it were
        //    undecided there (DomainExpression.Classify with that leaf set to 0), and the estimated distance |g| / |∇g|
        //    of a vertex from the surface is below the longest edge.
        //    For a signed distance function the estimate is the distance itself, so nothing is missed; for other
        //    functions it is a first-order estimate (too small for g = d² - r², which only makes more candidates).
        //  - Confirmed: a point of the tetrahedron with the opposite sign, found by Newton steps toward the zero from
        //    the vertex nearest the surface, kept inside the tetrahedron and going a little beyond the predicted zero.
        //    Near an ordinary visible surface the predicted zero lies outside the tetrahedron, which costs no evaluation
        //    (vertex gradients are kept), so the many candidates around every surface cost little.
        //  - A feature already seen but with too few vertices (UnresolvedVertices) is refined further; this uses the
        //    stored leaf values only.
        //  Everything is designed to evaluate a leaf as rarely as possible and to remember what was evaluated: a leaf
        //  may become expensive (a signed distance to a mesh). New vertices get all leaves once, which the cut needs.

        private int _revealCandidates, _revealConfirmed, _revealSplits;
        private long _revealEvaluations;        // leaf evaluations made by revealing (a gradient counts 3)
        private double _revealMilliseconds;

        /// <summary>A vertex closer to the surface than this × the longest edge makes the tetrahedron a candidate.</summary>
        private const double RevealReach = 1.0;

        /// <summary>
        /// The Newton steps go this much further: from outside a convex g (g = d² − r²) plain Newton steps approach the
        /// zero without crossing it, and a point beyond the surface is what is looked for.
        /// </summary>
        private const double RevealOvershoot = 1.5;

        /// <summary>A feature is resolved when one of its vertices has the roots on its edges at least this far (edge fraction).</summary>
        private const double RevealResolve = 0.5;

        /// <summary>Newton steps of the confirmation.</summary>
        private const int RevealSteps = 4;

        /// <summary>
        /// Leaves that are signed distance functions (|∇g| = 1: sdf of a mesh plus a constant): their value is the
        /// distance, which needs no gradient, and an expensive leaf is evaluated only where a surface may hide. Null
        /// when there are none.
        /// </summary>
        private readonly bool[]? _distanceLeaf;

        /// <summary>Estimated distance of each vertex from each leaf's surface (NaN = not computed yet) and the gradient there.</summary>
        private double[][] _revealDistance = [];
        private double[][] _revealSlope = [];

        /// <summary>
        /// Before a gradient is computed: a vertex whose value, divided by the steepest slope of the stored values
        /// along its edges, puts the surface more than this × the longest edge away is not looked at. A filter that
        /// costs no evaluation; the slope between samples can be smaller than the true gradient, hence the margin.
        /// </summary>
        private const double RevealPrefilter = 2.0;
        private (double X, double Y, double Z)[][] _revealGradient = [];

        private async Task RevealAsync()
        {
            var clock = Stopwatch.StartNew();
            const string phase = "Revealing small features";
            await ReportAsync(phase, 0);
            // edges at or below this length are not split: the background edges halved RevealHalvings times
            double limit2 = Math.Pow(_h / (1 << _s.RevealHalvings) * (1 + 1e-6), 2);
            _revealQuantum = _h * _h * 1e-9;
            RevealCaches();

            // the dynamic mesh for the whole phase; every tetrahedron is checked once, new ones as they appear
            int nt = TetCount;
            _rvTets = new GrowList<int>(_tets.Count + 4096);
            _rvAlive = new GrowList<bool>(nt + 1024);
            _rvHead = new int[_x.Length];
            Array.Fill(_rvHead, -1);
            _rvNext = new GrowList<int>(_tets.Count + 4096);
            _rvQueue = new Queue<int>(nt);
            var tets = _tets.Items;
            for (int t = 0; t < nt; t++) RvAdd(tets[t * 4], tets[t * 4 + 1], tets[t * 4 + 2], tets[t * 4 + 3]);

            var state = new sbyte[Math.Max(_leafCount, 1)];       // arrays: they live across the awaits
            var probe = new sbyte[Math.Max(_leafCount, 1)];
            for (int round = 0; ; round++)
            {
                // hidden surfaces (and bending ones): local, a split puts its new tetrahedra into the queue
                int popped = 0;
                while (_rvQueue.TryDequeue(out int t))
                {
                    if ((++popped & 4095) == 0) await ReportAsync(phase, (double)_revealSplits / (_revealSplits + _rvQueue.Count + 1));
                    if (!_rvAlive.Items[t] || LongestEdge2(t) <= limit2) continue;
                    LeafStates(_rvTets.Items, t, state);
                    if (!Marked(t, state, probe)) continue;
                    _revealConfirmed++;
                    var (a, b) = RvLongest(t);
                    RvSplit(a, b, 0);
                }

                // features seen but with too few vertices: a global pass over the components (no evaluation)
                await ReportAsync(phase, 1);
                ulong[] unresolved = UnresolvedVertices();
                int count = _rvAlive.Count, marked = 0;
                for (int t = 0; t < count; t++)
                {
                    if (!_rvAlive.Items[t] || LongestEdge2(t) <= limit2) continue;
                    var it = _rvTets.Items;
                    ulong iso = unresolved[it[t * 4]] | unresolved[it[t * 4 + 1]] | unresolved[it[t * 4 + 2]] | unresolved[it[t * 4 + 3]];
                    if (iso == 0) continue;
                    LeafStates(it, t, state);
                    _domain!.Classify(state.AsSpan(0, _leafCount), out ulong relevantNow);
                    if ((iso & relevantNow) == 0) continue;
                    marked++;
                    var (a, b) = RvLongest(t);
                    RvSplit(a, b, 0);
                }
                _revealConfirmed += marked;
                if (marked == 0) break;
            }

            // back to the plain list, in the order of the dynamic one
            var result = new GrowList<int>(_rvTets.Count);
            for (int t = 0; t < _rvAlive.Count; t++)
                if (_rvAlive.Items[t]) for (int c = 0; c < 4; c++) result.Add(_rvTets.Items[t * 4 + c]);
            _tets = result;
            _rvTets = new();
            _rvAlive = new();
            _rvHead = [];
            _rvNext = new();
            _rvQueue = null;
            _revealDistance = [];
            _revealGradient = [];
            _revealSlope = [];
            _revealMid = [];
            _revealMilliseconds += clock.Elapsed.TotalMilliseconds;
        }

        private void RevealCaches()
        {
            _revealDistance = new double[_leafCount][];
            _revealGradient = new (double, double, double)[_leafCount][];
            _revealSlope = new double[_leafCount][];
            for (int k = 0; k < _leafCount; k++)
            {
                _revealDistance[k] = new double[_x.Length];
                _revealGradient[k] = new (double, double, double)[_x.Length];
                _revealSlope[k] = new double[_x.Length];
                Array.Fill(_revealDistance[k], double.NaN);
                Array.Fill(_revealGradient[k], (double.NaN, 0, 0));
                Array.Fill(_revealSlope[k], double.NaN);
            }
        }

        /// <summary>The caches follow the vertex arrays when they grow.</summary>
        private void GrowRevealCaches()
        {
            for (int k = 0; k < _leafCount; k++)
            {
                int old = _revealDistance[k].Length;
                if (old >= _x.Length) continue;
                Array.Resize(ref _revealDistance[k], _x.Length);
                Array.Resize(ref _revealGradient[k], _x.Length);
                Array.Resize(ref _revealSlope[k], _x.Length);
                Array.Fill(_revealDistance[k], double.NaN, old, _x.Length - old);
                Array.Fill(_revealGradient[k], (double.NaN, 0, 0), old, _x.Length - old);
                Array.Fill(_revealSlope[k], double.NaN, old, _x.Length - old);
            }
        }

        /// <summary>
        /// Must tetrahedron t (leaf states given) be refined? A surface of a leaf that matters hides in it, or, with the
        /// curvature criterion, a surface that matters crosses it and bends too much.
        /// </summary>
        private bool Marked(int t, sbyte[] state, sbyte[] probe)
        {
            if (_s.RevealCurvature)
            {
                _domain!.Classify(state.AsSpan(0, _leafCount), out ulong crossing);
                for (ulong m = crossing; m != 0; m &= m - 1)
                {
                    int k = System.Numerics.BitOperations.TrailingZeroCount(m);
                    if (state[k] == 0 && Bends(t, k)) { _revealBent++; return true; }
                }
            }
            for (int k = 0; k < _leafCount; k++)
            {
                if (state[k] == 0) continue;                         // the cut sees this leaf here (or undefined)
                // would a surface of k hidden here matter? the answer of the tree with k undecided depends on k
                state.CopyTo(probe, 0);
                probe[k] = 0;
                _domain!.Classify(probe.AsSpan(0, _leafCount), out ulong relevant);
                if ((relevant & Bit(k)) != 0 && Hides(t, k, state[k])) return true;
            }
            return false;
        }

        /// <summary>
        /// Per vertex, the leaves (bit k) for which the vertex belongs to an unresolved feature. The vertices of one
        /// sign of leaf k, joined by edges, form components. A vertex is deep if on each of its edges to the other sign
        /// the linear root lies at least <see cref="RevealResolve"/> of the edge away from it (a vertex with no such
        /// edge is deep); a component without a deep vertex is unresolved: the cut would snap all its vertices onto the
        /// surface, or leave only slivers (a small ball with one or two vertices inside). Only the stored leaf values
        /// are used, no evaluation. (The estimate |g| / |∇g| is useless here: inside a small ball with g = d² − r² the
        /// gradient vanishes at the centre.)
        /// </summary>
        private ulong[] UnresolvedVertices()
        {
            int nt = _rvAlive.Count, nv = _nv;
            var tets = _rvTets.Items;
            var alive = _rvAlive.Items;
            var result = new ulong[nv];
            var parent = new int[nv];
            var size = new int[nv];
            var shallow = new bool[nv];                          // a root nearer than RevealResolve on some edge
            var resolved = new bool[nv];                         // per component root
            for (int k = 0; k < _leafCount; k++)
            {
                var g = _g[k];
                bool Signed(int v) => double.IsFinite(g[v]) && g[v] != 0 && !OnSurface(v, k);
                for (int v = 0; v < nv; v++) { parent[v] = v; size[v] = 1; shallow[v] = false; resolved[v] = false; }
                for (int t = 0; t < nt; t++)
                    for (int e = 0; e < 6 && alive[t]; e++)
                    {
                        int a = tets[t * 4 + EdgeA[e]], b = tets[t * 4 + EdgeB[e]];
                        if (!Signed(a) || !Signed(b)) continue;
                        if ((g[a] > 0) != (g[b] > 0))
                        {
                            double fa = g[a] / (g[a] - g[b]);         // root parameter from a
                            if (fa < RevealResolve) shallow[a] = true;
                            if (1 - fa < RevealResolve) shallow[b] = true;
                            continue;
                        }
                        int ra = Find(parent, a), rb = Find(parent, b);
                        if (ra == rb) continue;
                        if (size[ra] < size[rb]) (ra, rb) = (rb, ra);
                        parent[rb] = ra;
                        size[ra] += size[rb];
                    }
                for (int v = 0; v < nv; v++)
                    if (Signed(v) && !shallow[v]) resolved[Find(parent, v)] = true;
                for (int v = 0; v < nv; v++)
                {
                    if (!Signed(v)) continue;
                    int r = Find(parent, v);
                    if (!resolved[r] || size[r] == 1) result[v] |= Bit(k);
                }
            }
            return result;
        }

        /// <summary>The steepest slope of leaf k's stored values along the edges at v (no evaluation), computed once.</summary>
        private double Slope(int v, int k)
        {
            ref double s = ref _revealSlope[k][v];
            if (!double.IsNaN(s)) return s;
            double best = 0;
            var it = _rvTets.Items;
            var alive = _rvAlive.Items;
            for (int node = _rvHead[v]; node >= 0; node = _rvNext.Items[node])
                for (int t = node >> 2, c = 0; c < 4 && alive[t]; c++)
                {
                    int w = it[t * 4 + c];
                    if (w == v) continue;
                    double d = Math.Abs(_g[k][v] - _g[k][w]) / Math.Sqrt(Dist2(v, w));
                    if (d > best && double.IsFinite(d)) best = d;
                }
            return s = best;
        }

        // ---- curvature (MeshSettings.RevealCurvature)

        /// <summary>A crossed tetrahedron is refined where the surface's chord deviation over the longest edge would exceed this.</summary>
        private const double RevealBend = 0.05;

        /// <summary>Leaf values at edge midpoints, by leaf and edge: a later split of the edge reuses them.</summary>
        private Dictionary<long, double>[] _revealMid = [];

        private int _revealBent;

        /// <summary>
        /// Does the surface of leaf k bend too much in tetrahedron t (crossed by it)? The values at the 6 edge midpoints
        /// against the means of the ends are the second differences −eᵀHe / 8, which give the Hessian H of the leaf
        /// (exactly for a quadratic). Its part in the tangent plane (normal = gradient of the linear interpolation of
        /// the vertex values) over the gradient is the curvature κ of the surface, and κL/8 the chord deviation over the
        /// length. The curvature of g itself is not used: g = (z − c)² − t² bends along every edge, its surfaces are
        /// planes.
        /// </summary>
        private bool Bends(int t, int k)
        {
            var tets = _rvTets.Items;
            var g = _g[k];
            int v0 = tets[t * 4], v1 = tets[t * 4 + 1], v2 = tets[t * 4 + 2], v3 = tets[t * 4 + 3];

            // gradient of the linear interpolation: Σ (g_i − g_0) × row i of the barycentric inverse
            Span<double> inv = stackalloc double[9];
            if (!BarycentricInverse(v0, v1, v2, v3, inv)) return false;
            double d1 = g[v1] - g[v0], d2 = g[v2] - g[v0], d3 = g[v3] - g[v0];
            double nx = d1 * inv[0] + d2 * inv[3] + d3 * inv[6];
            double ny = d1 * inv[1] + d2 * inv[4] + d3 * inv[7];
            double nz = d1 * inv[2] + d2 * inv[5] + d3 * inv[8];
            double grad = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (!(grad > 0) || !double.IsFinite(grad)) return false;
            nx /= grad; ny /= grad; nz /= grad;

            // Hessian from the 6 second differences: rows [ex², ey², ez², 2exey, 2exez, 2eyez] · (Hxx, Hyy, Hzz, Hxy, Hxz, Hyz)
            Span<double> m = stackalloc double[42];          // 6 × 7, the right side last
            double longest2 = 0;
            for (int e = 0; e < 6; e++)
            {
                int a = tets[t * 4 + EdgeA[e]], b = tets[t * 4 + EdgeB[e]];
                double ex = _x[b] - _x[a], ey = _y[b] - _y[a], ez = _z[b] - _z[a];
                longest2 = Math.Max(longest2, ex * ex + ey * ey + ez * ez);
                double mid = MidValue(a, b, k);
                if (!double.IsFinite(mid)) return false;
                var row = m.Slice(e * 7, 7);
                row[0] = ex * ex; row[1] = ey * ey; row[2] = ez * ez;
                row[3] = 2 * ex * ey; row[4] = 2 * ex * ez; row[5] = 2 * ey * ez;
                row[6] = -8 * (mid - (g[a] + g[b]) / 2);
            }
            Span<double> h = stackalloc double[6];
            if (!Solve6(m, h)) return false;

            // tangent basis t1, t2 ⟂ n
            double ax = Math.Abs(nx) < 0.6 ? 1 : 0, ay = ax == 0 && Math.Abs(ny) < 0.6 ? 1 : 0, az = ax == 0 && ay == 0 ? 1 : 0;
            double t1x = ny * az - nz * ay, t1y = nz * ax - nx * az, t1z = nx * ay - ny * ax;
            double l1 = Math.Sqrt(t1x * t1x + t1y * t1y + t1z * t1z);
            t1x /= l1; t1y /= l1; t1z /= l1;
            double t2x = ny * t1z - nz * t1y, t2y = nz * t1x - nx * t1z, t2z = nx * t1y - ny * t1x;
            double haa = Bilinear(h, t1x, t1y, t1z, t1x, t1y, t1z), hab = Bilinear(h, t1x, t1y, t1z, t2x, t2y, t2z);
            double hbb = Bilinear(h, t2x, t2y, t2z, t2x, t2y, t2z);
            double kappa = (Math.Abs(haa + hbb) / 2 + Math.Sqrt((haa - hbb) * (haa - hbb) / 4 + hab * hab)) / grad;
            return kappa * Math.Sqrt(longest2) / 8 > RevealBend;
        }

        /// <summary>pᵀHq for the symmetric H given as (Hxx, Hyy, Hzz, Hxy, Hxz, Hyz).</summary>
        private static double Bilinear(ReadOnlySpan<double> h, double px, double py, double pz, double qx, double qy, double qz)
            => h[0] * px * qx + h[1] * py * qy + h[2] * pz * qz
             + h[3] * (px * qy + py * qx) + h[4] * (px * qz + pz * qx) + h[5] * (py * qz + pz * qy);

        /// <summary>Gaussian elimination with partial pivoting of a 6 × 6 system (rows of 7, the right side last).</summary>
        private static bool Solve6(Span<double> m, Span<double> x)
        {
            const int n = 6, w = 7;
            double scale = 0;
            for (int i = 0; i < n * w; i++) if (i % w != 6) scale = Math.Max(scale, Math.Abs(m[i]));
            if (!(scale > 0)) return false;
            for (int c = 0; c < n; c++)
            {
                int p = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(m[r * w + c]) > Math.Abs(m[p * w + c])) p = r;
                if (!(Math.Abs(m[p * w + c]) > 1e-12 * scale)) return false;
                if (p != c) for (int j = 0; j < w; j++) (m[p * w + j], m[c * w + j]) = (m[c * w + j], m[p * w + j]);
                for (int r = c + 1; r < n; r++)
                {
                    double f = m[r * w + c] / m[c * w + c];
                    if (f == 0) continue;
                    for (int j = c; j < w; j++) m[r * w + j] -= f * m[c * w + j];
                }
            }
            for (int c = n - 1; c >= 0; c--)
            {
                double sum = m[c * w + 6];
                for (int j = c + 1; j < n; j++) sum -= m[c * w + j] * x[j];
                x[c] = sum / m[c * w + c];
            }
            return true;
        }

        private double MidValue(int a, int b, int k)
        {
            if (_revealMid.Length != _leafCount)
            {
                _revealMid = new Dictionary<long, double>[_leafCount];
                for (int j = 0; j < _leafCount; j++) _revealMid[j] = new Dictionary<long, double>(PairKey.Comparer);
            }
            long key = PairKey.Edge(a, b);
            if (_revealMid[k].TryGetValue(key, out double value)) return value;
            value = _domain!.EvaluateLeaf(k, (_x[a] + _x[b]) / 2, (_y[a] + _y[b]) / 2, (_z[a] + _z[b]) / 2);
            _revealEvaluations++;
            _revealMid[k][key] = value;
            return value;
        }

        /// <summary>All leaves at a new midpoint of edge a-b, reusing remembered midpoint values (as EvaluateNewVertex).</summary>
        private void EvaluateMidpoint(int m, int a, int b)
        {
            long key = PairKey.Edge(a, b);
            for (int j = 0; j < _leafCount; j++)
            {
                if (_revealMid.Length != _leafCount || !_revealMid[j].Remove(key, out double val))
                {
                    val = _domain!.EvaluateLeaf(j, _x[m], _y[m], _z[m]);
                    _revealEvaluations++;
                }
                _g[j][m] = val;
                if (val == 0) _flags[m] |= Bit(j);
            }
        }

        private static int Find(int[] parent, int v)
        {
            while (parent[v] != v) { parent[v] = parent[parent[v]]; v = parent[v]; }
            return v;
        }

        private double LongestEdge2(int t)
        {
            var tets = _rvTets.Items;
            int v0 = tets[t * 4], v1 = tets[t * 4 + 1], v2 = tets[t * 4 + 2], v3 = tets[t * 4 + 3];
            return Math.Max(Math.Max(Math.Max(Dist2(v0, v1), Dist2(v0, v2)), Math.Max(Dist2(v0, v3), Dist2(v1, v2))),
                            Math.Max(Dist2(v1, v3), Dist2(v2, v3)));
        }

        // ---- bisection of the longest edge with closure
        //
        // A marked tetrahedron gets its longest edge split. The edge is split in every tetrahedron around it, so the mesh
        // stays conforming; a tetrahedron around it whose own longest edge is another one gets that edge split first
        // (strict longest-edge propagation, Rivara), which keeps the shapes bounded. Equal lengths are common in the BCC
        // mesh: lengths are compared rounded to a fixed grid (_revealQuantum) and ties go by the edge key, so every
        // tetrahedron sees the same order and the propagation ends.

        private double _revealQuantum;
        private GrowList<int> _rvTets = new();
        private GrowList<bool> _rvAlive = new();
        // tetrahedra around each vertex: linked lists in flat arrays (no objects: the WebAssembly GC is slow with many),
        // node t·4 + c is corner c of tetrahedron t, _rvHead[v] the first node of v, _rvNext the next; dead tetrahedra
        // stay in the lists and are skipped
        private int[] _rvHead = [];
        private GrowList<int> _rvNext = new();
        private readonly List<int> _rvSplitAround = new();
        private Queue<int>? _rvQueue;                          // tetrahedra still to check

        private const ulong BoxMask = 0xFC00000000000000UL;     // bits of the 6 box faces

        private int RvAdd(int a, int b, int c, int d)
        {
            int t = _rvAlive.Count;
            _rvTets.Add(a); _rvTets.Add(b); _rvTets.Add(c); _rvTets.Add(d);
            _rvAlive.Add(true);
            RvLink(a, t * 4); RvLink(b, t * 4 + 1); RvLink(c, t * 4 + 2); RvLink(d, t * 4 + 3);
            _rvQueue?.Enqueue(t);
            return t;
        }

        private void RvLink(int v, int node)
        {
            if (v >= _rvHead.Length)
            {
                int old = _rvHead.Length;
                Array.Resize(ref _rvHead, Math.Max(old * 2, v + 1));
                Array.Fill(_rvHead, -1, old, _rvHead.Length - old);
            }
            _rvNext.Add(_rvHead[v]);                          // at index node: nodes are added in order
            _rvHead[v] = node;
        }

        private void RvKill(int t)
        {
            _rvAlive.Items[t] = false;
        }

        private bool RvHas(int t, int v)
        {
            var it = _rvTets.Items;
            return it[t * 4] == v || it[t * 4 + 1] == v || it[t * 4 + 2] == v || it[t * 4 + 3] == v;
        }

        /// <summary>Is edge a-b longer than c-d in the fixed order (rounded length, then key)?</summary>
        private bool RvLonger(int a, int b, int c, int d)
        {
            long la = (long)Math.Round(Dist2(a, b) / _revealQuantum), lc = (long)Math.Round(Dist2(c, d) / _revealQuantum);
            if (la != lc) return la > lc;
            return PairKey.Edge(a, b) > PairKey.Edge(c, d);
        }

        private (int A, int B) RvLongest(int t)
        {
            var it = _rvTets.Items;
            int ba = it[t * 4 + EdgeA[0]], bb = it[t * 4 + EdgeB[0]];
            for (int e = 1; e < 6; e++)
            {
                int a = it[t * 4 + EdgeA[e]], b = it[t * 4 + EdgeB[e]];
                if (RvLonger(a, b, ba, bb)) { ba = a; bb = b; }
            }
            return (ba, bb);
        }

        /// <summary>Splits edge a-b in all tetrahedra around it, after splitting their longer edges first.</summary>
        private void RvSplit(int a, int b, int depth)
        {
            if (depth > 100) return;                          // cannot happen with a strict order; a guard only
            var around = depth == 0 ? _rvSplitAround : new List<int>();
            while (true)
            {
                around.Clear();
                for (int node = _rvHead[a]; node >= 0; node = _rvNext.Items[node])
                {
                    int t = node >> 2;
                    if (_rvAlive.Items[t] && RvHas(t, b)) around.Add(t);
                }
                if (around.Count == 0) return;                // split meanwhile by a deeper call
                bool ready = true;
                foreach (int t in around)
                {
                    var (p, q) = RvLongest(t);
                    if ((p == a && q == b) || (p == b && q == a)) continue;
                    RvSplit(p, q, depth + 1);
                    ready = false;
                    break;
                }
                if (ready) break;
            }

            int m = AddVertex((_x[a] + _x[b]) / 2, (_y[a] + _y[b]) / 2, (_z[a] + _z[b]) / 2, _flags[a] & _flags[b] & BoxMask);
            GrowRevealCaches();
            EvaluateMidpoint(m, a, b);                        // every leaf once (the cut uses them), remembered ones reused
            _revealSplits++;
            foreach (int t in around)
            {
                var it = _rvTets.Items;
                int v0 = it[t * 4], v1 = it[t * 4 + 1], v2 = it[t * 4 + 2], v3 = it[t * 4 + 3];
                RvKill(t);
                // replacing one end by the midpoint in place keeps the orientation
                RvAdd(v0 == b ? m : v0, v1 == b ? m : v1, v2 == b ? m : v2, v3 == b ? m : v3);
                RvAdd(v0 == a ? m : v0, v1 == a ? m : v1, v2 == a ? m : v2, v3 == a ? m : v3);
            }
        }

        /// <summary>Estimated distance of vertex v from the surface of leaf k (|g| / |∇g|; infinite if undefined).</summary>
        private double RevealDistance(int v, int k)
        {
            ref double d = ref _revealDistance[k][v];
            if (!double.IsNaN(d)) return d;
            double g = _g[k][v];
            if (OnSurface(v, k) || g == 0) return d = 0;
            if (!double.IsFinite(g)) return d = double.PositiveInfinity;
            if (_distanceLeaf is { } dl && dl[k]) return d = Math.Abs(g);     // |∇g| = 1: no evaluation
            var (gx, gy, gz) = RevealGradient(v, k);
            double n = Math.Sqrt(gx * gx + gy * gy + gz * gz);
            return d = n > 0 && double.IsFinite(n) ? Math.Abs(g) / n : double.PositiveInfinity;
        }

        /// <summary>The gradient of leaf k at vertex v, computed once (3 evaluations).</summary>
        private (double X, double Y, double Z) RevealGradient(int v, int k)
        {
            ref var grad = ref _revealGradient[k][v];
            if (!double.IsNaN(grad.X)) return grad;
            grad = ForwardGradient(k, _x[v], _y[v], _z[v], _g[k][v]);
            _revealEvaluations += Exact(k) ? 1 : 3;
            if (double.IsNaN(grad.X)) grad.X = double.PositiveInfinity;    // undefined: not computed again
            return grad;
        }

        /// <summary>Does tetrahedron t hide a part of leaf k's surface? All its vertices have the sign <paramref name="sign"/>.</summary>
        private bool Hides(int t, int k, int sign)
        {
            var tets = _rvTets.Items;
            int v0 = tets[t * 4], v1 = tets[t * 4 + 1], v2 = tets[t * 4 + 2], v3 = tets[t * 4 + 3];
            double longest = Math.Sqrt(Math.Max(Math.Max(Math.Max(Dist2(v0, v1), Dist2(v0, v2)), Math.Max(Dist2(v0, v3), Dist2(v1, v2))),
                                                Math.Max(Dist2(v1, v3), Dist2(v2, v3))));
            // a distance leaf: a vertex whose distance from the surface exceeds its edges here sees the whole
            // tetrahedron free of the surface (exact)
            if (_distanceLeaf is { } dlk && dlk[k])
                for (int c = 0; c < 4; c++)
                {
                    int v = tets[t * 4 + c];
                    double far2 = 0;
                    for (int o = 0; o < 4; o++) far2 = Math.Max(far2, Dist2(v, tets[t * 4 + o]));
                    if (_g[k][v] * _g[k][v] >= far2) return false;
                }

            // filter without evaluation: the stored values and their slopes along the edges,
            // and the start vertex: the nearest by that estimate; only it gets a gradient (evaluations)
            bool distance = _distanceLeaf is { } dl && dl[k];
            int start = -1;
            double best = double.PositiveInfinity;
            for (int c = 0; c < 4; c++)
            {
                int v = tets[t * 4 + c];
                double slope = Slope(v, k);
                double est = distance ? Math.Abs(_g[k][v]) : slope > 0 ? Math.Abs(_g[k][v]) / slope : double.PositiveInfinity;
                if (est < best) { best = est; start = v; }
            }
            if (!(best < RevealPrefilter * longest)) return false;
            double nearest = RevealDistance(start, k);
            if (!(nearest < RevealReach * longest)) return false;
            _revealCandidates++;

            // Newton steps toward the zero from the nearest vertex (its gradient is known), kept inside the tetrahedron
            Span<double> inv = stackalloc double[9];
            if (!BarycentricInverse(v0, v1, v2, v3, inv)) return false;
            double px = _x[start], py = _y[start], pz = _z[start], g = _g[k][start];
            if (g == 0 || nearest == 0) return false;
            var (gx, gy, gz) = RevealGradient(start, k);
            for (int step = 0; step < RevealSteps; step++)
            {
                if (step > 0 && !Exact(k)) { (gx, gy, gz) = ForwardGradient(k, px, py, pz, g); _revealEvaluations += 3; }
                double n2 = gx * gx + gy * gy + gz * gz;
                if (!(n2 > 0) || !double.IsFinite(n2)) return false;
                double f = g / n2;
                double qx = px - f * gx, qy = py - f * gy, qz = pz - f * gz;

                // the predicted zero outside the tetrahedron: the surface near it is elsewhere (the common case next to a
                // visible surface), no evaluation
                if (ExitParameter(v0, inv, px, py, pz, qx, qy, qz) < 1) return false;

                // a little beyond the predicted zero, kept inside the tetrahedron
                qx = px - RevealOvershoot * f * gx; qy = py - RevealOvershoot * f * gy; qz = pz - RevealOvershoot * f * gz;
                double exit = ExitParameter(v0, inv, px, py, pz, qx, qy, qz);
                bool leaves = exit < 1;
                if (leaves) { qx = px + exit * (qx - px); qy = py + exit * (qy - py); qz = pz + exit * (qz - pz); }
                if (Exact(k)) { var d = _domain!.EvaluateLeafGradient(k, qx, qy, qz); (g, gx, gy, gz) = (d.V, d.X, d.Y, d.Z); }   // the next step's gradient too
                else g = _domain!.EvaluateLeaf(k, qx, qy, qz);
                _revealEvaluations++;
                if (Opposite(g, sign)) return true;
                if (leaves || !double.IsFinite(g) || g == 0) return false;
                px = qx; py = qy; pz = qz;
            }
            return false;
        }

        private static bool Opposite(double g, int sign) => double.IsFinite(g) && (sign > 0 ? g < 0 : g > 0);

        /// <summary>The inverse of [v1-v0, v2-v0, v3-v0] (row-major), for barycentric coordinates; false if flat.</summary>
        private bool BarycentricInverse(int v0, int v1, int v2, int v3, Span<double> m)
        {
            double ax = _x[v1] - _x[v0], ay = _y[v1] - _y[v0], az = _z[v1] - _z[v0];
            double bx = _x[v2] - _x[v0], by = _y[v2] - _y[v0], bz = _z[v2] - _z[v0];
            double cx = _x[v3] - _x[v0], cy = _y[v3] - _y[v0], cz = _z[v3] - _z[v0];
            // columns a, b, c; inverse = adjugate / det
            double det = ax * (by * cz - bz * cy) - bx * (ay * cz - az * cy) + cx * (ay * bz - az * by);
            if (!(Math.Abs(det) > 0)) return false;
            double id = 1 / det;
            m[0] = (by * cz - bz * cy) * id; m[1] = (bz * cx - bx * cz) * id; m[2] = (bx * cy - by * cx) * id;
            m[3] = (az * cy - ay * cz) * id; m[4] = (ax * cz - az * cx) * id; m[5] = (ay * cx - ax * cy) * id;
            m[6] = (ay * bz - az * by) * id; m[7] = (az * bx - ax * bz) * id; m[8] = (ax * by - ay * bx) * id;
            return true;
        }

        /// <summary>
        /// Along the segment p → q (p in the tetrahedron), the parameter in [0, 1] where it leaves the tetrahedron,
        /// or 1 (or more) if q is inside too.
        /// </summary>
        private double ExitParameter(int v0, ReadOnlySpan<double> m, double px, double py, double pz, double qx, double qy, double qz)
        {
            Span<double> lp = stackalloc double[4];
            Span<double> lq = stackalloc double[4];
            Barycentric(v0, m, px, py, pz, lp);
            Barycentric(v0, m, qx, qy, qz, lq);
            double t = 1;
            for (int i = 0; i < 4; i++)
                if (lq[i] < 0)
                    t = Math.Min(t, Math.Max(0, lp[i]) / (Math.Max(0, lp[i]) - lq[i]));
            return t;
        }

        private void Barycentric(int v0, ReadOnlySpan<double> m, double px, double py, double pz, Span<double> l)
        {
            double dx = px - _x[v0], dy = py - _y[v0], dz = pz - _z[v0];
            l[1] = m[0] * dx + m[1] * dy + m[2] * dz;
            l[2] = m[3] * dx + m[4] * dy + m[5] * dz;
            l[3] = m[6] * dx + m[7] * dy + m[8] * dz;
            l[0] = 1 - l[1] - l[2] - l[3];
        }
    }
}
