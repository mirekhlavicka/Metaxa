using System.Numerics;

namespace Metaxa.Meshing;

/// <summary>What <see cref="TetMesher.RepairAsync"/> did.</summary>
/// <param name="Mesh">The repaired mesh; the given one if nothing had to be repaired or the result was refused.</param>
/// <param name="Outcome">Nothing to do, repaired, or refused (the result was not better).</param>
/// <param name="Before">The check of the given mesh.</param>
/// <param name="After">The check of <paramref name="Mesh"/>.</param>
/// <param name="Removed">Tetrahedra removed (bridges, tiny loose pieces, chains between touching empty regions).</param>
/// <param name="Doubled">Vertices added as a second copy, so that parts which only touch are separate.</param>
/// <param name="EdgesOpened">Pinched edges split in the middle.</param>
/// <param name="Rounds">Rounds that changed something.</param>
/// <param name="Milliseconds">Time, with both checks.</param>
public sealed record RepairResult(TetMesh Mesh, RepairOutcome Outcome, MeshDiagnosis Before, MeshDiagnosis After,
    int Removed, int Doubled, int EdgesOpened, int Rounds, double Milliseconds);

public enum RepairOutcome { NothingToDo, Repaired, Refused }

// Repair of a finished mesh (a separate step, never part of a build). Where two walls of one leaf come closer than a cell
// (the bottom of a sharp slit always does, whatever the cell size) the cut makes bridges: tetrahedra lying outside, and
// parts that touch in edges and vertices. Rounds of:
//  1. Bridges (DomainProbe.IsBridge: the centroid is far outside, or it is outside and the vertices are at two opposite
//     walls) are removed (nothing else moves, so nothing can invert), and tiny pieces that hang on nothing.
//  2. The tetrahedra around a vertex, joined through their faces at it, should form one group. Every further group gets
//     its own copy of the vertex: the walls are separate then, although they may touch in space.
//  3. An edge with more than 2 boundary triangles whose ends cannot be doubled (the parts are joined further on, at the
//     bottom of the slit) is split in the middle, and the new vertex is doubled.
//  4. Empty regions touching at a vertex inside connected material are joined by removing the tetrahedra between them,
//     if these lie near the surface.
//     A vertex of one wall's material left on the opposite wall (the tip of a tooth) goes back to its own wall.
//  5. Vertices exposed by the removal get the surface the domain ends at there and are placed on it; if a tetrahedron
//     would invert, they go a part of the way and try again in the next round.
//  6. Smoothing and flips around the changes. The next round looks only at the region they touched.
// The result is taken only if it is better (Better): an invalid triangle mesh, whose sign jumps inside the material, would
// otherwise be eaten away.
public static partial class TetMesher
{
    /// <summary>
    /// Removes bridges and pinches from a finished mesh (see <see cref="RepairResult"/>). The given mesh is not changed, and is
    /// returned itself if it is clean or if the repair did not make it better.
    /// </summary>
    public static async Task<RepairResult> RepairAsync(TetMesh mesh, MeshProgress? progress = null, CancellationToken ct = default)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Task<MeshDiagnosis> Check(TetMesh m)
            => MeshDiagnostics.CheckAsync(m, progress is null ? null : async p => await progress("Checking the mesh", p), ct);

        var before = await Check(mesh);
        var s = mesh.Settings;
        if (before.IsClean || string.IsNullOrWhiteSpace(s.Constraints))
            return new(mesh, RepairOutcome.NothingToDo, before, before, 0, 0, 0, 0, clock.Elapsed.TotalMilliseconds);

