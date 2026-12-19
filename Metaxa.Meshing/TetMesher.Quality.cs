using System.Numerics;

namespace Metaxa.Meshing;

public static partial class TetMesher
{
    private sealed partial class Builder
    {
        /// <summary>
        /// 5) Quality improvement of the final mesh.
        ///  a) Exact placement: every boundary vertex is moved onto its surfaces: one (Newton along the gradient), two
        ///     (onto their intersection curve) or three (the corner).
        ///  b) Smoothing (Gauss-Seidel): an interior vertex goes to the average of its neighbours, a surface vertex to
        ///     the average of its neighbours on the same surface (projected back), a vertex on a curve to the average of
        ///     its two neighbours on that curve (projected back); corners stay. A move is kept only if the worst
        ///     tetrahedron around the vertex improves.
        ///  c) Flips (TetMesher.Flips.cs): edge removal and 2-3 flips around bad tetrahedra, followed by smoothing of
        ///     the vertices involved; repeated a few rounds.
        /// Nothing gets inverted and boundary faces are never changed.
        /// </summary>
        private sealed partial class QualityStage(Builder b, double[] x, double[] y, double[] z, ulong[] flags, bool[] fixedVertex, int[] tets)
        {
            private const int PlacementPasses = 3;

            /// <summary>A smoothing move must improve the worst quality around the vertex at least this much.</summary>
            private const double MinGain = 1e-4;

            /// <summary>Boundary vertex whose elements are all good: a move must raise the mean of its triangles this much.</summary>
            private const double MeanGain = 2e-3;

            /// <summary>Boundary vertices whose worst element (triangles included) is above this are not moved for the mean.</summary>
            private const double TriangleGood = 0.8;

            /// <summary>Exact placement is kept if the worst tetrahedron stays above this, or keeps half its quality.</summary>
            private const double PlacementMinQuality = 0.05;

            /// <summary>Boundary triangles count in smoothing and flips: with QualityMesh, and always during curvature refinement.</summary>
            private bool TriangleAware => b._s.QualityMesh || _refine is not null;

            private int[] _tets = tets;
            private Adjacency _tetsOf;
            private Adjacency _neighbours;

            /// <summary>The tetrahedra after the flips.</summary>
            public int[] Tets => _tets;

            public async Task RunAsync()
            {
                int nv = x.Length;
                BuildAdjacency();
                _unplaced = new bool[nv];
                await PlaceAsync(PlacementPasses, false, false);

                var all = new bool[nv];
                Array.Fill(all, true);
                await SmoothAsync(all, b._s.SmoothingPasses, "Smoothing");

                // vertices whose placement was refused: again now that smoothing made room, then at any valid position
                // (the boundary must be exact; the flips below improve the tetrahedra around them)
                if (_unplacedCount > 0) await PlaceAsync(1, true, false);
                if (_unplacedCount > 0) await PlaceAsync(1, true, true);

                for (int round = 0; round < b._s.FlipRounds; round++)
                {
                    var touched = await FlipAsync(round);
                    if (touched is null) break;
                    BuildAdjacency();
                    await SmoothAsync(touched, Math.Max(2, b._s.SmoothingPasses / 2), "Smoothing after flips");
                    if (_unplacedCount > 0) await PlaceAsync(1, true, true);
                }
            }

            /// <summary>With <see cref="MeshSettings.CheckEachStage"/>: every tetrahedron must have a positive volume.</summary>
            private void CheckStage(string stage) => CheckVolumes(stage, b._s, x, y, z, _tets);

            private void BuildAdjacency()
            {
                _tetsOf = Adjacency.VertexTets(_tets, x.Length);
                _neighbours = Adjacency.VertexNeighbours(_tets, _tetsOf, x.Length);
                if (TriangleAware) BuildBoundaryTriangles();
            }

            // ------------------------------------------------------------------ a) exact placement

            /// <summary>Boundary vertices whose last placement was refused (still off their surfaces), and their number.</summary>
            private bool[] _unplaced = [];
            private int _unplacedCount;

