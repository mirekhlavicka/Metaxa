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

            /// <summary>Exact placement is kept if the worst tetrahedron stays above this, or keeps half its quality.</summary>
            private const double PlacementMinQuality = 0.05;

            private int[] _tets = tets;
            private Adjacency _tetsOf;
            private Adjacency _neighbours;

            /// <summary>The tetrahedra after the flips.</summary>
            public int[] Tets => _tets;

            public async Task RunAsync()
            {
                int nv = x.Length;
                BuildAdjacency();
                await PlaceAsync();

                var all = new bool[nv];
                Array.Fill(all, true);
                await SmoothAsync(all, b._s.SmoothingPasses, "Smoothing");

                for (int round = 0; round < b._s.FlipRounds; round++)
                {
                    var touched = await FlipAsync(round);
                    if (touched is null) break;
                    BuildAdjacency();
                    await SmoothAsync(touched, Math.Max(2, b._s.SmoothingPasses / 2), "Smoothing after flips");
                }
            }

            private void BuildAdjacency()
            {
                _tetsOf = Adjacency.VertexTets(_tets, x.Length);
                _neighbours = Adjacency.VertexNeighbours(_tets, _tetsOf, x.Length);
            }

            // ------------------------------------------------------------------ a) exact placement

            private async Task PlaceAsync()
            {
                int nv = x.Length;
                double maxMove = 0.5 * b._h;
                var surfaces = new int[3];

                // corners first, then curves, then surfaces (each pass in that order)
                for (int pass = 0; pass < PlacementPasses; pass++)
                {
                    for (int order = 3; order >= 1; order--)
                    {
                        for (int v = 0; v < nv; v++)
                        {
                            if ((v & 4095) == 0) await b.ReportAsync("Placing on surfaces", (pass + (3 - order + (double)v / nv) / 3) / PlacementPasses);
                            if (fixedVertex[v] || flags[v] == 0) continue;
                            int n = BitOperations.PopCount(flags[v]);
                            if (Math.Min(n, 3) != order) continue;

                            int count = SurfacesOf(flags[v], surfaces);
                            double px = x[v], py = y[v], pz = z[v];
                            if (!b.Project(surfaces.AsSpan(0, count), ref px, ref py, ref pz)) continue;
                            if (Math.Abs(px - x[v]) + Math.Abs(py - y[v]) + Math.Abs(pz - z[v]) > maxMove) continue;
                            if (px == x[v] && py == y[v] && pz == z[v]) continue;

                            double before = Worst(v, x[v], y[v], z[v], -2);
                            double after = Worst(v, px, py, pz, -2);
                            if (after > 0 && (after >= PlacementMinQuality || after >= 0.5 * before))
                            {
                                x[v] = px; y[v] = py; z[v] = pz;
                            }
                        }
                    }
                }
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
                        if (Math.Abs(ax - x[v]) + Math.Abs(ay - y[v]) + Math.Abs(az - z[v]) < negligible) continue;

                        double before = Worst(v, x[v], y[v], z[v], -2);
                        int count = SurfacesOf(f, surfaces);

                        // full step, then half step
                        for (int attempt = 0; attempt < 2; attempt++)
                        {
                            double t = attempt == 0 ? 1 : 0.5;
                            double px = x[v] + t * (ax - x[v]), py = y[v] + t * (ay - y[v]), pz = z[v] + t * (az - z[v]);
                            if (count > 0)
                            {
                                if (!b.Project(surfaces.AsSpan(0, count), ref px, ref py, ref pz)) continue;
                                if (Math.Abs(px - x[v]) + Math.Abs(py - y[v]) + Math.Abs(pz - z[v]) > maxMove) continue;
                            }
                            double after = Worst(v, px, py, pz, before + MinGain);
                            if (after > before + MinGain)
                            {
                                x[v] = px; y[v] = py; z[v] = pz;
                                next[v] = true;
                                foreach (int w in _neighbours.Of(v)) next[w] = true;
                                moved++;
                                break;
                            }
                        }
                    }
                    if (moved == 0) break;
                    (active, next) = (next, active == initial ? new bool[nv] : active);
                }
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
