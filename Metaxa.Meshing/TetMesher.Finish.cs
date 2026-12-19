using System.Globalization;
using System.Numerics;

namespace Metaxa.Meshing;

public static partial class TetMesher
{
    private sealed partial class Builder
    {
        // ------------------------------------------------------------------ 3) inside / outside

        /// <summary>Sign category of g_j on tetrahedron t (no tetrahedron crosses a surface, so its vertices agree).</summary>
        private sbyte TetCategory(int a, int b, int c, int d, int j)
        {
            sbyte found = 0;
            bool mixed = false;
            Span<int> v = [a, b, c, d];
            foreach (int u in v)
            {
                sbyte cat = VertexCategory(u, j);
                if (cat == 0) continue;
                if (found == 0) found = cat;
                else if (cat != found) mixed = true;
            }
            if (found != 0 && !mixed) return found;

            // All vertices on the surface, or undefined values mixed in: decide by the centroid
            double cx = 0.25 * (_x[a] + _x[b] + _x[c] + _x[d]);
            double cy = 0.25 * (_y[a] + _y[b] + _y[c] + _y[d]);
            double cz = 0.25 * (_z[a] + _z[b] + _z[c] + _z[d]);
            sbyte centre = Category(_domain!.EvaluateLeaf(j, cx, cy, cz));
            return centre == 0 ? (sbyte)1 : centre;
        }

        private async Task<TetMesh> FinishAsync()
        {
            // Keep the inside tetrahedra and renumber their vertices
            int nt = TetCount;
            var tets = _tets.Items;
            var map = new int[_nv];
            Array.Fill(map, -1);
            var kept = new GrowList<int>(_tets.Count);
            int nv = 0;
            var cat = new sbyte[Math.Max(_leafCount, 1)];

            for (int t = 0; t < nt; t++)
            {
                int a = tets[t * 4], b = tets[t * 4 + 1], c = tets[t * 4 + 2], d = tets[t * 4 + 3];
                bool inside = true;
                if (_domain is not null)
                {
                    for (int j = 0; j < _leafCount; j++) cat[j] = TetCategory(a, b, c, d, j);
                    inside = _domain.IsInside(cat);
                }
                if (inside)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        int v = tets[t * 4 + i];
                        if (map[v] < 0) map[v] = nv++;
                        kept.Add(map[v]);
                    }
                }
                if ((t & 8191) == 0) await ReportAsync("Inside / outside", (double)t / nt);
            }
            if (kept.Count == 0)
                throw new InvalidOperationException("No part of the box satisfies the inequalities.");

            var x = new double[nv];
            var y = new double[nv];
            var z = new double[nv];
            var oldFlags = new ulong[nv];
            for (int v = 0; v < _nv; v++)
            {
                int m = map[v];
                if (m < 0) continue;
                x[m] = _x[v]; y[m] = _y[v]; z[m] = _z[v]; oldFlags[m] = _flags[v];
            }
            var finalTets = kept.ToArray();
            CheckVolumes("inside / outside", _s, x, y, z, finalTets);

            // 4) boundary faces and their surfaces; vertex flags from them
            await ReportAsync("Boundary", 0);
            var (faces, faceSurface) = BoundaryFaces(x, y, z, oldFlags, finalTets);
            if (RestoreMissedCorners(x, y, z, oldFlags, faces, faceSurface) > 0)
                (faces, faceSurface) = BoundaryFaces(x, y, z, oldFlags, finalTets);

            var flags = new ulong[nv];
            var fixedVertex = new bool[nv];
            for (int f = 0; f < faceSurface.Length; f++)
            {
                int s = faceSurface[f];
                for (int i = 0; i < 3; i++)
                {
                    int v = faces[f * 3 + i];
                    if (s >= 0) flags[v] |= Bit(s);
                    else fixedVertex[v] = true;      // boundary of unknown surface: do not move it
                }
            }

