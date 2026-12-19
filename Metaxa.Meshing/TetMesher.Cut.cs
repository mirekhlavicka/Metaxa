namespace Metaxa.Meshing;

public static partial class TetMesher
{
    private sealed partial class Builder
    {
        private bool OnSurface(int v, int k) => (_flags[v] & Bit(k)) != 0;

        /// <summary>Sign category of g_k at vertex v; 0 when v lies on the surface.</summary>
        private sbyte VertexCategory(int v, int k) => OnSurface(v, k) ? (sbyte)0 : Category(_g[k][v]);

        /// <summary>-1 or +1; 0 for "on the surface" and "undefined" (such vertices never start a cut).</summary>
        private int StrictSign(int v, int k)
        {
            int c = VertexCategory(v, k);
            return c == 2 ? 0 : c;
        }

        /// <summary>
        /// Values of all leaves at a new vertex (0 for the surfaces it lies on). A leaf after <paramref name="last"/> (not cut
        /// yet) that is exactly 0 there marks the vertex as lying on that surface, as for the background vertices.
        /// </summary>
        private void EvaluateNewVertex(int v, int last)
        {
            for (int j = 0; j < _leafCount; j++)
            {
                if (OnSurface(v, j)) { _g[j][v] = 0; continue; }
                double val = _domain!.EvaluateLeaf(j, _x[v], _y[v], _z[v]);
                _g[j][v] = val;
                if (val == 0 && j > last) _flags[v] |= Bit(j);
            }
        }

        // ------------------------------------------------------------------ 2) cutting

        private static readonly int[] EdgeA = [0, 0, 0, 1, 1, 2];
        private static readonly int[] EdgeB = [1, 2, 3, 2, 3, 3];

        private async Task CutAsync(int k)
        {
            string phase = LeafPhase(k);
            var active = CoreTets(k);
            int nt = TetCount;
            var tets = _tets.Items;

            // Roots on the edges with opposite signs of the tetrahedra where leaf k matters (parameter from the lower id)
            var roots = new Dictionary<long, double>(PairKey.Comparer);
            for (int t = 0; t < nt; t++)
            {
                if (!active[t]) continue;
                for (int e = 0; e < 6; e++)
                {
                    int a = tets[t * 4 + EdgeA[e]], b = tets[t * 4 + EdgeB[e]];
                    if (StrictSign(a, k) * StrictSign(b, k) != -1) continue;
                    long key = PairKey.Edge(a, b);
                    if (!roots.ContainsKey(key))
                        roots[key] = EdgeRoot(k, Math.Min(a, b), Math.Max(a, b));
                }
                if ((t & 8191) == 0) await ReportAsync(phase, 0.3 + 0.3 * t / nt);
            }
            if (roots.Count == 0) return;

            // A root at an end vertex up to rounding (g there is noise such as 5e-17 instead of 0): that vertex lies on
            // the surface. Cutting would put a second vertex at the same point (zero-volume tetrahedra, later inverted),
            // and snapping may be refused by the vertex's other surfaces, although it would not move at all.
            TouchRoots(roots, k);

            // Snapping: a root near an end vertex moves the vertex onto the surface (nearest roots first)
            var around = Adjacency.VertexTets(_tets.AsSpan(), _nv);
            var candidates = new List<(double Frac, int V, int W, double Px, double Py, double Pz)>();
            foreach (var (key, tau) in roots)
            {
                int lo = (int)(key >> 32), hi = (int)(key & 0xFFFFFFFF);
                double px = _x[lo] + tau * (_x[hi] - _x[lo]);
                double py = _y[lo] + tau * (_y[hi] - _y[lo]);
                double pz = _z[lo] + tau * (_z[hi] - _z[lo]);
                if (tau < _s.SnapFraction) candidates.Add((tau, lo, hi, px, py, pz));
                if (1 - tau < _s.SnapFraction) candidates.Add((1 - tau, hi, lo, px, py, pz));
            }
            candidates.Sort((p, q) => p.Frac.CompareTo(q.Frac));
            var earlier = new double[k];
            foreach (var c in candidates)
                if (TrySnap(k, c.V, c.W, c.Px, c.Py, c.Pz, around, earlier)) _snapped++;
            await ReportAsync(phase, 0.7);

            // Snapping moved vertices: classify again; tetrahedra where leaf k matters now get their missing roots too
            active = CoreTets(k);
            tets = _tets.Items;
            for (int t = 0; t < nt; t++)
            {
                if (!active[t]) continue;
                for (int e = 0; e < 6; e++)
                {
                    int a = tets[t * 4 + EdgeA[e]], b = tets[t * 4 + EdgeB[e]];
                    if (StrictSign(a, k) * StrictSign(b, k) != -1) continue;
                    long key = PairKey.Edge(a, b);
                    if (!roots.ContainsKey(key))
                        roots[key] = EdgeRoot(k, Math.Min(a, b), Math.Max(a, b));
                }
            }
            TouchRoots(roots, k);      // the new roots too: every cut point stays strictly inside its edge

            // New vertices on the edges that are still cut
            var mids = new Dictionary<long, int>(PairKey.Comparer);
            _cutPointEdge.Clear();
            foreach (var (key, tau) in roots)
            {
                int lo = (int)(key >> 32), hi = (int)(key & 0xFFFFFFFF);
                if (StrictSign(lo, k) * StrictSign(hi, k) != -1) continue;   // an end vertex was snapped

                double px = _x[lo] + tau * (_x[hi] - _x[lo]);
                double py = _y[lo] + tau * (_y[hi] - _y[lo]);
                double pz = _z[lo] + tau * (_z[hi] - _z[lo]);
                int m = AddVertex(px, py, pz, (_flags[lo] & _flags[hi]) | Bit(k));
                EvaluateNewVertex(m, k - 1);
                mids[key] = m;
                _cutPointEdge[m] = key;
            }
            _cutPoints += mids.Count;
            if (mids.Count == 0) return;

            // Split the cut tetrahedra
            tets = _tets.Items;
            var newTets = new GrowList<int>(_tets.Count + mids.Count * 24);
            for (int t = 0; t < nt; t++)
            {
                int a0 = tets[t * 4], a1 = tets[t * 4 + 1], a2 = tets[t * 4 + 2], a3 = tets[t * 4 + 3];
                if (active[t]) SplitTet(newTets, k, a0, a1, a2, a3, mids);
                else BisectSplit(newTets, a0, a1, a2, a3, mids);     // passive: only the edges it shares with the others
                if ((t & 8191) == 0) await ReportAsync(phase, 0.8 + 0.2 * t / nt);
            }
            _tets = newTets;
        }

