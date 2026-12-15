// Port of TriangleMeshDistance (https://github.com/InteractiveComputerGraphics/TriangleMeshDistance) to C#.
//
// MIT License
//
// Copyright (c) 2021 José Antonio Fernández Fernández
//
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
// documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
// rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
// persons to whom the Software is furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
// Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
// WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
// COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
// OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

using System.Runtime.CompilerServices;

namespace Metaxa.Meshing.Sdf;

/// <summary>
/// Signed distance to a closed, consistently oriented triangle mesh (outward normals: negative inside).
/// The same algorithm as the C++ original: a bounding-sphere hierarchy built by median splits along the longest box
/// axis, Ericson's point-triangle distance, and the sign from the angle-weighted pseudonormal of the nearest feature
/// (Bærentzen and Aanæs). Changes: flat arrays instead of objects (no per-node or per-triangle objects, which the
/// WebAssembly GC handles badly), the triangle coordinates copied per triangle for locality, an iterative traversal
/// with an explicit stack, and the nearest point returned, so the gradient (p − q) / d comes for free.
/// Single-threaded use; a query allocates nothing.
/// </summary>
public sealed class TriangleMeshDistance
{
    // per triangle: 9 coordinates (a, b, c)
    private readonly double[] _tri;
    // per node: left child, right child (left = -1: a leaf, right = the triangle); per child its bounding sphere
    private readonly int[] _left, _right;
    private readonly double[] _sphere;            // per node: left centre xyz, radius, right centre xyz, radius (8)
    // pseudonormals: per triangle the face (3) and its edges 01, 12, 02 (9), per vertex (3)
    private readonly double[] _faceNormal, _edgeNormal, _vertexNormal;
    private readonly int[] _triangles;
    private readonly int _nodeCount;
    private int _lastTri = -1;                    // the nearest triangle of the last query
    private readonly double _tiny;                // below this distance the direction p − q is rounding noise
    private readonly double[]? _areaNormal;       // winding number: per node the sum of its triangles' area vectors (3)
    private readonly sbyte[]? _windOut;           // per triangle: the winding number on its outer side, once known (see Outside)
    private const sbyte WindUnknown = sbyte.MinValue, WindExact = sbyte.MaxValue;
    private readonly sbyte[]? _vertexClean;       // per vertex: 0 unknown, 1 its star is clean (the side test holds), -1 not
    private int[]? _starStart, _star;             // the triangles around each vertex (built on first use)

    /// <summary>All edges are shared by exactly two triangles (closed); the sign is meaningless otherwise.</summary>
    public bool IsClosed { get; }
    public int TriangleCount => _triangles.Length / 3;
    public int VertexCount { get; }

    /// <summary>Number of distance queries so far (for statistics).</summary>
    public long Queries { get; private set; }

    /// <summary>
    /// The sign comes from the generalized winding number (inside where it exceeds 1/2) instead of the nearest
    /// triangle's pseudonormal: robust for overlapping or self-intersecting parts, inner shells and small holes, where
    /// the pseudonormal sign jumps inside the model. The distance is the same (to all triangles, buried ones too, so a
    /// lower bound of the distance to the solid's boundary: g stays 1-Lipschitz). Each query costs a second traversal.
    /// </summary>
    public bool UsesWindingNumber => _areaNormal is not null;

    /// <summary>Winding-number evaluations so far (for statistics).</summary>
    public long WindingQueries { get; private set; }

    /// <summary>Bounding box of the vertices.</summary>
    public (double X, double Y, double Z) Min { get; }
    public (double X, double Y, double Z) Max { get; }

