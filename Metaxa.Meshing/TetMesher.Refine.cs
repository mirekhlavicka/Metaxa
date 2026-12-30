using System.Numerics;

namespace Metaxa.Meshing;

// Curvature refinement of a finished mesh (a posteriori): see RefineSettings.
//  - Measure: every boundary edge gets the surfaces of its two boundary triangles (the same surface: an edge on that
//    surface; two surfaces: an edge on the curve where they meet). Its midpoint is projected onto them (min-norm Newton,
//    Project); the distance δ against the edge length L decides. A triangle whose edges are all fine but whose centre
//    is not gets its longest edge split.
//  - Split: an edge a-c is bisected in all tetrahedra around it (a-b-c-d → a-m-c-d... each tetrahedron becomes two), so
//    the mesh stays conforming without any closure. Before that, longest-edge propagation (Rivara): while a tetrahedron
//    around a-c has a longer edge, that edge is split first. This grades the mesh into the interior and avoids needles.
//    The new vertex goes onto the surface(s) of the edge; an interior edge is split at its midpoint.
//  - Then smoothing and flips around the new vertices, with the approximation protected: no collapses, a boundary flip
//    must give a new edge within the tolerance, a curve vertex may move only if its curve edges stay within it, and the
//    largest move of a vertex follows its local edge length. The next round measures again.
public static partial class TetMesher
{
    /// <summary>
    /// Curvature refinement of a mesh made by <see cref="BuildAsync"/> (or by an earlier refinement): boundary edges whose
    /// chord deviates from the exact surface or curve by more than the tolerance are split (see <see cref="RefineSettings"/>).
    /// Returns a new mesh; the given one is not changed.
    /// </summary>
    public static async Task<TetMesh> RefineAsync(TetMesh mesh, RefineSettings refine, MeshProgress? progress = null, CancellationToken ct = default)
    {
        refine.Validate();
        var s = mesh.Settings;
        var domain = string.IsNullOrWhiteSpace(s.Constraints) ? null : DomainExpression.Parse(s.Constraints, s.Meshes);
        var builder = new Builder(domain, s, progress, ct);
        return await builder.RefineAsync(mesh, refine);
    }

    /// <summary>
    /// How well the boundary of the mesh follows the exact surfaces: worst chord deviation δ/L on surfaces and on curves,
    /// and how many boundary edges a refinement with these settings would split now (one projection per boundary edge).
    /// </summary>
    public static async Task<DeviationReport> MeasureDeviationAsync(TetMesh mesh, RefineSettings refine, MeshProgress? progress = null, CancellationToken ct = default)
    {
        refine.Validate();
        var s = mesh.Settings;
        var domain = string.IsNullOrWhiteSpace(s.Constraints) ? null : DomainExpression.Parse(s.Constraints, s.Meshes);
        var builder = new Builder(domain, s, progress, ct);
        return await builder.DeviationAsync(mesh.X, mesh.Y, mesh.Z, mesh.BoundaryFaces, mesh.FaceSurface, refine);
    }

    private sealed partial class Builder
    {
        private int _refineSplits, _refineRounds;

        /// <summary>No second triangle (yet) in <see cref="BoundaryEdges"/>.</summary>
        private const int Unset = int.MinValue;

        public async Task<TetMesh> RefineAsync(TetMesh mesh, RefineSettings r)
        {
            int nv = mesh.VertexCount;
            var fixedVertex = new bool[nv];
            for (int f = 0; f < mesh.FaceSurface.Length; f++)
                if (mesh.FaceSurface[f] < 0)
                    for (int i = 0; i < 3; i++) fixedVertex[mesh.BoundaryFaces[f * 3 + i]] = true;

            var stage = new QualityStage(this, (double[])mesh.X.Clone(), (double[])mesh.Y.Clone(), (double[])mesh.Z.Clone(),
                (ulong[])mesh.VertexFlags.Clone(), fixedVertex, (int[])mesh.Tetrahedra.Clone());
            await stage.RefineAsync(r);
            return await ToMeshAsync(mesh, stage, r);
        }

