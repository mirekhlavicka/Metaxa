using System.Runtime.InteropServices;
using Metaxa.Meshing;
using Metaxa.FEM;

namespace Metaxa.Web.Services;

public enum ClipAxis { None, X, Y, Z }

public enum ColorMode { Surface, Quality, Function, Error, Solution }

/// <summary>
/// Turns a <see cref="TetMesh"/> into triangles for the renderer. With a clip plane only the tetrahedra whose
/// centroid lies below it are kept, and the faces between kept and dropped tetrahedra show the inside of the mesh.
/// Face neighbours are found once per mesh, so moving the clip plane is a single pass over the tetrahedra.
/// </summary>
public sealed class MeshView
{
    private readonly TetMesh _mesh;
    private readonly int[] _across;        // per tetrahedron face (t * 4 + f): neighbour tetrahedron, or -1
    private readonly int[] _surface;       // per tetrahedron face: surface id of a boundary face, else -1
    private readonly float[] _quality;     // per tetrahedron
    private readonly double[] _cx, _cy, _cz;

    public MeshView(TetMesh mesh)
    {
        _mesh = mesh;
        int nt = mesh.TetrahedronCount;
        var tets = mesh.Tetrahedra;

        _across = new int[nt * 4];
        _surface = new int[nt * 4];
        Array.Fill(_across, -1);
        Array.Fill(_surface, -1);

        var open = new Dictionary<(int, int, int), int>(nt * 2);
        for (int t = 0; t < nt; t++)
        {
            for (int f = 0; f < 4; f++)
            {
                var key = Key(tets[t * 4 + (f + 1) % 4], tets[t * 4 + (f + 2) % 4], tets[t * 4 + (f + 3) % 4]);
                if (open.Remove(key, out int other))
                {
                    _across[t * 4 + f] = other >> 2;
                    _across[other] = t;
                }
                else open[key] = t * 4 + f;
            }
        }

        var bf = mesh.BoundaryFaces;
        for (int i = 0; i < mesh.BoundaryFaceCount; i++)
            if (open.TryGetValue(Key(bf[i * 3], bf[i * 3 + 1], bf[i * 3 + 2]), out int code))
                _surface[code] = mesh.FaceSurface[i];

        _quality = new float[nt];
        _cx = new double[nt]; _cy = new double[nt]; _cz = new double[nt];
        for (int t = 0; t < nt; t++)
        {
            _quality[t] = (float)mesh.Quality(t);
            int a = tets[t * 4], b = tets[t * 4 + 1], c = tets[t * 4 + 2], d = tets[t * 4 + 3];
            _cx[t] = 0.25 * (mesh.X[a] + mesh.X[b] + mesh.X[c] + mesh.X[d]);
            _cy[t] = 0.25 * (mesh.Y[a] + mesh.Y[b] + mesh.Y[c] + mesh.Y[d]);
            _cz[t] = 0.25 * (mesh.Z[a] + mesh.Z[b] + mesh.Z[c] + mesh.Z[d]);
        }
    }

    private static (int, int, int) Key(int a, int b, int c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        return (a, b, c);
    }

    /// <summary>Faces drawn per surface id (with the current clip).</summary>
    public int[] SurfaceFaceCounts { get; } = new int[64];

    /// <summary>Surface id of each triangle of the last <see cref="Build"/> (−1 for faces of the clip cut), for picking.</summary>
    public int[] TriangleSurface { get; private set; } = [];