        /// <summary>Root of g_k on the edge lo → hi (Illinois variant of regula falsi), as a parameter in (0, 1).</summary>
        private double EdgeRoot(int k, int lo, int hi)
        {
            double ax = _x[lo], ay = _y[lo], az = _z[lo];
            double dx = _x[hi] - ax, dy = _y[hi] - ay, dz = _z[hi] - az;
            double a = 0, b = 1, fa = _g[k][lo], fb = _g[k][hi];
            double c = 0.5, prev = double.NaN;
            int side = 0;
            var leaf = _domain!.Leaf(k);

            for (int it = 0; it < 60; it++)
            {
                c = (a * fb - b * fa) / (fb - fa);
                if (!(c > a && c < b)) c = 0.5 * (a + b);
                if (Math.Abs(c - prev) < 1e-13 || b - a < 1e-13) break;
                prev = c;

                double fc = leaf(ax + c * dx, ay + c * dy, az + c * dz);
                if (fc == 0) break;
                if (double.IsNaN(fc))
                {
                    // undefined inside the edge: plain bisection towards the end with the larger |g|
                    if (Math.Abs(fa) < Math.Abs(fb)) b = c; else a = c;
                    continue;
                }

                if ((fc < 0) == (fb < 0))
                {
                    b = c; fb = fc;
                    if (side == -1) fa *= 0.5;
                    side = -1;
                }
                else
                {
                    a = c; fa = fc;
                    if (side == 1) fb *= 0.5;
                    side = 1;
                }
            }
            return c;
        }

