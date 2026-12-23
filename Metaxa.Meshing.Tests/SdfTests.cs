using Metaxa.Meshing.Expressions;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Meshing.Tests;

/// <summary>
/// The C# port of TriangleMeshDistance: the tree query against brute force, the sign against analytic shapes, the box
/// (whose mesh is exact) against its exact signed distance, STL reading and writing, and sdf(name, x, y, z) in domains.
/// </summary>
public class SdfTests
{
    private static IEnumerable<(double X, double Y, double Z)> Points(int n, double half, int seed)
    {
        var rnd = new Random(seed);
        for (int i = 0; i < n; i++) yield return ((rnd.NextDouble() * 2 - 1) * half, (rnd.NextDouble() * 2 - 1) * half, (rnd.NextDouble() * 2 - 1) * half);
    }

    private static double BoxSdf(double x, double y, double z, double sx, double sy, double sz)
    {
        double qx = Math.Abs(x) - sx, qy = Math.Abs(y) - sy, qz = Math.Abs(z) - sz;
        double outside = Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2) + Math.Pow(Math.Max(qz, 0), 2));
        return outside + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Box_distance_is_exact_everywhere(int k)
    {
        var sdf = new TriangleMeshDistance(TriangleMeshes.Box(0.5, 0.3, 0.2, k).Vertices, TriangleMeshes.Box(0.5, 0.3, 0.2, k).Triangles);
        Assert.True(sdf.IsClosed);
        foreach (var (x, y, z) in Points(20000, 0.8, 1))
            Assert.Equal(BoxSdf(x, y, z, 0.5, 0.3, 0.2), sdf.Signed(x, y, z), 1e-12);
        // near edges and corners, where the sign comes from edge and vertex pseudonormals
        foreach (var (x, y, z) in Points(20000, 0.02, 2))
            foreach (var (cx, cy, cz) in new[] { (0.5, 0.3, 0.2), (-0.5, 0.3, 0.0), (0.5, 0.0, -0.2), (0.1, -0.3, 0.2) })
                Assert.Equal(BoxSdf(cx + x, cy + y, cz + z, 0.5, 0.3, 0.2), sdf.Signed(cx + x, cy + y, cz + z), 1e-12);
    }

    [Theory]
    [InlineData("sphere")]
    [InlineData("torus")]
    public void Tree_query_matches_brute_force_and_the_sign_matches_the_shape(string shape)
    {
        var mesh = shape == "sphere" ? TriangleMeshes.Sphere(0.7, 3) : TriangleMeshes.Torus(0.6, 0.25, 48, 24);
        var sdf = new TriangleMeshDistance(mesh.Vertices, mesh.Triangles);
        Assert.True(sdf.IsClosed);
        Func<double, double, double, double> exact = shape == "sphere"
            ? (x, y, z) => Math.Sqrt(x * x + y * y + z * z) - 0.7
            : (x, y, z) => Math.Sqrt(Math.Pow(Math.Sqrt(x * x + y * y) - 0.6, 2) + z * z) - 0.25;
        foreach (var (x, y, z) in Points(3000, 1, 3))
        {
            double d = sdf.Signed(x, y, z, out double qx, out double qy, out double qz);
            Assert.Equal(sdf.UnsignedBruteForce(x, y, z), Math.Abs(d), 1e-12);
            Assert.Equal(Math.Abs(d), Math.Sqrt((x - qx) * (x - qx) + (y - qy) * (y - qy) + (z - qz) * (z - qz)), 1e-12);
            double e = exact(x, y, z);
            if (Math.Abs(e) > 0.02) Assert.Equal(Math.Sign(e), Math.Sign(d));     // away from the chord error
            Assert.True(Math.Abs(d - e) < 0.02, $"{d} vs {e}");
        }
    }

    [Fact]
    public void An_open_mesh_is_reported()
    {
        var mesh = TriangleMeshes.Sphere(1, 2);
        var open = new TriangleMesh(mesh.Vertices, mesh.Triangles[3..]);
        Assert.False(new TriangleMeshDistance(open.Vertices, open.Triangles).IsClosed);
    }

    private static MeshCheckResult Check(TriangleMesh mesh) =>
        MeshCheck.CheckAsync(mesh, new TriangleMeshDistance(mesh.Vertices, mesh.Triangles), 60_000).GetAwaiter().GetResult();

    private static TriangleMesh Merge(TriangleMesh a, TriangleMesh b)
    {
        int n = a.Vertices.Length / 3;
        return new TriangleMesh([.. a.Vertices, .. b.Vertices], [.. a.Triangles, .. b.Triangles.Select(i => i + n)]);
    }

    [Fact]
    public void Mesh_check_passes_valid_solids()
    {
        var ball = Check(TriangleMeshes.Sphere(0.7, 3));
        Assert.True(ball.IsValidSolid);
        Assert.Equal((1, 0), (ball.Topology.Components, ball.Topology.Genus));
        Assert.True(ball.SignChanges > 100);
        var torus = Check(TriangleMeshes.Torus(0.6, 0.25, 48, 24));
        Assert.True(torus.IsValidSolid);
        Assert.Equal(1, torus.Topology.Genus);
        var twoBalls = Check(Merge(TriangleMeshes.Sphere(0.4, 3, -0.5), TriangleMeshes.Sphere(0.4, 3, 0.5)));
        Assert.True(twoBalls.IsValidSolid);                                    // disjoint shells are fine
        Assert.Equal(2, twoBalls.Topology.Components);
    }

    [Fact]
    public void Mesh_check_finds_overlapping_shells_and_open_meshes()
    {
        // two overlapping balls in one mesh (not a boolean union): inside the overlap the nearest triangle may belong
        // to either shell, and the sign jumps there without a surface
        var overlap = Check(Merge(TriangleMeshes.Sphere(0.5, 3, -0.25), TriangleMeshes.Sphere(0.5, 3, 0.25)));
        Assert.True(overlap.Topology.IsClosedManifold);                        // each shell is closed...
        Assert.True(overlap.SignJumps > 0);                                    // ...but the solid is not valid
        Assert.False(overlap.IsValidSolid);
        Assert.NotEmpty(overlap.JumpExamples);
        foreach (var (x, y, z) in overlap.JumpExamples)                       // inside the true union, not outside
            Assert.True(Math.Min(Math.Sqrt((x + 0.25) * (x + 0.25) + y * y + z * z), Math.Sqrt((x - 0.25) * (x - 0.25) + y * y + z * z)) < 0.5);
        // a ball inside a ball (an inner shell with the same orientation)
        var nested = Check(Merge(TriangleMeshes.Sphere(0.8, 3), TriangleMeshes.Sphere(0.4, 3)));
        Assert.True(nested.SignJumps > 0);
        var mesh = TriangleMeshes.Sphere(0.7, 3);
        var open = Check(new TriangleMesh(mesh.Vertices, mesh.Triangles[3..]));
        Assert.False(open.Topology.IsClosedManifold);
        Assert.False(open.IsValidSolid);
    }

    [Fact]
    public void The_winding_number_is_one_inside_and_zero_outside()
    {
        var m = TriangleMeshes.Torus(0.6, 0.25, 48, 24);
        var plain = new TriangleMeshDistance(m.Vertices, m.Triangles);
        var wind = new TriangleMeshDistance(m.Vertices, m.Triangles, windingNumber: true);
        Assert.True(wind.UsesWindingNumber);
        Assert.False(plain.UsesWindingNumber);
        Assert.Throws<InvalidOperationException>(() => plain.WindingNumber(0, 0, 0));
        foreach (var (x, y, z) in Points(300, 1, 7))
        {
            double d = plain.Signed(x, y, z), w = wind.WindingNumber(x, y, z);
            if (Math.Abs(d) > 0.01) Assert.True(Math.Abs(w - (d < 0 ? 1 : 0)) < 0.1, $"w {w} at distance {d}");
            // a valid solid: the same signed distance and gradient as with the pseudonormal
            Assert.Equal(d, wind.Signed(x, y, z));
            plain.SignedGradient(x, y, z, out double ax, out double ay, out double az);
            wind.SignedGradient(x, y, z, out double bx, out double by, out double bz);
            Assert.Equal((ax, ay, az), (bx, by, bz));
        }
    }

    [Fact]
    public void The_winding_number_repairs_overlapping_and_nested_shells()
    {
        // two overlapping balls in one mesh: the inside of the union, its boundary only (the buried caps are skipped)
        var two = Merge(TriangleMeshes.Sphere(0.5, 4, -0.25), TriangleMeshes.Sphere(0.5, 4, 0.25));
        var plain = new TriangleMeshDistance(two.Vertices, two.Triangles);
        var wind = new TriangleMeshDistance(two.Vertices, two.Triangles, windingNumber: true);
        Assert.Equal(-0.25, plain.Signed(0, 0, 0), 0.01);                       // the nearest cap, buried
        // the circle where the spheres meet; the triangles cut by the other sphere are kept whole, so their buried part
        // reaches inwards by up to a triangle (about 0.04 here)
        Assert.Equal(-Math.Sqrt(0.25 - 0.0625), wind.Signed(0, 0, 0), 0.04);
        Assert.True(wind.Signed(0, 0, 0) < -0.35);
        Assert.True(plain.Signed(-0.45, 0, 0) > 0);                              // inside the left ball, beside the right cap
        Assert.True(wind.Signed(-0.45, 0, 0) < 0);
        Assert.Equal(0, MeshCheck.CheckAsync(two, wind).GetAwaiter().GetResult().SignJumps);
        Assert.True(MeshCheck.CheckAsync(two, plain).GetAwaiter().GetResult().SignJumps > 0);
        // a ball inside a ball: the inner shell is buried
        var nested = Merge(TriangleMeshes.Sphere(0.8, 3), TriangleMeshes.Sphere(0.4, 3));
        var nw = new TriangleMeshDistance(nested.Vertices, nested.Triangles, windingNumber: true);
        Assert.Equal(-0.8, nw.Signed(0, 0, 0), 0.02);
        Assert.Equal(-0.2, nw.Signed(0.6, 0, 0), 0.02);
        Assert.Equal(2, nw.WindingNumber(0, 0, 0), 0.1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Overlapping_shells_are_meshed_with_the_winding_number(bool quality)
    {
        var two = Merge(TriangleMeshes.Sphere(0.5, 4, -0.25), TriangleMeshes.Sphere(0.5, 4, 0.25));
        var meshes = new Dictionary<string, TriangleMeshDistance> { ["two"] = new(two.Vertices, two.Triangles, windingNumber: true) };
        var s = new MeshSettings { CheckEachStage = true, Constraints = "sdf(two) < 0", Meshes = meshes, QualityMesh = quality, DivisionsX = 20, DivisionsY = 20, DivisionsZ = 20 };
        var m = await TetMesher.BuildAsync(s);
        RevealTests.AssertValid(m);
        var d = await MeshDiagnostics.CheckAsync(m);
        Assert.True(d.IsClean, d.Boundary.ToString());
        Assert.Equal(1, d.Boundary.Components);
        Assert.Equal(0, d.Boundary.Genus);
        double lens = Math.PI * (4 * 0.5 + 0.5) * 0.25 / 12, union = 2 * 4.0 / 3 * Math.PI * 0.125 - lens;
        Assert.True(Math.Abs(MeshChecks.Volume(m) / union - 1) < 0.02, $"{MeshChecks.Volume(m)} vs {union}");
    }

    [Fact]
    public void Stl_binary_and_ascii_round_trip()
    {
        var mesh = TriangleMeshes.Torus(0.6, 0.25, 32, 16);
        var binary = Stl.Read(Stl.WriteBinary(mesh));
        var ascii = Stl.Read(System.Text.Encoding.ASCII.GetBytes(Stl.WriteAscii(mesh)));
        foreach (var m in new[] { binary, ascii })
        {
            Assert.Equal(mesh.VertexCount, m.VertexCount);         // shared corners are merged again
            Assert.Equal(mesh.TriangleCount, m.TriangleCount);
            Assert.True(new TriangleMeshDistance(m.Vertices, m.Triangles).IsClosed);
        }
        var a = new TriangleMeshDistance(mesh.Vertices, mesh.Triangles);
        var b = new TriangleMeshDistance(binary.Vertices, binary.Triangles);
        var c = new TriangleMeshDistance(ascii.Vertices, ascii.Triangles);
        foreach (var (x, y, z) in Points(500, 1, 4))
        {
            Assert.Equal(a.Signed(x, y, z), b.Signed(x, y, z), 1e-6);   // binary: single precision
            Assert.Equal(a.Signed(x, y, z), c.Signed(x, y, z), 1e-14);  // ASCII: full precision (vertices renumbered)
        }
    }

    [Fact]
    public void Bad_stl_is_rejected()
    {
        Assert.Throws<FormatException>(() => Stl.Read(System.Text.Encoding.ASCII.GetBytes("solid x\nendsolid x\n")));
        Assert.Throws<FormatException>(() => Stl.Read(System.Text.Encoding.ASCII.GetBytes("solid x\nvertex 1 2 3\nvertex 1 2\n")));
    }

    /// <summary>The mesh as a PLY file with what real files have around the needed data: a comment, normals, colours, a vertex no face uses, an edge element.</summary>
    private static byte[] WritePly(double[] vertices, int[][] faces, string format, string newLine = "\n")
    {
        var file = new MemoryStream();
        bool ascii = format == "ascii", big = format == "binary_big_endian";
        void Text(string s) => file.Write(System.Text.Encoding.ASCII.GetBytes(s));
        void Bytes(byte[] b) { if (big) Array.Reverse(b); file.Write(b); }
        void Double(double v) { if (ascii) Text(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " "); else Bytes(BitConverter.GetBytes(v)); }
        void Float(float v) { if (ascii) Text(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " "); else Bytes(BitConverter.GetBytes(v)); }
        void Int(int v) { if (ascii) Text(v + " "); else Bytes(BitConverter.GetBytes(v)); }
        void Byte(byte v) { if (ascii) Text(v + " "); else file.WriteByte(v); }
        void Line() { if (ascii) Text(newLine); }

        int n = vertices.Length / 3;
        Text(string.Join(newLine, "ply", $"format {format} 1.0", "comment a test", $"element vertex {n + 1}",
            "property float nx", "property double x", "property double y", "property double z", "property uchar red",
            "element edge 1", "property int vertex1", "property list uchar float weights",
            $"element face {faces.Length}", "property uchar flags", "property list uchar int vertex_indices", "end_header") + newLine);
        for (int i = 0; i <= n; i++)
        {
            Float(0.5f);
            for (int a = 0; a < 3; a++) Double(i < n ? vertices[3 * i + a] : 100);
            Byte(200);
            Line();
        }
        Int(7); Byte(2); Float(1); Float(2); Line();
        foreach (var f in faces)
        {
            Byte(10); Byte((byte)f.Length);
            foreach (int v in f) Int(v);
            Line();
        }
        return file.ToArray();
    }

    [Theory]
    [InlineData("ascii", "\n")]
    [InlineData("ascii", "\r\n")]
    [InlineData("binary_little_endian", "\n")]
    [InlineData("binary_little_endian", "\r\n")]
    [InlineData("binary_big_endian", "\n")]
    public void Ply_is_read_in_all_formats(string format, string newLine)
    {
        var mesh = TriangleMeshes.Torus(0.6, 0.25, 32, 16);
        var m = TriangleMeshFile.Read(WritePly(mesh.Vertices, [.. mesh.Triangles.Chunk(3)], format, newLine));
        Assert.Equal(mesh.VertexCount, m.VertexCount);             // the unused vertex is gone
        Assert.Equal(mesh.TriangleCount, m.TriangleCount);
        var a = new TriangleMeshDistance(mesh.Vertices, mesh.Triangles);
        var b = new TriangleMeshDistance(m.Vertices, m.Triangles);
        Assert.True(b.IsClosed);
        foreach (var (x, y, z) in Points(500, 1, 4)) Assert.Equal(a.Signed(x, y, z), b.Signed(x, y, z), 1e-14);
    }

    [Fact]
    public void Ply_polygons_are_split_and_repeated_vertices_merged()
    {
        // a prism of height 1 over a dart (concave at (0.2, 0.2), area 0.2), every face with its own copies of its corners
        (double X, double Y)[] dart = [(0, 0), (1, 0), (0.2, 0.2), (0, 1)];
        for (int shift = 0; shift < 4; shift++)
        {
            var d = Enumerable.Range(0, 4).Select(i => dart[(i + shift) % 4]).ToArray();
            var polygons = new List<(double X, double Y, double Z)[]>
            {
                d.Select(p => (p.X, p.Y, 1.0)).ToArray(),
                d.Reverse().Select(p => (p.X, p.Y, 0.0)).ToArray(),
            };
            for (int i = 0; i < 4; i++)
            {
                var (p, q) = (d[i], d[(i + 1) % 4]);
                polygons.Add([(p.X, p.Y, 0), (q.X, q.Y, 0), (q.X, q.Y, 1), (p.X, p.Y, 1)]);
            }
            var vertices = polygons.SelectMany(f => f).SelectMany(p => new[] { p.X, p.Y, p.Z }).ToArray();
            var faces = Enumerable.Range(0, 6).Select(f => Enumerable.Range(4 * f, 4).ToArray()).ToArray();
            var m = TriangleMeshFile.Read(WritePly(vertices, faces, "binary_little_endian"));
            Assert.Equal((8, 12), (m.VertexCount, m.TriangleCount));
            var sdf = new TriangleMeshDistance(m.Vertices, m.Triangles);
            Assert.True(sdf.IsClosed);
            Assert.True(sdf.Signed(0.1, 0.1, 0.5) < 0);
            Assert.True(sdf.Signed(0.3, 0.3, 0.5) > 0);            // in the notch
            Assert.True(sdf.Signed(0.3, 0.3, 0.99) > 0);           // also just under its lid, if there were one
            double area = 0;
            for (int t = 0; t < m.Triangles.Length; t += 3)
            {
                double[] P(int k) => m.Vertices[(3 * m.Triangles[t + k])..(3 * m.Triangles[t + k] + 3)];
                var (p, q, r) = (P(0), P(1), P(2));
                if (p[2] == 1 && q[2] == 1 && r[2] == 1)
                    area += Math.Abs((q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0])) / 2;
            }
            Assert.Equal(0.2, area, 1e-14);                         // no triangle folded over
        }
    }

    [Fact]
    public void Bad_ply_is_rejected()
    {
        var mesh = TriangleMeshes.Box(0.5, 0.3, 0.2, 1);
        int[][] faces = [.. mesh.Triangles.Chunk(3)];
        foreach (var format in new[] { "ascii", "binary_little_endian", "binary_big_endian" })
        {
            var good = WritePly(mesh.Vertices, faces, format);
            for (int length = 4; length < good.Length - 2; length += 7)
                Assert.Throws<FormatException>(() => TriangleMeshFile.Read(good[..length]));
            Assert.Throws<FormatException>(() => TriangleMeshFile.Read(WritePly(mesh.Vertices, [[0, 1, 99]], format)));
            Assert.Throws<FormatException>(() => TriangleMeshFile.Read(WritePly(mesh.Vertices, [[0, 1, -1]], format)));
            Assert.Throws<FormatException>(() => TriangleMeshFile.Read(WritePly(mesh.Vertices, [], format)));
        }
        Assert.Throws<FormatException>(() => TriangleMeshFile.Read(WritePly(mesh.Vertices, faces, "ebcdic")));
    }

    private static Dictionary<string, TriangleMeshDistance> Ball()
    {
        var m = TriangleMeshes.Sphere(0.7, 4);
        return new() { ["ball"] = new TriangleMeshDistance(m.Vertices, m.Triangles) };
    }

    [Fact]
    public void The_sdf_function_evaluates_the_mesh()
    {
        var meshes = Ball();
        var sdf = meshes["ball"];
        foreach (var formula in new[] { "sdf(ball)", "sdf(ball, x, y, z)", "sdf('ball', x, y, z)", "SDF(Ball)" })
            Assert.Equal(sdf.Signed(0.3, -0.2, 0.5), ExpressionCompiler.Compile(formula, meshes)(0.3, -0.2, 0.5));
        Assert.Equal(sdf.Signed(0.1, -0.2, 1.0) - 0.1, ExpressionCompiler.Compile("sdf(ball, x - 0.2, y, 2*z) - 0.1", meshes)(0.3, -0.2, 0.5), 1e-15);
    }

    [Theory]
    [InlineData("sdf(other) < 0", "not loaded")]
    [InlineData("sdf(ball, x) < 0", "needs 1 argument")]
    [InlineData("sdf(1, x, y, z) < 0", "name of a mesh")]
    public void Bad_sdf_calls_are_rejected(string constraints, string message)
    {
        var e = Assert.Throws<FormatException>(() => DomainExpression.Parse(constraints, Ball()));
        Assert.Contains(message, e.Message);
        Assert.Contains("not loaded", Assert.Throws<FormatException>(() => DomainExpression.Parse("sdf(ball) < 0")).Message);
    }

    [Theory]
    [InlineData("sdf(ball) < 0", false)]
    [InlineData("sdf(ball) < 0", true)]
    [InlineData("sdf(ball, x - 0.1, y, z) < 0.1 and z < 0.3", false)]
    public async Task Domains_with_sdf_are_meshed(string constraints, bool quality)
    {
        var meshes = Ball();
        var s = new MeshSettings { CheckEachStage = true, Constraints = constraints, Meshes = meshes, QualityMesh = quality };
        var m = await TetMesher.BuildAsync(s);
        RevealTests.AssertValid(m);
        if (constraints == "sdf(ball) < 0")
        {
            var tri = TriangleMeshes.Sphere(0.7, 4);
            double exact = 0;           // volume enclosed by the triangle mesh
            for (int t = 0; t < tri.TriangleCount; t++)
            {
                var v = tri.Vertices; int a = tri.Triangles[t * 3] * 3, b = tri.Triangles[t * 3 + 1] * 3, c = tri.Triangles[t * 3 + 2] * 3;
                exact += (v[a] * (v[b + 1] * v[c + 2] - v[b + 2] * v[c + 1]) - v[a + 1] * (v[b] * v[c + 2] - v[b + 2] * v[c]) + v[a + 2] * (v[b] * v[c + 1] - v[b + 1] * v[c])) / 6;
            }
            Assert.True(Math.Abs(MeshChecks.Volume(m) / exact - 1) < 0.015, $"{MeshChecks.Volume(m)} vs {exact}");
        }
    }

    [Theory]
    [InlineData("sdf(ball)")]
    [InlineData("sdf(ball, x - 0.1, 2*y, z + 0.3*x) - 0.05")]
    [InlineData("sdf(ball) * sdf(ball, x + 0.2, y, z) + sin(x) * y**2 - pow(z, 3)")]
    [InlineData("min(sdf(ball), z - 0.2) / (1 + x*x) + sqrt(2 + y) - atan2(y, 2 + x) + if(x > 0, exp(x), cosh(x))")]
    public void The_exact_gradient_matches_differences(string formula)
    {
        var leaf = ExpressionCompiler.CompileLeaf(formula, Ball());
        Assert.NotNull(leaf.Gradient);
        const double h = 1e-6;
        int compared = 0;
        foreach (var (x, y, z) in Points(400, 0.9, 5))
        {
            var d = leaf.Gradient!(x, y, z);
            Assert.Equal(leaf.F(x, y, z), d.V, 1e-12);
            double fx = (leaf.F(x + h, y, z) - leaf.F(x - h, y, z)) / (2 * h);
            double fy = (leaf.F(x, y + h, z) - leaf.F(x, y - h, z)) / (2 * h);
            double fz = (leaf.F(x, y, z + h) - leaf.F(x, y, z - h)) / (2 * h);
            // skip points where the nearest triangle feature changes within h (creases, kinks of min): differences fail there
            if (Math.Abs(fx - d.X) + Math.Abs(fy - d.Y) + Math.Abs(fz - d.Z) > 1e-4) continue;
            compared++;
        }
        Assert.True(compared > 380, $"only {compared} of 400 points agree");
    }

    [Fact]
    public void The_sdf_gradient_points_away_from_the_nearest_point_and_has_unit_length()
    {
        var meshes = Ball();
        var leaf = ExpressionCompiler.CompileLeaf("sdf(ball) - 0.1", meshes);
        Assert.True(leaf.IsDistance);
        Assert.False(ExpressionCompiler.CompileLeaf("sdf(ball, 2*x, y, z)", meshes).IsDistance);
        Assert.Null(ExpressionCompiler.CompileLeaf("x*x + y*y - 1").Gradient);   // formulas keep numerical derivatives
        foreach (var (x, y, z) in Points(2000, 1, 6))
        {
            var d = leaf.Gradient!(x, y, z);
            Assert.Equal(1, Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z), 1e-9);
            double r = Math.Sqrt(x * x + y * y + z * z);
            if (r > 0.2) Assert.True((d.X * x + d.Y * y + d.Z * z) / r > 0.98);   // about radial (a polyhedron, not a sphere)
        }
        // on the surface itself: the face normal, not noise
        var m = TriangleMeshes.Sphere(0.7, 4);
        for (int t = 0; t < 50; t++)
        {
            int a = m.Triangles[t * 3], b = m.Triangles[t * 3 + 1], c = m.Triangles[t * 3 + 2];
            double px = (m.Vertices[a * 3] + m.Vertices[b * 3] + m.Vertices[c * 3]) / 3, py = (m.Vertices[a * 3 + 1] + m.Vertices[b * 3 + 1] + m.Vertices[c * 3 + 1]) / 3, pz = (m.Vertices[a * 3 + 2] + m.Vertices[b * 3 + 2] + m.Vertices[c * 3 + 2]) / 3;
            var d = leaf.Gradient!(px, py, pz);
            Assert.True((d.X * px + d.Y * py + d.Z * pz) / Math.Sqrt(px * px + py * py + pz * pz) > 0.99);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Far_vertices_of_a_distance_leaf_are_skipped_without_changing_the_mesh(bool quality)
    {
        var meshes = Ball();
        // the same values, but not recognised as a distance (+ 0*x): every background vertex is evaluated
        var plain = await TetMesher.BuildAsync(new MeshSettings { Constraints = "sdf(ball) + 0*x < 0", Meshes = meshes, QualityMesh = quality, DivisionsX = 24, DivisionsY = 24, DivisionsZ = 24 });
        var skip = await TetMesher.BuildAsync(new MeshSettings { Constraints = "sdf(ball) < 0", Meshes = meshes, QualityMesh = quality, DivisionsX = 24, DivisionsY = 24, DivisionsZ = 24 });
        Assert.Equal(0, plain.Statistics.FarSkipped);
        Assert.True(skip.Statistics.FarSkipped > 1000, $"{skip.Statistics.FarSkipped} skipped");
        Assert.Equal(plain.X, skip.X);
        Assert.Equal(plain.Y, skip.Y);
        Assert.Equal(plain.Z, skip.Z);
        Assert.Equal(plain.Tetrahedra, skip.Tetrahedra);
    }

    [Fact]
    public async Task Reveal_works_on_sdf_domains()
    {
        // a small mesh ball (r 0.04) on a big analytic one, as the UI example: lost without reveal
        var small = TriangleMeshes.Sphere(0.04, 3, 0.62, 0.55, 0.58);
        var meshes = new Dictionary<string, TriangleMeshDistance> { ["bump"] = new TriangleMeshDistance(small.Vertices, small.Triangles) };
        var s = new MeshSettings { CheckEachStage = true, Constraints = "x*x + y*y + z*z < 0.98 or sdf(bump) < 0", Meshes = meshes, RevealSmallFeatures = true, RevealCurvature = true };
        var m = await TetMesher.BuildAsync(s);
        RevealTests.AssertValid(m);
        Assert.True(m.Statistics.RevealSplits > 0);
        Assert.True(m.Statistics.EdgeVertices > 0);       // the curve where the two balls meet
        Assert.True(m.Statistics.FarSkipped > 0);
    }

    [Fact]
    public void Fit_to_cube_centres_and_scales_uniformly()
    {
        var box = TriangleMeshes.Box(5, 2, 1);                 // [-5, 5] × [-2, 2] × [-1, 1]
        var moved = box with { Vertices = box.Vertices.Select((c, i) => c + (i % 3 == 0 ? 10 : i % 3 == 1 ? -3 : 7)).ToArray() };
        var fit = moved.FitToCube();
        var sdf = new TriangleMeshDistance(fit.Vertices, fit.Triangles);
        Assert.Equal((-1, -0.4, -0.2), (Math.Round(sdf.Min.X, 12), Math.Round(sdf.Min.Y, 12), Math.Round(sdf.Min.Z, 12)));
        Assert.Equal((1, 0.4, 0.2), (Math.Round(sdf.Max.X, 12), Math.Round(sdf.Max.Y, 12), Math.Round(sdf.Max.Z, 12)));
        Assert.Equal(box.Triangles, fit.Triangles);
    }

    [Theory]
    [InlineData("sdf(ball)", true)]
    [InlineData("sdf(ball, x - 0.2, y + 0.1, z) - 0.05", true)]
    [InlineData("sdf(ball, cos(0.5)*x - sin(0.5)*y + 0.1, sin(0.5)*x + cos(0.5)*y, z - 0.3)", true)]
    [InlineData("sdf(ball, z, x, y)", true)]
    [InlineData("-sdf(ball, 0.6*x + 0.8*z, y, -0.8*x + 0.6*z)", true)]
    [InlineData("sdf(ball, 2*x, y, z)", false)]
    [InlineData("sdf(ball, 0.707*x - 0.707*y, 0.707*x + 0.707*y, z)", false)]     // rounded: not orthogonal
    [InlineData("sdf(ball, x*y, y, z)", false)]
    [InlineData("sdf(ball, if(x > 0, x, x), y, z)", false)]
    [InlineData("sdf(ball, sin(x), y, z)", false)]
    [InlineData("2*sdf(ball)", false)]
    public void Distance_leaves_are_recognised(string formula, bool distance)
        => Assert.Equal(distance, ExpressionCompiler.CompileLeaf(formula, Ball()).IsDistance);

    [Fact]
    public async Task A_moved_mesh_also_skips_far_vertices()
    {
        var m = await TetMesher.BuildAsync(new MeshSettings { Constraints = "sdf(ball, x - 0.1, y, z) < 0", Meshes = Ball() });
        RevealTests.AssertValid(m);
        Assert.True(m.Statistics.FarSkipped > 0);
    }
}
