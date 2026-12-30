using System.Text;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Meshing.Tests;

public class ExportTests
{
    /// <summary>Half of a ball: a curved and a plane surface, meeting in an edge.</summary>
    private static Task<TetMesh> HalfBall() => TetMesher.BuildAsync(new MeshSettings
    {
        Constraints = "x*x + y*y + z*z < 0.64 and z < 0.1", DivisionsX = 10, DivisionsY = 10, DivisionsZ = 10,
    });

    private static double Volume(TriangleMesh m)
    {
        double sum = 0;
        for (int t = 0; t < m.TriangleCount; t++)
        {
            var (a, b, c) = (P(m.Triangles[3 * t]), P(m.Triangles[3 * t + 1]), P(m.Triangles[3 * t + 2]));
            sum += a.X * (b.Y * c.Z - b.Z * c.Y) - a.Y * (b.X * c.Z - b.Z * c.X) + a.Z * (b.X * c.Y - b.Y * c.X);
        }
        return sum / 6;
        (double X, double Y, double Z) P(int v) => (m.Vertices[3 * v], m.Vertices[3 * v + 1], m.Vertices[3 * v + 2]);
    }

    [Fact]
    public async Task Stl_and_ply_hold_the_closed_boundary()
    {
        var mesh = await HalfBall();
        double volume = MeshChecks.Volume(mesh);
        int vertices = mesh.BoundaryFaces.Distinct().Count();
        foreach (var (data, tolerance) in new[] { (MeshExport.Stl(mesh), 1e-6), (MeshExport.Ply(mesh), 1e-12) })
        {
            var back = TriangleMeshFile.Read(data);
            Assert.Equal(mesh.BoundaryFaceCount, back.TriangleCount);
            Assert.Equal(vertices, back.VertexCount);
            Assert.True(new TriangleMeshDistance(back.Vertices, back.Triangles).IsClosed);
            Assert.Equal(volume, Volume(back), tolerance);                       // positive: the normals point outwards
        }
    }

    [Fact]
    public async Task Ply_has_the_surface_of_each_triangle()
    {
        var mesh = await HalfBall();
        var data = MeshExport.Ply(mesh);
        string header = Encoding.ASCII.GetString(data)[..Encoding.ASCII.GetString(data).IndexOf("end_header\n", StringComparison.Ordinal)];
        foreach (int s in mesh.FaceSurface.Distinct()) Assert.Contains($"comment surface {s}: {mesh.SurfaceLabels[s]}\n", header);
        int nv = mesh.BoundaryFaces.Distinct().Count(), start = header.Length + "end_header\n".Length + 24 * nv;
        Assert.Equal(start + 17 * mesh.BoundaryFaceCount, data.Length);
        for (int f = 0; f < mesh.BoundaryFaceCount; f++) Assert.Equal(mesh.FaceSurface[f], BitConverter.ToInt32(data, start + 17 * f + 13));

        // with colours: 3 more bytes per triangle, between its corners and its surface
        var colored = MeshExport.Ply(mesh, s => ((byte)(10 + s), 20, 30));
        int end = colored.AsSpan().IndexOf("end_header\n"u8) + "end_header\n".Length + 24 * nv;
        Assert.Contains("property uchar red\nproperty uchar green\nproperty uchar blue\nproperty int surface\n", Encoding.ASCII.GetString(colored, 0, end));
        Assert.Equal(end + 20 * mesh.BoundaryFaceCount, colored.Length);
        for (int f = 0; f < mesh.BoundaryFaceCount; f++)
        {
            Assert.Equal([(byte)(10 + mesh.FaceSurface[f]), 20, 30], colored[(end + 20 * f + 13)..(end + 20 * f + 16)]);
            Assert.Equal(mesh.FaceSurface[f], BitConverter.ToInt32(colored, end + 20 * f + 16));
        }
        Assert.Equal(mesh.BoundaryFaceCount, TriangleMeshFile.Read(colored).TriangleCount);
    }

