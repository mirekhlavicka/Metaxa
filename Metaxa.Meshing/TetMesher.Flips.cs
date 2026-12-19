namespace Metaxa.Meshing;

public static partial class TetMesher
{
    private sealed partial class Builder
    {
        private sealed partial class QualityStage
        {
            /// <summary>Tetrahedra below this quality are worked on by the flips (MeshSettings.ImproveBelow).</summary>
            private double FlipBelow => b._s.ImproveBelow;

            /// <summary>A flip must raise the worst quality of the tetrahedra it replaces at least this much.</summary>
            private const double FlipGain = 1e-3;

            /// <summary>Edges with more tetrahedra around them are not removed (cost grows as n³).</summary>
            private const int MaxRing = 7;

            // Mutable mesh used by the flips
            private GrowList<int> _ft = new();
            private GrowList<bool> _alive = new();
            private GrowList<double> _q = new();
            private List<int>[] _around = [];

            /// <summary>
            /// One round of flips. Every tetrahedron below <see cref="FlipBelow"/> (worst first, and the new ones that
            /// are still bad) tries
            ///  - edge removal for each of its 6 edges: the n tetrahedra around an interior edge d-e (n = 3..7; n = 3 is
            ///    the 3-2 flip) are replaced by 2(n-2) tetrahedra: each triangle of the best triangulation of the ring
            ///    of vertices around the edge, joined with d and with e. The best triangulation (maximising the worst
            ///    tetrahedron) is found by dynamic programming over the ring;
            ///  - the 2-3 flip for each of its 4 faces: the two tetrahedra on an interior face a-b-c are replaced by three
            ///    around the new edge between their apexes (only if that edge goes through the face).
            /// The best of these is done if it raises the worst quality of the tetrahedra it replaces. Only interior edges
            /// and faces are flipped, so the boundary stays as it is. Returns the vertices touched, or null if nothing changed.
            /// </summary>
            /// <param name="region">If given, only tetrahedra with a vertex in it start the queue (curvature refinement:
            /// around the new vertices); tetrahedra made by the flips are followed up anyway.</param>
            private async Task<bool[]?> FlipAsync(int round, bool[]? region = null)
            {
                int nv = x.Length;
                int nt = _tets.Length / 4;
                InitDynamic();

                var queue = new List<int>();
                for (int t = 0; t < nt; t++)
                    if ((region is null || InRegion(t, region)) && Badness(t) < 1) queue.Add(t);
                if (queue.Count == 0) { ReleaseDynamic(); return null; }
                var badness = new Dictionary<int, double>(queue.Count);
                foreach (int t in queue) badness[t] = Badness(t);
                queue.Sort((p, r) => badness[p].CompareTo(badness[r]));

                var touched = new bool[nv];
                int done = 0;
                int budget = 20 * queue.Count + 1000;
                string phase = $"Flips (round {round + 1})";

                for (int i = 0; i < queue.Count && budget-- > 0; i++)
                {
                    int t = queue[i];
                    if ((i & 1023) == 0) await b.ReportAsync(phase, Math.Min(1, (double)i / queue.Count));
                    if (!_alive.Items[t] || Badness(t) >= 1) continue;

                    int first = _alive.Count;
                    if (!ImproveAround(t)) continue;
                    done++;

                    for (int n = first; n < _alive.Count; n++)
                    {
                        for (int c = 0; c < 4; c++) touched[_ft.Items[n * 4 + c]] = true;
                        if (_alive.Items[n] && Badness(n) < 1) queue.Add(n);
                    }
                }
                if (done == 0) { ReleaseDynamic(); return null; }
                CompactDynamic();
                CheckStage(phase);
                return touched;
            }

            private bool InRegion(int t, bool[] region)
                => region[_ft.Items[t * 4]] || region[_ft.Items[t * 4 + 1]] || region[_ft.Items[t * 4 + 2]] || region[_ft.Items[t * 4 + 3]];

            /// <summary>The editable mesh (_ft, _alive, _q, _around) from _tets.</summary>
            private void InitDynamic()
            {
                int nv = x.Length;
                int nt = _tets.Length / 4;
                _ft = new GrowList<int>(_tets.Length + 1024);
                _alive = new GrowList<bool>(nt + 256);
                _q = new GrowList<double>(nt + 256);
                _around = new List<int>[nv];
                for (int v = 0; v < nv; v++) _around[v] = new List<int>(24);
                for (int t = 0; t < nt; t++)
                    AddFlipTet(_tets[t * 4], _tets[t * 4 + 1], _tets[t * 4 + 2], _tets[t * 4 + 3], orient: false);
            }