        /// <summary>
        /// The mesh after a refinement, an adaptation (<paramref name="r"/> null) or a <paramref name="repair"/>: unused vertices renumbered, boundary
        /// faces, statistics (the counts of the given mesh plus this run's).
        /// </summary>
        private async Task<TetMesh> ToMeshAsync(TetMesh mesh, QualityStage stage, RefineSettings? r, bool repair = false)
        {

            var (x, y, z, flags, tets) = (stage.X, stage.Y, stage.Z, stage.Flags, stage.Tets);
            if (stage.VerticesRemoved)
            {
                // collapses left unused vertices: renumber the used ones
                var renum = new int[x.Length];
                Array.Fill(renum, -1);
                foreach (int v in tets) renum[v] = 0;
                int used = 0;
                for (int v = 0; v < renum.Length; v++) if (renum[v] == 0) renum[v] = used++;
                var nx = new double[used]; var ny = new double[used]; var nz = new double[used]; var nf = new ulong[used];
                for (int v = 0; v < renum.Length; v++)
                    if (renum[v] >= 0) { nx[renum[v]] = x[v]; ny[renum[v]] = y[v]; nz[renum[v]] = z[v]; nf[renum[v]] = flags[v]; }
                for (int i = 0; i < tets.Length; i++) tets[i] = renum[tets[i]];
                (x, y, z, flags) = (nx, ny, nz, nf);
            }
            await ReportAsync("Boundary", 0);
            var (faces, faceSurface) = BoundaryFaces(x, y, z, flags, tets);

            var labels = (string?[])mesh.SurfaceLabels.Clone();
            foreach (int s in faceSurface)
                if (s >= 0) labels[s] ??= SurfaceLabel(s);

            // the deviation only after a refinement: an adaptation does not aim at it (and it costs a projection per edge)
            var deviation = r is null ? null : await DeviationAsync(x, y, z, faces, faceSurface, r);
            var old = mesh.Statistics;
            double ms = _clock.Elapsed.TotalMilliseconds;
            var stats = Statistics(x, y, z, flags, tets, faces) with
            {
                MaxSurfaceDeviation = deviation?.MaxSurface,
                MaxCurveDeviation = deviation?.MaxCurve,
                Touched = old.Touched,
                CornersRestored = old.CornersRestored,
                CutNonPositive = old.CutNonPositive,
                Snapped = old.Snapped,
                CutPoints = old.CutPoints,
                RepairSplits = old.RepairSplits,
                PrunedTetrahedra = old.PrunedTetrahedra,
                Flips23 = old.Flips23 + _flips23,
                Flips32 = old.Flips32 + _flips32,
                EdgeRemovals = old.EdgeRemovals + _edgeRemovals,
                BoundaryFlips = old.BoundaryFlips + _boundaryFlips,
                Collapses = old.Collapses + _collapses,
                Milliseconds = old.Milliseconds,
                RefineSplits = old.RefineSplits + (r is null ? 0 : _refineSplits),
                RefineRounds = old.RefineRounds + (r is null ? 0 : _refineRounds),
                RefineMilliseconds = old.RefineMilliseconds + (r is null ? 0 : ms),
                AdaptSplits = old.AdaptSplits + (r is null ? _refineSplits : 0),
                AdaptRounds = old.AdaptRounds + (r is null ? _refineRounds : 0),
                AdaptMilliseconds = old.AdaptMilliseconds + (r is null && !repair ? ms : 0),
            };
            return new TetMesh
            {
                X = x, Y = y, Z = z,
                VertexFlags = flags,
                Tetrahedra = tets,
                BoundaryFaces = faces,
                FaceSurface = faceSurface,
                SurfaceLabels = labels,
                Statistics = stats,
                Settings = mesh.Settings,
            };
        }

