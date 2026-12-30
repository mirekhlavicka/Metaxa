using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Meshing;

/// <summary>Named values for an exported mesh: one per node (vertices, then edge nodes) or one per tetrahedron.</summary>
public sealed record MeshField(string Name, double[] Values);

/// <summary>
/// The edge nodes of quadratic tetrahedra: their positions, and the 6 of each tetrahedron on its edges
/// 01, 02, 03, 12, 13, 23 (the order of the P2 elements in Metaxa.FEM).
/// </summary>
public sealed record EdgeNodes(double[] X, double[] Y, double[] Z, int[] TetEdges);

/// <summary>
/// A mesh as a file in a standard format: the boundary as STL or PLY, the tetrahedra as VTU (VTK, ParaView) or MSH (Gmsh).
/// </summary>
public static class MeshExport
{
    /// <summary>The boundary triangles with the vertices they use, outward normals, in the order of <see cref="TetMesh.BoundaryFaces"/>.</summary>
    public static TriangleMesh Boundary(TetMesh mesh)
    {
        var number = new int[mesh.VertexCount];
        Array.Fill(number, -1);
        var xyz = new List<double>();
        var triangles = new int[mesh.BoundaryFaces.Length];
        for (int i = 0; i < triangles.Length; i++)
        {
            int v = mesh.BoundaryFaces[i];
            if (number[v] < 0)
            {
                number[v] = xyz.Count / 3;
                xyz.Add(mesh.X[v]); xyz.Add(mesh.Y[v]); xyz.Add(mesh.Z[v]);
            }
            triangles[i] = number[v];
        }
        return new([.. xyz], triangles);
    }

    /// <summary>
    /// The boundary as binary STL (single precision). STL has no shared vertices: a reader joins equal points, so vertices
    /// doubled where parts only touch (<see cref="TetMesher.RepairAsync"/>) become one again.
    /// </summary>
    public static byte[] Stl(TetMesh mesh) => Sdf.Stl.WriteBinary(Boundary(mesh));

    /// <summary>
    /// The boundary as binary PLY in double precision, with the surface number of each triangle as the property "surface"
    /// (-1 = none) and the labels of the surfaces as comments.
    /// </summary>
    /// <param name="color">The sRGB colour of a surface number, or null for no colours. They are per triangle: a vertex
    /// where two surfaces meet has no colour of its own.</param>
    public static byte[] Ply(TetMesh mesh, Func<int, (byte R, byte G, byte B)>? color = null)
    {
        var boundary = Boundary(mesh);
        var header = new StringBuilder("ply\nformat binary_little_endian 1.0\ncomment written by Metaxa\n");
        foreach (int s in mesh.FaceSurface.Where(s => s >= 0).Distinct().Order())
            header.Append(CultureInfo.InvariantCulture, $"comment surface {s}: {OneLine(mesh.SurfaceLabels[s])}\n");
        header.Append(CultureInfo.InvariantCulture, $"element vertex {boundary.VertexCount}\n")
            .Append("property double x\nproperty double y\nproperty double z\n")
            .Append(CultureInfo.InvariantCulture, $"element face {boundary.TriangleCount}\n")
            .Append("property list uchar int vertex_indices\n")
            .Append(color is null ? "" : "property uchar red\nproperty uchar green\nproperty uchar blue\n")
            .Append("property int surface\nend_header\n");

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);        // little endian on every platform
        writer.Write(Encoding.ASCII.GetBytes(header.ToString()));
        foreach (double c in boundary.Vertices) writer.Write(c);
        for (int f = 0; f < boundary.TriangleCount; f++)
        {
            writer.Write((byte)3);
            for (int k = 0; k < 3; k++) writer.Write(boundary.Triangles[3 * f + k]);
            if (color is not null)
            {
                var (r, g, b) = color(mesh.FaceSurface[f]);
                writer.Write(r); writer.Write(g); writer.Write(b);
            }
            writer.Write(mesh.FaceSurface[f]);
        }
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>The physical group of the tetrahedra in <see cref="Msh"/>; surface s has the group s + 1.</summary>
    public const int VolumeGroup = 100;

    /// <summary>The physical group of boundary triangles without a surface in <see cref="Msh"/>.</summary>
    public const int NoSurfaceGroup = 65;