            /// <summary>The living tetrahedra of the editable mesh back into _tets.</summary>
            private void CompactDynamic()
            {
                var result = new GrowList<int>(_ft.Count);
                for (int t = 0; t < _alive.Count; t++)
                    if (_alive.Items[t])
                        for (int c = 0; c < 4; c++) result.Add(_ft.Items[t * 4 + c]);
                _tets = result.ToArray();
                ReleaseDynamic();
            }

            private void ReleaseDynamic()
            {
                _around = [];
                _ft = new();
            }

            private int AddFlipTet(int a, int bb, int c, int d, bool orient)
            {
                if (orient && Vol6(a, bb, c, d) < 0) (a, bb) = (bb, a);
                int t = _alive.Count;
                _ft.Add(a); _ft.Add(bb); _ft.Add(c); _ft.Add(d);
                _alive.Add(true);
                _q.Add(Q(a, bb, c, d));
                _around[a].Add(t); _around[bb].Add(t); _around[c].Add(t); _around[d].Add(t);
                return t;
            }

            private void KillFlipTet(int t)
            {
                _alive.Items[t] = false;
                for (int c = 0; c < 4; c++) _around[_ft.Items[t * 4 + c]].Remove(t);
            }

            private double TQ(int a, int bb, int c)
                => Geometry.TriangleQuality(x[a], y[a], z[a], x[bb], y[bb], z[bb], x[c], y[c], z[c]);

            /// <summary>The two vertices of tetrahedron t other than u and w.</summary>
            private (int, int) OtherTwo(int t, int u, int w)
            {
                int a = -1, bb = -1;
                for (int i = 0; i < 4; i++)
                {
                    int s = _ft.Items[t * 4 + i];
                    if (s == u || s == w) continue;
                    if (a < 0) a = s; else bb = s;
                }
                return (a, bb);
            }

            /// <summary>
            /// How bad tetrahedron t is for the flips, below 1 = to be improved: its quality relative to ImproveBelow and,
            /// with QualityMesh, the quality of its boundary triangles relative to TriangleGood.
            /// </summary>
            private double Badness(int t)
            {
                double q = _q.Items[t] / FlipBelow;
                if (!TriangleAware) return q;
                for (int f = 0; f < 4; f++)
                {
                    int a = _ft.Items[t * 4 + (f + 1) % 4], bb = _ft.Items[t * 4 + (f + 2) % 4], c = _ft.Items[t * 4 + (f + 3) % 4];
                    if (flags[a] == 0 || flags[bb] == 0 || flags[c] == 0) continue;
                    if (IsBoundaryFace(a, bb, c)) q = Math.Min(q, TQ(a, bb, c) / TriangleGood);
                }
                return q;
            }

            private double Vol6(int a, int bb, int c, int d)
                => Geometry.Volume6(x[a], y[a], z[a], x[bb], y[bb], z[bb], x[c], y[c], z[c], x[d], y[d], z[d]);

            private double Q(int a, int bb, int c, int d)
                => Geometry.MeanRatio(x[a], y[a], z[a], x[bb], y[bb], z[bb], x[c], y[c], z[c], x[d], y[d], z[d]);

            private bool HasVertex(int t, int v)
                => _ft.Items[t * 4] == v || _ft.Items[t * 4 + 1] == v || _ft.Items[t * 4 + 2] == v || _ft.Items[t * 4 + 3] == v;

            // ------------------------------------------------------------------ choosing the best operation

