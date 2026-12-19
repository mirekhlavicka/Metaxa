namespace Metaxa.Meshing;

public static partial class TetMesher
{
    private sealed partial class Builder
    {
        // ------------------------------------------------------------------ apriori classification
        //
        // Before cutting, every tetrahedron is classified with three-valued logic (DomainExpression.Classify): from the
        // signs of the leaves at its 4 vertices it is inside, outside, or undecided, and only the leaves the answer depends
        // on are "relevant" there. A leaf below an "or" whose other child is inside does not matter (e.g. where two spheres
        // of a union overlap), and neither does one below an "and" whose other child is outside.
        //  - Tetrahedra that are outside and have no relevant leaf, also not in their neighbourhood, are deleted at once:
        //    the cutting then works only near the boundary.
        //    The deleted ones keep one ring of neighbours around every tetrahedron with a relevant leaf.
        //  - Leaf k is cut only in the "core" tetrahedra, those where k is relevant. The classification uses the current
        //    vertices and values: it is done before every leaf, and again after snapping (a moved vertex changes all its
        //    tetrahedra), when tetrahedra that now depend on k get their cut points too.
        //  - A tetrahedron outside the core ones may still share a cut edge with an active one ("passive"): it is split by
        //    bisecting its cut edges one by one in a fixed order (BisectSplit), which gives the same face diagonals as the
        //    templates of SplitTet, so the mesh stays conforming.

        /// <summary>Every leaf at every vertex (the background mesh). New vertices get all leaves when they are made.</summary>
        private async Task EvaluateAllAsync()
        {
            for (int k = 0; k < _leafCount; k++)
            {
                if (_distanceLeaf is { } dl && dl[k]) { await EvaluateDistanceAsync(k); continue; }
                var gk = _g[k];
                var leaf = _domain!.Leaf(k);
                for (int v = 0; v < _nv; v++)
                {
                    double val = leaf(_x[v], _y[v], _z[v]);
                    gk[v] = val;
                    if (val == 0) _flags[v] |= Bit(k);
                    if ((v & 4095) == 0) await ReportAsync("Evaluating", (k + (double)v / _nv) / _leafCount);
                }
            }
        }

        /// <summary>
        /// A distance leaf (|g(p) − g(q)| ≤ |p − q|, e.g. sdf of a mesh, whose evaluation is expensive) on the background
        /// grid: a vertex takes the best bound |g(u)| − |p − u| over its already known neighbours u (the previous corner in
        /// x, y and z; for a cell centre the 8 corners of its cell). If that bound exceeds <see cref="FarMargin"/> edges the
        /// vertex keeps it, with u's sign, without an evaluation; such a lower bound of |g| changes no decision: edges with
        /// a sign change and tetrahedra the surface may cross have their vertices within one edge of the surface (exact),
        /// and the reveal prefilter discards vertices more than 2 edges away (the margin is 2 edges with reveal). A bound of a bound is still a bound.
        /// So _g of a distance leaf at a background vertex far from its surface is a lower bound with the right sign.
        /// </summary>
        private async Task EvaluateDistanceAsync(int k)
        {
            var gk = _g[k];
            var leaf = _domain!.Leaf(k);
            double hx = (_x1 - _x0) / _nx, hy = (_y1 - _y0) / _ny, hz = (_z1 - _z0) / _nz;
            // longer than every background edge (the corner-centre edges are half a cell diagonal, shorter than the longest side)
            double margin = (_s.RevealSmallFeatures ? RevealFarMargin : FarMargin) * Math.Max(hx, Math.Max(hy, hz));
            int corners = (_nx + 1) * (_ny + 1) * (_nz + 1);
            for (int v = 0; v < _nv; v++)
            {
                double bound = 0, sign = 0;
                void From(int u)
                {
                    double gu = gk[u];
                    if (!double.IsFinite(gu)) return;
                    double b = Math.Abs(gu) - Math.Sqrt(Dist2(u, v));
                    if (b > bound) { bound = b; sign = Math.Sign(gu); }
                }
                if (v < corners)
                {
                    int i = v % (_nx + 1), j = v / (_nx + 1) % (_ny + 1), l = v / ((_nx + 1) * (_ny + 1));
                    if (i > 0) From(v - 1);
                    if (j > 0) From(v - (_nx + 1));
                    if (l > 0) From(v - (_nx + 1) * (_ny + 1));
                }
                else
                {
                    int c = v - corners, i = c % _nx, j = c / _nx % _ny, l = c / (_nx * _ny);
                    for (int o = 0; o < 8; o++) From(Corner(i + (o & 1), j + (o >> 1 & 1), l + (o >> 2)));
                    if (i > 0) From(v - 1);
                }
                double val;
                if (bound > margin) { val = sign * bound; _farSkipped++; }
                else val = leaf(_x[v], _y[v], _z[v]);
                gk[v] = val;
                if (val == 0) _flags[v] |= Bit(k);
                if ((v & 4095) == 0) await ReportAsync("Evaluating", (k + (double)v / _nv) / _leafCount);
            }
        }

