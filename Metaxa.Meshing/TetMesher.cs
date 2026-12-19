using System.Diagnostics;
using System.Numerics;

namespace Metaxa.Meshing;

/// <summary>
/// Tetrahedral mesher of a domain given by inequalities (<see cref="DomainExpression"/>) inside a box.
///  1. Background mesh: body-centred cubic (BCC) lattice. The cube corners and cube centres are the vertices;
///     every pair of neighbouring centres together with the 4 corners of their common square gives 4 tetrahedra.
///     At the box, the centre and the square on the box face give 2 tetrahedra, so the box faces are exact.
///     Every vertex carries a 64-bit set of the surfaces it lies on (bits 0..57 leaves, 58..63 box faces).
///  2. For each leaf k (TetMesher.Cut.cs): roots of g_k on all edges with opposite signs. A root close to an
///     end vertex moves (snaps) that vertex onto the surface when that is safe; the other edges are cut. A new
///     vertex lies on k and on every surface both end vertices lie on: (A ∩ B) ∪ {k}, so the curves and points
///     where surfaces meet appear by themselves. Cut tetrahedra are split into tetrahedra, pyramids and prisms;
///     the quadrilateral faces always take the diagonal through their smallest vertex id, so two tetrahedra
///     sharing a face split it the same way and the mesh stays conforming. Tetrahedra lying flat on the
///     surface (all 4 vertices on it) get their longest edge split and the surface is cut again.
///  3. Now no tetrahedron crosses any surface: each has a fixed sign of every g_k and the logical tree decides
///     inside / outside (TetMesher.Finish.cs). Outside tetrahedra are dropped.
///  4. The surface of every boundary face is the one its 3 vertices share; vertex flags are rebuilt from the
///     boundary faces, so surfaces which are not part of the final boundary disappear from them.
///  5. Vertices are put exactly on their surfaces, curves (2D Newton) and corners (3D Newton), then smoothed;
///     a move is kept only if the worst tetrahedron around the vertex gets better (TetMesher.Quality.cs).
/// Single-threaded (WebAssembly); long loops report progress so a UI can yield.
/// </summary>
public static partial class TetMesher
{
    /// <summary>Builds the mesh. Throws <see cref="FormatException"/> for bad inequalities, <see cref="ArgumentException"/>
    /// for bad settings and <see cref="InvalidOperationException"/> when nothing of the box is inside.</summary>
    public static async Task<TetMesh> BuildAsync(MeshSettings settings, MeshProgress? progress = null, CancellationToken ct = default)
    {
        settings.Validate();
        var domain = string.IsNullOrWhiteSpace(settings.Constraints) ? null : DomainExpression.Parse(settings.Constraints, settings.Meshes);
        var builder = new Builder(domain, settings, progress, ct);
        return await builder.BuildAsync();
    }

    private static ulong Bit(int surface) => 1UL << surface;

    /// <summary>-1 (negative), +1 (positive), 0 (zero), 2 (undefined).</summary>
    private static sbyte Category(double v) => double.IsNaN(v) ? (sbyte)2 : v < 0 ? (sbyte)-1 : v > 0 ? (sbyte)1 : (sbyte)0;

    private sealed partial class Builder
    {
        private readonly DomainExpression? _domain;
        private readonly MeshSettings _s;
        private readonly int _leafCount;
        private readonly int _nx, _ny, _nz;
        private readonly double _x0, _x1, _y0, _y1, _z0, _z1;
        private readonly double _h;        // smallest cell size
        private readonly double _scale;    // size of the box
        private readonly double _diff;     // step of the numerical derivatives
        private readonly MeshProgress? _progress;
        private readonly CancellationToken _ct;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        // Vertices (structure of arrays, _nv used)
        private double[] _x = [], _y = [], _z = [];
        private ulong[] _flags = [];
        private readonly double[][] _g;    // _g[k][v] = g_k at vertex v (0 when v lies on surface k)
        private readonly bool[] _exact;    // leaves with an exact gradient (formulas with sdf)
        private int _nv;

        // Tetrahedra: 4 vertex ids each, positively oriented
        private GrowList<int> _tets = new();

        private int _touched, _cornersRestored, _cutNonPositive, _snapped, _cutPoints, _repairSplits, _flips23, _flips32, _edgeRemovals, _boundaryFlips, _collapses, _pruned;