        /// <summary>
        /// The boundary edges with the surfaces of their two boundary triangles: S1 == S2 for an edge on one surface,
        /// different for an edge on a curve; <see cref="TetMesh.NoSurface"/> if a triangle has none.
        /// </summary>
        private static Dictionary<long, (int S1, int S2)> BoundaryEdges(int[] faces, int[] faceSurface)
        {
            var edges = new Dictionary<long, (int S1, int S2)>(faces.Length, PairKey.Comparer);
            for (int f = 0; f < faceSurface.Length; f++)
            {
                int s = faceSurface[f];
                for (int e = 0; e < 3; e++)
                {
                    long key = PairKey.Edge(faces[f * 3 + e], faces[f * 3 + (e + 1) % 3]);
                    edges[key] = edges.TryGetValue(key, out var p) ? (p.S1, s) : (s, Unset);
                }
            }
            return edges;
        }

        /// <summary>Surfaces of a boundary edge as a bit set (1 bit: a surface, 2 bits: a curve); 0 if unknown.</summary>
        private static ulong EdgeMask(int s1, int s2)
            => s1 < 0 || s2 < 0 ? 0 : s1 == s2 ? Bit(s1) : Bit(s1) | Bit(s2);

        private static (int A, int C) EdgeEnds(long key) => ((int)(key >> 32), (int)(key & 0xFFFFFFFF));