        /// <summary>
        /// Background vertices farther than this many longest edges from a distance leaf's surface are not evaluated: 1 is
        /// enough for the cut (no sign change on their edges), reveal's prefilter looks 2 edges far.
        /// </summary>
        private const double FarMargin = 1.0, RevealFarMargin = 2.0;

        private int _farSkipped;

        /// <summary>
        /// Sign of each leaf on tetrahedron t: -1 / +1 when all its vertices off the surface agree (vertices on the surface
        /// are ignored), 0 when they differ, are undefined, or all lie on the surface.
        /// </summary>
        private void LeafStates(int[] tets, int t, Span<sbyte> state)
        {
            for (int j = 0; j < _leafCount; j++)
            {
                int found = 0;
                bool mixed = false;
                for (int c = 0; c < 4 && !mixed; c++)
                {
                    int cat = VertexCategory(tets[t * 4 + c], j);
                    if (cat == 0) continue;
                    if (cat == 2) { mixed = true; break; }
                    if (found == 0) found = cat;
                    else if (cat != found) mixed = true;
                }
                state[j] = mixed ? (sbyte)0 : (sbyte)found;
            }
        }

        /// <summary>Classification of every tetrahedron: root state (+1 / -1 / 0) and relevant leaves.</summary>
        private (sbyte[] Root, ulong[] Relevant) ClassifyTets()
        {
            int nt = TetCount;
            var tets = _tets.Items;
            var root = new sbyte[nt];
            var relevant = new ulong[nt];
            Span<sbyte> state = stackalloc sbyte[Math.Max(_leafCount, 1)];
            for (int t = 0; t < nt; t++)
            {
                LeafStates(tets, t, state);
                root[t] = (sbyte)_domain!.Classify(state[.._leafCount], out relevant[t]);
            }
            return (root, relevant);
        }

        /// <summary>Tetrahedra with any vertex in a tetrahedron where <paramref name="core"/> is true (one ring around them).</summary>
        private bool[] Spread(bool[] core)
        {
            int nt = TetCount;
            var tets = _tets.Items;
            var marked = new bool[_nv];
            for (int t = 0; t < nt; t++)
                if (core[t])
                    for (int c = 0; c < 4; c++) marked[tets[t * 4 + c]] = true;
            var result = new bool[nt];
            for (int t = 0; t < nt; t++)
                result[t] = marked[tets[t * 4]] || marked[tets[t * 4 + 1]] || marked[tets[t * 4 + 2]] || marked[tets[t * 4 + 3]];
            return result;
        }