            // 5) exact placement and smoothing
            var quality = new QualityStage(this, x, y, z, flags, fixedVertex, finalTets);
            await quality.RunAsync();
            finalTets = quality.Tets;
            if (quality.BoundaryChanged)
                // boundary flips and collapses replaced faces: their surface comes from the final vertex flags, which the
                // vertices were placed by (every flip and collapse keeps a common one). The cut-stage flags may name a surface
                // a vertex lost when the flags were rebuilt (a corner whose first faces did not include it), and the face
                // would then carry a surface its vertex is not on.
                (faces, faceSurface) = BoundaryFaces(x, y, z, flags, finalTets);
            if (quality.VerticesRemoved)
            {
                // collapses left unused vertices: renumber the used ones
                var renum = new int[x.Length];
                Array.Fill(renum, -1);
                foreach (int v in finalTets) renum[v] = 0;
                int used = 0;
                for (int v = 0; v < renum.Length; v++) if (renum[v] == 0) renum[v] = used++;
                var nx = new double[used]; var ny = new double[used]; var nz = new double[used]; var nf = new ulong[used];
                for (int v = 0; v < renum.Length; v++)
                    if (renum[v] >= 0) { nx[renum[v]] = x[v]; ny[renum[v]] = y[v]; nz[renum[v]] = z[v]; nf[renum[v]] = flags[v]; }
                for (int i = 0; i < finalTets.Length; i++) finalTets[i] = renum[finalTets[i]];
                for (int i = 0; i < faces.Length; i++) faces[i] = renum[faces[i]];
                (x, y, z, flags) = (nx, ny, nz, nf);
            }

            var labels = new string?[64];
            for (int f = 0; f < faceSurface.Length; f++)
            {
                int s = faceSurface[f];
                if (s >= 0) labels[s] ??= SurfaceLabel(s);
            }