        public Builder(DomainExpression? domain, MeshSettings s, MeshProgress? progress, CancellationToken ct)
        {
            _domain = domain;
            _s = s;
            _leafCount = domain?.LeafCount ?? 0;
            _x0 = s.XMin; _x1 = s.XMax; _y0 = s.YMin; _y1 = s.YMax; _z0 = s.ZMin; _z1 = s.ZMax;
            _nx = s.DivisionsX; _ny = s.DivisionsY; _nz = s.DivisionsZ;
            _h = Math.Min((_x1 - _x0) / _nx, Math.Min((_y1 - _y0) / _ny, (_z1 - _z0) / _nz));
            _scale = Math.Max(_x1 - _x0, Math.Max(_y1 - _y0, _z1 - _z0));
            _diff = 1e-6 * _scale;
            _progress = progress;
            _ct = ct;
            _g = new double[_leafCount][];
            for (int k = 0; k < _leafCount; k++) _g[k] = [];
            _exact = new bool[_leafCount];
            for (int k = 0; k < _leafCount; k++) _exact[k] = domain!.HasGradient(k);
            if (Enumerable.Range(0, _leafCount).Any(k => domain!.IsDistanceLeaf(k)))
                _distanceLeaf = Enumerable.Range(0, _leafCount).Select(k => domain!.IsDistanceLeaf(k)).ToArray();
        }

        public async Task<TetMesh> BuildAsync()
        {
            await ReportAsync("Background mesh", 0);
            CreateBackgroundMesh();
            CheckStage("background mesh");
            if (_leafCount > 0)
            {
                await EvaluateAllAsync();
                if (_s.RevealSmallFeatures)
                {
                    await RevealAsync();     // before pruning: it would delete hidden features
                    CheckStage("reveal");
                }
                await PruneOutsideAsync();
                CheckStage("pruning");
            }

            for (int k = 0; k < _leafCount; k++)
            {
                for (int round = 0; ; round++)
                {
                    await CutAsync(k);
                    CheckStage($"cut of surface {k} (round {round + 1})");
                    if (round >= _s.RepairRounds || !await RepairFlatAsync(k)) break;
                    CheckStage($"repair of flat tetrahedra on surface {k} (round {round + 1})");
                }
            }

            var mesh = await FinishAsync();
            return mesh;
        }

        private int TetCount => _tets.Count >> 2;

        /// <summary>With <see cref="MeshSettings.CheckEachStage"/>: every tetrahedron must have a positive volume.</summary>
        private void CheckStage(string stage) => CheckVolumes(stage, _s, _x, _y, _z, _tets.AsSpan());

        /// <summary>
        /// With <see cref="MeshSettings.CheckEachStage"/>: throws <see cref="InvalidOperationException"/> if a tetrahedron has
        /// a volume that is not positive, with the stage, their number and the first one.
        /// </summary>
        private static void CheckVolumes(string stage, MeshSettings s, double[] x, double[] y, double[] z, ReadOnlySpan<int> tets)
        {
            if (!s.CheckEachStage) return;
            int bad = 0, first = -1;
            for (int t = 0; t < tets.Length / 4; t++)
            {
                int a = tets[t * 4], b = tets[t * 4 + 1], c = tets[t * 4 + 2], d = tets[t * 4 + 3];
                if (Geometry.Volume6(x[a], y[a], z[a], x[b], y[b], z[b], x[c], y[c], z[c], x[d], y[d], z[d]) > 0) continue;
                if (bad++ == 0) first = t;
            }
            if (bad == 0) return;
            int v = tets[first * 4];
            throw new InvalidOperationException(FormattableString.Invariant(
                $"Mesh check after {stage}: {bad} tetrahedra with a volume that is not positive, the first at ({x[v]:G6}, {y[v]:G6}, {z[v]:G6})."));
        }

        private ValueTask ReportAsync(string phase, double fraction)
        {
            _ct.ThrowIfCancellationRequested();
            return _progress is null ? ValueTask.CompletedTask : _progress(phase, fraction);
        }

        private string LeafPhase(int k) => _leafCount == 1 ? "Cutting the surface" : $"Cutting surface {k + 1} / {_leafCount}";