    [Fact]
    public async Task Vtu_holds_the_tetrahedra_and_the_values()
    {
        var mesh = await HalfBall();
        var quality = Enumerable.Range(0, mesh.TetrahedronCount).Select(mesh.Quality).ToArray();
        var file = new VtuFile(MeshExport.Vtu(mesh, null, [new("u", mesh.X), new("a < b & \"c\"", mesh.Y)], [new("quality", quality)]));
        Assert.Equal(mesh.VertexCount, file.Points);
        Assert.Equal(mesh.TetrahedronCount, file.Cells);
        var points = file.Doubles("Points");
        for (int v = 0; v < mesh.VertexCount; v++) Assert.Equal((mesh.X[v], mesh.Y[v], mesh.Z[v]), (points[3 * v], points[3 * v + 1], points[3 * v + 2]));
        Assert.Equal(mesh.Tetrahedra, file.Ints("connectivity"));
        Assert.Equal(Enumerable.Range(1, mesh.TetrahedronCount).Select(t => 4 * t), file.Ints("offsets"));
        Assert.All(file.Bytes("types"), t => Assert.Equal(10, t));
        Assert.Equal(mesh.X, file.Doubles("u"));
        Assert.Equal(mesh.Y, file.Doubles("a < b & \"c\""));
        Assert.Equal(quality, file.Doubles("quality"));
    }

    [Fact]
    public async Task Msh_has_a_named_group_for_each_surface()
    {
        var mesh = await HalfBall();
        var lines = Encoding.UTF8.GetString(MeshExport.Msh(mesh)).Split('\n');
        Assert.Equal("2.2 0 8", lines[1]);
        foreach (int s in mesh.FaceSurface.Distinct()) Assert.Contains($"2 {s + 1} \"{mesh.SurfaceLabels[s]}\"", lines);
        Assert.Contains("3 100 \"domain\"", lines);

        int nodes = Array.IndexOf(lines, "$Nodes");
        Assert.Equal(mesh.VertexCount, int.Parse(lines[nodes + 1]));
        for (int v = 0; v < mesh.VertexCount; v++)
        {
            var p = lines[nodes + 2 + v].Split(' ').Select(w => double.Parse(w, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Assert.Equal([v + 1, mesh.X[v], mesh.Y[v], mesh.Z[v]], p);
        }
        int elements = Array.IndexOf(lines, "$Elements"), nf = mesh.BoundaryFaceCount;
        Assert.Equal(nf + mesh.TetrahedronCount, int.Parse(lines[elements + 1]));
        int[] Element(int i) => lines[elements + 2 + i].Split(' ').Select(int.Parse).ToArray();
        for (int f = 0; f < nf; f++)
            Assert.Equal([f + 1, 2, 2, mesh.FaceSurface[f] + 1, mesh.FaceSurface[f] + 1, .. mesh.BoundaryFaces[(3 * f)..(3 * f + 3)].Select(v => v + 1)], Element(f));
        for (int t = 0; t < mesh.TetrahedronCount; t++)
            Assert.Equal([nf + t + 1, 4, 2, 100, 100, .. mesh.Tetrahedra[(4 * t)..(4 * t + 4)].Select(v => v + 1)], Element(nf + t));
        Assert.Equal("$EndElements", lines[elements + 2 + nf + mesh.TetrahedronCount]);
    }

    [Fact]
    public async Task Msh_names_are_unique_and_without_quotes()
    {
        string sum = string.Join(" + ", Enumerable.Repeat("x*x", 40));
        var ball = TriangleMeshes.Sphere(0.6, 2);
        var mesh = await TetMesher.BuildAsync(new MeshSettings
        {
            // two long labels that agree in their first 100 characters, and one with quotes
            Constraints = $"{sum} < 0.4*40 and {sum} + 0.4*y < 0.16*40 and sdf(\"ball\") < 0", DivisionsX = 8, DivisionsY = 8, DivisionsZ = 8,
            Meshes = new Dictionary<string, TriangleMeshDistance> { ["ball"] = new(ball.Vertices, ball.Triangles) },
        });
        var lines = Encoding.UTF8.GetString(MeshExport.Msh(mesh)).Split('\n');
        var names = lines.SkipWhile(l => l != "$PhysicalNames").Skip(2).TakeWhile(l => l != "$EndPhysicalNames").Select(l => l.Split(' ', 3)[2]).ToList();
        Assert.Equal(mesh.FaceSurface.Distinct().Count() + 1, names.Count);
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(names, n => Assert.True(n.Length < 120 && n[0] == '"' && n[^1] == '"' && !n[1..^1].Contains('"'), n));
    }

    [Fact]
    public async Task Values_of_another_mesh_are_refused()
    {
        var mesh = await HalfBall();
        Assert.Throws<ArgumentException>(() => MeshExport.Vtu(mesh, null, [new("u", new double[3])]));
        Assert.Throws<ArgumentException>(() => MeshExport.Vtu(mesh, null, null, [new("q", new double[3])]));
        Assert.Throws<ArgumentException>(() => MeshExport.Vtu(mesh, new([], [], [], new int[6])));
    }
}