        /// <summary>Moves vertex v onto the root (px, py, pz) of the edge v-w, if that is safe.</summary>
        private bool TrySnap(int k, int v, int w, double px, double py, double pz, Adjacency around, double[] earlier)
        {
            // Still the same situation? (v or w may have been snapped by an earlier candidate)
            if (StrictSign(v, k) == 0 || StrictSign(w, k) == 0) return false;

            // v must stay on every surface it lies on: allowed only if w lies on them too (v slides along v-w)
            if ((_flags[v] & ~_flags[w]) != 0) return false;

            // No tetrahedron around v may flip or get squashed
            double ox = _x[v], oy = _y[v], oz = _z[v];
            foreach (int t in around.Of(v))
            {
                int a = _tets.Items[t * 4], b = _tets.Items[t * 4 + 1], c = _tets.Items[t * 4 + 2], d = _tets.Items[t * 4 + 3];
                double oldVolume = Volume6(a, b, c, d);
                _x[v] = px; _y[v] = py; _z[v] = pz;
                double newVolume = Volume6(a, b, c, d);
                _x[v] = ox; _y[v] = oy; _z[v] = oz;
                if (!(newVolume > SnapMinVolumeRatio * oldVolume)) return false;
            }

            // The move must not cross a surface that was cut before
            for (int j = 0; j < k; j++)
            {
                if (OnSurface(v, j)) continue;
                double val = _domain!.EvaluateLeaf(j, px, py, pz);
                if (Category(val) != Category(_g[j][v])) return false;
                earlier[j] = val;
            }

            _x[v] = px; _y[v] = py; _z[v] = pz;
            _flags[v] |= Bit(k);
            _g[k][v] = 0;
            for (int j = 0; j < k; j++)
                if (!OnSurface(v, j)) _g[j][v] = earlier[j];
            for (int j = k + 1; j < _leafCount; j++)
            {
                if (OnSurface(v, j)) continue;
                double val = _domain!.EvaluateLeaf(j, px, py, pz);
                _g[j][v] = val;
                if (val == 0) _flags[v] |= Bit(j);     // exactly on a surface not cut yet, as for the background vertices
            }
            return true;
        }

        /// <summary>Roots at an end vertex up to rounding (within <see cref="RootTouchFraction"/> × h): that vertex lies on the surface.</summary>
        private void TouchRoots(Dictionary<long, double> roots, int k)
        {
            double touch = RootTouchFraction * _h;
            foreach (var (key, tau) in roots)
            {
                int lo = (int)(key >> 32), hi = (int)(key & 0xFFFFFFFF);
                double length = Math.Sqrt(Dist2(lo, hi));
                if (tau * length <= touch) TouchSurface(lo, k);
                else if ((1 - tau) * length <= touch) TouchSurface(hi, k);
            }
        }

        /// <summary>A root closer than this × the smallest cell to an end vertex means the vertex lies on the surface.</summary>
        private const double RootTouchFraction = 1e-8;

        /// <summary>Vertex v lies on surface k (it is not moved: the distance is rounding noise).</summary>
        private void TouchSurface(int v, int k)
        {
            if (OnSurface(v, k)) return;
            _flags[v] |= Bit(k);
            _g[k][v] = 0;
            _touched++;
        }

        /// <summary>A snap may shrink a tetrahedron around the moved vertex to this fraction of its volume, not more.</summary>
        private const double SnapMinVolumeRatio = 0.1;

        // ------------------------------------------------------------------ orientation of the pieces

        /// <summary>The edge (as a pair key) each cut point of the current cut lies on.</summary>
        private readonly Dictionary<int, long> _cutPointEdge = [];

        /// <summary>The tetrahedron being split (positively oriented); its pieces are oriented from it.</summary>
        private int _p0, _p1, _p2, _p3;

