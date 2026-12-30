using Metaxa.Meshing;
using Metaxa.Meshing.Tests;

namespace Metaxa.FEM.Tests;

public class ExportTests
{
    /// <summary>VTK's order of the nodes: the vertices, then the edges 01, 12, 20, 03, 13, 23.</summary>
    private static readonly (int A, int B)[] VtkEdges = [(0, 1), (1, 2), (2, 0), (0, 3), (1, 3), (2, 3)];

    [Fact]
    public async Task Vtu_of_a_curved_P2_solution_has_quadratic_tetrahedra()
    {
        var mesh = await TetMesher.BuildAsync(new MeshSettings { Constraints = "x*x + y*y + z*z < 0.81", DivisionsX = 8, DivisionsY = 8, DivisionsZ = 8 });
        var solution = await PoissonSolver.SolveAsync(mesh, new PoissonProblem
        {
            Source = "1",
            Conditions = [new BoundaryCondition { Surface = mesh.SurfaceLabels.Single(l => l != null)!, Kind = BoundaryKind.Dirichlet, Value = "0" }],
        }, new SolverSettings { Elements = Elements.P2Curved });
        double[] u = [.. solution.U, .. solution.EdgeU];
        var file = new VtuFile(MeshExport.Vtu(mesh, new(solution.EdgeX, solution.EdgeY, solution.EdgeZ, solution.TetEdges), [new("u", u)]));

        Assert.Equal(u.Length, file.Points);
        Assert.Equal(u, file.Doubles("u"));
        Assert.All(file.Bytes("types"), t => Assert.Equal(24, t));
        var p = file.Doubles("Points");
        var cells = file.Ints("connectivity");
        Assert.Equal(10 * mesh.TetrahedronCount, cells.Length);
        double Distance(double x, double y, double z, int n) => Math.Sqrt(Math.Pow(x - p[3 * n], 2) + Math.Pow(y - p[3 * n + 1], 2) + Math.Pow(z - p[3 * n + 2], 2));
        int curved = 0;
        for (int t = 0; t < mesh.TetrahedronCount; t++)
            for (int k = 0; k < 6; k++)
            {
                int a = cells[10 * t + VtkEdges[k].A], b = cells[10 * t + VtkEdges[k].B], m = cells[10 * t + 4 + k];
                double off = Distance((p[3 * a] + p[3 * b]) / 2, (p[3 * a + 1] + p[3 * b + 1]) / 2, (p[3 * a + 2] + p[3 * b + 2]) / 2, m);
                Assert.True(off < 0.15 * Distance(p[3 * a], p[3 * a + 1], p[3 * a + 2], b), "an edge node on a wrong edge");
                if (off > 1e-9) curved++;
            }
        Assert.True(curved > 0);

        // Gmsh swaps the last two edges; its boundary triangles use the edge nodes of their edges 01, 12, 20
        var lines = System.Text.Encoding.UTF8.GetString(MeshExport.Msh(mesh, new(solution.EdgeX, solution.EdgeY, solution.EdgeZ, solution.TetEdges))).Split('\n');
        int start = Array.IndexOf(lines, "$Elements") + 2, nf = mesh.BoundaryFaceCount;
        int[] Element(int i, int type)
        {
            var e = lines[start + i].Split(' ').Select(int.Parse).ToArray();
            Assert.Equal(type, e[1]);
            return e[5..].Select(n => n - 1).ToArray();
        }
        var nodeOf = new Dictionary<(int, int), int>();
        for (int t = 0; t < mesh.TetrahedronCount; t++)
        {
            var c = cells[(10 * t)..(10 * t + 10)];
            Assert.Equal([.. c[..8], c[9], c[8]], Element(nf + t, 11));
            for (int k = 0; k < 6; k++) nodeOf[Pair(c[VtkEdges[k].A], c[VtkEdges[k].B])] = c[4 + k];
        }
        for (int f = 0; f < nf; f++)
        {
            var e = Element(f, 9);
            Assert.Equal(mesh.BoundaryFaces[(3 * f)..(3 * f + 3)], e[..3]);
            for (int k = 0; k < 3; k++) Assert.Equal(nodeOf[Pair(e[k], e[(k + 1) % 3])], e[3 + k]);
        }
        static (int, int) Pair(int a, int b) => a < b ? (a, b) : (b, a);
    }

    [Fact]
    public async Task Msh_of_a_P2_mesh_with_triangles_without_a_surface()
    {
        // sqrt(x) is undefined for x < 0: the boundary there belongs to no surface
        var mesh = await TetMesher.BuildAsync(new MeshSettings { Constraints = "sqrt(x) + y*y + z*z < 0.64", DivisionsX = 9, DivisionsY = 8, DivisionsZ = 8 });
        Assert.Contains(TetMesh.NoSurface, mesh.FaceSurface);
        var solution = await PoissonSolver.SolveAsync(mesh, new PoissonProblem
        {
            Source = "1",
            Conditions = [new BoundaryCondition { Surface = mesh.SurfaceLabels[mesh.FaceSurface.Max()]!, Kind = BoundaryKind.Dirichlet, Value = "0" }],
        }, new SolverSettings { Elements = Elements.P2Curved });
        string text = System.Text.Encoding.UTF8.GetString(MeshExport.Msh(mesh, new(solution.EdgeX, solution.EdgeY, solution.EdgeZ, solution.TetEdges)));
        Assert.Contains("2 65 \"no surface\"\n", text);
        Assert.EndsWith("$EndElements\n", text);
    }
}