            private bool ImproveAround(int t)
            {
                Span<int> v = [_ft.Items[t * 4], _ft.Items[t * 4 + 1], _ft.Items[t * 4 + 2], _ft.Items[t * 4 + 3]];

                double bestGain = FlipGain;
                int bestKind = 0;          // 1 = edge removal, 2 = 2-3 flip
                int bestA = -1, bestB = -1, bestFace = -1;
                Span<int> ring = stackalloc int[MaxRing];
                Span<int> ringTets = stackalloc int[MaxRing];

                for (int e = 0; e < 6; e++)
                {
                    int d = v[EdgeA[e]], ee = v[EdgeB[e]];
                    int n = Ring(d, ee, ring, ringTets, out double sigma);
                    if (n < 3)
                    {
                        double g = BoundaryFlip(d, ee, apply: false);
                        if (g > bestGain) { bestGain = g; bestKind = 3; bestA = d; bestB = ee; }
                        continue;
                    }
                    double old = 1;
                    for (int i = 0; i < n; i++) old = Math.Min(old, _q.Items[ringTets[i]]);
                    double best = BestTriangulation(d, ee, ring[..n], sigma, null);
                    if (best - old > bestGain) { bestGain = best - old; bestKind = 1; bestA = d; bestB = ee; }
                }

                for (int f = 0; f < 4; f++)
                {
                    var (gain, ok) = Flip23(t, f, apply: false);
                    if (ok && gain > bestGain) { bestGain = gain; bestKind = 2; bestFace = f; }
                }

                for (int e = 0; e < 12; e++)
                {
                    // both directions of the 6 edges
                    int from = v[EdgeA[e % 6]], to = v[EdgeB[e % 6]];
                    if (e >= 6) (from, to) = (to, from);
                    double g = CollapseGain(from, to);
                    if (g > bestGain && LinkCondition(from, to) && !_adapting && (_refine is null || _q.Items[t] < _rescueBelow || CollapseKeepsChords(from, to))) { bestGain = g; bestKind = 4; bestA = from; bestB = to; }
                }

                if (bestKind == 1)
                {
                    int n = Ring(bestA, bestB, ring, ringTets, out double sigma);
                    var triangles = new List<(int, int, int)>();
                    BestTriangulation(bestA, bestB, ring[..n], sigma, triangles);
                    for (int i = 0; i < n; i++) KillFlipTet(ringTets[i]);
                    foreach (var (p, q, r) in triangles)
                    {
                        // see BestTriangulation for the orientation
                        if (sigma > 0) { AddFlipTet(p, q, r, bestB, false); AddFlipTet(q, p, r, bestA, false); }
                        else { AddFlipTet(q, p, r, bestB, false); AddFlipTet(p, q, r, bestA, false); }
                    }
                    if (n == 3) b._flips32++; else b._edgeRemovals++;
                    return true;
                }
                if (bestKind == 2)
                {
                    Flip23(t, bestFace, apply: true);
                    b._flips23++;
                    return true;
                }
                if (bestKind == 3)
                {
                    BoundaryFlip(bestA, bestB, apply: true);
                    b._boundaryFlips++;
                    return true;
                }
                if (bestKind == 4)
                {
                    Collapse(bestA, bestB);
                    b._collapses++;
                    return true;
                }
                return false;
            }

            // ------------------------------------------------------------------ edge collapse

            /// <summary>Boundary triangles changed by a collapse may tilt by at most this (degrees).</summary>
            private const double MaxCollapseTiltDegrees = 25;

            /// <summary>True when vertices were removed by collapses (the caller must compact the vertices).</summary>
            public bool VerticesRemoved { get; private set; }