        /// <summary>
        /// Adds a piece of the tetrahedron being split (<see cref="_p0"/>..), positively oriented. The orientation comes
        /// from the pattern, not from the computed volume: every vertex of a piece is a vertex of the parent or a cut point
        /// on one of its edges, so the piece has barycentric coordinates in the parent, and their determinant is its signed
        /// share of the parent's volume. No piece degenerates while the cut points are strictly inside their edges (the
        /// templates always fill the parent exactly), so the sign is the same for every cut parameter: it is taken with
        /// all parameters ½, where the determinant is exact (entries 0, ½, 1). Near-zero volumes from cut points close to
        /// a vertex could otherwise get a sign from rounding and fold the mesh unseen. The real volume is then only
        /// checked (<see cref="MeshStatistics.CutNonPositive"/>).
        /// </summary>
        private void AddPiece(GrowList<int> output, int a, int b, int c, int d)
        {
            Span<double> m = stackalloc double[16];
            m.Clear();
            Barycentric(a, m[..4]);
            Barycentric(b, m.Slice(4, 4));
            Barycentric(c, m.Slice(8, 4));
            Barycentric(d, m.Slice(12, 4));
            double share = Det4(m);
            if (share == 0) throw new InvalidOperationException("Internal error: a degenerate piece in a cut pattern.");
            if (share < 0) (a, b) = (b, a);
            if (!(Volume6(a, b, c, d) > 0)) _cutNonPositive++;
            output.Add(a); output.Add(b); output.Add(c); output.Add(d);
        }

        /// <summary>Barycentric coordinates of v in the parent, with every cut point taken at the middle of its edge.</summary>
        private void Barycentric(int v, Span<double> row)
        {
            int i = ParentIndex(v);
            if (i >= 0) { row[i] = 1; return; }
            if (!_cutPointEdge.TryGetValue(v, out long key))
                throw new InvalidOperationException("Internal error: a piece vertex is neither a parent vertex nor a cut point.");
            int lo = ParentIndex((int)(key >> 32)), hi = ParentIndex((int)(key & 0xFFFFFFFF));
            if (lo < 0 || hi < 0) throw new InvalidOperationException("Internal error: a cut point not on an edge of the parent.");
            row[lo] = 0.5; row[hi] = 0.5;
        }

        private int ParentIndex(int v) => v == _p0 ? 0 : v == _p1 ? 1 : v == _p2 ? 2 : v == _p3 ? 3 : -1;

        private static double Det4(ReadOnlySpan<double> m)
        {
            double s0 = m[0] * m[5] - m[1] * m[4], s1 = m[0] * m[6] - m[2] * m[4], s2 = m[0] * m[7] - m[3] * m[4];
            double s3 = m[1] * m[6] - m[2] * m[5], s4 = m[1] * m[7] - m[3] * m[5], s5 = m[2] * m[7] - m[3] * m[6];
            double c5 = m[10] * m[15] - m[11] * m[14], c4 = m[9] * m[15] - m[11] * m[13], c3 = m[9] * m[14] - m[10] * m[13];
            double c2 = m[8] * m[15] - m[11] * m[12], c1 = m[8] * m[14] - m[10] * m[12], c0 = m[8] * m[13] - m[9] * m[12];
            return s0 * c5 - s1 * c4 + s2 * c3 + s3 * c2 - s4 * c1 + s5 * c0;
        }

        private int Mid(Dictionary<long, int> mids, int a, int b)
            => mids.TryGetValue(PairKey.Edge(a, b), out int m)
                ? m
                : throw new InvalidOperationException("Internal error: a cut edge has no cut point.");