        var builder = new Builder(DomainExpression.Parse(s.Constraints, s.Meshes), s, progress, ct);
        var (repaired, removed, doubled, opened, rounds) = await builder.RepairAsync(mesh);
        var after = repaired is null ? before : await Check(repaired);
        bool better = repaired is not null && Better(mesh, before, repaired, after);
        return new(better ? repaired! : mesh, better ? RepairOutcome.Repaired : RepairOutcome.Refused, before, better ? after : before,
            removed, doubled, opened, rounds, clock.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Fewer problems, no tetrahedron much worse than the worst before, no new boundary faces without a surface, and the volume
    /// kept (the bridges themselves are far below 1 %).
    /// </summary>
    private static bool Better(TetMesh mesh, MeshDiagnosis before, TetMesh repaired, MeshDiagnosis after)
    {
        static int Problems(MeshDiagnosis d) => d.OutsideTetrahedra + d.Boundary.OpenEdges + d.Boundary.NonManifoldEdges + d.Boundary.NonManifoldVertices;
        static int Unknown(TetMesh m) => m.FaceSurface.Count(f => f < 0);
        return Problems(after) < Problems(before)
            && repaired.Statistics.Inverted == 0
            && repaired.Statistics.MinQuality >= 0.5 * mesh.Statistics.MinQuality
            && Unknown(repaired) <= Unknown(mesh)
            && Math.Abs(after.Volume - before.Volume) <= 0.01 * before.Volume + before.OutsideVolume;
    }

    private sealed partial class Builder
    {
        private const int RepairLimit = 12;            // rounds
        private const int SmallPiece = 8;              // loose pieces up to this many tetrahedra are dropped
        private const double MaxVoidDepth = 0.26;      // a chain between empty regions: centroids at most this deep (× edge)
        private const double OffSurfaceLimit = 1e-6;   // × the box: a vertex farther from its surface is placed again

        private DomainProbe? _probe;
        private DomainProbe Probe => _probe ??= new DomainProbe(_domain!, _diff);

        private double Outside(double px, double py, double pz, out int leaf) => Probe.Outside(px, py, pz, out leaf);

        private bool OffSurface(int v, double[] x, double[] y, double[] z, ulong[] flags, bool[] fix)
        {
            if (flags[v] == 0 || fix[v]) return false;
            for (ulong f = flags[v]; f != 0; f &= f - 1)
                if (DistanceTo(BitOperations.TrailingZeroCount(f), x[v], y[v], z[v]) > OffSurfaceLimit * _scale) return true;
            return false;
        }

        /// <summary>
        /// The point nearest to (x, y, z) on the line where two walls of leaf s meet in a valley (the bottom of a slit). There
        /// Newton's method for one surface jumps from wall to wall; this one keeps the tangent planes of both and goes to
        /// their intersection. False if the leaf has only one wall there or it does not converge.
        /// </summary>
        private bool ProjectToValley(int s, double x, double y, double z, out double px, out double py, out double pz)
        {
            (px, py, pz) = (x, y, z);
            Span<double> plane = stackalloc double[8];         // per wall: unit normal, offset (n·p = offset on the wall)
            Span<double> j = stackalloc double[6];
            Span<double> g = stackalloc double[2];
            int walls = 0;
            for (int it = 0; it < 40; it++)
            {
                double value = ValueGradient(s, px, py, pz, out double gx, out double gy, out double gz);
                double n = Math.Sqrt(gx * gx + gy * gy + gz * gz);
                if (!(n > 0) || !double.IsFinite(value) || !double.IsFinite(n)) return false;
                if (walls == 2 && Math.Abs(value) / n < 1e-12 * _scale) return true;
                (gx, gy, gz) = (gx / n, gy / n, gz / n);
                double offset = gx * px + gy * py + gz * pz - value / n;
                // the wall this plane belongs to: the one with the closer normal; a second wall must differ by more than 5°
                double Closeness(ReadOnlySpan<double> q) => q[0] * gx + q[1] * gy + q[2] * gz;
                int k = walls == 0 ? 0
                    : walls == 1 ? (Closeness(plane) > 0.996 ? 0 : 1)
                    : Closeness(plane) >= Closeness(plane[4..]) ? 0 : 1;
                walls = Math.Max(walls, k + 1);
                (plane[4 * k], plane[4 * k + 1], plane[4 * k + 2], plane[4 * k + 3]) = (gx, gy, gz, offset);
                if (walls == 1) { double c = value / n; px -= c * gx; py -= c * gy; pz -= c * gz; continue; }
                for (int i = 0; i < 2; i++)
                {
                    (j[3 * i], j[3 * i + 1], j[3 * i + 2]) = (plane[4 * i], plane[4 * i + 1], plane[4 * i + 2]);
                    g[i] = plane[4 * i] * x + plane[4 * i + 1] * y + plane[4 * i + 2] * z - plane[4 * i + 3];
                }
                if (!NewtonStep(2, j, g, out double sx, out double sy, out double sz)) return false;
                (px, py, pz) = (x - sx, y - sy, z - sz);
            }
            return false;
        }

        /// <summary>The repaired mesh (null if no round changed anything) and what was done.</summary>
        public async Task<(TetMesh? Mesh, int Removed, int Doubled, int Opened, int Rounds)> RepairAsync(TetMesh mesh)
        {
            double[] x = (double[])mesh.X.Clone(), y = (double[])mesh.Y.Clone(), z = (double[])mesh.Z.Clone();
            var flags = (ulong[])mesh.VertexFlags.Clone();
            var fix = new bool[x.Length];
            for (int f = 0; f < mesh.FaceSurface.Length; f++)
                if (mesh.FaceSurface[f] < 0)
                    for (int i = 0; i < 3; i++) fix[mesh.BoundaryFaces[f * 3 + i]] = true;
            var tets = (int[])mesh.Tetrahedra.Clone();
            HashSet<int>? region = null;               // vertices the last round touched (null: look everywhere)
            int removed = 0, doubled = 0, opened = 0, rounds = 0, lastOff = -1;

            while (rounds < RepairLimit)
            {
                string phase = $"Repair (round {rounds + 1})";
                var changed = new HashSet<int>();

                // 1) bridges and tiny pieces
                var keep = new GrowList<int>(tets.Length);
                int bridges = 0;
                for (int t = 0; t < tets.Length; t += 4)
                {
                    if ((t & 16383) == 0) await ReportAsync(phase, (double)t / tets.Length);
                    int a = tets[t], b = tets[t + 1], c = tets[t + 2], d = tets[t + 3];
                    if (region is null || region.Contains(a) || region.Contains(b) || region.Contains(c) || region.Contains(d))
                    {
                        if (Probe.IsBridge(x, y, z, a, b, c, d, out _))
                        {
                            bridges++;
                            changed.Add(a); changed.Add(b); changed.Add(c); changed.Add(d);
                            continue;
                        }
                    }
                    keep.Add(a); keep.Add(b); keep.Add(c); keep.Add(d);
                }
                if (keep.Count == 0) return (null, 0, 0, 0, 0);
                tets = keep.ToArray();
                int dropped = DropSmallPieces(ref tets, SmallPiece, changed);

                // 2), 3) doubling, opening pinched edges
                var (X, Y, Z, F, Fix) = (x.ToList(), y.ToList(), z.ToList(), flags.ToList(), fix.ToList());
                int copies = DoubleVertices(tets, X, Y, Z, F, Fix, changed), edges = 0;
                for (int pass = 0; pass < 6; pass++)
                {
                    int n = SplitPinchedEdges(ref tets, X, Y, Z, F, Fix, changed);
                    if (n == 0) break;
                    edges += n;
                    copies += DoubleVertices(tets, X, Y, Z, F, Fix, changed);
                }
                (x, y, z, flags, fix) = ([.. X], [.. Y], [.. Z], [.. F], [.. Fix]);

                // 4) touching empty regions
                int carved = JoinVoids(ref tets, x, y, z, flags, changed);

                // 5) vertices exposed, and those still off their surface
                var (faces, _) = BoundaryFaces(x, y, z, flags, tets);
                foreach (int v in faces)
                {
                    if (flags[v] != 0 || fix[v]) continue;
                    double depth = Outside(x[v], y[v], z[v], out int leaf);
                    if (leaf >= 0 && !double.IsNaN(depth)) flags[v] = Bit(leaf); else fix[v] = true;
                    changed.Add(v);
                }
                int off = 0;
                foreach (int v in region ?? [])
                    if (OffSurface(v, x, y, z, flags, fix)) { changed.Add(v); off++; }
                if (bridges + dropped + copies + edges + carved == 0 && (off == 0 || off == lastOff)) break;
                lastOff = off;
                removed += bridges + dropped + carved;
                doubled += copies;
                opened += edges;
                rounds++;

                // 6) placement, smoothing, flips
                Compact(ref x, ref y, ref z, ref flags, ref fix, tets, ref changed);
                var stage = new QualityStage(this, x, y, z, flags, fix, tets);
                var touched = await stage.RepairImproveAsync(changed, mayCollapse: rounds >= 3);
                (x, y, z, flags, tets, fix) = (stage.X, stage.Y, stage.Z, stage.Flags, stage.Tets, stage.Fixed);
                region = [.. Enumerable.Range(0, touched.Length).Where(v => touched[v])];
                Compact(ref x, ref y, ref z, ref flags, ref fix, tets, ref region);
            }
            if (rounds == 0) return (null, 0, 0, 0, 0);
            var result = await ToMeshAsync(mesh, new QualityStage(this, x, y, z, flags, fix, tets), null, repair: true);
            return (result, removed, doubled, opened, rounds);
        }

        /// <summary>
        /// A vertex whose tetrahedra are joined, but whose boundary triangles form several fans: empty regions touch there.
        /// They are joined by removing the cheapest chain of tetrahedra around the vertex between two fans (cost: how deep
        /// the centroids lie inside); a chain through real material (deeper than a quarter of the edge) is left.
        /// </summary>
        private int JoinVoids(ref int[] tets, double[] x, double[] y, double[] z, ulong[] flags, HashSet<int> changed)
        {
            var (faces, _) = BoundaryFaces(x, y, z, flags, tets);
            var tri = new Dictionary<int, List<int>>();
            for (int i = 0; i < faces.Length; i++) { if (!tri.TryGetValue(faces[i], out var l)) tri[faces[i]] = l = []; l.Add(i / 3); }
            var of = Adjacency.VertexTets(tets, x.Length);
            var dead = new HashSet<int>();
            foreach (var (v, list) in tri)
            {
                // fans: triangles joined through an edge at v
                var root = new Dictionary<int, int>();
                int R(int a) { while (root[a] != a) a = root[a]; return a; }
                foreach (int f in list)
                {
                    int a = -1, b = -1; for (int i = 0; i < 3; i++) { int w = faces[f * 3 + i]; if (w == v) continue; if (a < 0) a = w; else b = w; }
                    root.TryAdd(a, a); root.TryAdd(b, b); root[R(a)] = R(b);
                }
                if (root.Keys.Select(R).Distinct().Count() < 2) continue;
                var around = of.Of(v).ToArray();
                if (around.Any(dead.Contains)) continue;                      // next round
                var isB = new Dictionary<FaceKey, int>();
                foreach (int f in list) isB[new FaceKey(faces[f * 3], faces[f * 3 + 1], faces[f * 3 + 2])] = R(faces[f * 3] == v ? faces[f * 3 + 1] : faces[f * 3]);
                var byFace = new Dictionary<FaceKey, List<int>>(); var fan = new Dictionary<int, HashSet<int>>(); var cost = new Dictionary<int, double>();
                IEnumerable<FaceKey> Faces(int[] ts, int t) { for (int k = 0; k < 4; k++) if (ts[t * 4 + k] != v) yield return new FaceKey(ts[t * 4 + (k + 1) % 4], ts[t * 4 + (k + 2) % 4], ts[t * 4 + (k + 3) % 4]); }
                foreach (int t in around)
                {
                    fan[t] = [];
                    foreach (var k in Faces(tets, t)) { if (isB.TryGetValue(k, out int q)) fan[t].Add(q); if (!byFace.TryGetValue(k, out var l)) byFace[k] = l = []; l.Add(t); }
                    double c1 = 0, c2 = 0, c3 = 0; for (int i = 0; i < 4; i++) { c1 += x[tets[t * 4 + i]] / 4; c2 += y[tets[t * 4 + i]] / 4; c3 += z[tets[t * 4 + i]] / 4; }
                    cost[t] = Math.Max(0, -Outside(c1, c2, c3, out _)) / LongestEdge(x, y, z, tets, t).Length + 0.01;      // + 0.01: the shorter chain
                }
                // Dijkstra from the tetrahedra on one fan to a tetrahedron on another
                double best = double.PositiveInfinity; List<int>? path = null;
                foreach (int start in around.Where(t => fan[t].Count > 0))
                {
                    var dist = new Dictionary<int, double> { [start] = cost[start] }; var prev = new Dictionary<int, int>(); var done = new HashSet<int>();
                    int own = fan[start].First();
                    while (true)
                    {
                        int t = -1; double dm = best; foreach (var (k, d) in dist) if (!done.Contains(k) && d < dm) { dm = d; t = k; }
                        if (t < 0) break;
                        done.Add(t);
                        if (fan[t].Any(q => q != own)) { best = dm; path = [t]; while (prev.TryGetValue(t, out int u)) { path.Add(u); t = u; } break; }
                        foreach (var k in Faces(tets, t)) foreach (int u in byFace[k])
                            if (!dist.TryGetValue(u, out double du) || dm + cost[u] < du) { if (u == t || done.Contains(u)) continue; dist[u] = dm + cost[u]; prev[u] = t; }
                    }
                }
                if (path is null || path.Any(t => cost[t] > MaxVoidDepth)) continue;
                foreach (int t in path) { dead.Add(t); for (int i = 0; i < 4; i++) changed.Add(tets[t * 4 + i]); }
            }
            if (dead.Count > 0)
            {
                var res = new GrowList<int>(tets.Length);
                for (int t = 0; t < tets.Length / 4; t++) if (!dead.Contains(t)) for (int i = 0; i < 4; i++) res.Add(tets[t * 4 + i]);
                tets = res.ToArray();
            }
            return dead.Count;
        }

        private static int Root(int[] p, int i) { while (p[i] != i) i = p[i] = p[p[i]]; return i; }

        private static int DropSmallPieces(ref int[] tets, int small, HashSet<int> changed)
        {
            int nt = tets.Length / 4; var p = new int[nt]; for (int i = 0; i < nt; i++) p[i] = i;
            var open = new Dictionary<FaceKey, int>(nt * 2);
            for (int t = 0; t < nt; t++) for (int f = 0; f < 4; f++)
            {
                var key = new FaceKey(tets[t * 4 + (f + 1) % 4], tets[t * 4 + (f + 2) % 4], tets[t * 4 + (f + 3) % 4]);
                if (open.Remove(key, out int u)) p[Root(p, u)] = Root(p, t); else open[key] = t;
            }
            var size = new int[nt]; for (int t = 0; t < nt; t++) size[Root(p, t)]++;
            var keep = new GrowList<int>(tets.Length); int n = 0;
            for (int t = 0; t < nt; t++)
                for (int i = 0; i < 4; i++)
                    if (size[Root(p, t)] > small) keep.Add(tets[t * 4 + i]); else { changed.Add(tets[t * 4 + i]); if (i == 0) n++; }
            tets = keep.ToArray();
            return n;
        }

        /// <summary>Every group of tetrahedra around a vertex joined through faces at it gets its own copy of the vertex.</summary>
        private static int DoubleVertices(int[] tets, List<double> X, List<double> Y, List<double> Z, List<ulong> F, List<bool> Fix, HashSet<int> changed)
        {
            int nv = X.Count, added = 0;
            var of = Adjacency.VertexTets(tets, nv);
            var link = new Dictionary<(int, int), int>(); var p = new int[1024];
            Span<int> o = stackalloc int[3];
            for (int v = 0; v < nv; v++)
            {
                if (F[v] == 0 && !changed.Contains(v)) continue;           // interior and untouched
                var list = of.Of(v).ToArray();
                if (list.Length < 2) continue;
                if (p.Length < list.Length) p = new int[list.Length * 2];
                link.Clear();
                int groups = list.Length;
                for (int i = 0; i < list.Length; i++) p[i] = i;
                for (int i = 0; i < list.Length; i++)
                {
                    int m = 0; for (int k = 0; k < 4; k++) { int w = tets[list[i] * 4 + k]; if (w != v) o[m++] = w; }
                    for (int k = 0; k < 3; k++)
                    {
                        int a = o[k], b = o[(k + 1) % 3]; var key = a < b ? (a, b) : (b, a);
                        if (link.TryGetValue(key, out int j)) { int ri = Root(p, i), rj = Root(p, j); if (ri != rj) { p[ri] = rj; groups--; } }
                        else link[key] = i;
                    }
                }
                if (groups == 1) continue;
                var copy = new Dictionary<int, int> { [Root(p, 0)] = v };
                changed.Add(v);
                for (int i = 0; i < list.Length; i++)
                {
                    int root = Root(p, i);
                    if (!copy.TryGetValue(root, out int id))
                    {
                        id = X.Count; copy[root] = id; added++;
                        X.Add(X[v]); Y.Add(Y[v]); Z.Add(Z[v]); F.Add(F[v]); Fix.Add(Fix[v]); changed.Add(id);
                    }
                    if (id != v) for (int k = 0; k < 4; k++) if (tets[list[i] * 4 + k] == v) tets[list[i] * 4 + k] = id;
                }
            }
            return added;
        }

        /// <summary>Edges in more than two boundary triangles are split at their middle (then the new vertex can be doubled).</summary>
        private int SplitPinchedEdges(ref int[] tets, List<double> X, List<double> Y, List<double> Z, List<ulong> F, List<bool> Fix, HashSet<int> changed)
        {
            var (faces, _) = BoundaryFaces([.. X], [.. Y], [.. Z], [.. F], tets);
            var count = new Dictionary<long, int>(PairKey.Comparer);
            for (int f = 0; f < faces.Length; f += 3) for (int e = 0; e < 3; e++)
            { long k = PairKey.Edge(faces[f + e], faces[f + (e + 1) % 3]); count[k] = count.GetValueOrDefault(k) + 1; }
            var bad = count.Where(c => c.Value > 2).Select(c => c.Key).Order().ToList();
            if (bad.Count == 0) return 0;
            var all = new List<int>(tets); var dead = new HashSet<int>();
            var around = new Dictionary<int, List<int>>();
            var ends = new HashSet<int>(bad.SelectMany(k => new[] { EdgeEnds(k).A, EdgeEnds(k).C }));
            void Reg(int t) { for (int i = 0; i < 4; i++) if (ends.Contains(all[t * 4 + i])) { if (!around.TryGetValue(all[t * 4 + i], out var l)) around[all[t * 4 + i]] = l = []; l.Add(t); } }
            for (int t = 0; t < all.Count / 4; t++) Reg(t);
            foreach (long k in bad)
            {
                var (a, c) = EdgeEnds(k);
                int m = X.Count;
                X.Add((X[a] + X[c]) / 2); Y.Add((Y[a] + Y[c]) / 2); Z.Add((Z[a] + Z[c]) / 2);
                ulong common = F[a] & F[c];
                if (common == 0) { Outside(X[m], Y[m], Z[m], out int leaf); if (leaf >= 0) common = Bit(leaf); }
                F.Add(common); Fix.Add(common == 0 || Fix[a] || Fix[c]); changed.Add(m); changed.Add(a); changed.Add(c);
                foreach (int t in around[a].ToArray())
                {
                    if (dead.Contains(t)) continue;
                    int ic = -1, ia = -1; for (int i = 0; i < 4; i++) { if (all[t * 4 + i] == c) ic = i; if (all[t * 4 + i] == a) ia = i; }
                    if (ic < 0) continue;
                    dead.Add(t); int n = all.Count / 4;
                    for (int i = 0; i < 4; i++) all.Add(i == ic ? m : all[t * 4 + i]);
                    for (int i = 0; i < 4; i++) all.Add(i == ia ? m : all[t * 4 + i]);
                    Reg(n); Reg(n + 1);
                }
            }
            var res = new List<int>(all.Count);
            for (int t = 0; t < all.Count / 4; t++) if (!dead.Contains(t)) for (int i = 0; i < 4; i++) res.Add(all[t * 4 + i]);
            tets = [.. res];
            return bad.Count;
        }

        private static void Compact(ref double[] x, ref double[] y, ref double[] z, ref ulong[] flags, ref bool[] fix, int[] tets, ref HashSet<int> changed)
        {
            var map = new int[x.Length]; Array.Fill(map, -1); foreach (int v in tets) map[v] = 0;
            int n = 0; for (int v = 0; v < map.Length; v++) if (map[v] == 0) map[v] = n++;
            if (n == x.Length) return;
            var (nx, ny, nz, nf, nb) = (new double[n], new double[n], new double[n], new ulong[n], new bool[n]);
            for (int v = 0; v < map.Length; v++) if (map[v] >= 0) { int m = map[v]; nx[m] = x[v]; ny[m] = y[v]; nz[m] = z[v]; nf[m] = flags[v]; nb[m] = fix[v]; }
            for (int i = 0; i < tets.Length; i++) tets[i] = map[tets[i]];
            changed = [.. changed.Where(v => map[v] >= 0).Select(v => map[v])];
            (x, y, z, flags, fix) = (nx, ny, nz, nf, nb);
        }

        private sealed partial class QualityStage
        {
            public bool[] Fixed => fixedVertex;

            /// <summary>
            /// The tip of a tooth: a vertex on the surface from which most edges run through an empty gap into the material they
            /// belong to, so it lies on the opposite wall. It goes to the middle of the points where they enter, projected onto
            /// the surface, if the tetrahedra allow it.
            /// </summary>
            private void PullBackTips(bool[] region)
            {
                var surface = new int[3];
                for (int v = 0; v < region.Length; v++)
                {
                    if (!region[v] || fixedVertex[v] || BitOperations.PopCount(flags[v]) != 1) continue;
                    double sx = 0, sy = 0, sz = 0;
                    int crossing = 0, entries = 0, all = 0;
                    foreach (int w in _neighbours.Of(v))
                    {
                        all++;
                        if (!b.Probe.CrossesGap(x[v], y[v], z[v], x[w], y[w], z[w], out double t)) continue;
                        crossing++;
                        if (t > 0.95) continue;                    // the whole edge is outside: no way in there
                        entries++;
                        sx += x[v] + t * (x[w] - x[v]); sy += y[v] + t * (y[w] - y[v]); sz += z[v] + t * (z[w] - z[v]);
                    }
                    if (entries == 0 || 2 * crossing < all) continue;
                    double px = sx / entries, py = sy / entries, pz = sz / entries;
                    int n = SurfacesOf(flags[v], surface);
                    if (!b.Project(surface.AsSpan(0, n), ref px, ref py, ref pz)) continue;
                    double before = Worst(v, x[v], y[v], z[v], -2), after = Worst(v, px, py, pz, -2);
                    if (after >= PlacementMinQuality || after >= 0.5 * before) { x[v] = px; y[v] = py; z[v] = pz; }
                }
                CheckStage("pulling back tips");
            }

            private void Placed(int v) { _unplaced[v] = false; _unplacedCount--; }

            /// <summary>
            /// Vertices that cannot be put on the surface are merged into a neighbour which lies on it (the one that leaves the
            /// best tetrahedra, not below <see cref="CollapseQuality"/>), if the mesh stays a manifold (link condition).
            /// </summary>
            private void CollapseUnplaced(bool[] region)
            {
                InitDynamic();
                for (int v = 0; v < region.Length; v++)
                {
                    if (!_unplaced[v] || _around[v].Count == 0) continue;
                    int best = -1;
                    double bestQ = CollapseQuality;
                    var neighbours = new HashSet<int>();
                    foreach (int t in _around[v]) for (int i = 0; i < 4; i++) neighbours.Add(_ft.Items[t * 4 + i]);
                    foreach (int w in neighbours)
                    {
                        if (w == v || _unplaced[w] || fixedVertex[w] || (flags[v] & ~flags[w]) != 0) continue;
                        double worst = 1;
                        int left = 0;
                        foreach (int t in _around[v])
                        {
                            if (HasVertex(t, w)) continue;
                            var (a, c, d, e) = Replaced(t, v, w);
                            worst = Math.Min(worst, Q(a, c, d, e));
                            left++;
                        }
                        if (left > 0 && worst > bestQ && LinkCondition(v, w)) { bestQ = worst; best = w; }
                    }
                    if (best < 0) continue;
                    foreach (int w in neighbours) region[w] = true;
                    Collapse(v, best);
                    Placed(v);
                }
                CompactDynamic();
                CheckStage("merging vertices off the surface");
            }

            private const double CollapseQuality = 0.3;

            /// <summary>Moves v the fraction t of the way if the tetrahedra around it stay acceptable.</summary>
            private bool MoveTowards(int v, double px, double py, double pz, double t)
            {
                double qx = x[v] + t * (px - x[v]), qy = y[v] + t * (py - y[v]), qz = z[v] + t * (pz - z[v]);
                double after = Worst(v, qx, qy, qz, -2);
                if (!(after >= Math.Min(0.3, Worst(v, x[v], y[v], z[v], -2)))) return false;
                (x[v], y[v], z[v]) = (qx, qy, qz);
                return true;
            }

            /// <summary>
            /// The point where the ray from v along the mean outward normal of its boundary triangles leaves the domain, at most a
            /// mean edge away. At the bottom of a slit Newton's method fails: it jumps between the two walls.
            /// </summary>
            private bool SurfaceOutwards(int v, out double px, out double py, out double pz)
            {
                (px, py, pz) = (x[v], y[v], z[v]);
                double nx = 0, ny = 0, nz = 0, length = 0;
                for (int i = _btriStart[v]; i < _btriStart[v + 1]; i++)
                {
                    int f = _btriList[i];
                    int a = _btri[f * 3], c = _btri[f * 3 + 1], d = _btri[f * 3 + 2], inner = -1;
                    foreach (int t in _tetsOf.Of(v))
                        if (HasVertexT(t, a) && HasVertexT(t, c) && HasVertexT(t, d))
                            for (int k = 0; k < 4; k++)
                                if (_tets[t * 4 + k] is int w && w != a && w != c && w != d) inner = w;
                    var (ax, ay, az) = OutwardNormal(a, c, d, inner);
                    nx += ax; ny += ay; nz += az;
                }
                foreach (int w in _neighbours.Of(v)) length += Length(v, w) / _neighbours.Of(v).Length;
                double norm = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (!(norm > 0)) return false;
                (nx, ny, nz) = (nx / norm, ny / norm, nz / norm);
                bool Out(double s) => b.Probe.IsOutside(x[v] + s * nx, y[v] + s * ny, z[v] + s * nz);
                double lo = 0, hi = 0;
                if (Out(0)) return false;
                for (double s = 0.05; s <= 1; s += 0.05)
                    if (Out(s * length)) { hi = s * length; break; } else lo = s * length;
                if (hi == 0) return false;
                for (int i = 0; i < 60 && lo < hi; i++) { double m = 0.5 * (lo + hi); if (Out(m)) hi = m; else lo = m; }
                (px, py, pz) = (x[v] + hi * nx, y[v] + hi * ny, z[v] + hi * nz);
                return true;
            }

            /// <summary>
            /// Places the changed boundary vertices, then smoothing and flips around them (not over the whole mesh). Returns the
            /// vertices of the region the work may have touched.
            /// </summary>
            public async Task<bool[]> RepairImproveAsync(HashSet<int> changed, bool mayCollapse)
            {
                int nv = x.Length;
                BuildAdjacency();
                CheckStage("removal and doubling");
                var region = new bool[nv];
                _unplaced = new bool[nv];
                foreach (int v in changed) { region[v] = true; foreach (int w in _neighbours.Of(v)) region[w] = true; }
                PullBackTips(region);
                foreach (int v in changed) if (flags[v] != 0 && !fixedVertex[v]) { _unplaced[v] = true; _unplacedCount++; }
                await PlaceAsync(1, true, false);
                await SmoothAsync((bool[])region.Clone(), 3, "Smoothing");
                if (_unplacedCount > 0) await PlaceAsync(1, true, true);
                for (int f = 0; f < b._s.FlipRounds; f++)
                {
                    var touched = await FlipAsync(f, region);
                    if (touched is null) break;
                    BuildAdjacency();
                    await SmoothAsync(touched, 3, "Smoothing after flips");
                    for (int v = 0; v < nv; v++) region[v] |= touched[v];
                    if (_unplacedCount > 0) await PlaceAsync(1, true, true);
                }
                // still refused: another way to the surface, or a part of the way (smoothing in the next round makes room)
                if (_unplacedCount > 0)
                {
                    BuildBoundaryTriangles();
                    var sf = new int[3];
                    for (int v = 0; v < nv; v++)
                    {
                        if (!_unplaced[v]) continue;
                        int n = SurfacesOf(flags[v], sf);
                        double px = x[v], py = y[v], pz = z[v];
                        bool projected = b.Project(sf.AsSpan(0, n), ref px, ref py, ref pz);
                        if (projected && MoveTowards(v, px, py, pz, 1)) { Placed(v); continue; }
                        if (n == 1 && b.ProjectToValley(sf[0], x[v], y[v], z[v], out double cx, out double cy, out double cz)
                            && MoveTowards(v, cx, cy, cz, 1)) { Placed(v); continue; }
                        if (n == 1 && SurfaceOutwards(v, out double ox, out double oy, out double oz))
                        {
                            if (MoveTowards(v, ox, oy, oz, 1)) { Placed(v); continue; }
                            if (!projected) (px, py, pz, projected) = (ox, oy, oz, true);
                        }
                        for (double t = 0.875; projected && t > 0.1 && !MoveTowards(v, px, py, pz, t); t -= 0.125) { }
                    }
                    CheckStage("partial placement");
                    if (mayCollapse && _unplacedCount > 0) CollapseUnplaced(region);
                }
                return region;
            }
        }
    }
}