        // ------------------------------------------------------------------ storage

        private int AddVertex(double x, double y, double z, ulong flags)
        {
            if (_nv == _x.Length)
            {
                int size = Math.Max(1024, _x.Length * 2);
                Array.Resize(ref _x, size);
                Array.Resize(ref _y, size);
                Array.Resize(ref _z, size);
                Array.Resize(ref _flags, size);
                for (int k = 0; k < _leafCount; k++) Array.Resize(ref _g[k], size);
            }
            _x[_nv] = x; _y[_nv] = y; _z[_nv] = z;
            _flags[_nv] = flags;
            for (int k = 0; k < _leafCount; k++) _g[k][_nv] = 0;
            return _nv++;
        }

        private double Volume6(int a, int b, int c, int d)
            => Geometry.Volume6(_x[a], _y[a], _z[a], _x[b], _y[b], _z[b], _x[c], _y[c], _z[c], _x[d], _y[d], _z[d]);

        /// <summary>Adds the tetrahedron, positively oriented.</summary>
        private static void AddTet(GrowList<int> tets, int a, int b, int c, int d, Builder self)
        {
            if (self.Volume6(a, b, c, d) < 0) (a, b) = (b, a);
            tets.Add(a); tets.Add(b); tets.Add(c); tets.Add(d);
        }

        private double Dist2(int a, int b)
        {
            double dx = _x[a] - _x[b], dy = _y[a] - _y[b], dz = _z[a] - _z[b];
            return dx * dx + dy * dy + dz * dz;
        }

        // ------------------------------------------------------------------ surfaces

        /// <summary>The function whose zero set is the surface: a leaf g_k, or a face of the box.</summary>
        private double SurfaceValue(int s, double x, double y, double z) => s switch
        {
            TetMesh.BoxXMin => x - _x0,
            TetMesh.BoxXMax => x - _x1,
            TetMesh.BoxYMin => y - _y0,
            TetMesh.BoxYMax => y - _y1,
            TetMesh.BoxZMin => z - _z0,
            TetMesh.BoxZMax => z - _z1,
            _ => _domain!.EvaluateLeaf(s, x, y, z),
        };

        /// <summary>Is surface s a leaf with an exact gradient (a formula with sdf)?</summary>
        private bool Exact(int s) => s < _leafCount && _exact[s];

        /// <summary>The value of surface s and its gradient: exact in one evaluation where the leaf has it, else forward differences.</summary>
        private double ValueGradient(int s, double x, double y, double z, out double gx, out double gy, out double gz)
        {
            if (Exact(s))
            {
                var d = _domain!.EvaluateLeafGradient(s, x, y, z);
                (gx, gy, gz) = (d.X, d.Y, d.Z);
                return d.V;
            }
            double g = SurfaceValue(s, x, y, z);
            (gx, gy, gz) = double.IsFinite(g) ? ForwardGradient(s, x, y, z, g) : (double.NaN, double.NaN, double.NaN);
            return g;
        }

        private (double Gx, double Gy, double Gz) Gradient(int s, double x, double y, double z)
        {
            if (Exact(s)) { var d = _domain!.EvaluateLeafGradient(s, x, y, z); return (d.X, d.Y, d.Z); }
            double h = _diff, inv = 1 / (2 * h);
            return ((SurfaceValue(s, x + h, y, z) - SurfaceValue(s, x - h, y, z)) * inv,
                    (SurfaceValue(s, x, y + h, z) - SurfaceValue(s, x, y - h, z)) * inv,
                    (SurfaceValue(s, x, y, z + h) - SurfaceValue(s, x, y, z - h)) * inv);
        }

        /// <summary>Forward differences from the known value g at the point: 3 evaluations instead of 6 (enough for Newton).</summary>
        private (double Gx, double Gy, double Gz) ForwardGradient(int s, double x, double y, double z, double g)
        {
            if (Exact(s)) { var d = _domain!.EvaluateLeafGradient(s, x, y, z); return (d.X, d.Y, d.Z); }
            double h = _diff, inv = 1 / h;
            return ((SurfaceValue(s, x + h, y, z) - g) * inv,
                    (SurfaceValue(s, x, y + h, z) - g) * inv,
                    (SurfaceValue(s, x, y, z + h) - g) * inv);
        }