        /// <summary>
        /// Splits tetrahedron (v0..v3) by the surface k, whose cut points on its edges are in <paramref name="mids"/>.
        /// Vertices on the surface (sign 0) are not cut. Possible cases by the number of vertices with sign + / -:
        ///   1 / 1 (two on the surface): 1 cut edge → 2 tetrahedra;
        ///   1 / 2 or 2 / 1 (one on the surface): tetrahedron + pyramid;
        ///   1 / 3 or 3 / 1: tetrahedron + prism;
        ///   2 / 2: two prisms.
        /// </summary>
        private void SplitTet(GrowList<int> output, int k, int v0, int v1, int v2, int v3, Dictionary<long, int> mids)
        {
            Span<int> v = [v0, v1, v2, v3];
            (_p0, _p1, _p2, _p3) = (v0, v1, v2, v3);
            Span<int> plus = stackalloc int[4], minus = stackalloc int[4], zero = stackalloc int[4];
            int np = 0, nm = 0, nz = 0;
            foreach (int u in v)
            {
                int s = StrictSign(u, k);
                if (s > 0) plus[np++] = u;
                else if (s < 0) minus[nm++] = u;
                else zero[nz++] = u;
            }

            if (np == 0 || nm == 0)
            {
                output.Add(v0); output.Add(v1); output.Add(v2); output.Add(v3);   // already oriented
                return;
            }

            if (np == 1 && nm == 1)
            {
                int a = plus[0], b = minus[0], m = Mid(mids, a, b);
                AddPiece(output, a, m, zero[0], zero[1]);
                AddPiece(output, m, b, zero[0], zero[1]);
                return;
            }

            // r = the vertex alone on its side
            int r; scoped Span<int> others;
            if (np == 1) { r = plus[0]; others = minus[..nm]; }
            else if (nm == 1) { r = minus[0]; others = plus[..np]; }
            else
            {
                // 2 / 2: two prisms
                int a1 = plus[0], a2 = plus[1], b1 = minus[0], b2 = minus[1];
                int m11 = Mid(mids, a1, b1), m12 = Mid(mids, a1, b2), m21 = Mid(mids, a2, b1), m22 = Mid(mids, a2, b2);
                Prism(output, a1, m11, m12, a2, m21, m22);
                Prism(output, b1, m11, m21, b2, m12, m22);
                return;
            }

            if (others.Length == 2)
            {
                // one vertex z on the surface: tetrahedron (r, m1, m2, z) + pyramid with apex z over (m1, p, q, m2)
                int p = others[0], q = others[1], z = zero[0];
                int m1 = Mid(mids, r, p), m2 = Mid(mids, r, q);
                AddPiece(output, r, m1, m2, z);
                PyramidSplit(output, z, m1, p, q, m2);
            }
            else
            {
                int p1 = others[0], p2 = others[1], p3 = others[2];
                int m1 = Mid(mids, r, p1), m2 = Mid(mids, r, p2), m3 = Mid(mids, r, p3);
                AddPiece(output, r, m1, m2, m3);
                Prism(output, p1, p2, p3, m1, m2, m3);
            }
        }

        /// <summary>Pyramid with apex and quadrilateral base q0-q1-q2-q3: 2 tetrahedra, diagonal through the smallest id.</summary>
        private void PyramidSplit(GrowList<int> output, int apex, int q0, int q1, int q2, int q3)
        {
            if (Math.Min(q0, q2) < Math.Min(q1, q3))
            {
                AddPiece(output, apex, q0, q1, q2);
                AddPiece(output, apex, q0, q2, q3);
            }
            else
            {
                AddPiece(output, apex, q1, q2, q3);
                AddPiece(output, apex, q1, q3, q0);
            }
        }

        /// <summary>
        /// Prism with triangles (a0, a1, a2), (b0, b1, b2) and edges ai-bi: 3 tetrahedra. Every quadrilateral face
        /// takes the diagonal through its smallest vertex id (the same choice as the neighbour on that face makes).
        /// The smallest vertex of the prism is on two quadrilaterals, both diagonals start there, so they never form
        /// a cycle and the split always exists.
        /// </summary>
        private void Prism(GrowList<int> output, int a0, int a1, int a2, int b0, int b1, int b2)
        {
            Span<int> a = [a0, a1, a2];
            Span<int> b = [b0, b1, b2];
            int best = 0;
            for (int i = 1; i < 3; i++) if (a[i] < a[best]) best = i;
            int bestB = 0;
            for (int i = 1; i < 3; i++) if (b[i] < b[bestB]) bestB = i;
            if (b[bestB] < a[best])
            {
                // the smallest vertex is in the b triangle: swap the roles of the triangles
                for (int i = 0; i < 3; i++) (a[i], b[i]) = (b[i], a[i]);
                best = bestB;
            }

            // rotate so that the smallest vertex is a[0]
            int s0 = a[best], s1 = a[(best + 1) % 3], s2 = a[(best + 2) % 3];
            int t0 = b[best], t1 = b[(best + 1) % 3], t2 = b[(best + 2) % 3];

            AddPiece(output, s0, t0, t1, t2);
            // pyramid with apex s0 over the quadrilateral (s1, s2, t2, t1)
            if (Math.Min(s1, t2) < Math.Min(s2, t1))
            {
                AddPiece(output, s0, s1, s2, t2);
                AddPiece(output, s0, s1, t2, t1);
            }
            else
            {
                AddPiece(output, s0, s1, s2, t1);
                AddPiece(output, s0, s2, t2, t1);
            }
        }