            var stats = Statistics(x, y, z, flags, finalTets, faces);
            return new TetMesh
            {
                X = x, Y = y, Z = z,
                VertexFlags = flags,
                Tetrahedra = finalTets,
                BoundaryFaces = faces,
                FaceSurface = faceSurface,
                SurfaceLabels = labels,
                Statistics = stats,
                Settings = _s,
            };
        }

        /// <summary>
        /// A boundary face without a common surface whose vertices together lie on exactly 3 surfaces, which meet at a point
        /// near the face: the cut made no vertex at that corner (each vertex lies on a different curve around it, found at the
        /// triple corner of three cylinders), and the face cuts the corner off. Its vertices would be kept fixed, off their
        /// curves. The vertex nearest the corner gets all 3 surfaces, so placement moves it onto the corner and the face
        /// gets the surface the other two share. Returns the number of corners restored.
        /// </summary>
        private int RestoreMissedCorners(double[] x, double[] y, double[] z, ulong[] flags, int[] faces, int[] faceSurface)
        {
            int restored = 0;
            Span<int> surfaces = stackalloc int[3];
            for (int f = 0; f < faceSurface.Length; f++)
            {
                if (faceSurface[f] != TetMesh.NoSurface) continue;
                int a = faces[f * 3], b = faces[f * 3 + 1], c = faces[f * 3 + 2];
                ulong union = flags[a] | flags[b] | flags[c];
                if ((flags[a] & flags[b] & flags[c]) != 0 || BitOperations.PopCount(union) != 3) continue;
                if (flags[a] == 0 || flags[b] == 0 || flags[c] == 0) continue;
                SurfacesOf(union, surfaces);

                double cx = (x[a] + x[b] + x[c]) / 3, cy = (y[a] + y[b] + y[c]) / 3, cz = (z[a] + z[b] + z[c]) / 3;
                double longest = Math.Sqrt(Math.Max(Sq(x, y, z, a, b), Math.Max(Sq(x, y, z, b, c), Sq(x, y, z, c, a))));
                double px = cx, py = cy, pz = cz;
                if (!Project(surfaces, ref px, ref py, ref pz)) continue;
                double dx = px - cx, dy = py - cy, dz = pz - cz;
                if (Math.Sqrt(dx * dx + dy * dy + dz * dz) > longest) continue;      // no corner near this face

                int nearest = a;
                double best = double.PositiveInfinity;
                foreach (int v in (ReadOnlySpan<int>)[a, b, c])
                {
                    double ex = x[v] - px, ey = y[v] - py, ez = z[v] - pz, d = ex * ex + ey * ey + ez * ez;
                    if (d < best) { best = d; nearest = v; }
                }
                if ((flags[nearest] & union) == union) continue;
                // placement must reach the corner from the vertex itself (same Newton, same move limit)
                double qx = x[nearest], qy = y[nearest], qz = z[nearest];
                if (!Project(surfaces, ref qx, ref qy, ref qz)) continue;
                if (Math.Abs(qx - x[nearest]) + Math.Abs(qy - y[nearest]) + Math.Abs(qz - z[nearest]) > 0.5 * _h) continue;
                flags[nearest] |= union;
                restored++;
            }
            _cornersRestored += restored;
            return restored;
        }

        private static double Sq(double[] x, double[] y, double[] z, int a, int b)
        {
            double dx = x[a] - x[b], dy = y[a] - y[b], dz = z[a] - z[b];
            return dx * dx + dy * dy + dz * dz;
        }

        private string SurfaceLabel(int s) => s switch
        {
            TetMesh.BoxXMin => $"x = {Fmt(_x0)}",
            TetMesh.BoxXMax => $"x = {Fmt(_x1)}",
            TetMesh.BoxYMin => $"y = {Fmt(_y0)}",
            TetMesh.BoxYMax => $"y = {Fmt(_y1)}",
            TetMesh.BoxZMin => $"z = {Fmt(_z0)}",
            TetMesh.BoxZMax => $"z = {Fmt(_z1)}",
            _ => _domain!.LeafLabel(s),
        };

        private static string Fmt(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

        /// <summary>
        /// Faces that belong to one tetrahedron only, oriented outwards, with the surface they lie on: the one all
        /// 3 vertices share (the nearest one if they share more, <see cref="TetMesh.NoSurface"/> if none).
        /// </summary>
        private (int[] Faces, int[] Surface) BoundaryFaces(double[] x, double[] y, double[] z, ulong[] flags, int[] tets)
        {
            int nt = tets.Length / 4;
            var open = new Dictionary<FaceKey, int>(nt * 2);
            for (int t = 0; t < nt; t++)
            {
                for (int f = 0; f < 4; f++)
                {
                    var key = new FaceKey(tets[t * 4 + (f + 1) % 4], tets[t * 4 + (f + 2) % 4], tets[t * 4 + (f + 3) % 4]);
                    if (!open.Remove(key)) open[key] = t * 4 + f;
                }
            }

            var faces = new int[open.Count * 3];
            var surface = new int[open.Count];
            int n = 0;
            foreach (int code in open.Values)
            {
                int t = code >> 2, f = code & 3;
                int opposite = tets[t * 4 + f];
                int a = tets[t * 4 + (f + 1) % 4], b = tets[t * 4 + (f + 2) % 4], c = tets[t * 4 + (f + 3) % 4];

                // outward: the opposite vertex must be on the negative side of (a, b, c)
                if (Geometry.Volume6(x[a], y[a], z[a], x[b], y[b], z[b], x[c], y[c], z[c], x[opposite], y[opposite], z[opposite]) > 0)
                    (b, c) = (c, b);
                faces[n * 3] = a; faces[n * 3 + 1] = b; faces[n * 3 + 2] = c;

                ulong common = flags[a] & flags[b] & flags[c];
                if (common == 0) surface[n] = TetMesh.NoSurface;
                else if (BitOperations.PopCount(common) == 1) surface[n] = BitOperations.TrailingZeroCount(common);
                else
                {
                    double cx = (x[a] + x[b] + x[c]) / 3, cy = (y[a] + y[b] + y[c]) / 3, cz = (z[a] + z[b] + z[c]) / 3;
                    int best = TetMesh.NoSurface;
                    double bestDistance = double.PositiveInfinity;
                    for (ulong rest = common; rest != 0; rest &= rest - 1)
                    {
                        int s = BitOperations.TrailingZeroCount(rest);
                        double d = DistanceTo(s, cx, cy, cz);
                        if (d < bestDistance) { bestDistance = d; best = s; }
                    }
                    surface[n] = best;
                }
                n++;
            }
            return (faces, surface);
        }

        private MeshStatistics Statistics(double[] x, double[] y, double[] z, ulong[] flags, int[] tets, int[] faces)
        {
            int nt = tets.Length / 4;
            double minQ = double.PositiveInfinity, sumQ = 0, minD = double.PositiveInfinity, maxD = 0;
            int below01 = 0, below03 = 0, inverted = 0, dihedralBelow10 = 0, dihedralAbove165 = 0;
            double small = 10 * Math.PI / 180, large = 165 * Math.PI / 180;
            for (int t = 0; t < nt; t++)
            {
                int a = tets[t * 4], b = tets[t * 4 + 1], c = tets[t * 4 + 2], d = tets[t * 4 + 3];
                double q = Geometry.MeanRatio(x[a], y[a], z[a], x[b], y[b], z[b], x[c], y[c], z[c], x[d], y[d], z[d]);
                if (q < 0) { inverted++; q = 0; }
                minQ = Math.Min(minQ, q);
                sumQ += q;
                if (q < 0.1) below01++;
                if (q < 0.3) below03++;
                double tMin = double.PositiveInfinity, tMax = 0;

                for (int e = 0; e < 6; e++)
                {
                    int p = tets[t * 4 + EdgeA[e]], r = tets[t * 4 + EdgeB[e]];
                    int o1 = tets[t * 4 + EdgeA[5 - e]], o2 = tets[t * 4 + EdgeB[5 - e]];   // the opposite edge
                    double angle = Geometry.Dihedral(x[p], y[p], z[p], x[r], y[r], z[r], x[o1], y[o1], z[o1], x[o2], y[o2], z[o2]);
                    tMin = Math.Min(tMin, angle);
                    tMax = Math.Max(tMax, angle);
                }
                minD = Math.Min(minD, tMin);
                maxD = Math.Max(maxD, tMax);
                if (tMin < small) dihedralBelow10++;
                if (tMax > large) dihedralAbove165++;
            }

            int nf = faces.Length / 3;
            double minTq = 1, sumTq = 0, minAngle = 180;
            int angleBelow20 = 0, angleBelow30 = 0;
            for (int f = 0; f < nf; f++)
            {
                int a = faces[f * 3], b = faces[f * 3 + 1], c = faces[f * 3 + 2];
                double tq = Geometry.TriangleQuality(x[a], y[a], z[a], x[b], y[b], z[b], x[c], y[c], z[c]);
                double angle = Geometry.TriangleMinAngle(x[a], y[a], z[a], x[b], y[b], z[b], x[c], y[c], z[c]) * 180 / Math.PI;
                minTq = Math.Min(minTq, tq);
                sumTq += tq;
                minAngle = Math.Min(minAngle, angle);
                if (angle < 20) angleBelow20++;
                if (angle < 30) angleBelow30++;
            }

            int edgeVertices = 0, corners = 0;
            foreach (ulong f in flags)
            {
                int c = BitOperations.PopCount(f);
                if (c == 2) edgeVertices++;
                else if (c >= 3) corners++;
            }

            return new MeshStatistics
            {
                Vertices = x.Length,
                Tetrahedra = nt,
                BoundaryFaces = nf,
                EdgeVertices = edgeVertices,
                CornerVertices = corners,
                MinQuality = minQ,
                MeanQuality = sumQ / nt,
                BelowQuality01 = below01,
                BelowQuality03 = below03,
                Inverted = inverted,
                MinDihedralDegrees = minD * 180 / Math.PI,
                MaxDihedralDegrees = maxD * 180 / Math.PI,
                DihedralBelow10 = dihedralBelow10,
                DihedralAbove165 = dihedralAbove165,
                MinBoundaryTriangleQuality = minTq,
                MeanBoundaryTriangleQuality = nf > 0 ? sumTq / nf : 1,
                MinBoundaryAngleDegrees = nf > 0 ? minAngle : 0,
                BoundaryAngleBelow20 = angleBelow20,
                BoundaryAngleBelow30 = angleBelow30,
                Touched = _touched,
                CornersRestored = _cornersRestored,
                CutNonPositive = _cutNonPositive,
                Snapped = _snapped,
                CutPoints = _cutPoints,
                RepairSplits = _repairSplits,
                Flips23 = _flips23,
                Flips32 = _flips32,
                EdgeRemovals = _edgeRemovals,
                BoundaryFlips = _boundaryFlips,
                Collapses = _collapses,
                PrunedTetrahedra = _pruned,
                RevealCandidates = _revealCandidates,
                RevealConfirmed = _revealConfirmed,
                RevealBent = _revealBent,
                RevealSplits = _revealSplits,
                RevealMilliseconds = _revealMilliseconds,
                RevealEvaluations = _revealEvaluations,
                FarSkipped = _farSkipped,
                Milliseconds = _clock.Elapsed.TotalMilliseconds,
            };
        }
    }
}