        /// <summary>Approximate distance of the point from surface s: |g| / |∇g|.</summary>
        private double DistanceTo(int s, double x, double y, double z)
        {
            double g, gx, gy, gz;
            if (Exact(s)) g = ValueGradient(s, x, y, z, out gx, out gy, out gz);
            else { g = SurfaceValue(s, x, y, z); (gx, gy, gz) = Gradient(s, x, y, z); }
            double n = Math.Sqrt(gx * gx + gy * gy + gz * gz);
            return double.IsFinite(g) && n > 0 ? Math.Abs(g) / n : double.PositiveInfinity;
        }

        /// <summary>
        /// Newton's method for the point on all given surfaces (1, 2 or 3 of them) nearest to (x, y, z):
        /// the step is the smallest one that solves the linearised equations, d = Jᵀ (J Jᵀ)⁻¹ g.
        /// With one surface it moves along the gradient, with two in the plane of the two gradients
        /// (onto the intersection curve), with three it is the ordinary 3D Newton method (the corner).
        /// False if it does not converge.
        /// </summary>
        private bool Project(ReadOnlySpan<int> surfaces, ref double x, ref double y, ref double z)
        {
            int n = surfaces.Length;
            Span<double> g = stackalloc double[3];
            Span<double> j = stackalloc double[9];     // rows = gradients
            double px = x, py = y, pz = z;

            for (int it = 0; it < 25; it++)
            {
                bool zero = true;
                for (int i = 0; i < n; i++)
                {
                    g[i] = ValueGradient(surfaces[i], px, py, pz, out double gx, out double gy, out double gz);
                    if (!double.IsFinite(g[i])) return false;
                    if (g[i] != 0) zero = false;
                    j[i * 3] = gx; j[i * 3 + 1] = gy; j[i * 3 + 2] = gz;
                }
                if (zero) break;
                if (!NewtonStep(n, j, g, out double sx, out double sy, out double sz)) return false;

                px -= sx; py -= sy; pz -= sz;
                if (Math.Abs(sx) + Math.Abs(sy) + Math.Abs(sz) < 1e-12 * _scale) break;
                if (it == 24) return false;
            }
            x = px; y = py; z = pz;
            return true;
        }

        /// <summary>Gradients of the given surfaces at a point (rows of <paramref name="j"/>); false if not finite.</summary>
        private bool SurfaceGradients(ReadOnlySpan<int> surfaces, double x, double y, double z, Span<double> j)
        {
            for (int i = 0; i < surfaces.Length; i++)
            {
                double g = ValueGradient(surfaces[i], x, y, z, out double gx, out double gy, out double gz);
                if (!double.IsFinite(g)) return false;
                if (!double.IsFinite(gx) || !double.IsFinite(gy) || !double.IsFinite(gz)) return false;
                j[i * 3] = gx; j[i * 3 + 1] = gy; j[i * 3 + 2] = gz;
            }
            return true;
        }

        /// <summary>
        /// Projection for a short move from a point on the surfaces: the chord method, Newton with the gradients
        /// <paramref name="j"/> taken once at the starting vertex. Each step costs one evaluation per surface instead of
        /// four, and converges fast because the gradient hardly changes over a short move. Falls back to
        /// <see cref="Project"/> if it does not converge within a few steps; the result is just as accurate.
        /// </summary>
        private bool ProjectChord(ReadOnlySpan<int> surfaces, ReadOnlySpan<double> j, ref double x, ref double y, ref double z)
        {
            int n = surfaces.Length;
            Span<double> g = stackalloc double[3];
            double px = x, py = y, pz = z;
            for (int it = 0; it < 12; it++)
            {
                bool zero = true;
                for (int i = 0; i < n; i++)
                {
                    g[i] = SurfaceValue(surfaces[i], px, py, pz);
                    if (!double.IsFinite(g[i])) return Project(surfaces, ref x, ref y, ref z);
                    if (g[i] != 0) zero = false;
                }
                if (zero) { x = px; y = py; z = pz; return true; }
                if (!NewtonStep(n, j, g, out double sx, out double sy, out double sz)) break;
                px -= sx; py -= sy; pz -= sz;
                if (Math.Abs(sx) + Math.Abs(sy) + Math.Abs(sz) < 1e-12 * _scale) { x = px; y = py; z = pz; return true; }
            }
            return Project(surfaces, ref x, ref y, ref z);
        }

