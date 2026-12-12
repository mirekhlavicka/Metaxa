namespace Metaxa.Meshing.Tests;

/// <summary>Checks of a finished mesh that must hold for every domain.</summary>
internal static class MeshChecks
{
    /// <summary>Volume of the mesh: the sum of the tetrahedra.</summary>
    public static double Volume(TetMesh m)
    {
        double vol = 0;
        var t = m.Tetrahedra;
        for (int i = 0; i < m.TetrahedronCount; i++)
        {
            int a = t[i * 4], b = t[i * 4 + 1], c = t[i * 4 + 2], d = t[i * 4 + 3];
            vol += Geometry.Volume6(m.X[a], m.Y[a], m.Z[a], m.X[b], m.Y[b], m.Z[b], m.X[c], m.Y[c], m.Z[c], m.X[d], m.Y[d], m.Z[d]) / 6;
        }
        return vol;
    }

    /// <summary>Volume enclosed by the boundary faces (divergence theorem). Equals <see cref="Volume"/> only if the faces point outwards.</summary>
    public static double VolumeFromBoundary(TetMesh m)
    {
        double vol = 0;
        var f = m.BoundaryFaces;
        for (int i = 0; i < m.BoundaryFaceCount; i++)
        {
            int a = f[i * 3], b = f[i * 3 + 1], c = f[i * 3 + 2];
            vol += Geometry.Volume6(0, 0, 0, m.X[a], m.Y[a], m.Z[a], m.X[b], m.Y[b], m.Z[b], m.X[c], m.Y[c], m.Z[c]) / 6;
        }
        return vol;
    }

    /// <summary>Faces used by more than 2 tetrahedra (0 for a conforming mesh).</summary>
    public static int NonConformingFaces(TetMesh m)
    {
        var count = new Dictionary<(int, int, int), int>();
        var t = m.Tetrahedra;
        Span<int> v = stackalloc int[3];
        for (int i = 0; i < m.TetrahedronCount; i++)
            for (int f = 0; f < 4; f++)
            {
                v[0] = t[i * 4 + (f + 1) % 4]; v[1] = t[i * 4 + (f + 2) % 4]; v[2] = t[i * 4 + (f + 3) % 4];
                v.Sort();
                var key = (v[0], v[1], v[2]);
                count[key] = count.GetValueOrDefault(key) + 1;
            }
        return count.Values.Count(c => c > 2);
    }

    /// <summary>
    /// The boundary faces are exactly the faces of one tetrahedron (as sets of 3 vertices). Returns the number of
    /// mismatches: faces of one tetrahedron missing from the boundary plus boundary faces that are not such faces.
    /// </summary>
    public static int BoundaryMismatches(TetMesh m)
    {
        var count = new Dictionary<(int, int, int), int>();
        var t = m.Tetrahedra;
        Span<int> v = stackalloc int[3];
        for (int i = 0; i < m.TetrahedronCount; i++)
            for (int f = 0; f < 4; f++)
            {
                v[0] = t[i * 4 + (f + 1) % 4]; v[1] = t[i * 4 + (f + 2) % 4]; v[2] = t[i * 4 + (f + 3) % 4];
                v.Sort();
                var key = (v[0], v[1], v[2]);
                count[key] = count.GetValueOrDefault(key) + 1;
            }
        var single = count.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToHashSet();

        var boundary = new HashSet<(int, int, int)>();
        var bf = m.BoundaryFaces;
        for (int i = 0; i < m.BoundaryFaceCount; i++)
        {
            v[0] = bf[i * 3]; v[1] = bf[i * 3 + 1]; v[2] = bf[i * 3 + 2];
            v.Sort();
            boundary.Add((v[0], v[1], v[2]));
        }
        return single.Count(k => !boundary.Contains(k)) + boundary.Count(k => !single.Contains(k));
    }

    /// <summary>Directed boundary edges a→b without the opposite b→a (0 = closed, consistently oriented surface).</summary>
    public static int OpenBoundaryEdges(TetMesh m)
    {
        var directed = new HashSet<(int, int)>();
        var f = m.BoundaryFaces;
        for (int i = 0; i < m.BoundaryFaceCount; i++)
            for (int k = 0; k < 3; k++)
                directed.Add((f[i * 3 + k], f[i * 3 + (k + 1) % 3]));
        return directed.Count(e => !directed.Contains((e.Item2, e.Item1)));
    }

    /// <summary>Vertices not used by any tetrahedron.</summary>
    public static int UnusedVertices(TetMesh m)
    {
        var used = new bool[m.VertexCount];
        foreach (int v in m.Tetrahedra) used[v] = true;
        return used.Count(u => !u);
    }

    /// <summary>
    /// Largest distance of a boundary vertex from a surface it is flagged on: |g| / |∇g| for the leaves of the expression,
    /// the coordinate difference for the box faces.
    /// </summary>
    public static double MaxSurfaceDistance(TetMesh m, MeshSettings s)
    {
        var dom = string.IsNullOrWhiteSpace(s.Constraints) ? null : DomainExpression.Parse(s.Constraints, s.Meshes);
        double max = 0, h = 1e-6;
        for (int v = 0; v < m.VertexCount; v++)
        {
            double x = m.X[v], y = m.Y[v], z = m.Z[v];
            for (ulong rest = m.VertexFlags[v]; rest != 0; rest &= rest - 1)
            {
                int k = System.Numerics.BitOperations.TrailingZeroCount(rest);
                double d = k switch
                {
                    TetMesh.BoxXMin => Math.Abs(x - s.XMin),
                    TetMesh.BoxXMax => Math.Abs(x - s.XMax),
                    TetMesh.BoxYMin => Math.Abs(y - s.YMin),
                    TetMesh.BoxYMax => Math.Abs(y - s.YMax),
                    TetMesh.BoxZMin => Math.Abs(z - s.ZMin),
                    TetMesh.BoxZMax => Math.Abs(z - s.ZMax),
                    _ => LeafDistance(dom!, k, x, y, z, h),
                };
                max = Math.Max(max, d);
            }
        }
        return max;
    }

    private static double LeafDistance(DomainExpression dom, int k, double x, double y, double z, double h)
    {
        double g = dom.EvaluateLeaf(k, x, y, z);
        double gx = (dom.EvaluateLeaf(k, x + h, y, z) - dom.EvaluateLeaf(k, x - h, y, z)) / (2 * h);
        double gy = (dom.EvaluateLeaf(k, x, y + h, z) - dom.EvaluateLeaf(k, x, y - h, z)) / (2 * h);
        double gz = (dom.EvaluateLeaf(k, x, y, z + h) - dom.EvaluateLeaf(k, x, y, z - h)) / (2 * h);
        return Math.Abs(g) / Math.Sqrt(gx * gx + gy * gy + gz * gz);
    }

    /// <summary>Boundary faces whose surface id is not flagged on all three of their vertices.</summary>
    public static int FacesWithWrongSurface(TetMesh m)
    {
        int bad = 0;
        for (int i = 0; i < m.BoundaryFaceCount; i++)
        {
            int s = m.FaceSurface[i];
            if (s == TetMesh.NoSurface) continue;
            ulong bit = 1UL << s;
            for (int k = 0; k < 3; k++)
                if ((m.VertexFlags[m.BoundaryFaces[i * 3 + k]] & bit) == 0) { bad++; break; }
        }
        return bad;
    }
}