        /// <summary>
        /// Chord deviation of the segment (a, c) from the surfaces in <paramref name="mask"/> (1 or 2 of them): the distance
        /// of its midpoint from the projection of the midpoint, which is returned in (px, py, pz). +∞ if that fails.
        /// </summary>
        private double ChordDeviation(double ax, double ay, double az, double cx, double cy, double cz, ulong mask,
            out double px, out double py, out double pz)
        {
            px = 0.5 * (ax + cx); py = 0.5 * (ay + cy); pz = 0.5 * (az + cz);
            Span<int> surfaces = stackalloc int[3];
            int n = SurfacesOf(mask, surfaces);
            if (n < 1 || n > 2) return double.PositiveInfinity;
            double mx = px, my = py, mz = pz;
            if (!Project(surfaces[..n], ref px, ref py, ref pz)) return double.PositiveInfinity;
            double dx = px - mx, dy = py - my, dz = pz - mz;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>
        /// Worst δ/L of the boundary edges on one surface and on curves (edges whose projection jumps by more than half
        /// their length are left out), and the number of edges above the tolerance and longer than the smallest edge.
        /// </summary>
        public async Task<DeviationReport> DeviationAsync(double[] x, double[] y, double[] z, int[] faces, int[] faceSurface, RefineSettings r)
        {
            double maxSurface = 0, maxCurve = 0, minEdge = r.MinEdgeFraction * _h;
            int above = 0, measured = 0, i = 0;
            var edges = BoundaryEdges(faces, faceSurface);
            foreach (var (key, (s1, s2)) in edges)
            {
                if ((++i & 4095) == 0) await ReportAsync("Measuring the deviation", (double)i / edges.Count);
                ulong mask = EdgeMask(s1, s2);
                if (mask == 0) continue;
                var (a, c) = EdgeEnds(key);
                double lx = x[c] - x[a], ly = y[c] - y[a], lz = z[c] - z[a];
                double len = Math.Sqrt(lx * lx + ly * ly + lz * lz);
                double dev = ChordDeviation(x[a], y[a], z[a], x[c], y[c], z[c], mask, out _, out _, out _);
                if (!(len > 0) || !(dev <= 0.5 * len)) continue;
                measured++;
                if (dev > r.Tolerance * len && len > minEdge) above++;
                if (BitOperations.PopCount(mask) == 1) maxSurface = Math.Max(maxSurface, dev / len);
                else maxCurve = Math.Max(maxCurve, dev / len);
            }
            return new DeviationReport(maxSurface, maxCurve, above, measured);
        }

        private sealed partial class QualityStage
        {
            /// <summary>Set during refinement: smoothing and flips then keep the approximation within its tolerance.</summary>
            private RefineSettings? _refine;

            /// <summary>Edges up to this length are not split (and not held to the tolerance).</summary>
            private double _minEdge;

            /// <summary>
            /// During refinement: a tetrahedron below this quality (<see cref="RescueFraction"/> × the worst before the
            /// refinement) may be improved even if the approximation gets worse there: smoothing may move a curve vertex,
            /// a boundary flip may make an edge, and a collapse may remove a vertex (also a new one) regardless of the
            /// chord deviation. 0 outside refinement.
            /// </summary>
            private double _rescueBelow;

            /// <summary>
            /// Where a curve bends tighter than a cell, the midpoint of a curve edge projects far off the edge (up to L/2)
            /// and the tetrahedra around the new vertex become flat; with the chord rules alone the improvement stage could
            /// not repair them (sixteen rings around a circle: worst tetrahedron 0.52 → 0.11). Below this fraction of the
            /// worst quality before the refinement, quality wins over the approximation. Refusing such splits instead
            /// (a quality floor on the split) left those cases good but made others worse: many splits are bad at first and
            /// repaired by the flips.
            /// </summary>
            private const double RescueFraction = 0.75;

            /// <summary>Vertices in use while splitting (the arrays may be longer).</summary>
            private int _nvUsed;

            /// <summary>Longest-edge propagation goes at most this deep.</summary>
            private const int MaxPropagation = 16;

            /// <summary>The centre of a triangle may deviate this much more than an edge midpoint (4/3 on a sphere).</summary>
            private const double CentreFactor = 4.0 / 3;

            /// <summary>A longer edge of a tetrahedron around the edge to split is split first only if it is this much longer. Strict longest-edge
            /// propagation (1) runs deep into the regular interior grid.</summary>
            private const double PropagateRatio = 1.25;     // 1 (strict LEPP): about 2x the vertices; 1.5: worse worst tetrahedra

            public double[] X => x;
            public double[] Y => y;
            public double[] Z => z;
            public ulong[] Flags => flags;

            public async Task RefineAsync(RefineSettings r)
            {
                _refine = r;
                _minEdge = r.MinEdgeFraction * b._h;
                _rescueBelow = RescueFraction * WorstQuality();
                for (int round = 0; round < r.Rounds; round++)
                {
                    string phase = $"Refinement (round {round + 1})";
                    await b.ReportAsync(phase, 0);
                    var (faces, surface) = b.BoundaryFaces(x, y, z, flags, _tets);
                    var marked = Mark(faces, surface, r.Tolerance);
                    if (marked.Count == 0) break;

                    int start = x.Length;
                    InitDynamic();
                    _nvUsed = start;
                    for (int i = 0; i < marked.Count; i++)
                    {
                        if ((i & 255) == 0) await b.ReportAsync(phase, (double)i / marked.Count);
                        var (a, c) = marked[i];
                        if (EdgeExists(a, c)) RefineEdge(a, c, 0);
                    }
                    if (!await ImproveAfterSplitsAsync(start)) break;     // nothing could be split
                }
                _refine = null;
                _rescueBelow = 0;
            }

            /// <summary>The smallest mean ratio of the tetrahedra.</summary>
            private double WorstQuality()
            {
                double worst = 1;
                for (int t = 0; t < _tets.Length / 4; t++)
                {
                    int a = _tets[t * 4], bb = _tets[t * 4 + 1], c = _tets[t * 4 + 2], d = _tets[t * 4 + 3];
                    worst = Math.Min(worst, Geometry.MeanRatio(x[a], y[a], z[a], x[bb], y[bb], z[bb], x[c], y[c], z[c], x[d], y[d], z[d]));
                }
                return worst;
            }

            /// <summary>
            /// After a round of splits (new vertices from <paramref name="start"/>): the arrays trimmed, then smoothing, flips
            /// and angle flips around the new vertices. False if no vertex was added.
            /// </summary>
            private async Task<bool> ImproveAfterSplitsAsync(int start)
            {
                CompactDynamic();
                Array.Resize(ref x, _nvUsed);
                Array.Resize(ref y, _nvUsed);
                Array.Resize(ref z, _nvUsed);
                Array.Resize(ref flags, _nvUsed);
                Array.Resize(ref fixedVertex, _nvUsed);
                if (_nvUsed == start) return false;
                CheckStage("edge splits");
                b._refineRounds++;

                // smoothing and flips around the new vertices
                BuildAdjacency();
                var active = new bool[_nvUsed];
                for (int v = start; v < _nvUsed; v++)
                {
                    active[v] = true;
                    foreach (int w in _neighbours.Of(v)) active[w] = true;
                }
                int passes = Math.Max(2, b._s.SmoothingPasses / 2);
                await SmoothAsync(active, passes, "Smoothing after refinement");
                // the flips only start around the new vertices (and grow with what they touch): the rest of the mesh
                // was improved by the build already; over the whole mesh they cost about 3x the refinement itself
                var region = active;
                for (int f = 0; f < b._s.FlipRounds; f++)
                {
                    var touched = await FlipAsync(f, region);
                    if (touched is null) break;
                    BuildAdjacency();
                    await SmoothAsync(touched, passes, "Smoothing after flips");
                    for (int v = 0; v < touched.Length; v++) region[v] |= touched[v];
                }
                // last, with no smoothing after it (fast-mode smoothing ignores the triangles and would undo part of it)
                await b.ReportAsync("Angle flips", 0);
                if (AngleFlips(region) is not null) BuildAdjacency();
                CheckStage("angle flips");
                return true;
            }

            /// <summary>
            /// Bisection leaves boundary triangles with 30° angles (a halved equilateral triangle). This pass tries the 2-2 flip
            /// of every boundary edge on one surface with an end in the region and keeps it when the smallest angle of the two
            /// triangles rises (see
            /// BoundaryFlip with forAngles). Up to 3 passes over the edges. Returns the vertices touched, or null.
            /// </summary>
            private bool[]? AngleFlips(bool[] region)
            {
                var (faces, surface) = b.BoundaryFaces(x, y, z, flags, _tets);
                var edges = new List<(int A, int C)>();
                foreach (var (key, (s1, s2)) in BoundaryEdges(faces, surface))
                {
                    if (s1 < 0 || s1 != s2) continue;
                    var (a, c) = EdgeEnds(key);
                    if (region[a] || region[c]) edges.Add((a, c));
                }

                InitDynamic();
                var touched = new bool[x.Length];
                int total = 0;
                for (int pass = 0; pass < 3; pass++)
                {
                    int done = 0;
                    foreach (var (a, c) in edges)
                    {
                        if (!EdgeExists(a, c) || !(BoundaryFlip(a, c, apply: false, forAngles: true) > 0)) continue;
                        int first = _alive.Count;
                        BoundaryFlip(a, c, apply: true, forAngles: true);
                        for (int t = first; t < _alive.Count; t++)
                            for (int i = 0; i < 4; i++) touched[_ft.Items[t * 4 + i]] = true;
                        b._boundaryFlips++;
                        done++;
                    }
                    total += done;
                    if (done == 0) break;
                }
                if (total == 0) { ReleaseDynamic(); return null; }
                CompactDynamic();
                return touched;
            }

            private double Length(int a, int c)
            {
                double dx = x[c] - x[a], dy = y[c] - y[a], dz = z[c] - z[a];
                return Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }

            /// <summary>
            /// Boundary edges to split: δ &gt; tolerance · L (and L above the smallest edge; a projection jumping more than L/2
            /// is not trusted). Then triangles with all edges fine but the centre off the surface: their longest edge.
            /// </summary>
            private List<(int A, int C)> Mark(int[] faces, int[] surface, double tolerance)
            {
                var marked = new List<(int A, int C)>();
                var set = new HashSet<long>(PairKey.Comparer);
                foreach (var (key, (s1, s2)) in BoundaryEdges(faces, surface))
                {
                    ulong mask = EdgeMask(s1, s2);
                    if (mask == 0) continue;
                    var (a, c) = EdgeEnds(key);
                    if (fixedVertex[a] || fixedVertex[c]) continue;
                    double len = Length(a, c);
                    if (len <= _minEdge) continue;
                    double dev = b.ChordDeviation(x[a], y[a], z[a], x[c], y[c], z[c], mask, out _, out _, out _);
                    if (dev > tolerance * len && dev < 0.5 * len)
                    {
                        marked.Add((a, c));
                        set.Add(key);
                    }
                }

                for (int f = 0; f < surface.Length; f++)
                {
                    int s = surface[f];
                    if (s < 0) continue;
                    int a = faces[f * 3], c = faces[f * 3 + 1], d = faces[f * 3 + 2];
                    if (set.Contains(PairKey.Edge(a, c)) || set.Contains(PairKey.Edge(c, d)) || set.Contains(PairKey.Edge(d, a))) continue;
                    // longest edge
                    double lac = Length(a, c), lcd = Length(c, d), lda = Length(d, a);
                    int p = a, q = c;
                    double len = lac;
                    if (lcd > len) { p = c; q = d; len = lcd; }
                    if (lda > len) { p = d; q = a; len = lda; }
                    if (len <= _minEdge || fixedVertex[p] || fixedVertex[q]) continue;

                    double cx = (x[a] + x[c] + x[d]) / 3, cy = (y[a] + y[c] + y[d]) / 3, cz = (z[a] + z[c] + z[d]) / 3;
                    double px = cx, py = cy, pz = cz;
                    if (!b.Project([s], ref px, ref py, ref pz)) continue;
                    double dev = Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy) + (pz - cz) * (pz - cz));
                    // on a smooth surface the centre of a triangle deviates about 4/3 as much as the midpoint of its edges
                    if (dev > CentreFactor * tolerance * len && dev < 0.5 * len && set.Add(PairKey.Edge(p, q))) marked.Add((p, q));
                }
                return marked;
            }