        /// <summary>
        /// The smallest step d solving J d = g for n = 1, 2 or 3 surfaces: d = Jᵀ (J Jᵀ)⁻¹ g. False when the gradients are
        /// (nearly) dependent or not finite.
        /// </summary>
        private static bool NewtonStep(int n, ReadOnlySpan<double> j, ReadOnlySpan<double> g, out double sx, out double sy, out double sz)
        {
            sx = sy = sz = 0;
            if (n == 1)
            {
                double n2 = j[0] * j[0] + j[1] * j[1] + j[2] * j[2];
                if (!(n2 > 0) || !double.IsFinite(n2)) return false;
                double c = g[0] / n2;
                sx = c * j[0]; sy = c * j[1]; sz = c * j[2];
                return true;
            }
            if (n == 2)
            {
                // (J Jᵀ) [α β]ᵀ = g, step = α a + β b
                double aa = j[0] * j[0] + j[1] * j[1] + j[2] * j[2];
                double bb = j[3] * j[3] + j[4] * j[4] + j[5] * j[5];
                double ab = j[0] * j[3] + j[1] * j[4] + j[2] * j[5];
                double det = aa * bb - ab * ab;
                if (!(det > 1e-12 * aa * bb) || !double.IsFinite(det)) return false;   // (nearly) tangent surfaces
                double alpha = (g[0] * bb - ab * g[1]) / det;
                double beta = (aa * g[1] - ab * g[0]) / det;
                sx = alpha * j[0] + beta * j[3];
                sy = alpha * j[1] + beta * j[4];
                sz = alpha * j[2] + beta * j[5];
                return true;
            }
            double d3 = Det3(j[0], j[1], j[2], j[3], j[4], j[5], j[6], j[7], j[8]);
            double norm = Math.Sqrt((j[0] * j[0] + j[1] * j[1] + j[2] * j[2]) * (j[3] * j[3] + j[4] * j[4] + j[5] * j[5])
                                  * (j[6] * j[6] + j[7] * j[7] + j[8] * j[8]));
            if (!(Math.Abs(d3) > 1e-6 * norm) || !double.IsFinite(d3)) return false;
            sx = Det3(g[0], j[1], j[2], g[1], j[4], j[5], g[2], j[7], j[8]) / d3;
            sy = Det3(j[0], g[0], j[2], j[3], g[1], j[5], j[6], g[2], j[8]) / d3;
            sz = Det3(j[0], j[1], g[0], j[3], j[4], g[1], j[6], j[7], g[2]) / d3;
            return true;
        }

        private static double Det3(double a, double b, double c, double d, double e, double f, double g, double h, double i)
            => a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);

        /// <summary>Up to 3 surface ids of a flag set (lowest bits first).</summary>
        private static int SurfacesOf(ulong flags, Span<int> result)
        {
            int n = 0;
            for (ulong rest = flags; rest != 0 && n < result.Length; rest &= rest - 1)
                result[n++] = BitOperations.TrailingZeroCount(rest);
            return n;
        }

        // ------------------------------------------------------------------ 1) background mesh

        private int Corner(int i, int j, int k) => (k * (_ny + 1) + j) * (_nx + 1) + i;
        private int Centre(int i, int j, int k) => (_nx + 1) * (_ny + 1) * (_nz + 1) + (k * _ny + j) * _nx + i;