            /// <summary>
            /// Moves boundary vertices onto their surfaces (corners first, then curves, then surfaces). A move is kept if the
            /// worst tetrahedron around stays above <see cref="PlacementMinQuality"/> or keeps half its quality; with
            /// <paramref name="anyValid"/> if nothing inverts. <paramref name="onlyUnplaced"/>: only the vertices refused before.
            /// </summary>
            private async Task PlaceAsync(int passes, bool onlyUnplaced, bool anyValid)
            {
                int nv = x.Length;
                double maxMove = 0.5 * b._h;
                var surfaces = new int[3];

                for (int pass = 0; pass < passes; pass++)
                {
                    for (int order = 3; order >= 1; order--)
                    {
                        for (int v = 0; v < nv; v++)
                        {
                            if ((v & 4095) == 0) await b.ReportAsync("Placing on surfaces", (pass + (3 - order + (double)v / nv) / 3) / passes);
                            if (fixedVertex[v] || flags[v] == 0 || (onlyUnplaced && !_unplaced[v])) continue;
                            int n = BitOperations.PopCount(flags[v]);
                            if (Math.Min(n, 3) != order) continue;

                            int count = SurfacesOf(flags[v], surfaces);
                            double px = x[v], py = y[v], pz = z[v];
                            bool placed = false;
                            if (b.Project(surfaces.AsSpan(0, count), ref px, ref py, ref pz)
                                && Math.Abs(px - x[v]) + Math.Abs(py - y[v]) + Math.Abs(pz - z[v]) <= maxMove)
                            {
                                if (px == x[v] && py == y[v] && pz == z[v]) placed = true;
                                else
                                {
                                    double before = Worst(v, x[v], y[v], z[v], -2);
                                    double after = Worst(v, px, py, pz, -2);
                                    if (after > 0 && (anyValid || after >= PlacementMinQuality || after >= 0.5 * before))
                                    {
                                        x[v] = px; y[v] = py; z[v] = pz;
                                        placed = true;
                                    }
                                }
                            }
                            if (placed == _unplaced[v]) { _unplaced[v] = !placed; _unplacedCount += placed ? -1 : 1; }
                        }
                    }
                }
                CheckStage(anyValid ? "placement at any valid position" : "placement");
            }

            // ------------------------------------------------------------------ b) smoothing

            /// <summary>
            /// Smoothing passes over the "active" vertices: first those given, later only those with a neighbour (or
            /// themselves) moved in the previous pass. The BCC interior is already optimal, so it drops out quickly.
            /// </summary>
            private async Task SmoothAsync(bool[] initial, int passes, string phase)
            {
                int nv = x.Length;
                double maxMove = 0.5 * b._h;
                double negligible = 1e-4 * b._h;
                var surfaces = new int[3];
                var jac = new double[9];               // gradients of the surfaces at the vertex, reused by its candidates
                var active = initial;
                var next = new bool[nv];

                for (int pass = 0; pass < passes; pass++)
                {
                    Array.Clear(next);
                    int moved = 0;
                    for (int v = 0; v < nv; v++)
                    {
                        if ((v & 4095) == 0) await b.ReportAsync(phase, (pass + (double)v / nv) / passes);
                        if (!active[v] || fixedVertex[v]) continue;
                        ulong f = flags[v];
                        int n = BitOperations.PopCount(f);
                        if (n >= 3) continue;                       // corners stay

                        // average of the neighbours lying on all surfaces of v
                        double ax = 0, ay = 0, az = 0;
                        int m = 0;
                        foreach (int w in _neighbours.Of(v))
                        {
                            if ((flags[w] & f) != f) continue;
                            ax += x[w]; ay += y[w]; az += z[w];
                            m++;
                        }
                        if (m == 0 || (n == 2 && m < 2)) continue;
                        ax /= m; ay /= m; az /= m;

                        // after a refinement the edges are no longer about one cell: the limits follow the shortest edge at v
                        double moveLimit = maxMove, tiny = negligible;
                        if (_refine is not null)
                        {
                            double shortest = double.PositiveInfinity;
                            foreach (int w in _neighbours.Of(v)) shortest = Math.Min(shortest, Length(v, w));
                            moveLimit = Math.Min(maxMove, 0.5 * shortest);
                            tiny = Math.Min(negligible, 1e-4 * shortest);
                        }
                        if (Math.Abs(ax - x[v]) + Math.Abs(ay - y[v]) + Math.Abs(az - z[v]) < tiny) continue;

                        bool quality = TriangleAware;
                        double before = quality ? WorstWithBoundary(v, x[v], y[v], z[v], -2) : Worst(v, x[v], y[v], z[v], -2);
                        int count = SurfacesOf(f, surfaces);
                        bool chord = count > 0 && b.SurfaceGradients(surfaces.AsSpan(0, count), x[v], y[v], z[v], jac);

                        // targets: the average of the neighbours; for a surface vertex also the area-weighted centroid
                        // of its boundary triangles (evens out the triangles). Each with a full and a half step.
                        int targets = 1;
                        double cx = 0, cy = 0, cz = 0;
                        if (quality && n == 1 && BoundaryCentroid(v, out cx, out cy, out cz)) targets = 2;

                        // Two modes. Something bad around v (below ImproveBelow): maximise the worst element. All good and v on
                        // the boundary: maximise the mean quality of its triangles, keeping every element above ImproveBelow.
                        double good = b._s.ImproveBelow;
                        bool meanMode = quality && n >= 1 && before >= good;
                        if (meanMode && before >= TriangleGood) continue;          // its triangles are fine already
                        double bestQ = meanMode ? TriangleMean(v, x[v], y[v], z[v]) + MeanGain : before + MinGain;
                        double bx = 0, by = 0, bz = 0;
                        bool found = false;
                        // candidates in order: the centroid (if any), the average, half a step to the average;
                        // the first that improves is taken (each costs a projection)
                        for (int k = 2 - targets; k < 3 && !found; k++)
                        {
                            bool centroid = k == 0;
                            double tx = centroid ? cx : ax, ty = centroid ? cy : ay, tz = centroid ? cz : az;
                            double t = k < 2 ? 1 : 0.5;
                            {
                                double px = x[v] + t * (tx - x[v]), py = y[v] + t * (ty - y[v]), pz = z[v] + t * (tz - z[v]);
                                if (count > 0)
                                {
                                    if (!(chord
                                        ? b.ProjectChord(surfaces.AsSpan(0, count), jac, ref px, ref py, ref pz)
                                        : b.Project(surfaces.AsSpan(0, count), ref px, ref py, ref pz))) continue;
                                    if (Math.Abs(px - x[v]) + Math.Abs(py - y[v]) + Math.Abs(pz - z[v]) > moveLimit) continue;
                                }
                                double after;
                                if (meanMode)
                                {
                                    if (WorstWithBoundary(v, px, py, pz, good) <= good) continue;
                                    after = TriangleMean(v, px, py, pz);
                                }
                                else after = quality ? WorstWithBoundary(v, px, py, pz, bestQ) : Worst(v, px, py, pz, bestQ);
                                // during refinement a curve vertex must keep its curve edges within the tolerance (unless
                                // a tetrahedron around it is very bad)
                                if (after > bestQ && (_refine is null || n != 2 || before < _rescueBelow || CurveChordOk(v, f, px, py, pz)))
                                {
                                    bestQ = after; bx = px; by = py; bz = pz; found = true;
                                }
                            }
                        }
                        if (found)
                        {
                            x[v] = bx; y[v] = by; z[v] = bz;
                            next[v] = true;
                            foreach (int w in _neighbours.Of(v)) next[w] = true;
                            moved++;
                        }
                    }
                    if (moved == 0) break;
                    (active, next) = (next, active == initial ? new bool[nv] : active);
                }
                CheckStage(phase);
            }

