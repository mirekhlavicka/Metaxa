using System.Runtime.InteropServices;
using Metaxa.Meshing;
using Metaxa.FEM;

namespace Metaxa.Web.Services;

/// <summary>The clip plane: none, perpendicular to an axis, or facing the camera as it was when taken (View, 2026-12-22).</summary>
public enum ClipAxis { None, X, Y, Z, View }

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

    /// <summary>
    /// Feature edges (2026-12-22): boundary edges whose two boundary triangles lie on different surfaces (or one on none),
    /// 4 ints each: the vertices a, b and the two faces as t * 4 + f.
    /// </summary>
    private readonly int[] _features;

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

        // feature edges: the boundary faces around each boundary edge
        var firstFace = new Dictionary<(int, int), int>(mesh.BoundaryFaceCount * 2);
        var features = new List<int>();
        for (int code = 0; code < nt * 4; code++)
        {
            if (_across[code] >= 0) continue;
            int t = code >> 2, f = code & 3;
            for (int k = 1; k <= 3; k++)
            {
                int a = tets[t * 4 + (f + k) % 4], b = tets[t * 4 + (f + k % 3 + 1) % 4];
                var key = a < b ? (a, b) : (b, a);
                if (!firstFace.Remove(key, out int other)) { firstFace[key] = code; continue; }
                if (_surface[other] == _surface[code]) continue;
                features.Add(key.Item1); features.Add(key.Item2); features.Add(other); features.Add(code);
            }
        }
        _features = [.. features];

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

    /// <summary>The tetrahedron each triangle of the last <see cref="Build"/> belongs to (for the probe).</summary>
    public int[] TriangleTet { get; private set; } = [];

    /// <summary>Per triangle of the last <see cref="Build"/>: the barycentric coordinates of its 3 corners in its tetrahedron (12 floats).</summary>
    private float[] _triangleBary = [];

    /// <summary>
    /// The probe (2026-12-22): the barycentric coordinates in its tetrahedron of the point with barycentric coordinates
    /// (w0, w1, w2) in drawn triangle <paramref name="triangle"/>; false for an index outside the last drawing.
    /// </summary>
    public bool ProbePoint(int triangle, double w0, double w1, double w2, Span<double> lambda)
    {
        if (triangle < 0 || triangle >= TriangleTet.Length) return false;
        for (int i = 0; i < 4; i++)
        {
            int o = triangle * 12 + i;
            lambda[i] = w0 * _triangleBary[o] + w1 * _triangleBary[o + 4] + w2 * _triangleBary[o + 8];
        }
        return true;
    }

    /// <summary>
    /// The FEM value in tetrahedron t at barycentric coordinates l: P1 (<paramref name="quadratic"/> null) linear in the
    /// vertex values <paramref name="u"/>; P2 the 10 shape functions λi(2λi − 1) and 4λiλj with the edge values.
    /// </summary>
    public double ValueAt(int t, ReadOnlySpan<double> l, double[] u, QuadraticField? quadratic)
    {
        var tets = _mesh.Tetrahedra;
        double value = 0;
        if (quadratic is null)
        {
            for (int i = 0; i < 4; i++) value += l[i] * u[tets[t * 4 + i]];
            return value;
        }
        for (int i = 0; i < 4; i++) value += l[i] * (2 * l[i] - 1) * u[tets[t * 4 + i]];
        for (int k = 0; k < 6; k++)
        {
            var (i, j) = P2Element.TetEdges[k];
            value += 4 * l[i] * l[j] * quadratic.U[quadratic.TetEdges[t * 6 + k]];
        }
        return value;
    }

    /// <summary>Quality (mean ratio) of tetrahedron t.</summary>
    public double QualityOf(int t) => _quality[t];

    /// <summary>The drawn triangles of a surface (indices into the last <see cref="Build"/>), as raw int32 bytes for scene.js.</summary>
    public byte[] TrianglesOf(int surface)
    {
        var list = new List<int>();
        for (int i = 0; i < TriangleSurface.Length; i++) if (TriangleSurface[i] == surface) list.Add(i);
        return MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(list)).ToArray();
    }

    /// <summary>What <see cref="Build"/> returns for scene.js.</summary>
    /// <param name="CutStart">Triangles from here on are the exact cut (drawn without wireframe lines, 2026-12-22: the
    /// wireframe shows only the surfaces); = Triangles without an exact cut.</param>
    /// <param name="Outline">The exact cut: where the plane meets the drawn surface triangles, line segments (6 floats each)
    /// drawn with the wireframe; null without an exact cut.</param>
    /// <param name="Plane">The clip plane for the GPU, (nx, ny, nz, c): kept where n·p + c ≥ 0; null for no clipping.</param>
    /// <param name="IsoStart">Triangles from here on are isosurfaces (drawn with their own material, no lines); = Triangles without.</param>
    /// <param name="Features">Feature curves (where two surfaces meet) next to a drawn boundary face, as line segments (6 floats each), or null.</param>
    /// <param name="Normals">Smooth shading: a normal per triangle corner (9 floats per triangle), or null (flat shading).</param>
    public sealed record Drawing(byte[] Positions, byte[] Colors, byte[]? Values, int Triangles, int CutStart, byte[]? Outline, double[]? Plane, int IsoStart,
        byte[]? Features = null, byte[]? Normals = null);

    /// <summary>The number of feature edges of the mesh (boundary edges between different surfaces).</summary>
    public int FeatureEdgeCount => _features.Length / 4;

    /// <summary>Surface id of isosurface triangles in <see cref="TriangleSurface"/> (the clip cut is −1).</summary>
    public const int IsoSurface = -2;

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
    /// triangle; NaN far below, see <see cref="Normalised"/>), which scene.js draws as levels. With <paramref name="errors"/> (colour mode Error: the
    /// interpolation error per tetrahedron relative to the range of g) each face takes its tetrahedron's colour on the
    /// scale of <see cref="ErrorColor"/> (error / <paramref name="tolerance"/>). With a P2 <paramref name="quadratic"/> solution
    /// (its vertex values in <paramref name="function"/>) each face is drawn as 4 triangles through its edge midpoint nodes,
    /// with their values and positions (on the exact surface for curved P2), so the quadratic u shows between the vertices.
    /// With <paramref name="isoLevels"/> (2026-12-22; values of <paramref name="function"/>) the isosurfaces function = level
    /// are added after the boundary and the cut, coloured by their level: marching tetrahedra with the cut's routine
    /// (<see cref="Crossing"/>), exact for a linear function; a P2 solution is split into 8 tetrahedra through its edge
    /// nodes first (piecewise linear through the 10 nodes). Without an exact cut only the kept tetrahedra get them; with it,
    /// all, and the GPU clips them at the plane like the boundary.
    /// </summary>
    public Drawing Build(ClipAxis axis, double clip, bool flip, ColorMode mode,
        MeshSettings box, double[]? function = null, double low = 0, double high = 1, double[]? errors = null, double tolerance = 1,
        QuadraticField? quadratic = null, bool exact = false, double[]? isoLevels = null, double[]? viewNormal = null,
        bool features = false, bool smooth = false)
    {
        int nt = _mesh.TetrahedronCount;
        // the plane's unit normal n; coord = n·p per vertex, c = n·centroid per tetrahedron, [lo, hi] = n·p over the box
        double[]? normal = axis switch
        {
            ClipAxis.X => [1, 0, 0],
            ClipAxis.Y => [0, 1, 0],
            ClipAxis.Z => [0, 0, 1],
            ClipAxis.View when viewNormal is { Length: 3 } => viewNormal,
            _ => null,
        };
        double[]? c = axis switch { ClipAxis.X => _cx, ClipAxis.Y => _cy, ClipAxis.Z => _cz, _ => null };
        double[]? coord = axis switch { ClipAxis.X => _mesh.X, ClipAxis.Y => _mesh.Y, ClipAxis.Z => _mesh.Z, _ => null };
        var (lo, hi) = axis switch
        {
            ClipAxis.X => (box.XMin, box.XMax),
            ClipAxis.Y => (box.YMin, box.YMax),
            ClipAxis.Z => (box.ZMin, box.ZMax),
            _ => (0.0, 1.0),
        };
        if (axis == ClipAxis.View && normal is not null)
        {
            var (nx, ny, nz) = (normal[0], normal[1], normal[2]);
            coord = new double[_mesh.VertexCount];
            for (int v = 0; v < coord.Length; v++) coord[v] = nx * _mesh.X[v] + ny * _mesh.Y[v] + nz * _mesh.Z[v];
            c = new double[nt];
            for (int t = 0; t < nt; t++) c[t] = nx * _cx[t] + ny * _cy[t] + nz * _cz[t];
            (lo, hi) = (double.PositiveInfinity, double.NegativeInfinity);
            foreach (double bx in (ReadOnlySpan<double>)[box.XMin, box.XMax])
                foreach (double by in (ReadOnlySpan<double>)[box.YMin, box.YMax])
                    foreach (double bz in (ReadOnlySpan<double>)[box.ZMin, box.ZMax])
                    {
                        double d = nx * bx + ny * by + nz * bz;
                        (lo, hi) = (Math.Min(lo, d), Math.Max(hi, d));
                    }
        }
        double cut = lo + clip * (hi - lo);
        exact &= coord is not null;

        Array.Clear(SurfaceFaceCounts);
        var positions = new List<float>();
        var colors = new List<float>();
        var values = function is null ? null : new List<float>();
        var triangleSurface = new List<int>();
        var triangleTet = new List<int>();
        var triangleBary = new List<float>();
        var tets = _mesh.Tetrahedra;
        var (x, y, z) = (_mesh.X, _mesh.Y, _mesh.Z);
        float Normalised(double v) => MeshView.Normalised(v, low, high);

        (float, float, float) FaceColor(int t, int surface) => mode == ColorMode.Quality ? QualityColor(_quality[t])
            : mode == ColorMode.Error && errors is not null ? ErrorColor(errors[t] / tolerance)
            : surface >= 0 ? SurfaceColor(surface) : CutColor;

        var drawnFace = features ? new bool[nt * 4] : null;
        // smooth shading: per drawn triangle its boundary face (t * 4 + f, −1 = flat) and its 3 corner nodes (vertex id, or −1 − edge)
        var shadeFace = smooth ? new List<int>() : null;
        var shadeNodes = smooth ? new List<int>() : null;

        void Face(int t, int f)
        {
            if (drawnFace is not null) drawnFace[t * 4 + f] = true;
            int opposite = tets[t * 4 + f];
            int a = tets[t * 4 + (f + 1) % 4], b = tets[t * 4 + (f + 2) % 4], d = tets[t * 4 + (f + 3) % 4];
            if (Geometry.Volume6(x[a], y[a], z[a], x[b], y[b], z[b], x[d], y[d], z[d], x[opposite], y[opposite], z[opposite]) > 0)
                (b, d) = (d, b);    // outward

            int surface = _surface[t * 4 + f];
            if (surface >= 0) SurfaceFaceCounts[surface]++;
            triangleSurface.Add(surface);
            var (r, g, bl) = FaceColor(t, surface);
            int la = Local(t, a), lb = Local(t, b), ld = Local(t, d);

            if (quadratic is not null && function is not null)
            {
                // the face's edge nodes
                int eab = quadratic.TetEdges[t * 6 + EdgeOf[la * 4 + lb]];
                int ebd = quadratic.TetEdges[t * 6 + EdgeOf[lb * 4 + ld]];
                int eda = quadratic.TetEdges[t * 6 + EdgeOf[ld * 4 + la]];
                // corners: vertex ids ≥ 0, edge nodes as −1 − edge
                foreach (var (p, q, w) in (ReadOnlySpan<(int, int, int)>)[(a, -1 - eab, -1 - eda), (-1 - eab, b, -1 - ebd), (-1 - eda, -1 - ebd, d), (-1 - eab, -1 - ebd, -1 - eda)])
                {
                    triangleTet.Add(t);
                    if (shadeFace is not null)
                    {
                        shadeFace.Add(_across[t * 4 + f] < 0 ? t * 4 + f : -1);
                        shadeNodes!.Add(p); shadeNodes.Add(q); shadeNodes.Add(w);
                    }
                    foreach (int node in (ReadOnlySpan<int>)[p, q, w])
                    {
                        // barycentric coordinates in t: a vertex, or the midpoint of the edge between two of the face's corners
                        var (i0, i1) = node >= 0 ? (Local(t, node), Local(t, node))
                            : node == -1 - eab ? (la, lb) : node == -1 - ebd ? (lb, ld) : (ld, la);
                        for (int i = 0; i < 4; i++) triangleBary.Add((i == i0 ? 0.5f : 0f) + (i == i1 ? 0.5f : 0f));
                        double nx, ny, nz, nu;
                        if (node >= 0) { nx = x[node]; ny = y[node]; nz = z[node]; nu = function[node]; }
                        else { int e = -1 - node; nx = quadratic.X[e]; ny = quadratic.Y[e]; nz = quadratic.Z[e]; nu = quadratic.U[e]; }
                        positions.Add((float)nx); positions.Add((float)ny); positions.Add((float)nz);
                        colors.Add(r); colors.Add(g); colors.Add(bl);
                        values!.Add(Normalised(nu));
                    }
                }
                triangleSurface.Add(surface); triangleSurface.Add(surface); triangleSurface.Add(surface);   // 4 per face
                return;
            }

            triangleTet.Add(t);
            if (shadeFace is not null)
            {
                shadeFace.Add(_across[t * 4 + f] < 0 ? t * 4 + f : -1);
                shadeNodes!.Add(a); shadeNodes.Add(b); shadeNodes.Add(d);
            }
            foreach (int lv in (ReadOnlySpan<int>)[la, lb, ld])
                for (int i = 0; i < 4; i++) triangleBary.Add(i == lv ? 1f : 0f);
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
            int n = positions.Count / 9;
            (_isoStart, _isoKeep) = (n, keep);
            if (isoLevels is { Length: > 0 } && function is not null && values is not null)
                AddIsosurfaces(keep, isoLevels, function, quadratic, low, high, positions, colors, values, triangleSurface, triangleTet, triangleBary);
            TriangleSurface = [.. triangleSurface];
            TriangleTet = [.. triangleTet];
            _triangleBary = [.. triangleBary];
            return new(ToBytes(positions), ToBytes(colors), values is null ? null : ToBytes(values), positions.Count / 9, n, null, null, n,
                FeatureLines(drawnFace, quadratic is not null && function is not null ? quadratic : null),
                shadeFace is null ? null : Normals(positions, shadeFace, shadeNodes!, quadratic is not null && function is not null ? quadratic : null));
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

        // the outline: where the plane crosses the drawn surface triangles (also the 4 sub-triangles of a curved P2 face)
        int ax = axis switch { ClipAxis.X => 0, ClipAxis.Y => 1, ClipAxis.Z => 2, _ => -1 };    // −1: a general normal
        var outline = new List<float>();
        Span<double> td = stackalloc double[3];
        for (int i = 0; i < positions.Count; i += 9)
        {
            int nNeg = 0;
            for (int k = 0; k < 3; k++)
            {
                double p = ax >= 0 ? positions[i + 3 * k + ax]
                    : normal![0] * positions[i + 3 * k] + normal[1] * positions[i + 3 * k + 1] + normal[2] * positions[i + 3 * k + 2];
                td[k] = flip ? cut - p : p - cut;
                if (td[k] < 0) nNeg++;
            }
            if (nNeg == 0 || nNeg == 3) continue;
            for (int k = 0; k < 3; k++)
            {
                int k2 = (k + 1) % 3;
                if (td[k] < 0 == td[k2] < 0) continue;      // two of the three sides cross
                double s = td[k] / (td[k] - td[k2]);
                for (int j = 0; j < 3; j++)
                    outline.Add(j == ax ? (float)cut : (float)((1 - s) * positions[i + 3 * k + j] + s * positions[i + 3 * k2 + j]));
            }
        }

        // the plane: one polygon per tetrahedron with vertices on both sides; its corners on the crossed edges, each with
        // barycentric coordinates in the tetrahedron (for P2)
        Span<double> lam = stackalloc double[16];                        // up to 4 corners × 4 barycentric coordinates
        Span<double> m01 = stackalloc double[4], m12 = stackalloc double[4], m20 = stackalloc double[4];   // P2: side midpoints
        Span<double> td4 = stackalloc double[4];
        for (int t = 0; t < nt; t++)
        {
            for (int i = 0; i < 4; i++) td4[i] = dist[tets[t * 4 + i]];
            int corners = Crossing(td4, lam);
            if (corners == 0) continue;

            var (cr, cg, cb) = FaceColor(t, -1);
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
            triangleTet.Add(t);
            for (int i = 0; i < 4; i++) triangleBary.Add((float)l0[i]);
            for (int i = 0; i < 4; i++) triangleBary.Add((float)l1[i]);
            for (int i = 0; i < 4; i++) triangleBary.Add((float)l2[i]);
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

        double Value(int t, ReadOnlySpan<double> l) => ValueAt(t, l, function!, quadratic);

        int isoStart = positions.Count / 9;
        (_isoStart, _isoKeep) = (isoStart, null);
        if (isoLevels is { Length: > 0 } && function is not null && values is not null)
            AddIsosurfaces(null, isoLevels, function, quadratic, low, high, positions, colors, values, triangleSurface, triangleTet, triangleBary);

        TriangleSurface = [.. triangleSurface];
        TriangleTet = [.. triangleTet];
        _triangleBary = [.. triangleBary];
        // three.js keeps n·p + c ≥ 0; kept is dist ≤ 0, i.e. −dist ≥ 0. A little slack, so the cut polygons (on the plane) are not clipped.
        double slack = 1e-6 * (hi - lo);
        double[] plane = flip ? [normal[0], normal[1], normal[2], -cut + slack] : [-normal[0], -normal[1], -normal[2], cut + slack];
        return new(ToBytes(positions), ToBytes(colors), values is null ? null : ToBytes(values), positions.Count / 9, cutStart, ToBytes(outline), plane, isoStart,
            FeatureLines(drawnFace, quadratic is not null && function is not null ? quadratic : null),
            shadeFace is null ? null : Normals(positions, shadeFace, shadeNodes!, quadratic is not null && function is not null ? quadratic : null));
    }

    /// <summary>
    /// Adds the isosurfaces function = level in the tetrahedra kept (null: all) to a drawing's lists: marching tetrahedra,
    /// a P2 solution split into 8 tetrahedra through its edge nodes. Used by <see cref="Build"/> and <see cref="Recolour"/>.
    /// </summary>
    private void AddIsosurfaces(bool[]? keep, double[] isoLevels, double[] function, QuadraticField? quadratic, double low, double high,
        List<float> positions, List<float> colors, List<float> values, List<int> triangleSurface, List<int> triangleTet, List<float> triangleBary)
    {
        int nt = _mesh.TetrahedronCount;
        var tets = _mesh.Tetrahedra;
        var (x, y, z) = (_mesh.X, _mesh.Y, _mesh.Z);
        Span<double> d = stackalloc double[4];
        Span<double> sub = stackalloc double[16];                    // crossing corners in the (sub-)tetrahedron
        Span<double> l = stackalloc double[12];                      // a triangle's corners in t
        Span<double> nodeValue = stackalloc double[10];              // P2: the 4 vertices and the 6 edge nodes
        for (int t = 0; t < nt; t++)
        {
            if (keep is not null && !keep[t]) continue;
            bool defined = true;
            for (int i = 0; i < 4; i++)
            {
                nodeValue[i] = function[tets[t * 4 + i]];
                if (!double.IsFinite(nodeValue[i])) defined = false;
            }
            if (!defined) continue;                                  // NaN region: no isosurface
            if (quadratic is not null)
                for (int k = 0; k < 6; k++) nodeValue[4 + k] = quadratic.U[quadratic.TetEdges[t * 6 + k]];
            foreach (double level in isoLevels)
            {
                float shown = Normalised(level, low, high);
                if (quadratic is null)
                {
                    for (int i = 0; i < 4; i++) d[i] = nodeValue[i] - level;
                    int corners = Crossing(d, sub);
                    for (int k = 1; k + 1 < corners; k++)
                        IsoTriangle(t, sub[..4], sub.Slice(k * 4, 4), sub.Slice((k + 1) * 4, 4), shown);
                    continue;
                }
                for (int st = 0; st < 8; st++)
                {
                    for (int i = 0; i < 4; i++) d[i] = nodeValue[SubTets[st * 4 + i]] - level;
                    int corners = Crossing(d, sub);
                    if (corners == 0) continue;
                    // the corners in t: through the barycentric coordinates of the sub-tetrahedron's nodes
                    for (int k = 1; k + 1 < corners; k++)
                    {
                        l.Clear();
                        for (int c3 = 0; c3 < 3; c3++)
                        {
                            var row = sub.Slice((c3 == 0 ? 0 : k + c3 - 1) * 4, 4);
                            for (int i = 0; i < 4; i++)
                            {
                                int node = SubTets[st * 4 + i];
                                for (int j = 0; j < 4; j++) l[c3 * 4 + j] += row[i] * NodeBary[node * 4 + j];
                            }
                        }
                        IsoTriangle(t, l[..4], l.Slice(4, 4), l.Slice(8, 4), shown);
                    }
                }
            }
        }

        void IsoTriangle(int t, ReadOnlySpan<double> l0, ReadOnlySpan<double> l1, ReadOnlySpan<double> l2, float shown)
        {
            foreach (var l in (ReadOnlySpan<int>)[0, 1, 2])
            {
                var (px, py, pz) = Point(t, l == 0 ? l0 : l == 1 ? l1 : l2);
                positions.Add((float)px); positions.Add((float)py); positions.Add((float)pz);
                colors.Add(CutColor.Item1); colors.Add(CutColor.Item2); colors.Add(CutColor.Item3);
                values.Add(shown);
            }
            triangleSurface.Add(IsoSurface);
            triangleTet.Add(t);
            for (int i = 0; i < 4; i++) triangleBary.Add((float)l0[i]);
            for (int i = 0; i < 4; i++) triangleBary.Add((float)l1[i]);
            for (int i = 0; i < 4; i++) triangleBary.Add((float)l2[i]);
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
    }

    /// <summary>
    /// The value sent to the shader: [low, high] → 0..1, values outside beyond that (the shader clamps them); undefined is
    /// far below everything, so a triangle with an undefined corner is grey as a whole.
    /// </summary>
    private static float Normalised(double v, double low, double high)
        => !double.IsFinite(v) ? -1e6f : high > low ? (float)Math.Clamp((v - low) / (high - low), -900, 900) : 0.5f;

    /// <summary>What <see cref="Recolour"/> returns: values of all triangles, and the isosurfaces' positions (null: none drawn).</summary>
    public sealed record Recoloured(byte[] Values, byte[]? IsoPositions, int Triangles);

    /// <summary>
    /// The last <see cref="Build"/> with other values of the function (a frame of the heat equation, another range): the
    /// values of its triangles, and the isosurfaces made anew. The surface, the cut, their lines and normals stay as they
    /// are in the browser. P2: the edge nodes must be those of that drawing.
    /// </summary>
    public Recoloured Recolour(double[] function, QuadraticField? quadratic, double low, double high, double[]? isoLevels)
    {
        var tets = _mesh.Tetrahedra;
        var values = new List<float>(_isoStart * 3);
        Span<double> l = stackalloc double[4];
        for (int i = 0; i < _isoStart; i++)
        {
            if (quadratic is not null)
            {
                for (int o = i * 12; o < i * 12 + 12; o += 4)
                {
                    for (int j = 0; j < 4; j++) l[j] = _triangleBary[o + j];
                    values.Add(Normalised(ValueAt(TriangleTet[i], l, function, quadratic), low, high));
                }
                continue;
            }
            int t = TriangleTet[i] * 4;
            double u0 = function[tets[t]], u1 = function[tets[t + 1]], u2 = function[tets[t + 2]], u3 = function[tets[t + 3]];
            for (int o = i * 12; o < i * 12 + 12; o += 4)
                values.Add(Normalised(_triangleBary[o] * u0 + _triangleBary[o + 1] * u1 + _triangleBary[o + 2] * u2 + _triangleBary[o + 3] * u3, low, high));
        }
        if (isoLevels is null) return new(ToBytes(values), null, _isoStart);

        var positions = new List<float>();
        var surface = new List<int>();
        var tet = new List<int>();
        var bary = new List<float>();
        AddIsosurfaces(_isoKeep, isoLevels, function, quadratic, low, high, positions, [], values, surface, tet, bary);
        TriangleSurface = [.. TriangleSurface.AsSpan(0, _isoStart), .. surface];
        TriangleTet = [.. TriangleTet.AsSpan(0, _isoStart), .. tet];
        _triangleBary = [.. _triangleBary.AsSpan(0, _isoStart * 12), .. bary];
        return new(ToBytes(values), ToBytes(positions), TriangleTet.Length);
    }

    private int _isoStart;          // the last Build: its isosurfaces start at this triangle
    private bool[]? _isoKeep;       // and are drawn in these tetrahedra (null: all)

    // ------------------------------------------------------------------ smooth shading (2026-12-22)

    private TetMesher.Projector? _projector;
    private readonly Dictionary<(int, int), (float, float, float)> _exactNormal = [];     // (vertex, surface) → unit gradient or NaN
    private Dictionary<(int, int), (double, double, double)>? _averaged;                  // (vertex, surface) → averaged outward normal

    /// <summary>
    /// A normal per triangle corner. Boundary faces: the exact normal ∇g/|∇g| of the face's surface at the corner (a mesh
    /// vertex, or a P2 edge node on the curved surface), turned to the side of the drawn triangle; where the gradient is
    /// not usable (undefined, zero, or more than 60° from the triangle) or the face has no surface, the angle-weighted
    /// average of the outward normals of the boundary faces of the same surface around the vertex (the triangle's own
    /// normal at an edge node). Other triangles (the cut, inner faces, isosurfaces) keep their flat normal.
    /// Triangles after the last recorded one (the cut, isosurfaces) are flat.
    /// </summary>
    private byte[] Normals(List<float> positions, List<int> shadeFace, List<int> shadeNodes, QuadraticField? quadratic)
    {
        int n = positions.Count / 9;
        var normals = new float[n * 9];
        for (int i = 0; i < n; i++)
        {
            int o = i * 9;
            double ux = positions[o + 3] - positions[o], uy = positions[o + 4] - positions[o + 1], uz = positions[o + 5] - positions[o + 2];
            double vx = positions[o + 6] - positions[o], vy = positions[o + 7] - positions[o + 1], vz = positions[o + 8] - positions[o + 2];
            double fx = uy * vz - uz * vy, fy = uz * vx - ux * vz, fz = ux * vy - uy * vx;
            double fl = Math.Sqrt(fx * fx + fy * fy + fz * fz);
            if (fl > 0) { fx /= fl; fy /= fl; fz /= fl; }
            int code = i < shadeFace.Count ? shadeFace[i] : -1;
            for (int k = 0; k < 3; k++)
            {
                var (nx, ny, nz) = code < 0 ? (fx, fy, fz)
                    : CornerNormal(shadeNodes[i * 3 + k], _surface[code], positions[o + 3 * k], positions[o + 3 * k + 1], positions[o + 3 * k + 2], fx, fy, fz, quadratic);
                normals[o + 3 * k] = (float)nx; normals[o + 3 * k + 1] = (float)ny; normals[o + 3 * k + 2] = (float)nz;
            }
        }
        return MemoryMarshal.AsBytes(normals.AsSpan()).ToArray();
    }

    private (double, double, double) CornerNormal(int node, int surface, double px, double py, double pz, double fx, double fy, double fz, QuadraticField? quadratic)
    {
        if (surface >= 0)
        {
            (float, float, float) g;
            if (node < 0 || !_exactNormal.TryGetValue((node, surface), out g))
            {
                _projector ??= new TetMesher.Projector(_mesh);
                g = _projector.Gradient(surface, px, py, pz, out double gx, out double gy, out double gz)
                    ? ((float, float, float))(gx, gy, gz) : (float.NaN, float.NaN, float.NaN);
                if (float.IsFinite(g.Item1))
                {
                    double l = Math.Sqrt((double)g.Item1 * g.Item1 + (double)g.Item2 * g.Item2 + (double)g.Item3 * g.Item3);
                    g = ((float)(g.Item1 / l), (float)(g.Item2 / l), (float)(g.Item3 / l));
                }
                if (node >= 0) _exactNormal[(node, surface)] = g;
            }
            if (float.IsFinite(g.Item1))
            {
                double c = g.Item1 * fx + g.Item2 * fy + g.Item3 * fz;
                if (Math.Abs(c) >= 0.5) return c >= 0 ? (g.Item1, g.Item2, g.Item3) : (-g.Item1, -g.Item2, -g.Item3);
            }
        }
        if (node < 0) return (fx, fy, fz);
        _averaged ??= AveragedNormals();
        if (_averaged.TryGetValue((node, surface), out var a))
        {
            double c = a.Item1 * fx + a.Item2 * fy + a.Item3 * fz;
            return c >= 0 ? a : (-a.Item1, -a.Item2, -a.Item3);
        }
        return (fx, fy, fz);
    }

    /// <summary>Per (vertex, surface): the angle-weighted average of the outward normals of the boundary faces of that surface around the vertex.</summary>
    private Dictionary<(int, int), (double, double, double)> AveragedNormals()
    {
        var sum = new Dictionary<(int, int), (double, double, double)>();
        var tets = _mesh.Tetrahedra;
        var (x, y, z) = (_mesh.X, _mesh.Y, _mesh.Z);
        for (int code = 0; code < _across.Length; code++)
        {
            if (_across[code] >= 0) continue;
            int t = code >> 2, f = code & 3;
            int opposite = tets[t * 4 + f];
            int a = tets[t * 4 + (f + 1) % 4], b = tets[t * 4 + (f + 2) % 4], d = tets[t * 4 + (f + 3) % 4];
            if (Geometry.Volume6(x[a], y[a], z[a], x[b], y[b], z[b], x[d], y[d], z[d], x[opposite], y[opposite], z[opposite]) > 0)
                (b, d) = (d, b);    // outward
            double ux = x[b] - x[a], uy = y[b] - y[a], uz = z[b] - z[a];
            double vx = x[d] - x[a], vy = y[d] - y[a], vz = z[d] - z[a];
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nl == 0) continue;
            (nx, ny, nz) = (nx / nl, ny / nl, nz / nl);
            int s = _surface[code];
            ReadOnlySpan<int> corner = [a, b, d];
            for (int k = 0; k < 3; k++)
            {
                int p = corner[k], q = corner[(k + 1) % 3], r = corner[(k + 2) % 3];
                double ax = x[q] - x[p], ay = y[q] - y[p], az = z[q] - z[p];
                double bx = x[r] - x[p], by = y[r] - y[p], bz = z[r] - z[p];
                double cos = (ax * bx + ay * by + az * bz) / Math.Sqrt((ax * ax + ay * ay + az * az) * (bx * bx + by * by + bz * bz));
                double angle = Math.Acos(Math.Clamp(cos, -1, 1));
                var old = sum.GetValueOrDefault((p, s));
                sum[(p, s)] = (old.Item1 + angle * nx, old.Item2 + angle * ny, old.Item3 + angle * nz);
            }
        }
        foreach (var key in sum.Keys.ToList())
        {
            var (sx, sy, sz) = sum[key];
            double l = Math.Sqrt(sx * sx + sy * sy + sz * sz);
            sum[key] = l > 0 ? (sx / l, sy / l, sz / l) : (0, 0, 0);
        }
        return sum;
    }

    /// <summary>
    /// The feature edges with a drawn boundary face beside them, as line segments; with a drawn P2 solution through the
    /// edge node (curved on the boundary), as the faces are drawn. Null when not asked for.
    /// </summary>
    private byte[]? FeatureLines(bool[]? drawnFace, QuadraticField? quadratic)
    {
        if (drawnFace is null) return null;
        var lines = new List<float>();
        var (x, y, z) = (_mesh.X, _mesh.Y, _mesh.Z);
        for (int i = 0; i < _features.Length; i += 4)
        {
            int a = _features[i], b = _features[i + 1], c1 = _features[i + 2], c2 = _features[i + 3];
            if (!drawnFace[c1] && !drawnFace[c2]) continue;
            if (quadratic is null)
            {
                lines.Add((float)x[a]); lines.Add((float)y[a]); lines.Add((float)z[a]);
                lines.Add((float)x[b]); lines.Add((float)y[b]); lines.Add((float)z[b]);
                continue;
            }
            int t = c1 >> 2;
            int e = quadratic.TetEdges[t * 6 + EdgeOf[Local(t, a) * 4 + Local(t, b)]];
            var (mx, my, mz) = ((float)quadratic.X[e], (float)quadratic.Y[e], (float)quadratic.Z[e]);
            lines.Add((float)x[a]); lines.Add((float)y[a]); lines.Add((float)z[a]); lines.Add(mx); lines.Add(my); lines.Add(mz);
            lines.Add(mx); lines.Add(my); lines.Add(mz); lines.Add((float)x[b]); lines.Add((float)y[b]); lines.Add((float)z[b]);
        }
        return ToBytes(lines);
    }

    /// <summary>
    /// Where a linear function with values <paramref name="d"/> at the 4 corners of a tetrahedron crosses zero (negative =
    /// one side, the rest the other): the polygon's corners in cyclic order, each as 4 barycentric coordinates in
    /// <paramref name="lambda"/> (on the crossed edges). Returns the number of corners: 0, 3 or 4.
    /// </summary>
    public static int Crossing(ReadOnlySpan<double> d, Span<double> lambda)
    {
        Span<int> neg = stackalloc int[4], pos = stackalloc int[4];
        int nn = 0, np = 0;
        for (int i = 0; i < 4; i++)
        {
            if (d[i] < 0) neg[nn++] = i;
            else pos[np++] = i;
        }
        if (nn == 0 || np == 0) return 0;
        int corners = 0;
        void Corner(Span<double> l, ReadOnlySpan<double> d, int i, int j)
        {
            double s = d[i] / (d[i] - d[j]);
            var row = l.Slice(corners * 4, 4);
            row.Clear();
            row[i] = 1 - s; row[j] = s;
            corners++;
        }
        if (nn == 1 || np == 1)
        {
            int r = nn == 1 ? neg[0] : pos[0];
            var others = nn == 1 ? pos[..np] : neg[..nn];
            foreach (int o in others) Corner(lambda, d, r, o);
        }
        else
        {
            Corner(lambda, d, neg[0], pos[0]); Corner(lambda, d, neg[0], pos[1]); Corner(lambda, d, neg[1], pos[1]); Corner(lambda, d, neg[1], pos[0]);
        }
        return corners;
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

    /// <summary>The same in sRGB, 0..255; a boundary triangle without a surface has the colour of the cut, as in the view.</summary>
    public static (byte R, byte G, byte B) SurfaceRgb(int surface)
    {
        var (r, g, b) = surface >= 0 ? SurfaceColor(surface) : CutColor;
        return ((byte)ToSrgb(r), (byte)ToSrgb(g), (byte)ToSrgb(b));
    }

    public static string SurfaceCss(int surface)
    {
        var (r, g, b) = SurfaceRgb(surface);
        return $"rgb({r}, {g}, {b})";
    }

    private static int ToSrgb(float linear) => (int)Math.Round(255 * Math.Sqrt(Math.Clamp(linear, 0, 1)));

    // ---- levels of a function: the same 16 colours as scene.js (viridis stops in sRGB, interpolated in sRGB)

    public const int Levels = 16;

    private static readonly (float R, float G, float B)[] LevelStops =
    [
        (0.267f, 0.005f, 0.329f), (0.231f, 0.322f, 0.546f), (0.128f, 0.567f, 0.551f), (0.369f, 0.789f, 0.383f), (0.993f, 0.906f, 0.144f),
    ];

    /// <summary>The continuous scale as a CSS gradient through the viridis stops (as scene.js interpolates them).</summary>
    public static string ContinuousCss()
    {
        static int Byte(float c) => (int)Math.Round(255 * Math.Clamp(c, 0, 1));
        var stops = LevelStops.Select((c, i) => $"rgb({Byte(c.R)}, {Byte(c.G)}, {Byte(c.B)}) {(100.0 * i / (LevelStops.Length - 1)).ToString("F0", System.Globalization.CultureInfo.InvariantCulture)}%");
        return $"linear-gradient(90deg, {string.Join(", ", stops)})";
    }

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

    /// <summary>
    /// A P2 tetrahedron's 10 nodes (0..3 the vertices, 4 + k the midpoint of local edge k of <see cref="P2Element.TetEdges"/>)
    /// as barycentric coordinates (4 per node).
    /// </summary>
    private static readonly double[] NodeBary = BuildNodeBary();

    private static double[] BuildNodeBary()
    {
        var b = new double[40];
        for (int i = 0; i < 4; i++) b[i * 4 + i] = 1;
        for (int k = 0; k < 6; k++)
        {
            var (i, j) = P2Element.TetEdges[k];
            b[(4 + k) * 4 + i] = 0.5;
            b[(4 + k) * 4 + j] = 0.5;
        }
        return b;
    }

    /// <summary>
    /// The 8 tetrahedra a P2 tetrahedron is split into for its isosurfaces (node numbers as in <see cref="NodeBary"/>): one at
    /// each vertex, and the inner octahedron cut along the diagonal between the midpoints of edges 02 and 13.
    /// </summary>
    private static readonly int[] SubTets = BuildSubTets();

    private static int[] BuildSubTets()
    {
        int M(int i, int j) => 4 + EdgeOf[i * 4 + j];
        int m01 = M(0, 1), m02 = M(0, 2), m03 = M(0, 3), m12 = M(1, 2), m13 = M(1, 3), m23 = M(2, 3);
        return
        [
            0, m01, m02, m03,
            m01, 1, m12, m13,
            m02, m12, 2, m23,
            m03, m13, m23, 3,
            m01, m02, m03, m13,
            m01, m02, m12, m13,
            m02, m03, m13, m23,
            m02, m12, m13, m23,
        ];
    }
}