            /// <summary>
            /// Gain of collapsing vertex v into its neighbour w (v disappears, w stays where it is): the tetrahedra
            /// containing both are deleted, in the others v is replaced by w. Allowed only if v lies on a subset of w's
            /// surfaces (so surfaces, curves and corners are kept), all changed tetrahedra stay positive, and changed
            /// boundary triangles tilt less than <see cref="MaxCollapseTiltDegrees"/>. Returns new worst quality around v
            /// minus the old one, or -1. The topology (link condition) is checked separately.
            /// </summary>
            private double CollapseGain(int v, int w)
            {
                if (fixedVertex[v] || (flags[v] & ~flags[w]) != 0) return -1;

                double old = 1, worst = 1;
                foreach (int t in _around[v])
                {
                    old = Math.Min(old, _q.Items[t]);
                    if (HasVertex(t, w)) continue;
                    var (a, bb, c, d) = Replaced(t, v, w);
                    double q = Q(a, bb, c, d);
                    if (!(q > 0)) return -1;
                    worst = Math.Min(worst, q);
                }

                bool quality = TriangleAware;
                if (quality && flags[v] != 0)
                {
                    // old boundary triangles of v, including those that disappear (they contain w)
                    foreach (int t in _around[v])
                        for (int f = 0; f < 4; f++)
                        {
                            int opposite = _ft.Items[t * 4 + f];
                            if (opposite == v) continue;
                            var (a, bb) = OtherTwo(t, v, opposite);
                            if (IsBoundaryFace(v, a, bb)) old = Math.Min(old, TQ(v, a, bb));
                        }
                }

                // boundary triangles of v that survive: (v, a, b) becomes (w, a, b)
                if (flags[v] != 0)
                {
                    double cosLimit = Math.Cos(MaxCollapseTiltDegrees * Math.PI / 180);
                    foreach (int t in _around[v])
                    {
                        if (HasVertex(t, w)) continue;
                        for (int f = 0; f < 4; f++)
                        {
                            int opposite = _ft.Items[t * 4 + f];
                            if (opposite == v) continue;
                            int a = -1, bb = -1;
                            for (int i = 0; i < 4; i++)
                            {
                                int u = _ft.Items[t * 4 + i];
                                if (u == v || u == opposite) continue;
                                if (a < 0) a = u; else bb = u;
                            }
                            if (!IsBoundaryFace(v, a, bb)) continue;
                            if (quality) worst = Math.Min(worst, TQ(w, a, bb));
                            var before = OutwardNormal(v, a, bb, opposite);
                            var after = OutwardNormal(w, a, bb, opposite);
                            double nb = Math.Sqrt(Dot(before, before)), na = Math.Sqrt(Dot(after, after));
                            if (!(nb > 0 && na > 0) || Dot(before, after) / (nb * na) < cosLimit) return -1;
                        }
                    }
                }
                return worst - old;
            }

            private (int, int, int, int) Replaced(int t, int v, int w)
            {
                int a = _ft.Items[t * 4], bb = _ft.Items[t * 4 + 1], c = _ft.Items[t * 4 + 2], d = _ft.Items[t * 4 + 3];
                return (a == v ? w : a, bb == v ? w : bb, c == v ? w : c, d == v ? w : d);
            }

            /// <summary>Is (a, bb, c) a face of exactly one tetrahedron?</summary>
            private bool IsBoundaryFace(int a, int bb, int c)
            {
                int count = 0;
                foreach (int t in _around[a])
                    if (HasVertex(t, bb) && HasVertex(t, c) && ++count > 1) return false;
                return count == 1;
            }

            /// <summary>
            /// Link condition for collapsing edge v-w: Lk(v) ∩ Lk(w) = Lk(vw), compared on vertices, edges and triangles.
            /// The boundary is closed with a virtual vertex ∞ (-1) joined to every boundary vertex, edge and triangle, so
            /// the test also keeps the boundary a manifold. When it holds, the collapse gives a valid tetrahedralization.
            /// </summary>
            private bool LinkCondition(int v, int w)
            {
                var (vv, ve, vt) = Link(v);
                var (wv, we, wt) = Link(w);
                vv.IntersectWith(wv);
                ve.IntersectWith(we);
                vt.IntersectWith(wt);
                if (vt.Count != 0) return false;           // the link of an edge has no triangles

                // link of the edge v-w
                var ev = new HashSet<int>();
                var ee = new HashSet<(int, int)>();
                foreach (int t in _around[v])
                {
                    if (!HasVertex(t, w)) continue;
                    int c = -1, d = -1;
                    for (int i = 0; i < 4; i++)
                    {
                        int u = _ft.Items[t * 4 + i];
                        if (u == v || u == w) continue;
                        if (c < 0) c = u; else d = u;
                    }
                    ev.Add(c); ev.Add(d);
                    ee.Add(Pair(c, d));
                    if (IsBoundaryFace(v, w, c)) { ev.Add(-1); ee.Add(Pair(c, -1)); }
                    if (IsBoundaryFace(v, w, d)) { ev.Add(-1); ee.Add(Pair(d, -1)); }
                }
                return vv.SetEquals(ev) && ve.SetEquals(ee);
            }