    /// <summary>The drawn triangles of a surface (indices into the last <see cref="Build"/>), as raw int32 bytes for scene.js.</summary>
    public byte[] TrianglesOf(int surface)
    {
        var list = new List<int>();
        for (int i = 0; i < TriangleSurface.Length; i++) if (TriangleSurface[i] == surface) list.Add(i);
        return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(list)).ToArray();
    }

    /// <summary>What <see cref="Build"/> returns for scene.js.</summary>
    /// <param name="CutStart">Triangles from here on are the exact cut (drawn with <paramref name="CutLines"/> as their lines);
    /// = Triangles without an exact cut.</param>
    /// <param name="CutLines">Line segments of the exact cut (the traces of the tetrahedra on the plane, 6 floats each), or null.</param>
    /// <param name="Plane">The clip plane for the GPU, (nx, ny, nz, c): kept where n·p + c ≥ 0; null for no clipping.</param>
    public sealed record Drawing(byte[] Positions, byte[] Colors, byte[]? Values, int Triangles, int CutStart, byte[]? CutLines, double[]? Plane);

    /// <summary>
    /// Triangles to draw: positions and colours (9 floats per triangle each) as raw bytes for scene.js.
    /// <paramref name="clip"/> is 0..1 across the box along <paramref name="axis"/>; <paramref name="flip"/> keeps the other side.
    /// Without <paramref name="exact"/> the tetrahedra whose centroid is on the kept side are drawn (their outer faces: the
    /// boundary and the faces towards the dropped ones, which show the mesh inside). With <paramref name="exact"/> (2026-12-21)
    /// the boundary faces near the kept side are drawn whole and the GPU clips them at the plane (<see cref="Drawing.Plane"/>),
    /// and the plane itself is drawn exactly: the polygon (triangle or quadrilateral) where it cuts each tetrahedron, with
    /// the values interpolated along the cut edges, so the levels of a P1 function on it are exact; a P2 solution is evaluated
    /// with its quadratic shape functions on 4 sub-triangles of each cut triangle (straight tetrahedra).
    /// With <paramref name="function"/> (a value per vertex) also its values normalised from [lo, hi] to 0..1 (3 floats per
    /// triangle; NaN becomes −1), which scene.js draws as levels. With <paramref name="errors"/> (colour mode Error: the
    /// interpolation error per tetrahedron relative to the range of g) each face takes its tetrahedron's colour on the
    /// scale of <see cref="ErrorColor"/> (error / <paramref name="tolerance"/>). With a P2 <paramref name="quadratic"/> solution
    /// (its vertex values in <paramref name="function"/>) each face is drawn as 4 triangles through its edge midpoint nodes,
    /// with their values and positions (on the exact surface for curved P2), so the quadratic u shows between the vertices.
    /// </summary>
    public Drawing Build(ClipAxis axis, double clip, bool flip, ColorMode mode,
        MeshSettings box, double[]? function = null, double low = 0, double high = 1, double[]? errors = null, double tolerance = 1,
        PoissonSolution? quadratic = null, bool exact = false)
    {
        int nt = _mesh.TetrahedronCount;
        double[]? c = axis switch { ClipAxis.X => _cx, ClipAxis.Y => _cy, ClipAxis.Z => _cz, _ => null };
        double[]? coord = axis switch { ClipAxis.X => _mesh.X, ClipAxis.Y => _mesh.Y, ClipAxis.Z => _mesh.Z, _ => null };
        var (lo, hi) = axis switch
        {
            ClipAxis.X => (box.XMin, box.XMax),
            ClipAxis.Y => (box.YMin, box.YMax),
            ClipAxis.Z => (box.ZMin, box.ZMax),
            _ => (0.0, 1.0),
        };
        double cut = lo + clip * (hi - lo);
        exact &= coord is not null;

        Array.Clear(SurfaceFaceCounts);
        var positions = new List<float>();
        var colors = new List<float>();
        var values = function is null ? null : new List<float>();
        var triangleSurface = new List<int>();
        double scale = high > low ? 1 / (high - low) : 0;
        var tets = _mesh.Tetrahedra;
        var (x, y, z) = (_mesh.X, _mesh.Y, _mesh.Z);
        float Normalised(double v) => double.IsFinite(v) ? (float)(scale > 0 ? (v - low) * scale : 0.5) : -1f;

        (float, float, float) FaceColor(int t, int surface) => mode == ColorMode.Quality ? QualityColor(_quality[t])
            : mode == ColorMode.Error && errors is not null ? ErrorColor(errors[t] / tolerance)
            : surface >= 0 ? SurfaceColor(surface) : CutColor;

        void Face(int t, int f)
        {
            int opposite = tets[t * 4 + f];
            int a = tets[t * 4 + (f + 1) % 4], b = tets[t * 4 + (f + 2) % 4], d = tets[t * 4 + (f + 3) % 4];
            if (Geometry.Volume6(x[a], y[a], z[a], x[b], y[b], z[b], x[d], y[d], z[d], x[opposite], y[opposite], z[opposite]) > 0)
                (b, d) = (d, b);    // outward

            int surface = _surface[t * 4 + f];
            if (surface >= 0) SurfaceFaceCounts[surface]++;
            triangleSurface.Add(surface);
            var (r, g, bl) = FaceColor(t, surface);

            if (quadratic is not null && function is not null)
            {
                // the face's corners (in drawing order) as local ids, and its edge nodes
                int la = Local(t, a), lb = Local(t, b), ld = Local(t, d);
                int eab = quadratic.TetEdges[t * 6 + EdgeOf[la * 4 + lb]];
                int ebd = quadratic.TetEdges[t * 6 + EdgeOf[lb * 4 + ld]];
                int eda = quadratic.TetEdges[t * 6 + EdgeOf[ld * 4 + la]];
                // corners: vertex ids ≥ 0, edge nodes as −1 − edge
                foreach (var (p, q, w) in (ReadOnlySpan<(int, int, int)>)[(a, -1 - eab, -1 - eda), (-1 - eab, b, -1 - ebd), (-1 - eda, -1 - ebd, d), (-1 - eab, -1 - ebd, -1 - eda)])
                {
                    foreach (int node in (ReadOnlySpan<int>)[p, q, w])
                    {
                        double nx, ny, nz, nu;
                        if (node >= 0) { nx = x[node]; ny = y[node]; nz = z[node]; nu = function[node]; }
                        else { int e = -1 - node; nx = quadratic.EdgeX[e]; ny = quadratic.EdgeY[e]; nz = quadratic.EdgeZ[e]; nu = quadratic.EdgeU[e]; }
                        positions.Add((float)nx); positions.Add((float)ny); positions.Add((float)nz);
                        colors.Add(r); colors.Add(g); colors.Add(bl);
                        values!.Add(Normalised(nu));
                    }
                }
                triangleSurface.Add(surface); triangleSurface.Add(surface); triangleSurface.Add(surface);   // 4 per face
                return;
            }

            foreach (int v in (ReadOnlySpan<int>)[a, b, d])
            {
                positions.Add((float)x[v]); positions.Add((float)y[v]); positions.Add((float)z[v]);
                colors.Add(r); colors.Add(g); colors.Add(bl);
                values?.Add(Normalised(function![v]));
            }
        }

        if (!exact)
        {
            var keep = new bool[nt];
            for (int t = 0; t < nt; t++)
                keep[t] = c is null || (flip ? c[t] >= cut : c[t] <= cut);
            for (int t = 0; t < nt; t++)
            {
                if (!keep[t]) continue;
                for (int f = 0; f < 4; f++)
                {
                    int nb = _across[t * 4 + f];
                    if (nb >= 0 && keep[nb]) continue;     // inner face of the kept part
                    Face(t, f);
                }
            }
            TriangleSurface = [.. triangleSurface];
            int n = positions.Count / 9;
            return new(ToBytes(positions), ToBytes(colors), values is null ? null : ToBytes(values), n, n, null, null);
        }

        // ---- exact cut: kept where dist ≤ 0
        var dist = new double[_mesh.VertexCount];
        for (int v = 0; v < dist.Length; v++) dist[v] = flip ? cut - coord![v] : coord![v] - cut;

        // the boundary faces with a vertex on the kept side, whole (the GPU clips them at the plane)
        for (int t = 0; t < nt; t++)
            for (int f = 0; f < 4; f++)
            {
                if (_across[t * 4 + f] >= 0) continue;
                int a = tets[t * 4 + (f + 1) % 4], b = tets[t * 4 + (f + 2) % 4], d = tets[t * 4 + (f + 3) % 4];
                if (dist[a] <= 0 || dist[b] <= 0 || dist[d] <= 0) Face(t, f);
            }
        int cutStart = positions.Count / 9;

        // the plane: one polygon per tetrahedron with vertices on both sides; its corners on the crossed edges, each with
        // barycentric coordinates in the tetrahedron (for P2)
        var lines = new List<float>();
        Span<int> neg = stackalloc int[4], pos = stackalloc int[4];     // local vertex numbers
        Span<double> lam = stackalloc double[16];                        // up to 4 corners × 4 barycentric coordinates
        Span<double> m01 = stackalloc double[4], m12 = stackalloc double[4], m20 = stackalloc double[4];   // P2: side midpoints
        for (int t = 0; t < nt; t++)
        {
            int nn = 0, np = 0;
            for (int i = 0; i < 4; i++)
            {
                if (dist[tets[t * 4 + i]] < 0) neg[nn++] = i;
                else pos[np++] = i;
            }
            if (nn == 0 || np == 0) continue;

            // corners in cyclic order
            int corners = 0;
            void Corner(Span<double> l, int i, int j)
            {
                double di = dist[tets[t * 4 + i]], dj = dist[tets[t * 4 + j]];
                double s = di / (di - dj);
                var row = l.Slice(corners * 4, 4);
                row.Clear();
                row[i] = 1 - s; row[j] = s;
                corners++;
            }
            if (nn == 1 || np == 1)
            {
                bool single = nn == 1;
                int r = single ? neg[0] : pos[0];
                var others = single ? pos[..np] : neg[..nn];
                foreach (int o in others) Corner(lam, r, o);
            }
            else
            {
                Corner(lam, neg[0], pos[0]); Corner(lam, neg[0], pos[1]); Corner(lam, neg[1], pos[1]); Corner(lam, neg[1], pos[0]);
            }

            var (cr, cg, cb) = FaceColor(t, -1);
            for (int k = 0; k < corners; k++)
            {
                int k2 = (k + 1) % corners;
                var (px, py, pz) = Point(t, lam.Slice(k * 4, 4));
                var (qx, qy, qz) = Point(t, lam.Slice(k2 * 4, 4));
                lines.Add((float)px); lines.Add((float)py); lines.Add((float)pz);
                lines.Add((float)qx); lines.Add((float)qy); lines.Add((float)qz);
            }
            for (int k = 1; k + 1 < corners; k++)       // fan: (0, k, k + 1)
            {
                var l0 = lam[..4]; var l1 = lam.Slice(k * 4, 4); var l2 = lam.Slice((k + 1) * 4, 4);
                if (quadratic is not null && function is not null)
                {
                    // 4 sub-triangles through the side midpoints, u from the P2 shape functions
                    for (int i = 0; i < 4; i++) { m01[i] = 0.5 * (l0[i] + l1[i]); m12[i] = 0.5 * (l1[i] + l2[i]); m20[i] = 0.5 * (l2[i] + l0[i]); }
                    CutTriangle(t, l0, m01, m20, cr, cg, cb);
                    CutTriangle(t, m01, l1, m12, cr, cg, cb);
                    CutTriangle(t, m20, m12, l2, cr, cg, cb);
                    CutTriangle(t, m01, m12, m20, cr, cg, cb);
                }
                else CutTriangle(t, l0, l1, l2, cr, cg, cb);
            }
        }

        void CutTriangle(int t, ReadOnlySpan<double> l0, ReadOnlySpan<double> l1, ReadOnlySpan<double> l2, float r, float g, float b)
        {
            CutVertex(t, l0, r, g, b);
            CutVertex(t, l1, r, g, b);
            CutVertex(t, l2, r, g, b);
            triangleSurface.Add(-1);
        }

        void CutVertex(int t, ReadOnlySpan<double> l, float r, float g, float b)
        {
            var (px, py, pz) = Point(t, l);
            positions.Add((float)px); positions.Add((float)py); positions.Add((float)pz);
            colors.Add(r); colors.Add(g); colors.Add(b);
            if (values is not null) values.Add(Normalised(Value(t, l)));
        }

        (double, double, double) Point(int t, ReadOnlySpan<double> l)
        {
            double px = 0, py = 0, pz = 0;
            for (int i = 0; i < 4; i++)
            {
                int v = tets[t * 4 + i];
                px += l[i] * x[v]; py += l[i] * y[v]; pz += l[i] * z[v];
            }
            return (px, py, pz);
        }

        // P1: linear in the barycentric coordinates; P2: the 10 shape functions λi(2λi − 1) and 4λiλj
        double Value(int t, ReadOnlySpan<double> l)
        {
            double u = 0;
            if (quadratic is null)
            {
                for (int i = 0; i < 4; i++) u += l[i] * function![tets[t * 4 + i]];
                return u;
            }
            for (int i = 0; i < 4; i++) u += l[i] * (2 * l[i] - 1) * function![tets[t * 4 + i]];
            for (int k = 0; k < 6; k++)
            {
                var (i, j) = P2Element.TetEdges[k];
                u += 4 * l[i] * l[j] * quadratic.EdgeU[quadratic.TetEdges[t * 6 + k]];
            }
            return u;
        }

        TriangleSurface = [.. triangleSurface];
        // three.js keeps n·p + c ≥ 0; kept is dist ≤ 0, i.e. −dist ≥ 0. A little slack, so the cut polygons (on the plane) are not clipped.
        double slack = 1e-6 * (hi - lo);
        double[] normal = axis switch { ClipAxis.X => [1, 0, 0], ClipAxis.Y => [0, 1, 0], _ => [0, 0, 1] };
        double[] plane = flip ? [normal[0], normal[1], normal[2], -cut + slack] : [-normal[0], -normal[1], -normal[2], cut + slack];
        return new(ToBytes(positions), ToBytes(colors), values is null ? null : ToBytes(values), positions.Count / 9, cutStart,
            ToBytes(lines), plane);
    }

    /// <summary>The colour of faces that are not on a surface (the cut through the mesh), linear RGB.</summary>
    private static readonly (float, float, float) CutColor = (0.62f, 0.64f, 0.67f);

    private int Local(int t, int v)
    {
        var tets = _mesh.Tetrahedra;
        for (int i = 0; i < 4; i++) if (tets[t * 4 + i] == v) return i;
        throw new InvalidOperationException("Vertex not in its tetrahedron.");
    }

    /// <summary>Local edge number (as in <see cref="P2Element.TetEdges"/>) of local vertices i, j: EdgeOf[i * 4 + j].</summary>
    private static readonly int[] EdgeOf = BuildEdgeOf();

    private static int[] BuildEdgeOf()
    {
        var r = new int[16];
        for (int k = 0; k < 6; k++)
        {
            var (i, j) = P2Element.TetEdges[k];
            r[i * 4 + j] = r[j * 4 + i] = k;
        }
        return r;
    }

    private static byte[] ToBytes(List<float> values) => MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(values)).ToArray();

    // ------------------------------------------------------------------ colours (linear RGB, as three.js expects)

    private static readonly (float R, float G, float B)[] LeafPalette =
    [
        (0.93f, 0.45f, 0.18f), (0.20f, 0.55f, 0.90f), (0.35f, 0.78f, 0.38f), (0.85f, 0.30f, 0.60f),
        (0.95f, 0.78f, 0.20f), (0.55f, 0.40f, 0.90f), (0.20f, 0.80f, 0.80f), (0.90f, 0.30f, 0.30f),
    ];

    /// <summary>Colour of a surface: leaves cycle through a palette, the box faces are muted blue-greys.</summary>
    public static (float R, float G, float B) SurfaceColor(int surface)
    {
        if (surface >= TetMesh.BoxXMin)
        {
            float shade = 0.30f + 0.04f * (surface - TetMesh.BoxXMin);
            return (shade, shade + 0.06f, shade + 0.14f);
        }
        var (r, g, b) = LeafPalette[surface % LeafPalette.Length];
        return (r * r, g * g, b * b);     // sRGB-ish → linear
    }

    public static string SurfaceCss(int surface)
    {
        var (r, g, b) = SurfaceColor(surface);
        return $"rgb({ToSrgb(r)}, {ToSrgb(g)}, {ToSrgb(b)})";
    }

    private static int ToSrgb(float linear) => (int)Math.Round(255 * Math.Sqrt(Math.Clamp(linear, 0, 1)));

    // ---- levels of a function: the same 16 colours as scene.js (viridis stops in sRGB, interpolated in sRGB)

    public const int Levels = 16;

    private static readonly (float R, float G, float B)[] LevelStops =
    [
        (0.267f, 0.005f, 0.329f), (0.231f, 0.322f, 0.546f), (0.128f, 0.567f, 0.551f), (0.369f, 0.789f, 0.383f), (0.993f, 0.906f, 0.144f),
    ];

    /// <summary>CSS colour of level i (0..15), as scene.js shows it.</summary>
    public static string LevelCss(int i)
    {
        float t = (i + 0.5f) / Levels * (LevelStops.Length - 1);
        int k = Math.Min((int)t, LevelStops.Length - 2);
        float f = t - k;
        var (a, b) = (LevelStops[k], LevelStops[k + 1]);
        static int Byte(float c) => (int)Math.Round(255 * Math.Clamp(c, 0, 1));
        return $"rgb({Byte(a.R + (b.R - a.R) * f)}, {Byte(a.G + (b.G - a.G) * f)}, {Byte(a.B + (b.B - a.B) * f)})";
    }

    // ---- the error of g relative to the tolerance, on a log scale from 0.01 to 10: cool below the tolerance (1),
    //      warm above it (the tetrahedra the next round refines)

    /// <summary>The ratios at the stops of the error scale, and their colours (sRGB).</summary>
    public static readonly double[] ErrorRatios = [0.01, 0.1, 1, 3, 10];

    private static readonly (float R, float G, float B)[] ErrorStops =
    [
        (0.16f, 0.24f, 0.48f), (0.24f, 0.56f, 0.78f), (0.88f, 0.88f, 0.80f), (0.96f, 0.56f, 0.20f), (0.80f, 0.12f, 0.14f),
    ];

    /// <summary>Colour (linear RGB) of a tetrahedron whose error is <paramref name="ratio"/> × the tolerance; grey if undefined.</summary>
    public static (float R, float G, float B) ErrorColor(double ratio)
    {
        if (double.IsNaN(ratio)) return (0.09f, 0.09f, 0.09f);
        double l = Math.Log10(Math.Clamp(ratio, ErrorRatios[0], ErrorRatios[^1]));
        int i = 0;
        while (i < ErrorRatios.Length - 2 && l > Math.Log10(ErrorRatios[i + 1])) i++;
        double l0 = Math.Log10(ErrorRatios[i]), l1 = Math.Log10(ErrorRatios[i + 1]);
        float f = (float)Math.Clamp((l - l0) / (l1 - l0), 0, 1);
        var (a, b) = (ErrorStops[i], ErrorStops[i + 1]);
        float r = a.R + (b.R - a.R) * f, g = a.G + (b.G - a.G) * f, bl = a.B + (b.B - a.B) * f;
        return (r * r, g * g, bl * bl);     // sRGB-ish → linear, as the other colours
    }

    /// <summary>The error scale as a CSS gradient (positions on the same log scale).</summary>
    public static string ErrorGradientCss()
    {
        double l0 = Math.Log10(ErrorRatios[0]), l1 = Math.Log10(ErrorRatios[^1]);
        var stops = ErrorRatios.Select((ratio, i) =>
        {
            var (r, g, b) = ErrorStops[i];
            double pos = (Math.Log10(ratio) - l0) / (l1 - l0) * 100;
            return $"rgb({(int)(r * 255)}, {(int)(g * 255)}, {(int)(b * 255)}) {pos.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}%";
        });
        return $"linear-gradient(90deg, {string.Join(", ", stops)})";
    }

    private static readonly (float R, float G, float B)[] QualityStops =
    [
        (0.843f, 0.188f, 0.153f), (0.988f, 0.553f, 0.349f), (0.996f, 0.878f, 0.545f), (0.851f, 0.937f, 0.545f), (0.102f, 0.596f, 0.314f),
    ];

    /// <summary>Red (bad, quality 0) … green (regular tetrahedron, quality 1), linear RGB.</summary>
    public static (float R, float G, float B) QualityColor(float q)
    {
        float t = Math.Clamp(q, 0, 1) * (QualityStops.Length - 1);
        int i = Math.Min((int)t, QualityStops.Length - 2);
        float f = t - i;
        var (a, b) = (QualityStops[i], QualityStops[i + 1]);
        float r = a.R + (b.R - a.R) * f, g = a.G + (b.G - a.G) * f, bl = a.B + (b.B - a.B) * f;
        return (r * r, g * g, bl * bl);
    }
}
