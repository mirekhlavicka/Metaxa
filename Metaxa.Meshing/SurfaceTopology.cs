namespace Metaxa.Meshing;

/// <summary>
/// The topology of a triangle surface: the boundary of a <see cref="TetMesh"/> or a triangle mesh (STL).
/// A diagnosis, not part of the build: bridges between nearby parts of a domain (gaps narrower than a cell, meshed as
/// solid) join pieces or add handles, which shows here as fewer <see cref="Components"/> or a higher <see cref="Genus"/>
/// than the model has.
/// </summary>
/// <param name="Vertices">Vertices used by the triangles.</param>
/// <param name="Edges">Distinct edges.</param>
/// <param name="Faces">Triangles.</param>
/// <param name="Components">Connected pieces (triangles sharing a vertex are connected).</param>
/// <param name="OpenEdges">Edges in only one triangle (0 for a closed surface).</param>
/// <param name="NonManifoldEdges">Edges in more than two triangles.</param>
/// <param name="NonManifoldVertices">Vertices whose triangles do not form one fan (pieces touching in a point).</param>
public sealed record SurfaceTopology(int Vertices, int Edges, int Faces, int Components, int OpenEdges, int NonManifoldEdges, int NonManifoldVertices)
{
    /// <summary>Euler characteristic V − E + F (2 per sphere-like piece, 0 per torus-like piece).</summary>
    public int EulerCharacteristic => Vertices - Edges + Faces;

    /// <summary>A closed surface without non-manifold edges or vertices: then <see cref="Genus"/> is meaningful.</summary>
    public bool IsClosedManifold => OpenEdges == 0 && NonManifoldEdges == 0 && NonManifoldVertices == 0;

    /// <summary>The number of handles of all pieces together, (2·pieces − χ) / 2; −1 if the surface is not a closed manifold.</summary>
    public int Genus => IsClosedManifold ? (2 * Components - EulerCharacteristic) / 2 : -1;

    public override string ToString()
        => $"{Components} piece{(Components == 1 ? "" : "s")}, χ = {EulerCharacteristic}"
         + (IsClosedManifold ? $", genus {Genus}" : $" (open edges {OpenEdges}, non-manifold edges {NonManifoldEdges}, vertices {NonManifoldVertices})");

    /// <summary>The topology of the boundary surface of a tetrahedral mesh (box faces included).</summary>
    public static SurfaceTopology OfBoundary(TetMesh mesh) => Of(mesh.VertexCount, mesh.BoundaryFaces);

    /// <summary>The topology of a triangle mesh (3 vertex ids per triangle).</summary>
    public static SurfaceTopology Of(int vertexCount, ReadOnlySpan<int> triangles)
    {
        int faces = triangles.Length / 3;
        var edgeCount = new Dictionary<long, int>(triangles.Length, PairKey.Comparer);
        var used = new bool[vertexCount];
        var parent = new int[vertexCount];
        for (int i = 0; i < vertexCount; i++) parent[i] = i;
        int Find(int v) { while (parent[v] != v) v = parent[v] = parent[parent[v]]; return v; }

        // the triangles around each vertex, as one flat list (start / count per vertex)
        var degree = new int[vertexCount + 1];
        for (int f = 0; f < faces; f++)
        {
            int a = triangles[3 * f], b = triangles[3 * f + 1], c = triangles[3 * f + 2];
            used[a] = used[b] = used[c] = true;
            degree[a]++; degree[b]++; degree[c]++;
            foreach (long e in (ReadOnlySpan<long>)[PairKey.Edge(a, b), PairKey.Edge(b, c), PairKey.Edge(c, a)])
                edgeCount[e] = edgeCount.GetValueOrDefault(e) + 1;
            int ra = Find(a), rb = Find(b), rc = Find(c);
            parent[rb] = ra;
            parent[Find(rc)] = ra;
        }
        var start = new int[vertexCount + 1];
        for (int v = 0; v < vertexCount; v++) start[v + 1] = start[v] + degree[v];
        var fill = (int[])start.Clone();
        var around = new int[3 * faces];
        for (int f = 0; f < faces; f++)
            for (int i = 0; i < 3; i++) around[fill[triangles[3 * f + i]]++] = f;

        int vertices = 0, components = 0;
        for (int v = 0; v < vertexCount; v++)
            if (used[v]) { vertices++; if (Find(v) == v) components++; }

        int open = 0, nonManifoldEdges = 0;
        foreach (int n in edgeCount.Values)
        {
            if (n == 1) open++;
            else if (n > 2) nonManifoldEdges++;
        }

        // a vertex is manifold if its triangles form one fan: their edges opposite the vertex (the link) are connected
        int nonManifoldVertices = 0;
        var link = new Dictionary<int, int>();
        for (int v = 0; v < vertexCount; v++)
        {
            if (!used[v]) continue;
            link.Clear();
            int Root(int u) { while (link[u] != u) u = link[u] = link[link[u]]; return u; }
            int pieces = 0;
            for (int i = start[v]; i < start[v + 1]; i++)
            {
                int f = around[i];
                int p = -1, q = -1;
                for (int j = 0; j < 3; j++)
                {
                    int w = triangles[3 * f + j];
                    if (w == v) continue;
                    if (p < 0) p = w; else q = w;
                }
                if (!link.ContainsKey(p)) { link[p] = p; pieces++; }
                if (!link.ContainsKey(q)) { link[q] = q; pieces++; }
                int rp = Root(p), rq = Root(q);
                if (rp != rq) { link[rq] = rp; pieces--; }
            }
            if (pieces != 1) nonManifoldVertices++;
        }
        return new SurfaceTopology(vertices, edgeCount.Count, faces, components, open, nonManifoldEdges, nonManifoldVertices);
    }
}