            // ------------------------------------------------------------------ boundary triangles

            private int[] _btri = [];            // 3 vertex ids per boundary triangle
            private int[] _btriStart = [];       // triangles of vertex v: _btriList[_btriStart[v] .. _btriStart[v + 1]]
            private int[] _btriList = [];

            /// <summary>Boundary triangles of the current tetrahedra (faces of one tetrahedron only) and the triangles of each vertex.</summary>
            private void BuildBoundaryTriangles()
            {
                int nv = x.Length, nt = _tets.Length / 4;
                var tri = new GrowList<int>(1024);
                for (int t = 0; t < nt; t++)
                {
                    for (int f = 0; f < 4; f++)
                    {
                        int a = _tets[t * 4 + (f + 1) % 4], c = _tets[t * 4 + (f + 2) % 4], d = _tets[t * 4 + (f + 3) % 4];
                        if (flags[a] == 0 || flags[c] == 0 || flags[d] == 0) continue;    // not all on the boundary
                        bool shared = false;
                        foreach (int s in _tetsOf.Of(a))
                        {
                            if (s == t) continue;
                            if (HasVertexT(s, c) && HasVertexT(s, d)) { shared = true; break; }
                        }
                        if (shared) continue;
                        tri.Add(a); tri.Add(c); tri.Add(d);
                    }
                }
                _btri = tri.ToArray();

                _btriStart = new int[nv + 1];
                foreach (int v in _btri) _btriStart[v + 1]++;
                for (int v = 0; v < nv; v++) _btriStart[v + 1] += _btriStart[v];
                _btriList = new int[_btri.Length];
                var fill = (int[])_btriStart.Clone();
                for (int i = 0; i < _btri.Length; i++) _btriList[fill[_btri[i]]++] = i / 3;
            }