        private void CreateBackgroundMesh()
        {
            for (int k = 0; k <= _nz; k++)
            {
                double z = k == _nz ? _z1 : _z0 + (_z1 - _z0) * k / _nz;
                for (int j = 0; j <= _ny; j++)
                {
                    double y = j == _ny ? _y1 : _y0 + (_y1 - _y0) * j / _ny;
                    for (int i = 0; i <= _nx; i++)
                    {
                        double x = i == _nx ? _x1 : _x0 + (_x1 - _x0) * i / _nx;
                        ulong f = 0;
                        if (i == 0) f |= Bit(TetMesh.BoxXMin);
                        if (i == _nx) f |= Bit(TetMesh.BoxXMax);
                        if (j == 0) f |= Bit(TetMesh.BoxYMin);
                        if (j == _ny) f |= Bit(TetMesh.BoxYMax);
                        if (k == 0) f |= Bit(TetMesh.BoxZMin);
                        if (k == _nz) f |= Bit(TetMesh.BoxZMax);
                        AddVertex(x, y, z, f);
                    }
                }
            }
            for (int k = 0; k < _nz; k++)
                for (int j = 0; j < _ny; j++)
                    for (int i = 0; i < _nx; i++)
                        AddVertex(_x0 + (_x1 - _x0) * (i + 0.5) / _nx,
                                  _y0 + (_y1 - _y0) * (j + 0.5) / _ny,
                                  _z0 + (_z1 - _z0) * (k + 0.5) / _nz, 0);

            _tets = new GrowList<int>(_nx * _ny * _nz * 12 * 4 + 64);
            for (int k = 0; k < _nz; k++)
            {
                for (int j = 0; j < _ny; j++)
                {
                    for (int i = 0; i < _nx; i++)
                    {
                        int c = Centre(i, j, k);

                        // +x / -x: the square in the plane x = i+1 (or i)
                        if (i + 1 < _nx) Octahedron(c, Centre(i + 1, j, k), Corner(i + 1, j, k), Corner(i + 1, j + 1, k), Corner(i + 1, j + 1, k + 1), Corner(i + 1, j, k + 1));
                        else Pyramid(c, Corner(i + 1, j, k), Corner(i + 1, j + 1, k), Corner(i + 1, j + 1, k + 1), Corner(i + 1, j, k + 1), j + k);
                        if (i == 0) Pyramid(c, Corner(0, j, k), Corner(0, j + 1, k), Corner(0, j + 1, k + 1), Corner(0, j, k + 1), j + k);

                        // +y / -y
                        if (j + 1 < _ny) Octahedron(c, Centre(i, j + 1, k), Corner(i, j + 1, k), Corner(i + 1, j + 1, k), Corner(i + 1, j + 1, k + 1), Corner(i, j + 1, k + 1));
                        else Pyramid(c, Corner(i, j + 1, k), Corner(i + 1, j + 1, k), Corner(i + 1, j + 1, k + 1), Corner(i, j + 1, k + 1), i + k);
                        if (j == 0) Pyramid(c, Corner(i, 0, k), Corner(i + 1, 0, k), Corner(i + 1, 0, k + 1), Corner(i, 0, k + 1), i + k);

                        // +z / -z
                        if (k + 1 < _nz) Octahedron(c, Centre(i, j, k + 1), Corner(i, j, k + 1), Corner(i + 1, j, k + 1), Corner(i + 1, j + 1, k + 1), Corner(i, j + 1, k + 1));
                        else Pyramid(c, Corner(i, j, k + 1), Corner(i + 1, j, k + 1), Corner(i + 1, j + 1, k + 1), Corner(i, j + 1, k + 1), i + j);
                        if (k == 0) Pyramid(c, Corner(i, j, 0), Corner(i + 1, j, 0), Corner(i + 1, j + 1, 0), Corner(i, j + 1, 0), i + j);
                    }
                }
            }
        }

        /// <summary>The 4 BCC tetrahedra around the segment between two cell centres (q0..q3 = their common square, in order).</summary>
        private void Octahedron(int c1, int c2, int q0, int q1, int q2, int q3)
        {
            AddTet(_tets, c1, c2, q0, q1, this);
            AddTet(_tets, c1, c2, q1, q2, this);
            AddTet(_tets, c1, c2, q2, q3, this);
            AddTet(_tets, c1, c2, q3, q0, this);
        }

        /// <summary>Half octahedron between a cell centre and a square on the box: 2 tetrahedra, diagonals alternating.</summary>
        private void Pyramid(int c, int q0, int q1, int q2, int q3, int parity)
        {
            if ((parity & 1) == 0)
            {
                AddTet(_tets, c, q0, q1, q2, this);
                AddTet(_tets, c, q0, q2, q3, this);
            }
            else
            {
                AddTet(_tets, c, q1, q2, q3, this);
                AddTet(_tets, c, q1, q3, q0, this);
            }
        }
    }
}
