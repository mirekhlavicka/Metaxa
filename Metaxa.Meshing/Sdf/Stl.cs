using System.Globalization;
using System.Text;

namespace Metaxa.Meshing.Sdf;

/// <summary>A triangle mesh as flat arrays: xyz per vertex, 3 vertex indices per triangle.</summary>
public sealed record TriangleMesh(double[] Vertices, int[] Triangles)
{
    public int VertexCount => Vertices.Length / 3;
    public int TriangleCount => Triangles.Length / 3;

    /// <summary>
    /// The mesh moved and scaled uniformly so that its bounding box is centred at the origin and its longest side spans
    /// [-half, half] (the proportions are kept), e.g. to combine it with formulas written for the cube [-1, 1]³.
    /// </summary>
    public TriangleMesh FitToCube(double half = 1)
    {
        if (VertexCount == 0) return this;
        Span<double> lo = [double.MaxValue, double.MaxValue, double.MaxValue], hi = [double.MinValue, double.MinValue, double.MinValue];
        for (int i = 0; i < Vertices.Length; i++)
        {
            lo[i % 3] = Math.Min(lo[i % 3], Vertices[i]);
            hi[i % 3] = Math.Max(hi[i % 3], Vertices[i]);
        }
        double size = Math.Max(hi[0] - lo[0], Math.Max(hi[1] - lo[1], hi[2] - lo[2]));
        if (!(size > 0)) return this;
        double scale = 2 * half / size;
        var v = new double[Vertices.Length];
        for (int i = 0; i < v.Length; i++) v[i] = (Vertices[i] - 0.5 * (lo[i % 3] + hi[i % 3])) * scale;
        return this with { Vertices = v };
    }
}

/// <summary>
/// STL files, binary and ASCII. STL stores every triangle with its own 3 points; identical points are merged into one
/// vertex (exact match of the coordinates as stored, which is what exporters write for shared corners), so the mesh is
/// connected, as the pseudonormals of <see cref="TriangleMeshDistance"/> need. Degenerate triangles (two equal
/// corners after merging) are dropped. The facet normals in the file are ignored: the orientation is the vertex order.
/// </summary>
public static class Stl
{
    public static TriangleMesh Read(byte[] data)
    {
        if (IsBinary(data)) return ReadBinary(data);
        return ReadAscii(Encoding.ASCII.GetString(data));
    }

    /// <summary>Binary if the size matches the triangle count in the header (ASCII files start with "solid", but so do some binary ones).</summary>
    private static bool IsBinary(byte[] data)
    {
        if (data.Length < 84) return false;
        uint n = BitConverter.ToUInt32(data, 80);
        return 84L + 50L * n == data.Length;
    }

