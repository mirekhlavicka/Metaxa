namespace Metaxa.Meshing.Sdf;

/// <summary>Closed, outward-oriented triangle meshes of simple shapes (tests, benchmarks, examples).</summary>
public static class TriangleMeshes
{
    /// <summary>A sphere: an icosahedron subdivided <paramref name="levels"/> times (20·4^levels triangles), vertices on the sphere.</summary>
    public static TriangleMesh Sphere(double radius, int levels, double cx = 0, double cy = 0, double cz = 0)
    {
        double t = (1 + Math.Sqrt(5)) / 2;
        var v = new List<(double X, double Y, double Z)>
        {
            (-1, t, 0), (1, t, 0), (-1, -t, 0), (1, -t, 0), (0, -1, t), (0, 1, t),
            (0, -1, -t), (0, 1, -t), (t, 0, -1), (t, 0, 1), (-t, 0, -1), (-t, 0, 1),
        };
        var f = new List<(int, int, int)>
        {
            (0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11), (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
            (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1),
        };
        for (int i = 0; i < v.Count; i++) v[i] = Unit(v[i]);
        for (int level = 0; level < levels; level++)
        {
            var mid = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                long key = (long)Math.Min(a, b) << 32 | (uint)Math.Max(a, b);
                if (mid.TryGetValue(key, out int m)) return m;
                v.Add(Unit(((v[a].X + v[b].X) / 2, (v[a].Y + v[b].Y) / 2, (v[a].Z + v[b].Z) / 2)));
                return mid[key] = v.Count - 1;
            }
            var next = new List<(int, int, int)>(f.Count * 4);
            foreach (var (a, b, c) in f)
            {
                int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                next.Add((a, ab, ca)); next.Add((b, bc, ab)); next.Add((c, ca, bc)); next.Add((ab, bc, ca));
            }
            f = next;
        }
        var vertices = new double[v.Count * 3];
        for (int i = 0; i < v.Count; i++)
        {
            vertices[i * 3] = cx + radius * v[i].X; vertices[i * 3 + 1] = cy + radius * v[i].Y; vertices[i * 3 + 2] = cz + radius * v[i].Z;
        }
        return new TriangleMesh(vertices, Flatten(f));
    }

    /// <summary>A torus around the z axis (major radius <paramref name="major"/>, tube <paramref name="minor"/>), n × m quads split in two.</summary>
    public static TriangleMesh Torus(double major, double minor, int n, int m)
    {
        var vertices = new double[n * m * 3];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
            {
                double u = 2 * Math.PI * i / n, w = 2 * Math.PI * j / m;
                double r = major + minor * Math.Cos(w);
                int k = (i * m + j) * 3;
                vertices[k] = r * Math.Cos(u); vertices[k + 1] = r * Math.Sin(u); vertices[k + 2] = minor * Math.Sin(w);
            }
        var f = new List<(int, int, int)>(2 * n * m);
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
            {
                int a = i * m + j, b = (i + 1) % n * m + j, c = (i + 1) % n * m + (j + 1) % m, d = i * m + (j + 1) % m;
                f.Add((a, b, c)); f.Add((a, c, d));
            }
        return new TriangleMesh(vertices, Flatten(f));
    }

    /// <summary>An axis-aligned box, each face a k × k grid of quads split in two.</summary>
    public static TriangleMesh Box(double sx, double sy, double sz, int k = 1)
    {
        var vertices = new List<double>();
        var index = new Dictionary<(long, long, long), int>();
        var f = new List<(int, int, int)>();
        int V(double x, double y, double z)
        {
            var key = ((long)Math.Round(x * 1e9), (long)Math.Round(y * 1e9), (long)Math.Round(z * 1e9));
            if (index.TryGetValue(key, out int i)) return i;
            vertices.Add(x); vertices.Add(y); vertices.Add(z);
            return index[key] = vertices.Count / 3 - 1;
        }
        // each face: origin o, edge directions u, v with u × v pointing outwards
        var faces = new (double[] O, double[] U, double[] V)[]
        {
            ([sx, -sy, -sz], [0, 2 * sy, 0], [0, 0, 2 * sz]), ([-sx, -sy, -sz], [0, 0, 2 * sz], [0, 2 * sy, 0]),
            ([-sx, sy, -sz], [0, 0, 2 * sz], [2 * sx, 0, 0]), ([-sx, -sy, -sz], [2 * sx, 0, 0], [0, 0, 2 * sz]),
            ([-sx, -sy, sz], [2 * sx, 0, 0], [0, 2 * sy, 0]), ([-sx, -sy, -sz], [0, 2 * sy, 0], [2 * sx, 0, 0]),
        };
        foreach (var (o, u, w) in faces)
            for (int i = 0; i < k; i++)
                for (int j = 0; j < k; j++)
                {
                    int P(int a, int b) => V(o[0] + u[0] * a / k + w[0] * b / k, o[1] + u[1] * a / k + w[1] * b / k, o[2] + u[2] * a / k + w[2] * b / k);
                    int p00 = P(i, j), p10 = P(i + 1, j), p11 = P(i + 1, j + 1), p01 = P(i, j + 1);
                    f.Add((p00, p10, p11)); f.Add((p00, p11, p01));
                }
        return new TriangleMesh([.. vertices], Flatten(f));
    }

    private static (double X, double Y, double Z) Unit((double X, double Y, double Z) p)
    {
        double n = Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
        return (p.X / n, p.Y / n, p.Z / n);
    }

    private static int[] Flatten(List<(int, int, int)> f)
    {
        var r = new int[f.Count * 3];
        for (int i = 0; i < f.Count; i++) (r[i * 3], r[i * 3 + 1], r[i * 3 + 2]) = f[i];
        return r;
    }
}