        /// <summary>Deletes the tetrahedra that are outside and have no relevant leaf in their neighbourhood.</summary>
        private async Task PruneOutsideAsync()
        {
            await ReportAsync("Inside / outside apriori", 0);
            var (root, relevant) = ClassifyTets();
            int nt = TetCount;
            var core = new bool[nt];
            for (int t = 0; t < nt; t++) core[t] = relevant[t] != 0;
            var keep = Spread(core);

            var tets = _tets.Items;
            var kept = new GrowList<int>(_tets.Count);
            for (int t = 0; t < nt; t++)
            {
                if (!keep[t] && root[t] < 0) { _pruned++; continue; }
                for (int c = 0; c < 4; c++) kept.Add(tets[t * 4 + c]);
            }
            _tets = kept;
            await ReportAsync("Inside / outside apriori", 1);
        }

        /// <summary>Tetrahedra in which leaf k must be cut: those where the answer of the tree depends on k.</summary>
        private bool[] CoreTets(int k)
        {
            var (_, relevant) = ClassifyTets();
            ulong bit = Bit(k);
            var core = new bool[relevant.Length];
            for (int t = 0; t < core.Length; t++) core[t] = (relevant[t] & bit) != 0;
            return core;
        }

        /// <summary>
        /// Split of a passive tetrahedron: some of its edges have cut points, but not necessarily all edges where the leaf
        /// changes sign (the leaf does not matter here). The cut edges are bisected one by one, in descending order of
        /// (larger vertex id, smaller vertex id); each bisection halves every piece containing that edge. On a face with two
        /// cut points this gives the diagonal through the smaller of the two vertices opposite to their common vertex,
        /// which is the diagonal through the smallest id that the templates of SplitTet take (cut points are newer, so
        /// their ids are larger), and two passive neighbours bisect in the same order. So all faces match.
        /// </summary>
        private void BisectSplit(GrowList<int> output, int v0, int v1, int v2, int v3, Dictionary<long, int> mids)
        {
            Span<int> v = [v0, v1, v2, v3];
            Span<(int A, int B, int M)> cuts = stackalloc (int, int, int)[6];
            int n = 0;
            for (int e = 0; e < 6; e++)
            {
                int a = v[EdgeA[e]], b = v[EdgeB[e]];
                if (mids.TryGetValue(PairKey.Edge(a, b), out int m)) cuts[n++] = (Math.Max(a, b), Math.Min(a, b), m);
            }
            cuts = cuts[..n];
            // descending by (larger id, smaller id)
            for (int i = 1; i < n; i++)
                for (int j = i; j > 0 && (cuts[j].A > cuts[j - 1].A || (cuts[j].A == cuts[j - 1].A && cuts[j].B > cuts[j - 1].B)); j--)
                    (cuts[j], cuts[j - 1]) = (cuts[j - 1], cuts[j]);

            // pieces: at most 2^6, each 4 ids
            Span<int> pieces = stackalloc int[64 * 4];
            Span<int> next = stackalloc int[64 * 4];
            int count = 1;
            pieces[0] = v0; pieces[1] = v1; pieces[2] = v2; pieces[3] = v3;
            foreach (var (a, b, m) in cuts)
            {
                int nc = 0;
                for (int p = 0; p < count; p++)
                {
                    var piece = pieces.Slice(p * 4, 4);
                    int ia = piece.IndexOf(a), ib = piece.IndexOf(b);
                    if (ia < 0 || ib < 0)
                    {
                        piece.CopyTo(next.Slice(nc++ * 4, 4));
                        continue;
                    }
                    var first = next.Slice(nc++ * 4, 4);
                    piece.CopyTo(first);
                    first[ib] = m;                 // the half at a
                    var second = next.Slice(nc++ * 4, 4);
                    piece.CopyTo(second);
                    second[ia] = m;                // the half at b
                }
                count = nc;
                var swap = pieces; pieces = next; next = swap;
            }
            for (int p = 0; p < count; p++)
                for (int c = 0; c < 4; c++) output.Add(pieces[p * 4 + c]);     // a vertex replaced in place: the parent's orientation
        }
    }
}