            /// <summary>
            /// Longest-edge propagation, then the split of a-c: while a tetrahedron around a-c has a longer edge, that edge
            /// is refined first (recursively). False if a-c itself could not be split.
            /// </summary>
            private bool RefineEdge(int a, int c, int depth)
            {
                for (int guard = 0; guard < 32 && depth < MaxPropagation; guard++)
                {
                    double best = Length(a, c) * (PropagateRatio + 1e-9);
                    int p = -1, q = -1;
                    foreach (int t in _around[a])
                    {
                        if (!HasVertex(t, c)) continue;
                        for (int e = 0; e < 6; e++)
                        {
                            int u = _ft.Items[t * 4 + EdgeA[e]], w = _ft.Items[t * 4 + EdgeB[e]];
                            double len = Length(u, w);
                            if (len > best) { best = len; p = u; q = w; }
                        }
                    }
                    if (p < 0 || !RefineEdge(p, q, depth + 1)) break;
                }
                return SplitEdge(a, c);
            }

            /// <summary>
            /// Splits edge a-c at a new vertex m in all tetrahedra around it: (a, c, d, e) → (a, m, d, e) and (m, c, d, e).
            /// m goes onto the surface(s) of the edge (its boundary triangles), an interior edge is split at its midpoint, an
            /// edge on a boundary of unknown surface too (m is then fixed). False, with nothing changed, if m cannot be put on
            /// its surfaces or a tetrahedron would invert.
            /// </summary>
            private bool SplitEdge(int a, int c)
            {
                var ring = new List<int>(12);
                foreach (int t in _around[a])
                    if (HasVertex(t, c)) ring.Add(t);
                if (ring.Count == 0) return false;

                var (mask, unknown) = EdgeSurfaces(a, c, ring);
                double len = Length(a, c);
                double px = 0.5 * (x[a] + x[c]), py = 0.5 * (y[a] + y[c]), pz = 0.5 * (z[a] + z[c]);
                bool atMidpoint = false;            // a boundary vertex left at the midpoint (adaptation without projection)
                if (!unknown && mask != 0)
                {
                    if (_projectNew)
                    {
                        double dev = b.ChordDeviation(x[a], y[a], z[a], x[c], y[c], z[c], mask, out px, out py, out pz);
                        if (!(dev <= 0.5 * len)) return false;
                    }
                    else atMidpoint = true;
                }

                int m = AddRefineVertex(px, py, pz, unknown ? 0 : mask, unknown || atMidpoint);
                foreach (int t in ring)
                {
                    var (p0, p1, p2, p3) = Replaced(t, c, m);
                    var (r0, r1, r2, r3) = Replaced(t, a, m);
                    if (!(Vol6(p0, p1, p2, p3) > 0) || !(Vol6(r0, r1, r2, r3) > 0))
                    {
                        _nvUsed--;              // give the slot back
                        return false;
                    }
                }
                foreach (int t in ring)
                {
                    var (p0, p1, p2, p3) = Replaced(t, c, m);
                    var (r0, r1, r2, r3) = Replaced(t, a, m);
                    KillFlipTet(t);
                    AddFlipTet(p0, p1, p2, p3, orient: false);
                    AddFlipTet(r0, r1, r2, r3, orient: false);
                }
                b._refineSplits++;
                return true;
            }