            private (HashSet<int> V, HashSet<(int, int)> E, HashSet<(int, int, int)> T) Link(int v)
            {
                var vs = new HashSet<int>();
                var es = new HashSet<(int, int)>();
                var ts = new HashSet<(int, int, int)>();
                Span<int> o = stackalloc int[3];
                foreach (int t in _around[v])
                {
                    int n = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        int u = _ft.Items[t * 4 + i];
                        if (u != v) o[n++] = u;
                    }
                    vs.Add(o[0]); vs.Add(o[1]); vs.Add(o[2]);
                    es.Add(Pair(o[0], o[1])); es.Add(Pair(o[1], o[2])); es.Add(Pair(o[0], o[2]));
                    ts.Add(Triple(o[0], o[1], o[2]));
                    // faces (v, a, b) on the boundary: the cone to ∞
                    for (int i = 0; i < 3; i++)
                    {
                        int a = o[i], bb = o[(i + 1) % 3];
                        if (!IsBoundaryFace(v, a, bb)) continue;
                        vs.Add(-1);
                        es.Add(Pair(a, -1)); es.Add(Pair(bb, -1));
                        ts.Add(Triple(a, bb, -1));
                    }
                }
                return (vs, es, ts);
            }

            private static (int, int) Pair(int a, int c) => a < c ? (a, c) : (c, a);

            private static (int, int, int) Triple(int a, int bb, int c)
            {
                if (a > bb) (a, bb) = (bb, a);
                if (bb > c) (bb, c) = (c, bb);
                if (a > bb) (a, bb) = (bb, a);
                return (a, bb, c);
            }

            private void Collapse(int v, int w)
            {
                var tets = _around[v].ToArray();
                bool boundary = flags[v] != 0;
                foreach (int t in tets) KillFlipTet(t);
                foreach (int t in tets)
                {
                    if (HasVertex(t, w)) continue;
                    var (a, bb, c, d) = Replaced(t, v, w);
                    AddFlipTet(a, bb, c, d, false);       // orientation is kept: v's position is just replaced by w's
                }
                VerticesRemoved = true;
                if (boundary || IsOnBoundary(w)) BoundaryChanged = true;
            }

            private bool IsOnBoundary(int w) => flags[w] != 0;

            // ------------------------------------------------------------------ boundary flips

            /// <summary>Two boundary triangles may be flipped only if they bend less than this (degrees).</summary>
            private const double MaxBoundaryBendDegrees = 20;

            /// <summary>True when a boundary flip changed the boundary faces.</summary>
            public bool BoundaryChanged { get; private set; }