            private bool HasVertexT(int t, int v)
                => _tets[t * 4] == v || _tets[t * 4 + 1] == v || _tets[t * 4 + 2] == v || _tets[t * 4 + 3] == v;

            /// <summary>
            /// Worst of the tetrahedra around v (mean ratio) and of the boundary triangles around v (4√3·area / Σ l²),
            /// with v at (px, py, pz); -1 if a tetrahedron inverts. Same early exit as <see cref="Worst"/>.
            /// </summary>
            private double WorstWithBoundary(int v, double px, double py, double pz, double stopAtOrBelow)
            {
                double worst = Worst(v, px, py, pz, stopAtOrBelow);
                if (worst <= stopAtOrBelow || flags[v] == 0) return worst;
                for (int i = _btriStart[v]; i < _btriStart[v + 1]; i++)
                {
                    int f = _btriList[i];
                    int a = _btri[f * 3], c = _btri[f * 3 + 1], d = _btri[f * 3 + 2];
                    double q = Geometry.TriangleQuality(
                        a == v ? px : x[a], a == v ? py : y[a], a == v ? pz : z[a],
                        c == v ? px : x[c], c == v ? py : y[c], c == v ? pz : z[c],
                        d == v ? px : x[d], d == v ? py : y[d], d == v ? pz : z[d]);
                    if (q < worst) worst = q;
                    if (worst <= stopAtOrBelow) return worst;
                }
                return worst;
            }

            /// <summary>Mean quality of the boundary triangles around v with v at (px, py, pz).</summary>
            private double TriangleMean(int v, double px, double py, double pz)
            {
                double sum = 0;
                int count = 0;
                for (int i = _btriStart[v]; i < _btriStart[v + 1]; i++)
                {
                    int f = _btriList[i];
                    int a = _btri[f * 3], c = _btri[f * 3 + 1], d = _btri[f * 3 + 2];
                    sum += Geometry.TriangleQuality(
                        a == v ? px : x[a], a == v ? py : y[a], a == v ? pz : z[a],
                        c == v ? px : x[c], c == v ? py : y[c], c == v ? pz : z[c],
                        d == v ? px : x[d], d == v ? py : y[d], d == v ? pz : z[d]);
                    count++;
                }
                return count > 0 ? sum / count : 1;
            }

            /// <summary>Area-weighted centroid of the boundary triangles around v; false if v has none.</summary>
            private bool BoundaryCentroid(int v, out double cx, out double cy, out double cz)
            {
                cx = cy = cz = 0;
                double total = 0;
                for (int i = _btriStart[v]; i < _btriStart[v + 1]; i++)
                {
                    int f = _btriList[i];
                    int a = _btri[f * 3], c = _btri[f * 3 + 1], d = _btri[f * 3 + 2];
                    double ux = x[c] - x[a], uy = y[c] - y[a], uz = z[c] - z[a];
                    double wx = x[d] - x[a], wy = y[d] - y[a], wz = z[d] - z[a];
                    double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                    double area = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    cx += area * (x[a] + x[c] + x[d]) / 3;
                    cy += area * (y[a] + y[c] + y[d]) / 3;
                    cz += area * (z[a] + z[c] + z[d]) / 3;
                    total += area;
                }
                if (!(total > 0)) return false;
                cx /= total; cy /= total; cz /= total;
                return true;
            }

            /// <summary>
            /// Worst mean ratio of the tetrahedra around v with v at (px, py, pz); -1 if one of them inverts.
            /// Stops as soon as it is known to be at most <paramref name="stopAtOrBelow"/> (the move would be rejected anyway).
            /// </summary>
            private double Worst(int v, double px, double py, double pz, double stopAtOrBelow)
            {
                double worst = 1;
                foreach (int t in _tetsOf.Of(v))
                {
                    int a = _tets[t * 4], c1 = _tets[t * 4 + 1], c2 = _tets[t * 4 + 2], d = _tets[t * 4 + 3];
                    double q = Geometry.MeanRatio(
                        a == v ? px : x[a], a == v ? py : y[a], a == v ? pz : z[a],
                        c1 == v ? px : x[c1], c1 == v ? py : y[c1], c1 == v ? pz : z[c1],
                        c2 == v ? px : x[c2], c2 == v ? py : y[c2], c2 == v ? pz : z[c2],
                        d == v ? px : x[d], d == v ? py : y[d], d == v ? pz : z[d]);
                    if (q < worst) worst = q;
                    if (worst < 0) return -1;
                    if (worst <= stopAtOrBelow) return worst;
                }
                return worst;
            }
        }
    }
}