            /// <summary>
            /// Surfaces of edge a-c from its boundary triangles (a bit set: 1 bit on a surface, 2 on a curve, 0 inside);
            /// Unknown when a triangle has no surface or there are more than 2.
            /// </summary>
            private (ulong Mask, bool Unknown) EdgeSurfaces(int a, int c, List<int> ring)
            {
                if ((flags[a] == 0 && !fixedVertex[a]) || (flags[c] == 0 && !fixedVertex[c])) return (0, false);   // an end inside
                ulong mask = 0;
                bool unknown = false;
                foreach (int t in ring)
                {
                    var (o1, o2) = OtherTwo(t, a, c);
                    if (IsBoundaryFace(a, c, o1)) { int s = TriangleSurface(a, c, o1); if (s < 0) unknown = true; else mask |= Bit(s); }
                    if (IsBoundaryFace(a, c, o2)) { int s = TriangleSurface(a, c, o2); if (s < 0) unknown = true; else mask |= Bit(s); }
                }
                if (BitOperations.PopCount(mask) > 2) unknown = true;
                return (mask, unknown);
            }

            /// <summary>The surface of a boundary triangle, as in BoundaryFaces: the one its vertices share (the nearest if more).</summary>
            private int TriangleSurface(int a, int c, int d)
            {
                ulong common = flags[a] & flags[c] & flags[d];
                if (common == 0) return TetMesh.NoSurface;
                if (BitOperations.PopCount(common) == 1) return BitOperations.TrailingZeroCount(common);
                double cx = (x[a] + x[c] + x[d]) / 3, cy = (y[a] + y[c] + y[d]) / 3, cz = (z[a] + z[c] + z[d]) / 3;
                int best = TetMesh.NoSurface;
                double bestDistance = double.PositiveInfinity;
                for (ulong rest = common; rest != 0; rest &= rest - 1)
                {
                    int s = BitOperations.TrailingZeroCount(rest);
                    double dist = b.DistanceTo(s, cx, cy, cz);
                    if (dist < bestDistance) { bestDistance = dist; best = s; }
                }
                return best;
            }