            /// <summary>
            /// Boundary edge p-q between two boundary triangles (p, q, v0) and (q, p, vk) on the same surface, with the fan
            /// of tetrahedra (p, q, v_i, v_i+1) around it. The fan is replaced by the best triangulation of the polygon
            /// v0..vk, each triangle joined with p and with q; the boundary then has the triangles (p, v0, vk) and
            /// (q, vk, v0) instead: the 2-2 flip of the surface triangles. With a fan of one tetrahedron that tetrahedron is
            /// a flat cap on the boundary and is simply removed. Allowed only when all 4 vertices lie on a common surface,
            /// both pairs of triangles bend less than <see cref="MaxBoundaryBendDegrees"/> (so the boundary hardly moves and
            /// feature edges are never flipped) and the edge v0-vk does not exist yet. Returns the gain (new worst quality
            /// minus old worst), or -1 if not possible; with <paramref name="apply"/> it is done.
            /// </summary>
            private double BoundaryFlip(int p, int q, bool apply, bool forAngles = false)
            {
                Span<int> ring = stackalloc int[MaxRing];
                Span<int> ringTets = stackalloc int[MaxRing];
                int m = OpenRing(p, q, ring, ringTets, out double sigma);
                if (m < 2) return -1;
                int v0 = ring[0], vk = ring[m - 1];

                if ((flags[p] & flags[q] & flags[v0] & flags[vk]) == 0) return -1;
                if (fixedVertex[p] || fixedVertex[q] || fixedVertex[v0] || fixedVertex[vk]) return -1;
                if (m == 2 && (_around[p].Count == 1 || _around[q].Count == 1)) return -1;   // p or q would be left alone
                if (m >= 3 && EdgeExists(v0, vk)) return -1;

                // outward normals of the old boundary triangles, then of the new ones
                var n1 = OutwardNormal(p, q, v0, ring[1]);
                var n2 = OutwardNormal(p, q, vk, ring[m - 2]);
                if (!SmallBend(n1, n2)) return -1;
                var avg = (n1.X + n2.X, n1.Y + n2.Y, n1.Z + n2.Z);
                var m1 = Normal(p, v0, vk);
                var m2 = Normal(q, vk, v0);
                if (Dot(m1, avg) < 0) m1 = (-m1.X, -m1.Y, -m1.Z);
                if (Dot(m2, avg) < 0) m2 = (-m2.X, -m2.Y, -m2.Z);
                if (!SmallBend(m1, avg) || !SmallBend(m2, avg)) return -1;

                double old = 1;
                for (int i = 0; i < m - 1; i++) old = Math.Min(old, _q.Items[ringTets[i]]);
                double worst = m >= 3 ? BestTriangulation(p, q, ring[..m], sigma, null) : 1;
                double gain;
                if (forAngles)
                {
                    // for the smallest angle of the two boundary triangles; the tetrahedra must not get worse (or stay good)
                    if (m < 3) return -1;                       // no flat caps removed here
                    double oldAngle = Math.Min(MinAngle(p, q, v0), MinAngle(p, q, vk));
                    double newAngle = Math.Min(MinAngle(p, v0, vk), MinAngle(q, vk, v0));
                    if (!(newAngle > oldAngle + AngleFlipGain)) return -1;
                    if (!(worst > 0) || worst < Math.Min(old, FlipBelow)) return -1;
                    gain = newAngle - oldAngle;
                }
                else
                {
                    if (TriangleAware)
                    {
                        old = Math.Min(old, Math.Min(TQ(p, q, v0), TQ(p, q, vk)));
                        worst = Math.Min(worst, Math.Min(TQ(p, v0, vk), TQ(q, vk, v0)));
                    }
                    if (!(worst > 0)) return -1;
                    gain = worst - old;
                }
                // during refinement the new boundary edge v0-vk must stay within the tolerance (unless a tetrahedron is very bad)
                if (_refine is not null && !(old < _rescueBelow) && !ChordOk(v0, vk, flags[p] & flags[q] & flags[v0] & flags[vk])) return -1;
                if (!apply) return gain;

                var triangles = new List<(int, int, int)>();
                if (m >= 3) BestTriangulation(p, q, ring[..m], sigma, triangles);
                for (int i = 0; i < m - 1; i++) KillFlipTet(ringTets[i]);
                foreach (var (a, bb, c) in triangles)
                {
                    if (sigma > 0) { AddFlipTet(a, bb, c, q, false); AddFlipTet(bb, a, c, p, false); }
                    else { AddFlipTet(bb, a, c, q, false); AddFlipTet(a, bb, c, p, false); }
                }
                BoundaryChanged = true;
                return gain;
            }

            /// <summary>An angle flip must raise the smallest angle of the two boundary triangles at least this much (radians, 1°).</summary>
            private const double AngleFlipGain = Math.PI / 180;

            private double MinAngle(int a, int bb, int c)
                => Geometry.TriangleMinAngle(x[a], y[a], z[a], x[bb], y[bb], z[bb], x[c], y[c], z[c]);

            /// <summary>
            /// The open fan around boundary edge p-q: vertices ring[0..m-1] in order, tetrahedra ringTets[i] =
            /// (p, q, ring[i], ring[i+1]). Returns m (number of ring vertices), 0 if it is not a single open chain.
            /// </summary>
            private int OpenRing(int p, int q, Span<int> ring, Span<int> ringTets, out double sigma)
            {
                sigma = 0;
                Span<int> pa = stackalloc int[MaxRing], pb = stackalloc int[MaxRing], pt = stackalloc int[MaxRing];
                int n = 0;
                foreach (int t in _around[p])
                {
                    if (!HasVertex(t, q)) continue;
                    if (n == MaxRing - 1) return 0;
                    int o1 = -1, o2 = -1;
                    for (int c = 0; c < 4; c++)
                    {
                        int u = _ft.Items[t * 4 + c];
                        if (u == p || u == q) continue;
                        if (o1 < 0) o1 = u; else o2 = u;
                    }
                    pa[n] = o1; pb[n] = o2; pt[n] = t; n++;
                }
                if (n == 0) return 0;

                // the chain starts at a vertex used by one pair only
                int start = -1, ends = 0;
                for (int i = 0; i < 2 * n; i++)
                {
                    int u = i < n ? pa[i] : pb[i - n], uses = 0;
                    for (int j = 0; j < n; j++) uses += (pa[j] == u ? 1 : 0) + (pb[j] == u ? 1 : 0);
                    if (uses == 1) { ends++; start = u; }
                }
                if (ends != 2) return 0;

                Span<bool> used = stackalloc bool[MaxRing];
                ring[0] = start;
                for (int k = 0; k < n; k++)
                {
                    int found = -1;
                    for (int j = 0; j < n && found < 0; j++)
                    {
                        if (used[j]) continue;
                        if (pa[j] == ring[k]) { found = j; ring[k + 1] = pb[j]; }
                        else if (pb[j] == ring[k]) { found = j; ring[k + 1] = pa[j]; }
                    }
                    if (found < 0) return 0;
                    used[found] = true;
                    ringTets[k] = pt[found];
                }
                sigma = Math.Sign(Vol6(p, q, ring[0], ring[1]));
                return sigma == 0 ? 0 : n + 1;
            }