    private static TriangleMesh ReadBinary(byte[] data)
    {
        int n = (int)BitConverter.ToUInt32(data, 80);
        var builder = new TriangleMeshBuilder(n);
        for (int t = 0; t < n; t++)
        {
            int o = 84 + t * 50 + 12;                       // skip the normal
            int a = builder.Vertex(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4), BitConverter.ToSingle(data, o + 8));
            int b = builder.Vertex(BitConverter.ToSingle(data, o + 12), BitConverter.ToSingle(data, o + 16), BitConverter.ToSingle(data, o + 20));
            int c = builder.Vertex(BitConverter.ToSingle(data, o + 24), BitConverter.ToSingle(data, o + 28), BitConverter.ToSingle(data, o + 32));
            builder.Triangle(a, b, c);
        }
        return builder.ToMesh();
    }

    private static TriangleMesh ReadAscii(string text)
    {
        var builder = new TriangleMeshBuilder(1024);
        Span<int> corner = stackalloc int[3];
        int k = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("vertex", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) throw new FormatException($"Bad vertex line: {line}");
            corner[k++] = builder.Vertex(Parse(parts[1]), Parse(parts[2]), Parse(parts[3]));
            if (k == 3) { builder.Triangle(corner[0], corner[1], corner[2]); k = 0; }
        }
        if (k != 0) throw new FormatException("The number of vertices is not a multiple of 3.");
        if (builder.TriangleCount == 0) throw new FormatException("No triangles found (neither STL nor PLY).");
        return builder.ToMesh();
    }

    private static double Parse(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>Binary STL (single-precision coordinates).</summary>
    public static byte[] WriteBinary(TriangleMesh mesh)
    {
        var data = new byte[84 + 50 * mesh.TriangleCount];
        Encoding.ASCII.GetBytes("binary STL written by Metaxa").CopyTo(data, 0);
        BitConverter.GetBytes((uint)mesh.TriangleCount).CopyTo(data, 80);
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            int o = 84 + t * 50;
            var (nx, ny, nz) = Normal(mesh, t);
            Put(data, o, nx, ny, nz);
            for (int c = 0; c < 3; c++)
            {
                int v = mesh.Triangles[t * 3 + c];
                Put(data, o + 12 + c * 12, mesh.Vertices[v * 3], mesh.Vertices[v * 3 + 1], mesh.Vertices[v * 3 + 2]);
            }
        }
        return data;
    }

    /// <summary>ASCII STL (round-trip precision).</summary>
    public static string WriteAscii(TriangleMesh mesh, string name = "metaxa")
    {
        var sb = new StringBuilder();
        sb.Append("solid ").Append(name).Append('\n');
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            var (nx, ny, nz) = Normal(mesh, t);
            sb.Append(CultureInfo.InvariantCulture, $"  facet normal {nx:R} {ny:R} {nz:R}\n    outer loop\n");
            for (int c = 0; c < 3; c++)
            {
                int v = mesh.Triangles[t * 3 + c];
                sb.Append(CultureInfo.InvariantCulture, $"      vertex {mesh.Vertices[v * 3]:R} {mesh.Vertices[v * 3 + 1]:R} {mesh.Vertices[v * 3 + 2]:R}\n");
            }
            sb.Append("    endloop\n  endfacet\n");
        }
        sb.Append("endsolid ").Append(name).Append('\n');
        return sb.ToString();
    }

    private static void Put(byte[] data, int o, double x, double y, double z)
    {
        BitConverter.GetBytes((float)x).CopyTo(data, o);
        BitConverter.GetBytes((float)y).CopyTo(data, o + 4);
        BitConverter.GetBytes((float)z).CopyTo(data, o + 8);
    }

    private static (double, double, double) Normal(TriangleMesh m, int t)
    {
        int a = m.Triangles[t * 3], b = m.Triangles[t * 3 + 1], c = m.Triangles[t * 3 + 2];
        double ux = m.Vertices[b * 3] - m.Vertices[a * 3], uy = m.Vertices[b * 3 + 1] - m.Vertices[a * 3 + 1], uz = m.Vertices[b * 3 + 2] - m.Vertices[a * 3 + 2];
        double vx = m.Vertices[c * 3] - m.Vertices[a * 3], vy = m.Vertices[c * 3 + 1] - m.Vertices[a * 3 + 1], vz = m.Vertices[c * 3 + 2] - m.Vertices[a * 3 + 2];
        double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
        double n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        return n > 0 ? (nx / n, ny / n, nz / n) : (0, 0, 0);
    }
}

/// <summary>Reads a triangle mesh file of any supported format, recognised by its content: PLY, else STL.</summary>
public static class TriangleMeshFile
{
    public static TriangleMesh Read(byte[] data) => Ply.IsPly(data) ? Ply.Read(data) : Stl.Read(data);
}

/// <summary>Collects triangles, merging vertices with identical coordinates and dropping degenerate triangles.</summary>
internal sealed class TriangleMeshBuilder(int triangles)
{
    private readonly Dictionary<(double, double, double), int> _index = new(triangles);
    private readonly List<double> _vertices = new(triangles * 3);
    private readonly List<int> _triangles = new(triangles * 3);

    public int TriangleCount => _triangles.Count / 3;

    public (double X, double Y, double Z) Point(int i) => (_vertices[3 * i], _vertices[3 * i + 1], _vertices[3 * i + 2]);

    public int Vertex(double x, double y, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z)) throw new FormatException("A vertex coordinate is not a finite number.");
        if (x == 0) x = 0; if (y == 0) y = 0; if (z == 0) z = 0;       // -0 and 0 are one point
        if (_index.TryGetValue((x, y, z), out int i)) return i;
        i = _vertices.Count / 3;
        _vertices.Add(x); _vertices.Add(y); _vertices.Add(z);
        _index.Add((x, y, z), i);
        return i;
    }

    public void Triangle(int a, int b, int c)
    {
        if (a == b || b == c || a == c) return;
        _triangles.Add(a); _triangles.Add(b); _triangles.Add(c);
    }

    public TriangleMesh ToMesh() => new([.. _vertices], [.. _triangles]);
}