        // ------------------------------------------------------------------ repair of flat tetrahedra

        /// <summary>
        /// Tetrahedra with all 4 vertices on surface k lie flat on the (curved) surface: inside or outside cannot be
        /// told from their vertices. Their longest edge is split at the midpoint, which is off the surface. Only edges
        /// whose tetrahedra are not touched by another split in the same round are taken (each tetrahedron then has at
        /// most one split edge). True if something was split (the surface must then be cut again).
        /// </summary>
        private async Task<bool> RepairFlatAsync(int k)
        {
            int nt = TetCount;
            var tets = _tets.Items;
            ulong bit = Bit(k);
            Adjacency? around = null;
            bool[]? touched = null;
            var splits = new Dictionary<long, int>(PairKey.Comparer);
            var shell = new List<int>();

            for (int t = 0; t < nt; t++)
            {
                int a0 = tets[t * 4], a1 = tets[t * 4 + 1], a2 = tets[t * 4 + 2], a3 = tets[t * 4 + 3];
                if ((_flags[a0] & _flags[a1] & _flags[a2] & _flags[a3] & bit) == 0) continue;

                around ??= Adjacency.VertexTets(_tets.AsSpan(), _nv);
                touched ??= new bool[nt];
                if (touched[t]) continue;

                // longest edge
                int ea = a0, eb = a1;
                double best = -1;
                for (int e = 0; e < 6; e++)
                {
                    int p = tets[t * 4 + EdgeA[e]], q = tets[t * 4 + EdgeB[e]];
                    double l = Dist2(p, q);
                    if (l > best) { best = l; ea = p; eb = q; }
                }

                double mx = 0.5 * (_x[ea] + _x[eb]), my = 0.5 * (_y[ea] + _y[eb]), mz = 0.5 * (_z[ea] + _z[eb]);
                double gm = _domain!.EvaluateLeaf(k, mx, my, mz);
                if (!double.IsFinite(gm) || Math.Abs(gm) <= 1e-9 * _scale) continue;   // the surface is flat here

                // all tetrahedra around the edge must be free
                shell.Clear();
                bool free = true;
                foreach (int s in around.Value.Of(ea))
                {
                    if (!HasVertex(tets, s, eb)) continue;
                    if (touched[s]) { free = false; break; }
                    shell.Add(s);
                }
                if (!free) continue;
                foreach (int s in shell) touched[s] = true;

                int m = AddVertex(mx, my, mz, _flags[ea] & _flags[eb] & ~bit);
                EvaluateNewVertex(m, k);
                splits[PairKey.Edge(ea, eb)] = m;
                if ((t & 8191) == 0) await ReportAsync(LeafPhase(k), 0.9);
            }
            if (splits.Count == 0) return false;
            _repairSplits += splits.Count;

            var newTets = new GrowList<int>(_tets.Count + splits.Count * 16);
            for (int t = 0; t < nt; t++)
            {
                int split = -1;
                if (touched![t])
                {
                    for (int e = 0; e < 6 && split < 0; e++)
                        if (splits.ContainsKey(PairKey.Edge(tets[t * 4 + EdgeA[e]], tets[t * 4 + EdgeB[e]]))) split = e;
                }
                if (split < 0)
                {
                    for (int c = 0; c < 4; c++) newTets.Add(tets[t * 4 + c]);
                    continue;
                }

                // the two halves keep the parent's vertex order (one vertex replaced by the midpoint): same orientation
                int m = splits[PairKey.Edge(tets[t * 4 + EdgeA[split]], tets[t * 4 + EdgeB[split]])];
                for (int c = 0; c < 4; c++) newTets.Add(c == EdgeB[split] ? m : tets[t * 4 + c]);
                for (int c = 0; c < 4; c++) newTets.Add(c == EdgeA[split] ? m : tets[t * 4 + c]);
            }
            _tets = newTets;
            return true;
        }

        private static bool HasVertex(int[] tets, int t, int v)
            => tets[t * 4] == v || tets[t * 4 + 1] == v || tets[t * 4 + 2] == v || tets[t * 4 + 3] == v;
    }
}