            private bool EdgeExists(int a, int c)
            {
                foreach (int t in _around[a])
                    if (HasVertex(t, c)) return true;
                return false;
            }

            private (double X, double Y, double Z) Normal(int a, int bb, int c)
            {
                double ux = x[bb] - x[a], uy = y[bb] - y[a], uz = z[bb] - z[a];
                double vx = x[c] - x[a], vy = y[c] - y[a], vz = z[c] - z[a];
                return (uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
            }

            /// <summary>Normal of triangle (a, bb, c) pointing away from the tetrahedron's fourth vertex.</summary>
            private (double X, double Y, double Z) OutwardNormal(int a, int bb, int c, int inner)
            {
                var n = Normal(a, bb, c);
                double side = n.X * (x[inner] - x[a]) + n.Y * (y[inner] - y[a]) + n.Z * (z[inner] - z[a]);
                return side > 0 ? (-n.X, -n.Y, -n.Z) : n;
            }

            private static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) c)
                => a.X * c.X + a.Y * c.Y + a.Z * c.Z;

            private static bool SmallBend((double X, double Y, double Z) a, (double X, double Y, double Z) c)
            {
                double na = Math.Sqrt(Dot(a, a)), nc = Math.Sqrt(Dot(c, c));
                if (!(na > 0 && nc > 0)) return false;
                return Dot(a, c) / (na * nc) > Math.Cos(MaxBoundaryBendDegrees * Math.PI / 180);
            }

            /// <summary>
            /// The ring of vertices around the interior edge d-e, in order, and the tetrahedra around it
            /// (ringTets[i] = (d, e, ring[i], ring[i+1])). sigma = orientation sign of (d, e, ring[0], ring[1]).
            /// Returns 0 when the edge is on the boundary, has too many tetrahedra, or the ring is not a simple cycle.
            /// </summary>
            private int Ring(int d, int e, Span<int> ring, Span<int> ringTets, out double sigma)
            {
                sigma = 0;
                Span<int> pa = stackalloc int[MaxRing], pb = stackalloc int[MaxRing], pt = stackalloc int[MaxRing];
                int n = 0;
                foreach (int t in _around[d])
                {
                    if (!HasVertex(t, e)) continue;
                    if (n == MaxRing) return 0;
                    int o1 = -1, o2 = -1;
                    for (int c = 0; c < 4; c++)
                    {
                        int u = _ft.Items[t * 4 + c];
                        if (u == d || u == e) continue;
                        if (o1 < 0) o1 = u; else o2 = u;
                    }
                    pa[n] = o1; pb[n] = o2; pt[n] = t; n++;
                }
                if (n < 3) return 0;

                // chain the pairs into a cycle
                Span<bool> used = stackalloc bool[MaxRing];
                ring[0] = pa[0]; ring[1] = pb[0]; ringTets[0] = pt[0]; used[0] = true;
                for (int k = 1; k < n; k++)
                {
                    int last = ring[k], found = -1;
                    for (int j = 0; j < n && found < 0; j++)
                    {
                        if (used[j]) continue;
                        if (pa[j] == last) { found = j; if (k + 1 < n) ring[k + 1] = pb[j]; else if (pb[j] != ring[0]) return 0; }
                        else if (pb[j] == last) { found = j; if (k + 1 < n) ring[k + 1] = pa[j]; else if (pa[j] != ring[0]) return 0; }
                    }
                    if (found < 0) return 0;          // open chain: boundary edge
                    used[found] = true;
                    ringTets[k] = pt[found];
                }

                sigma = Math.Sign(Vol6(d, e, ring[0], ring[1]));
                return sigma == 0 ? 0 : n;
            }