    /// <summary>
    /// The mesh for Gmsh and FEM programs (.msh, version 2.2 as text: the one most programs read): the boundary triangles,
    /// with a physical group per surface named by its label, and the tetrahedra (group "domain"). All group numbers differ,
    /// because some programs do not keep the dimensions apart. With <paramref name="edges"/> the elements are quadratic.
    /// </summary>
    public static byte[] Msh(TetMesh mesh, EdgeNodes? edges = null)
    {
        int nv = mesh.VertexCount, nt = mesh.TetrahedronCount, nf = mesh.BoundaryFaceCount;
        if (edges is not null && edges.TetEdges.Length != 6 * nt) throw new ArgumentException("The edge nodes belong to another mesh.", nameof(edges));
        var text = new StringBuilder("$MeshFormat\n2.2 0 8\n$EndMeshFormat\n");

        var surfaces = mesh.FaceSurface.Distinct().Order().ToList();
        text.Append(CultureInfo.InvariantCulture, $"$PhysicalNames\n{surfaces.Count + 1}\n");
        var used = new HashSet<string> { "domain" };
        foreach (int s in surfaces)
        {
            string name = GroupName(s < 0 ? "no surface" : mesh.SurfaceLabels[s] ?? $"surface {s}");
            if (!used.Add(name)) used.Add(name += $" ({Group(s)})");
            text.Append(CultureInfo.InvariantCulture, $"2 {Group(s)} \"{name}\"\n");
        }
        text.Append(CultureInfo.InvariantCulture, $"3 {VolumeGroup} \"domain\"\n$EndPhysicalNames\n");

        text.Append(CultureInfo.InvariantCulture, $"$Nodes\n{nv + (edges?.X.Length ?? 0)}\n");
        for (int i = 0; i < nv; i++) Node(i, mesh.X[i], mesh.Y[i], mesh.Z[i]);
        for (int i = 0; i < (edges?.X.Length ?? 0); i++) Node(nv + i, edges!.X[i], edges.Y[i], edges.Z[i]);
        text.Append("$EndNodes\n");

        // the edge nodes of the boundary triangles are found by the ends of their edges
        var nodeOf = new Dictionary<long, int>(PairKey.Comparer);
        var onBoundary = new bool[nv];                                  // not from the flags: triangles without a surface give none
        foreach (int v in mesh.BoundaryFaces) onBoundary[v] = true;
        if (edges is not null)
            for (int t = 0; t < nt; t++)
                for (int k = 0; k < 6; k++)
                {
                    var (a, b) = EdgeEnds[k];
                    int va = mesh.Tetrahedra[4 * t + a], vb = mesh.Tetrahedra[4 * t + b];
                    if (onBoundary[va] && onBoundary[vb]) nodeOf[PairKey.Edge(va, vb)] = nv + edges.TetEdges[6 * t + k];
                }

        text.Append(CultureInfo.InvariantCulture, $"$Elements\n{nf + nt}\n");
        for (int f = 0; f < nf; f++)
        {
            int a = mesh.BoundaryFaces[3 * f], b = mesh.BoundaryFaces[3 * f + 1], c = mesh.BoundaryFaces[3 * f + 2];
            Element(f, edges is null ? 2 : 9, Group(mesh.FaceSurface[f]));
            Use(a); Use(b); Use(c);
            if (edges is not null) { Use(nodeOf[PairKey.Edge(a, b)]); Use(nodeOf[PairKey.Edge(b, c)]); Use(nodeOf[PairKey.Edge(c, a)]); }
            text.Append('\n');
        }
        ReadOnlySpan<int> gmshEdge = [0, 3, 1, 2, 5, 4];                 // Gmsh numbers the edges 01, 12, 20, 03, 23, 13
        for (int t = 0; t < nt; t++)
        {
            Element(nf + t, edges is null ? 4 : 11, VolumeGroup);
            for (int k = 0; k < 4; k++) Use(mesh.Tetrahedra[4 * t + k]);
            if (edges is not null) foreach (int k in gmshEdge) Use(nv + edges.TetEdges[6 * t + k]);
            text.Append('\n');
        }
        text.Append("$EndElements\n");
        return Encoding.UTF8.GetBytes(text.ToString());

        static int Group(int surface) => surface < 0 ? NoSurfaceGroup : surface + 1;

        // quotes end a name and Gmsh reads it into a short buffer
        static string GroupName(string label)
        {
            string s = OneLine(label).Replace('"', '\'');
            return s.Length <= 100 ? s : s[..97] + "...";
        }

        void Node(int i, double x, double y, double z) => text.Append(CultureInfo.InvariantCulture, $"{i + 1} {x:R} {y:R} {z:R}\n");

        // number, type, 2 tags: the physical group and the elementary entity (the same number)
        void Element(int i, int type, int group) => text.Append(CultureInfo.InvariantCulture, $"{i + 1} {type} 2 {group} {group}");

        void Use(int node) => text.Append(' ').Append(node + 1);
    }

    /// <summary>The ends of the edges in the order of <see cref="EdgeNodes.TetEdges"/>.</summary>
    private static readonly (int A, int B)[] EdgeEnds = [(0, 1), (0, 2), (0, 3), (1, 2), (1, 3), (2, 3)];