    /// <param name="vertices">xyz per vertex.</param>
    /// <param name="triangles">3 vertex indices per triangle, counter-clockwise seen from outside.</param>
    /// <param name="windingNumber">Take the sign from the winding number (see <see cref="UsesWindingNumber"/>).</param>
    public TriangleMeshDistance(double[] vertices, int[] triangles, bool windingNumber = false)
    {
        int nt = triangles.Length / 3, nv = vertices.Length / 3;
        if (nt == 0) throw new ArgumentException("The mesh has no triangles.");
        if (triangles.Length % 3 != 0 || vertices.Length % 3 != 0) throw new ArgumentException("Coordinates and indices come in threes.");
        foreach (int i in triangles)
            if ((uint)i >= (uint)nv) throw new ArgumentException("A triangle refers to a vertex that does not exist.");
        VertexCount = nv;
        _triangles = (int[])triangles.Clone();

        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        for (int v = 0; v < nv; v++)
        {
            minX = Math.Min(minX, vertices[v * 3]); maxX = Math.Max(maxX, vertices[v * 3]);
            minY = Math.Min(minY, vertices[v * 3 + 1]); maxY = Math.Max(maxY, vertices[v * 3 + 1]);
            minZ = Math.Min(minZ, vertices[v * 3 + 2]); maxZ = Math.Max(maxZ, vertices[v * 3 + 2]);
        }
        Min = (minX, minY, minZ);
        Max = (maxX, maxY, maxZ);
        _tiny = 1e-9 * Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ));

        // ---- the tree: built over a permutation of the triangles, then the coordinates are stored in leaf order
        var order = new int[nt];
        for (int i = 0; i < nt; i++) order[i] = i;
        int maxNodes = 2 * nt - 1;
        _left = new int[maxNodes];
        _right = new int[maxNodes];
        _sphere = new double[maxNodes * 8];
        var key = new double[nt];
        int count = 1;
        Span<double> rootSphere = stackalloc double[4];
        Build(0, rootSphere, vertices, order, key, 0, nt, ref count);
        _nodeCount = count;

        _tri = new double[nt * 9];
        for (int t = 0; t < nt; t++)
            for (int c = 0; c < 3; c++)
            {
                int v = triangles[t * 3 + c];
                _tri[t * 9 + c * 3] = vertices[v * 3];
                _tri[t * 9 + c * 3 + 1] = vertices[v * 3 + 1];
                _tri[t * 9 + c * 3 + 2] = vertices[v * 3 + 2];
            }

        // ---- pseudonormals
        _faceNormal = new double[nt * 3];
        _edgeNormal = new double[nt * 9];
        _vertexNormal = new double[nv * 3];
        var edgeSum = new Dictionary<long, (double X, double Y, double Z, int Count)>(nt * 2);
        for (int t = 0; t < nt; t++)
        {
            int i0 = triangles[t * 3], i1 = triangles[t * 3 + 1], i2 = triangles[t * 3 + 2];
            var a = P(vertices, i0); var b = P(vertices, i1); var c = P(vertices, i2);
            var n = Normalized(Cross(Sub(b, a), Sub(c, a)));
            _faceNormal[t * 3] = n.X; _faceNormal[t * 3 + 1] = n.Y; _faceNormal[t * 3 + 2] = n.Z;

            double alpha0 = Angle(Sub(b, a), Sub(c, a)), alpha1 = Angle(Sub(a, b), Sub(c, b)), alpha2 = Angle(Sub(b, c), Sub(a, c));
            AddScaled(_vertexNormal, i0, alpha0, n);
            AddScaled(_vertexNormal, i1, alpha1, n);
            AddScaled(_vertexNormal, i2, alpha2, n);

            AddEdge(edgeSum, i0, i1, n, nv);
            AddEdge(edgeSum, i1, i2, n, nv);
            AddEdge(edgeSum, i0, i2, n, nv);
        }
        for (int v = 0; v < nv; v++)
        {
            var n = Normalized((_vertexNormal[v * 3], _vertexNormal[v * 3 + 1], _vertexNormal[v * 3 + 2]));
            _vertexNormal[v * 3] = n.X; _vertexNormal[v * 3 + 1] = n.Y; _vertexNormal[v * 3 + 2] = n.Z;
        }
        for (int t = 0; t < nt; t++)
        {
            int i0 = triangles[t * 3], i1 = triangles[t * 3 + 1], i2 = triangles[t * 3 + 2];
            SetEdge(t, 0, edgeSum[EdgeKey(i0, i1, nv)]);
            SetEdge(t, 1, edgeSum[EdgeKey(i1, i2, nv)]);
            SetEdge(t, 2, edgeSum[EdgeKey(i0, i2, nv)]);
        }
        bool closed = true;
        foreach (var e in edgeSum.Values) if (e.Count != 2) { closed = false; break; }
        IsClosed = closed;

        if (windingNumber)
        {
            _windOut = new sbyte[nt];
            Array.Fill(_windOut, WindUnknown);
            _vertexClean = new sbyte[nv];
            // children have larger ids than their parent (pre-order), so one pass from the end sums the subtrees
            _areaNormal = new double[_nodeCount * 3];
            for (int node = _nodeCount - 1; node >= 0; node--)
            {
                int o = node * 3;
                if (_left[node] == -1)
                {
                    int t = _right[node] * 9;
                    double ux = _tri[t + 3] - _tri[t], uy = _tri[t + 4] - _tri[t + 1], uz = _tri[t + 5] - _tri[t + 2];
                    double vx = _tri[t + 6] - _tri[t], vy = _tri[t + 7] - _tri[t + 1], vz = _tri[t + 8] - _tri[t + 2];
                    _areaNormal[o] = 0.5 * (uy * vz - uz * vy);
                    _areaNormal[o + 1] = 0.5 * (uz * vx - ux * vz);
                    _areaNormal[o + 2] = 0.5 * (ux * vy - uy * vx);
                }
                else
                {
                    int l = _left[node] * 3, r = _right[node] * 3;
                    _areaNormal[o] = _areaNormal[l] + _areaNormal[r];
                    _areaNormal[o + 1] = _areaNormal[l + 1] + _areaNormal[r + 1];
                    _areaNormal[o + 2] = _areaNormal[l + 2] + _areaNormal[r + 2];
                }
            }
        }
    }

    /// <summary>A cluster farther than this many radii counts by its dipole term (Barill et al. 2018 use 2).</summary>
    private const double WindingFar = 2;

    /// <summary>
    /// The generalized winding number at p (Jacobson et al. 2013): the solid angle of the mesh seen from p over 4π,
    /// 1 inside a closed outward-oriented mesh, 0 outside, 2 inside two overlapping shells, near 1/2 at a hole. Fast
    /// evaluation as Barill et al. 2018, with the distance tree: a subtree whose bounding sphere is farther than
    /// <see cref="WindingFar"/> radii adds its dipole term A·(c − p) / |c − p|³ (A = sum of its triangles' area vectors,
    /// c = the sphere centre); nearer ones are opened, down to the exact solid angle of each triangle (Van Oosterom and
    /// Strackee). Only with the winding-number option.
    /// </summary>
    public double WindingNumber(double x, double y, double z)
    {
        var area = _areaNormal ?? throw new InvalidOperationException("The mesh was built without the winding-number option.");
        WindingQueries++;
        Span<int> stack = stackalloc int[128];
        int top = 0;
        stack[top++] = 0;
        double sum = 0;
        var sphere = _sphere;
        while (top > 0)
        {
            int node = stack[--top];
            if (_left[node] == -1)
            {
                sum += SolidAngle(_right[node] * 9, x, y, z);
                continue;
            }
            for (int side = 0; side < 2; side++)
            {
                int child = side == 0 ? _left[node] : _right[node];
                int s = node * 8 + side * 4;
                double dx = sphere[s] - x, dy = sphere[s + 1] - y, dz = sphere[s + 2] - z;
                double d2 = dx * dx + dy * dy + dz * dz, r = sphere[s + 3] * WindingFar;
                if (d2 > r * r)
                {
                    int a = child * 3;
                    sum += (area[a] * dx + area[a + 1] * dy + area[a + 2] * dz) / (d2 * Math.Sqrt(d2));
                }
                else
                {
                    if (top >= stack.Length) throw new InvalidOperationException("Tree too deep.");
                    stack[top++] = child;
                }
            }
        }
        return sum / (4 * Math.PI);
    }

    /// <summary>The signed solid angle of triangle t (coordinates at offset o) seen from p: positive from the inner side.</summary>
    private double SolidAngle(int o, double x, double y, double z)
    {
        var tri = _tri;
        double ax = tri[o] - x, ay = tri[o + 1] - y, az = tri[o + 2] - z;
        double bx = tri[o + 3] - x, by = tri[o + 4] - y, bz = tri[o + 5] - z;
        double cx = tri[o + 6] - x, cy = tri[o + 7] - y, cz = tri[o + 8] - z;
        double la = Math.Sqrt(ax * ax + ay * ay + az * az), lb = Math.Sqrt(bx * bx + by * by + bz * bz), lc = Math.Sqrt(cx * cx + cy * cy + cz * cz);
        double det = ax * (by * cz - bz * cy) - ay * (bx * cz - bz * cx) + az * (bx * cy - by * cx);
        double den = la * lb * lc + (ax * bx + ay * by + az * bz) * lc + (ax * cx + ay * cy + az * cz) * lb + (bx * cx + by * cy + bz * cz) * la;
        return 2 * Math.Atan2(det, den);
    }

    /// <summary>
    /// Is p outside? Without the option: on the outer side of the nearest feature's pseudonormal. With it: the winding
    /// number below 1/2, mostly without computing it. No triangle meets the open ball B(p, d), so w is the same in it
    /// and equals w just beside the nearest point q, on p's side of the nearest triangle t: the value on t's outer
    /// side, or that + 1 on its inner side (crossing a sheet inwards adds 1). That value is the same all over t
    /// unless another sheet cuts through t; it is measured once per triangle, just off the centre and near the corners
    /// and edge midpoints, and kept if all seven agree on an integer. Otherwise (a sheet crosses t) w is computed for
    /// every query near t. Sampled near the surface, where nearly all queries of the mesher are, this saves almost
    /// every evaluation.
    /// </summary>
    private bool Outside(double x, double y, double z, double qx, double qy, double qz, double nx, double ny, double nz, int tri, int entity)
    {
        bool side = (x - qx) * nx + (y - qy) * ny + (z - qz) * nz >= 0;
        if (_windOut is not { } cache) return side;
        sbyte w = cache[tri];
        if (w == WindUnknown) cache[tri] = w = MeasureOuterWinding(tri);
        if (w == WindExact || entity == 6 && !WellShaped(tri)) return WindingNumber(x, y, z) < 0.5;
        // q on an edge or a vertex: the side comes from that feature's pseudonormal, which holds only for a clean star
        // (it failed at a vertex of a nearly degenerate triangle of the Michelin man): its corners' stars must be clean
        if (entity != 6)
        {
            int t3 = tri * 3;
            bool clean = entity switch
            {
                0 or 1 or 2 => VertexClean(_triangles[t3 + entity], w),
                3 => VertexClean(_triangles[t3], w) && VertexClean(_triangles[t3 + 1], w),
                4 => VertexClean(_triangles[t3 + 1], w) && VertexClean(_triangles[t3 + 2], w),
                _ => VertexClean(_triangles[t3], w) && VertexClean(_triangles[t3 + 2], w),
            };
            if (!clean) return WindingNumber(x, y, z) < 0.5;
        }
        return (side ? w : w + 1) < 0.5;
    }

    /// <summary>
    /// With the winding-number option: is triangle t buried, not part of the solid's boundary? The boundary separates
    /// w &lt; 1/2 from w &gt; 1/2: outer side 0, inner side 1. Any other value (an inner shell, the part of an
    /// overlapping shell inside another) is skipped by the distance search, so g is the distance to the boundary
    /// and has no false zeros inside the solid (projection and snapping stayed on such sheets). A triangle crossed by
    /// another sheet (no single value) is kept. Classified on first need and kept.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Buried(int t)
    {
        if (_windOut is not { } cache || _allBuried) return false;
        sbyte w = cache[t];
        if (w == WindUnknown) cache[t] = w = MeasureOuterWinding(t);
        return w != 0 && w != WindExact;
    }

    /// <summary>
    /// Is the star of vertex v clean: all its triangles well shaped (the smallest angle's sine above 1e-4, so their
    /// normals and angles mean something) and with the same winding number <paramref name="w"/> on their outer side?
    /// Then the pseudonormal side test at v and its edges is right (Bærentzen and Aanæs). Kept per vertex.
    /// </summary>
    private bool VertexClean(int v, sbyte w)
    {
        var flags = _vertexClean!;
        if (flags[v] == 0)
        {
            if (_starStart is null) BuildStars();
            bool ok = true;
            for (int i = _starStart![v]; i < _starStart[v + 1] && ok; i++)
            {
                int t = _star![i];
                if (_windOut![t] == WindUnknown) _windOut[t] = MeasureOuterWinding(t);
                ok = _windOut[t] == w && WellShaped(t);
            }
            flags[v] = ok ? (sbyte)1 : (sbyte)-1;
        }
        return flags[v] == 1;
    }

    private bool WellShaped(int t)
    {
        int o = t * 9;
        double ux = _tri[o + 3] - _tri[o], uy = _tri[o + 4] - _tri[o + 1], uz = _tri[o + 5] - _tri[o + 2];
        double vx = _tri[o + 6] - _tri[o], vy = _tri[o + 7] - _tri[o + 1], vz = _tri[o + 8] - _tri[o + 2];
        double wx = vx - ux, wy = vy - uy, wz = vz - uz;
        double cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
        double area2 = Math.Sqrt(cx * cx + cy * cy + cz * cz);                  // |u × v| = 2 area
        double l2 = Math.Max(ux * ux + uy * uy + uz * uz, Math.Max(vx * vx + vy * vy + vz * vz, wx * wx + wy * wy + wz * wz));
        return area2 > 1e-4 * l2;           // 2 area / longest² bounds the sine of the smallest angle from below
    }

    private void BuildStars()
    {
        int nv = VertexCount, nt = _triangles.Length / 3;
        var start = new int[nv + 1];
        foreach (int v in _triangles) start[v + 1]++;
        for (int v = 0; v < nv; v++) start[v + 1] += start[v];
        var fill = (int[])start.Clone();
        var star = new int[_triangles.Length];
        for (int t = 0; t < nt; t++)
            for (int c = 0; c < 3; c++) star[fill[_triangles[t * 3 + c]]++] = t;
        _starStart = start;
        _star = star;
    }

    private sbyte MeasureOuterWinding(int tri)
    {
        int o = tri * 9;
        double nx = _faceNormal[tri * 3], ny = _faceNormal[tri * 3 + 1], nz = _faceNormal[tri * 3 + 2];
        double eps = 1e3 * _tiny;                                   // 1e-6 of the mesh size off the triangle
        double cx = (_tri[o] + _tri[o + 3] + _tri[o + 6]) / 3, cy = (_tri[o + 1] + _tri[o + 4] + _tri[o + 7]) / 3, cz = (_tri[o + 2] + _tri[o + 5] + _tri[o + 8]) / 3;
        int value = int.MinValue;
        for (int k = 0; k < 7; k++)
        {
            // the centre, 0.97 of the way to each corner and to each edge midpoint: a sheet crossing the triangle
            // separates its corners or cuts an edge, so some sample sees the other value
            double tx, ty, tz;
            if (k == 0) (tx, ty, tz) = (cx, cy, cz);
            else if (k <= 3) (tx, ty, tz) = (_tri[o + 3 * (k - 1)], _tri[o + 3 * (k - 1) + 1], _tri[o + 3 * (k - 1) + 2]);
            else
            {
                int i = o + 3 * (k - 4), j = o + 3 * ((k - 3) % 3);
                (tx, ty, tz) = ((_tri[i] + _tri[j]) / 2, (_tri[i + 1] + _tri[j + 1]) / 2, (_tri[i + 2] + _tri[j + 2]) / 2);
            }
            double px = cx + 0.97 * (tx - cx), py = cy + 0.97 * (ty - cy), pz = cz + 0.97 * (tz - cz);
            double w = WindingNumber(px + eps * nx, py + eps * ny, pz + eps * nz);
            double r = Math.Round(w);
            if (!(Math.Abs(w - r) < 0.2) || Math.Abs(r) > 100) return WindExact;
            if (value == int.MinValue) value = (int)r;
            else if (value != (int)r) return WindExact;
        }
        return (sbyte)value;
    }

    /// <summary>The signed distance (negative inside).</summary>
    public double Signed(double x, double y, double z) => Signed(x, y, z, out _, out _, out _);

    /// <summary>The signed distance (negative inside) and the nearest point on the mesh.</summary>
    public double Signed(double x, double y, double z, out double qx, out double qy, out double qz)
    {
        double d = Nearest(x, y, z, out int tri, out int entity, out qx, out qy, out qz);
        var (nx, ny, nz) = Pseudonormal(tri, entity);
        return Outside(x, y, z, qx, qy, qz, nx, ny, nz, tri, entity) ? d : -d;
    }

    /// <summary>
    /// The signed distance and its gradient: the unit vector from the nearest point q to p, outwards ((p − q) / d). With
    /// q inside a triangle that is the triangle's normal, taken directly (exact also at d ≈ 0); on an edge or a vertex it is
    /// (p − q) / d, or the pseudonormal when p is almost on the surface (the direction is then only rounding noise).
    /// Where two parts of the mesh are equally near the distance has a crease and the gradient jumps, as it should.
    /// </summary>
    public double SignedGradient(double x, double y, double z, out double gx, out double gy, out double gz)
    {
        double d = Nearest(x, y, z, out int tri, out int entity, out double qx, out double qy, out double qz);
        var (nx, ny, nz) = Pseudonormal(tri, entity);
        double ux = x - qx, uy = y - qy, uz = z - qz;
        bool side = ux * nx + uy * ny + uz * nz >= 0;      // on the pseudonormal's side: (p − q) / d = +n there
        bool outside = Outside(x, y, z, qx, qy, qz, nx, ny, nz, tri, entity);
        if (entity == 6 || d <= _tiny)
        {
            // the unsigned gradient is ±n; the signed one points outwards (by the sign in use)
            double f = side == outside ? 1 : -1;
            gx = f * nx; gy = f * ny; gz = f * nz;
        }
        else
        {
            double inv = 1 / d;
            if (!outside) inv = -inv;
            gx = ux * inv; gy = uy * inv; gz = uz * inv;
        }
        return outside ? d : -d;
    }

    private (double X, double Y, double Z) Pseudonormal(int tri, int entity)
    {
        switch (entity)
        {
            case 0: case 1: case 2:
                {
                    int v = _triangles[tri * 3 + entity];
                    return (_vertexNormal[v * 3], _vertexNormal[v * 3 + 1], _vertexNormal[v * 3 + 2]);
                }
            case 3: case 4: case 5:
                {
                    int e = tri * 9 + (entity - 3) * 3;
                    return (_edgeNormal[e], _edgeNormal[e + 1], _edgeNormal[e + 2]);
                }
            default:
                return (_faceNormal[tri * 3], _faceNormal[tri * 3 + 1], _faceNormal[tri * 3 + 2]);
        }
    }

    /// <summary>The unsigned distance and the nearest point on the mesh.</summary>
    public double Unsigned(double x, double y, double z, out double qx, out double qy, out double qz)
        => Nearest(x, y, z, out _, out _, out qx, out qy, out qz);

    /// <summary>The unsigned distance by testing every triangle (for checks only).</summary>
    public double UnsignedBruteForce(double x, double y, double z)
    {
        double best = double.MaxValue;
        for (int t = 0; t < _triangles.Length / 3; t++)
            best = Math.Min(best, PointTriangle(_tri, t * 9, x, y, z, out _, out _, out _, out _));
        return Math.Sqrt(best);
    }

    // entity: 0, 1, 2 = vertex a, b, c; 3 = edge ab, 4 = bc, 5 = ac; 6 = face
    private double Nearest(double x, double y, double z, out int bestTri, out int bestEntity, out double qx, out double qy, out double qz)
    {
        Queries++;
        Span<int> stack = stackalloc int[128];
        Span<double> bound = stackalloc double[128];       // the sphere distance the node was pushed with
        int top = 0;
        double best = double.MaxValue;                     // the distance (not squared), as in the original
        bestTri = -1; bestEntity = 6; qx = qy = qz = double.NaN;
        // start from the triangle nearest to the previous point: queries come in nearby sequences (grid order, one
        // vertex during smoothing), so this bounds the search tightly from the start; the result is the same
        if (_lastTri >= 0 && !Buried(_lastTri))
        {
            double d2 = PointTriangle(_tri, _lastTri * 9, x, y, z, out int entity, out double px, out double py, out double pz);
            best = Math.Sqrt(d2);
            bestTri = _lastTri; bestEntity = entity; qx = px; qy = py; qz = pz;
        }
        stack[top] = 0; bound[top] = double.MinValue; top++;
        var sphere = _sphere;
        while (top > 0)
        {
            top--;
            if (bound[top] >= best) continue;               // the result got closer meanwhile
            int node = stack[top];
            if (_left[node] == -1)
            {
                int t = _right[node];
                if (t == bestTri) continue;
                double d2 = PointTriangle(_tri, t * 9, x, y, z, out int entity, out double px, out double py, out double pz);
                if (d2 < best * best && !Buried(t))
                {
                    best = Math.Sqrt(d2);
                    bestTri = t; bestEntity = entity; qx = px; qy = py; qz = pz;
                }
                continue;
            }
            int s = node * 8;
            double dxl = x - sphere[s], dyl = y - sphere[s + 1], dzl = z - sphere[s + 2];
            double dl = Math.Sqrt(dxl * dxl + dyl * dyl + dzl * dzl) - sphere[s + 3];
            double dxr = x - sphere[s + 4], dyr = y - sphere[s + 5], dzr = z - sphere[s + 6];
            double dr = Math.Sqrt(dxr * dxr + dyr * dyr + dzr * dzr) - sphere[s + 7];
            if (top + 2 > stack.Length) throw new InvalidOperationException("Tree too deep.");
            // the nearer child is visited first: pushed last
            if (dl < dr)
            {
                if (dr < best) { stack[top] = _right[node]; bound[top] = dr; top++; }
                if (dl < best) { stack[top] = _left[node]; bound[top] = dl; top++; }
            }
            else
            {
                if (dl < best) { stack[top] = _left[node]; bound[top] = dl; top++; }
                if (dr < best) { stack[top] = _right[node]; bound[top] = dr; top++; }
            }
        }
        if (bestTri < 0 && _windOut is not null && !_allBuried)
        {
            // every triangle is buried (no boundary at all, e.g. an inverted mesh): measure to all of them
            _allBuried = true;
            try { return Nearest(x, y, z, out bestTri, out bestEntity, out qx, out qy, out qz); }
            finally { _allBuried = false; }
        }
        _lastTri = bestTri;
        return best;
    }

    private bool _allBuried;

    /// <summary>Squared distance from p to triangle t (coordinates at <paramref name="o"/>), the nearest entity and point (Ericson, as the original).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double PointTriangle(double[] tri, int o, double px, double py, double pz, out int entity, out double qx, out double qy, out double qz)
    {
        double ax = tri[o], ay = tri[o + 1], az = tri[o + 2];
        double bx = tri[o + 3], by = tri[o + 4], bz = tri[o + 5];
        double cx = tri[o + 6], cy = tri[o + 7], cz = tri[o + 8];
        double abx = bx - ax, aby = by - ay, abz = bz - az;
        double acx = cx - ax, acy = cy - ay, acz = cz - az;
        double bcx = cx - bx, bcy = cy - by, bcz = cz - bz;
        double pax = px - ax, pay = py - ay, paz = pz - az;
        double pbx = px - bx, pby = py - by, pbz = pz - bz;
        double pcx = px - cx, pcy = py - cy, pcz = pz - cz;

        double snom = pax * abx + pay * aby + paz * abz, sdenom = -(pbx * abx + pby * aby + pbz * abz);
        double tnom = pax * acx + pay * acy + paz * acz, tdenom = -(pcx * acx + pcy * acy + pcz * acz);
        if (snom <= 0 && tnom <= 0) { entity = 0; qx = ax; qy = ay; qz = az; return pax * pax + pay * pay + paz * paz; }

        double unom = pbx * bcx + pby * bcy + pbz * bcz, udenom = -(pcx * bcx + pcy * bcy + pcz * bcz);
        if (sdenom <= 0 && unom <= 0) { entity = 1; qx = bx; qy = by; qz = bz; return pbx * pbx + pby * pby + pbz * pbz; }
        if (tdenom <= 0 && udenom <= 0) { entity = 2; qx = cx; qy = cy; qz = cz; return pcx * pcx + pcy * pcy + pcz * pcz; }

        // normal n = ab × ac
        double nx = aby * acz - abz * acy, ny = abz * acx - abx * acz, nz = abx * acy - aby * acx;

        // outside ab: n · ((a − p) × (b − p))
        double vc = nx * (pay * pbz - paz * pby) + ny * (paz * pbx - pax * pbz) + nz * (pax * pby - pay * pbx);
        if (vc <= 0 && snom >= 0 && sdenom >= 0)
        {
            double arc = snom / (snom + sdenom);
            entity = 3; qx = ax + arc * abx; qy = ay + arc * aby; qz = az + arc * abz;
            return Sq(px - qx, py - qy, pz - qz);
        }
        // outside bc: n · ((b − p) × (c − p))
        double va = nx * (pby * pcz - pbz * pcy) + ny * (pbz * pcx - pbx * pcz) + nz * (pbx * pcy - pby * pcx);
        if (va <= 0 && unom >= 0 && udenom >= 0)
        {
            double arc = unom / (unom + udenom);
            entity = 4; qx = bx + arc * bcx; qy = by + arc * bcy; qz = bz + arc * bcz;
            return Sq(px - qx, py - qy, pz - qz);
        }
        // outside ac: n · ((c − p) × (a − p))
        double vb = nx * (pcy * paz - pcz * pay) + ny * (pcz * pax - pcx * paz) + nz * (pcx * pay - pcy * pax);
        if (vb <= 0 && tnom >= 0 && tdenom >= 0)
        {
            double arc = tnom / (tnom + tdenom);
            entity = 5; qx = ax + arc * acx; qy = ay + arc * acy; qz = az + arc * acz;
            return Sq(px - qx, py - qy, pz - qz);
        }
        // inside the face
        double sum = va + vb + vc, u = va / sum, v = vb / sum, w = 1 - u - v;
        entity = 6;
        qx = u * ax + v * bx + w * cx; qy = u * ay + v * by + w * cy; qz = u * az + v * bz + w * cz;
        return Sq(px - qx, py - qy, pz - qz);
    }

    private static double Sq(double x, double y, double z) => x * x + y * y + z * z;

    // ---- construction helpers

    private void Build(int node, Span<double> sphere, double[] vertices, int[] order, double[] key, int begin, int end, ref int count)
    {
        var tris = _triangles;
        int n = end - begin;
        if (n == 1)
        {
            int t = order[begin];
            _left[node] = -1;
            _right[node] = t;
            var a = P(vertices, tris[t * 3]); var b = P(vertices, tris[t * 3 + 1]); var c = P(vertices, tris[t * 3 + 2]);
            double cx = (a.X + b.X + c.X) / 3, cy = (a.Y + b.Y + c.Y) / 3, cz = (a.Z + b.Z + c.Z) / 3;
            double r2 = Math.Max(Math.Max(Sq(a.X - cx, a.Y - cy, a.Z - cz), Sq(b.X - cx, b.Y - cy, b.Z - cz)), Sq(c.X - cx, c.Y - cy, c.Z - cz));
            sphere[0] = cx; sphere[1] = cy; sphere[2] = cz; sphere[3] = Math.Sqrt(r2);
            return;
        }

        // box and mean of all triangle vertices
        double mx = 0, my = 0, mz = 0;
        double loX = double.MaxValue, loY = double.MaxValue, loZ = double.MaxValue, hiX = double.MinValue, hiY = double.MinValue, hiZ = double.MinValue;
        for (int i = begin; i < end; i++)
            for (int c = 0; c < 3; c++)
            {
                int v = tris[order[i] * 3 + c];
                double x = vertices[v * 3], y = vertices[v * 3 + 1], z = vertices[v * 3 + 2];
                mx += x; my += y; mz += z;
                loX = Math.Min(loX, x); hiX = Math.Max(hiX, x);
                loY = Math.Min(loY, y); hiY = Math.Max(hiY, y);
                loZ = Math.Min(loZ, z); hiZ = Math.Max(hiZ, z);
            }
        mx /= 3 * n; my /= 3 * n; mz /= 3 * n;
        double dx = hiX - loX, dy = hiY - loY, dz = hiZ - loZ;
        int axis = dx >= dy && dx >= dz ? 0 : dy >= dz ? 1 : 2;     // the first largest, as std::max_element

        double radius2 = 0;
        for (int i = begin; i < end; i++)
            for (int c = 0; c < 3; c++)
            {
                int v = tris[order[i] * 3 + c];
                radius2 = Math.Max(radius2, Sq(mx - vertices[v * 3], my - vertices[v * 3 + 1], mz - vertices[v * 3 + 2]));
            }
        sphere[0] = mx; sphere[1] = my; sphere[2] = mz; sphere[3] = Math.Sqrt(radius2);

        // sort by the first vertex along the axis (as the original; ties keep no particular order)
        for (int i = begin; i < end; i++) key[i] = vertices[tris[order[i] * 3] * 3 + axis];
        Array.Sort(key, order, begin, n);
        int mid = (int)(0.5 * (begin + end));

        int left = count++;
        _left[node] = left;
        Build(left, _sphere.AsSpan(node * 8, 4), vertices, order, key, begin, mid, ref count);
        int right = count++;
        _right[node] = right;
        Build(right, _sphere.AsSpan(node * 8 + 4, 4), vertices, order, key, mid, end, ref count);
    }

    private static (double X, double Y, double Z) P(double[] v, int i) => (v[i * 3], v[i * 3 + 1], v[i * 3 + 2]);
    private static (double X, double Y, double Z) Sub((double X, double Y, double Z) a, (double X, double Y, double Z) b) => (a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    private static (double X, double Y, double Z) Cross((double X, double Y, double Z) a, (double X, double Y, double Z) b)
        => (a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    private static (double X, double Y, double Z) Normalized((double X, double Y, double Z) a)
    {
        double n = Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);
        return (a.X / n, a.Y / n, a.Z / n);
    }
    private static double Angle((double X, double Y, double Z) a, (double X, double Y, double Z) b)
    {
        var u = Normalized(a); var w = Normalized(b);
        return Math.Acos(Math.Clamp(u.X * w.X + u.Y * w.Y + u.Z * w.Z, -1, 1));
    }
    private static void AddScaled(double[] arr, int i, double s, (double X, double Y, double Z) n)
    {
        arr[i * 3] += s * n.X; arr[i * 3 + 1] += s * n.Y; arr[i * 3 + 2] += s * n.Z;
    }
    private static long EdgeKey(int i, int j, int nv) => (long)Math.Min(i, j) * nv + Math.Max(i, j);
    private static void AddEdge(Dictionary<long, (double X, double Y, double Z, int Count)> sum, int i, int j, (double X, double Y, double Z) n, int nv)
    {
        long k = EdgeKey(i, j, nv);
        sum[k] = sum.TryGetValue(k, out var e) ? (e.X + n.X, e.Y + n.Y, e.Z + n.Z, e.Count + 1) : (n.X, n.Y, n.Z, 1);
    }
    private void SetEdge(int t, int e, (double X, double Y, double Z, int Count) sum)
    {
        var n = Normalized((sum.X, sum.Y, sum.Z));
        _edgeNormal[t * 9 + e * 3] = n.X; _edgeNormal[t * 9 + e * 3 + 1] = n.Y; _edgeNormal[t * 9 + e * 3 + 2] = n.Z;
    }
}