            private int AddRefineVertex(double px, double py, double pz, ulong f, bool fix)
            {
                if (_nvUsed == x.Length)
                {
                    int size = Math.Max(_nvUsed + 1024, _nvUsed * 3 / 2);
                    Array.Resize(ref x, size);
                    Array.Resize(ref y, size);
                    Array.Resize(ref z, size);
                    Array.Resize(ref flags, size);
                    Array.Resize(ref fixedVertex, size);
                    int old = _around.Length;
                    Array.Resize(ref _around, size);
                    for (int i = old; i < size; i++) _around[i] = new List<int>(16);
                }
                int m = _nvUsed++;
                x[m] = px; y[m] = py; z[m] = pz;
                flags[m] = f;
                fixedVertex[m] = fix;
                _around[m].Clear();
                return m;
            }

            /// <summary>
            /// During refinement: may the curve vertex v (surfaces f) move to (px, py, pz)? Each of its curve edges must stay
            /// within the tolerance, or at least not get worse (relative to its length) than now.
            /// </summary>
            private bool CurveChordOk(int v, ulong f, double px, double py, double pz)
            {
                double tolerance = _refine!.Tolerance;
                foreach (int w in _neighbours.Of(v))
                {
                    if ((flags[w] & f) != f) continue;
                    double lx = x[w] - px, ly = y[w] - py, lz = z[w] - pz;
                    double len = Math.Sqrt(lx * lx + ly * ly + lz * lz);
                    if (len <= _minEdge) continue;
                    double dev = b.ChordDeviation(px, py, pz, x[w], y[w], z[w], f, out _, out _, out _);
                    if (dev <= tolerance * len) continue;
                    double oldLen = Length(v, w);
                    double oldDev = b.ChordDeviation(x[v], y[v], z[v], x[w], y[w], z[w], f, out _, out _, out _);
                    if (!(dev / len <= oldDev / oldLen)) return false;
                }
                return true;
            }