    private static string OneLine(string? label) => string.Join(' ', (label ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// The tetrahedra as a VTK XML unstructured grid (.vtu), the arrays as base64 in the XML (meshio cannot read raw
    /// appended data; a third larger). With <paramref name="edges"/> they are
    /// 10-node quadratic tetrahedra, curved where the edge nodes are off the middle of their edges.
    /// </summary>
    /// <param name="nodeFields">Values at the vertices, then at the edge nodes.</param>
    /// <param name="cellFields">Values per tetrahedron.</param>
    public static byte[] Vtu(TetMesh mesh, EdgeNodes? edges = null, IReadOnlyList<MeshField>? nodeFields = null, IReadOnlyList<MeshField>? cellFields = null)
    {
        int nv = mesh.VertexCount, nt = mesh.TetrahedronCount, nodes = nv + (edges?.X.Length ?? 0), perCell = edges is null ? 4 : 10;
        if (edges is not null && edges.TetEdges.Length != 6 * nt) throw new ArgumentException("The edge nodes belong to another mesh.", nameof(edges));
        foreach (var f in nodeFields ?? [])
            if (f.Values.Length != nodes) throw new ArgumentException($"\"{f.Name}\" has {f.Values.Length} values for {nodes} nodes.", nameof(nodeFields));
        foreach (var f in cellFields ?? [])
            if (f.Values.Length != nt) throw new ArgumentException($"\"{f.Name}\" has {f.Values.Length} values for {nt} tetrahedra.", nameof(cellFields));

        var points = new double[3 * nodes];
        for (int i = 0; i < nodes; i++)
            (points[3 * i], points[3 * i + 1], points[3 * i + 2]) = i < nv
                ? (mesh.X[i], mesh.Y[i], mesh.Z[i])
                : (edges!.X[i - nv], edges.Y[i - nv], edges.Z[i - nv]);

        // VTK numbers the edges of a quadratic tetrahedron 01, 12, 20, 03, 13, 23
        ReadOnlySpan<int> vtkEdge = [0, 3, 1, 2, 4, 5];
        var connectivity = new int[perCell * nt];
        var offsets = new int[nt];
        for (int t = 0; t < nt; t++)
        {
            for (int k = 0; k < 4; k++) connectivity[perCell * t + k] = mesh.Tetrahedra[4 * t + k];
            for (int k = 4; k < perCell; k++) connectivity[perCell * t + k] = nv + edges!.TetEdges[6 * t + vtkEdge[k - 4]];
            offsets[t] = perCell * (t + 1);
        }
        var types = new byte[nt];
        Array.Fill(types, (byte)(edges is null ? 10 : 24));             // VTK_TETRA, VTK_QUADRATIC_TETRA

        var xml = new StringBuilder("<?xml version=\"1.0\"?>\n<VTKFile type=\"UnstructuredGrid\" version=\"1.0\" byte_order=\"LittleEndian\" header_type=\"UInt64\">\n<UnstructuredGrid>\n");
        xml.Append(CultureInfo.InvariantCulture, $"<Piece NumberOfPoints=\"{nodes}\" NumberOfCells=\"{nt}\">\n");
        Section("PointData", () => { foreach (var f in nodeFields ?? []) Add(f.Name, "Float64", f.Values); }, nodeFields);
        Section("CellData", () => { foreach (var f in cellFields ?? []) Add(f.Name, "Float64", f.Values); }, cellFields);
        Section("Points", () => Add("Points", "Float64", points, 3));
        Section("Cells", () =>
        {
            Add("connectivity", "Int32", connectivity);
            Add("offsets", "Int32", offsets);
            Add("types", "UInt8", types);
        });
        xml.Append("</Piece>\n</UnstructuredGrid>\n</VTKFile>\n");
        return Encoding.UTF8.GetBytes(xml.ToString());

        void Section(string name, Action content, IReadOnlyList<MeshField>? fields = null)
        {
            xml.Append('<').Append(name);
            if (fields is { Count: > 0 }) xml.Append(" Scalars=\"").Append(SecurityElement.Escape(fields[0].Name)).Append('"');
            xml.Append(">\n");
            content();
            xml.Append("</").Append(name).Append(">\n");
        }

        // each array: its size in bytes, then the values (little endian, as WebAssembly and all .NET desktops)
        void Add<T>(string name, string type, T[] values, int components = 1) where T : unmanaged
        {
            var bytes = MemoryMarshal.AsBytes(values.AsSpan());
            var block = new byte[8 + bytes.Length];
            BitConverter.TryWriteBytes(block, (ulong)bytes.Length);
            bytes.CopyTo(block.AsSpan(8));
            xml.Append(CultureInfo.InvariantCulture, $"<DataArray type=\"{type}\" Name=\"{SecurityElement.Escape(name)}\" NumberOfComponents=\"{components}\" format=\"binary\">\n")
                .Append(Convert.ToBase64String(block)).Append("\n</DataArray>\n");
        }
    }
}