            /// <summary>
            /// Best triangulation of the ring (maximising the worst of the new tetrahedra), Klincsek's dynamic programming.
            /// With the axis d → e pointing up and the ring counter-clockwise (sigma &gt; 0), triangle (p, q, r) taken in
            /// ring order gives the tetrahedra (p, q, r, e) and (q, p, r, d), both positively oriented; for sigma &lt; 0 the
            /// first two vertices are swapped. Returns the worst quality (-1 if no valid triangulation); fills
            /// <paramref name="triangles"/> when given.
            /// </summary>
            private double BestTriangulation(int d, int e, ReadOnlySpan<int> ring, double sigma, List<(int, int, int)>? triangles)
            {
                int n = ring.Length;
                Span<double> best = stackalloc double[MaxRing * MaxRing];
                Span<int> split = stackalloc int[MaxRing * MaxRing];

                for (int len = 2; len < n; len++)
                {
                    for (int i = 0; i + len < n; i++)
                    {
                        int j = i + len;
                        double value = -2;
                        int arg = -1;
                        for (int k = i + 1; k < j; k++)
                        {
                            double left = k - i >= 2 ? best[i * MaxRing + k] : 1;
                            double right = j - k >= 2 ? best[k * MaxRing + j] : 1;
                            double m = Math.Min(left, right);
                            if (m <= value) continue;
                            int p = ring[i], q = ring[k], r = ring[j];
                            double qe = sigma > 0 ? Q(p, q, r, e) : Q(q, p, r, e);
                            double qd = sigma > 0 ? Q(q, p, r, d) : Q(p, q, r, d);
                            m = Math.Min(m, Math.Min(qe, qd));
                            if (m > value) { value = m; arg = k; }
                        }
                        best[i * MaxRing + j] = value;
                        split[i * MaxRing + j] = arg;
                    }
                }

                double result = best[n - 1];
                if (triangles is not null && result > 0)
                {
                    // walk the split table: sub-polygons ring[i..j] still to triangulate
                    Span<(int I, int J)> stack = stackalloc (int, int)[MaxRing];
                    int top = 0;
                    stack[top++] = (0, n - 1);
                    while (top > 0)
                    {
                        var (i, j) = stack[--top];
                        if (j - i < 2) continue;
                        int k = split[i * MaxRing + j];
                        triangles.Add((ring[i], ring[k], ring[j]));
                        stack[top++] = (i, k);
                        stack[top++] = (k, j);
                    }
                }
                return result;
            }

            /// <summary>
            /// 2-3 flip of face f of tetrahedron t (the face opposite its vertex f). Returns the gain (new worst quality
            /// minus old worst) and whether the flip is possible; with <paramref name="apply"/> it is done.
            /// </summary>
            private (double Gain, bool Ok) Flip23(int t, int f, bool apply)
            {
                int d = _ft.Items[t * 4 + f];
                int a = _ft.Items[t * 4 + (f + 1) % 4], bb = _ft.Items[t * 4 + (f + 2) % 4], c = _ft.Items[t * 4 + (f + 3) % 4];

                int other = -1;
                foreach (int s in _around[a])
                    if (s != t && HasVertex(s, bb) && HasVertex(s, c)) { other = s; break; }
                if (other < 0) return (0, false);          // boundary face

                int e = -1;
                for (int i = 0; i < 4; i++)
                {
                    int u = _ft.Items[other * 4 + i];
                    if (u != a && u != bb && u != c) e = u;
                }

                // the new edge d-e must go through the face: the three new tetrahedra have the same orientation
                double v1 = Vol6(d, e, a, bb), v2 = Vol6(d, e, bb, c), v3 = Vol6(d, e, c, a);
                if (!(v1 > 0 && v2 > 0 && v3 > 0) && !(v1 < 0 && v2 < 0 && v3 < 0)) return (0, false);
                if (v1 < 0) (d, e) = (e, d);

                double newWorst = Math.Min(Q(d, e, a, bb), Math.Min(Q(d, e, bb, c), Q(d, e, c, a)));
                double oldWorst = Math.Min(_q.Items[t], _q.Items[other]);
                if (apply)
                {
                    KillFlipTet(t);
                    KillFlipTet(other);
                    AddFlipTet(d, e, a, bb, false);
                    AddFlipTet(d, e, bb, c, false);
                    AddFlipTet(d, e, c, a, false);
                }
                return (newWorst - oldWorst, true);
            }
        }
    }
}