            /// <summary>
            /// During refinement: would collapsing v into w keep the boundary within the tolerance? Each boundary triangle
            /// (v, a, c) that survives becomes (w, a, c), with the new boundary edges w-a and w-c; they are checked on the
            /// curve their ends share (if it contains the triangle's surface) or on the triangle's surface.
            /// </summary>
            private bool CollapseKeepsChords(int v, int w)
            {
                if (flags[v] == 0) return true;                 // an interior vertex: the boundary does not change
                foreach (int t in _around[v])
                {
                    if (HasVertex(t, w)) continue;
                    for (int f = 0; f < 4; f++)
                    {
                        int opposite = _ft.Items[t * 4 + f];
                        if (opposite == v) continue;
                        var (a, c) = OtherTwo(t, v, opposite);
                        if (!IsBoundaryFace(v, a, c)) continue;
                        int s = TriangleSurface(v, a, c);
                        if (s < 0) return false;
                        // the new edges w-a, w-c: below half the tolerance, or no worse than the edges v-a, v-c they replace
                        double limit = Math.Max(0.5 * _refine!.Tolerance,
                            Math.Max(RelativeDeviation(v, a, EdgeCheckMask(v, a, s)), RelativeDeviation(v, c, EdgeCheckMask(v, c, s))));
                        if (RelativeDeviation(w, a, EdgeCheckMask(w, a, s)) > limit || RelativeDeviation(w, c, EdgeCheckMask(w, c, s)) > limit) return false;
                    }
                }
                return true;
            }

            private ulong EdgeCheckMask(int p, int q, int s)
            {
                ulong common = flags[p] & flags[q];
                return (common & Bit(s)) != 0 && BitOperations.PopCount(common) == 2 ? common : Bit(s);
            }

            /// <summary>During refinement: is the new boundary edge a-c (on the surfaces in mask) within the tolerance?</summary>
            private bool ChordOk(int a, int c, ulong mask)
            {
                double len = Length(a, c);
                if (len <= _minEdge) return true;
                double dev = b.ChordDeviation(x[a], y[a], z[a], x[c], y[c], z[c], mask, out _, out _, out _);
                return dev <= _refine!.Tolerance * len;
            }

            /// <summary>The chord deviation δ/L of edge a-c on the surfaces in mask (0 for edges at the smallest length).</summary>
            private double RelativeDeviation(int a, int c, ulong mask)
            {
                double len = Length(a, c);
                if (len <= _minEdge) return 0;
                return b.ChordDeviation(x[a], y[a], z[a], x[c], y[c], z[c], mask, out _, out _, out _) / len;
            }
        }
    }
}
