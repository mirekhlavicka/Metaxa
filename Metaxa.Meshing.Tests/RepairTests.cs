using Metaxa.Meshing.Sdf;

namespace Metaxa.Meshing.Tests;

/// <summary>Repair of bridges and pinches (<see cref="TetMesher.RepairAsync"/>).</summary>
public class RepairTests(Xunit.Abstractions.ITestOutputHelper output)
{
    // a ball in a cup: between them a slit narrowing to zero at 15°; both walls in one leaf (the factor stops the splitting of min)
    private const string Slit = "1.0*min(sqrt(x*x+y*y+z*z)-0.5, (0.5+0.268*z-sqrt(x*x+y*y))/1.035) + 0.0*x < 0"
        + " and x*x+y*y+z*z < 0.81 and z < 0.4 and z > -0.2";

    private static MeshSettings SlitSettings(int divisions, bool quality) => new()
    {
        CheckEachStage = true, Constraints = Slit, QualityMesh = quality, RevealSmallFeatures = true, RevealCurvature = true,
        DivisionsX = divisions, DivisionsY = divisions, DivisionsZ = divisions,
    };

    [Theory]
    [InlineData(12, false)]
    [InlineData(12, true)]
    [InlineData(16, false)]
    [InlineData(16, true)]
    public async Task A_slit_narrowing_to_zero_is_repaired(int divisions, bool quality)
    {
        var s = SlitSettings(divisions, quality);
        var m = await TetMesher.BuildAsync(s);
        var r = await TetMesher.RepairAsync(m);
        // most bridges are thinner than half their edge, so their centroid is never far outside (the first check saw only 60 to 100)
        Assert.True(r.Before.OutsideTetrahedra > 500, $"{r.Before.OutsideTetrahedra}");
        Assert.Equal(RepairOutcome.Repaired, r.Outcome);
        Assert.True(r.After.IsClean, $"{r.After.Boundary}, outside {r.After.OutsideTetrahedra}");
        Assert.Equal(1, r.After.Boundary.Components);
        Assert.Equal(0, r.After.Boundary.Genus);
        Assert.Equal(0, r.Mesh.Statistics.Inverted);
        Assert.Equal(0, MeshChecks.NonConformingFaces(r.Mesh));
        Assert.Equal(0, MeshChecks.BoundaryMismatches(r.Mesh));
        Assert.Equal(0, MeshChecks.OpenBoundaryEdges(r.Mesh));
        Assert.Equal(0, MeshChecks.UnusedVertices(r.Mesh));
        Assert.Equal(0, MeshChecks.FacesWithWrongSurface(r.Mesh));
        Assert.DoesNotContain(TetMesh.NoSurface, r.Mesh.FaceSurface);
        // a few vertices at the bottom of the slit cannot reach the surface without spoiling tetrahedra: they stay inside, near it
        int off = VerticesOffTheSurface(r.Mesh);
        Assert.True(off <= 6, $"{off} vertices off the surface");
        Assert.True(MeshChecks.MaxSurfaceDistance(r.Mesh, s) < 0.03, $"{MeshChecks.MaxSurfaceDistance(r.Mesh, s)}");
        Assert.True(r.Mesh.Statistics.MinQuality > 0.3, $"{r.Mesh.Statistics.MinQuality}");
        // material where there should be none is at least halved, and little is lost elsewhere. The net volume is no measure:
        // the chords of the convex surfaces lose volume and the bridges hide a part of it
        var (volume, extra) = VolumeAndExtra(m);
        var (volumeAfter, extraAfter) = VolumeAndExtra(r.Mesh);
        double lost = volume - extra - (volumeAfter - extraAfter);
        output.WriteLine($"{off} vertices off the surface, extra volume {extra:E2} -> {extraAfter:E2}, lost {lost:E2}, "
            + $"quality {m.Statistics.MinQuality:F3} -> {r.Mesh.Statistics.MinQuality:F3}");
        Assert.True(extraAfter < 0.5 * extra, $"{extra:E2} -> {extraAfter:E2}");
        Assert.True(lost < 0.5 * (extra - extraAfter), $"lost {lost:E2}");
        Assert.Equal(m.Statistics.AdaptRounds, r.Mesh.Statistics.AdaptRounds);
    }

    /// <summary>The volume of the mesh and the part of it outside the slit domain (120 points in every tetrahedron at the boundary).</summary>
    private static (double Volume, double Extra) VolumeAndExtra(TetMesh m)
    {
        static bool Outside(double x, double y, double z)
        {
            double rho = Math.Sqrt(x * x + y * y), r = Math.Sqrt(rho * rho + z * z);
            return !((r < 0.5 || rho > 0.5 + 0.268 * z) && r < 0.9 && z < 0.4 && z > -0.2);
        }

        const int n = 8;
        double volume = 0, extra = 0;
        for (int t = 0; t < m.TetrahedronCount; t++)
        {
            var v = m.Tetrahedra.AsSpan(4 * t, 4);
            var (a, b, c, d) = (P(v[0]), P(v[1]), P(v[2]), P(v[3]));
            double size = Math.Abs(Dot(b - a, Cross(c - a, d - a))) / 6;
            volume += size;
            if ((m.VertexFlags[v[0]] | m.VertexFlags[v[1]] | m.VertexFlags[v[2]] | m.VertexFlags[v[3]]) == 0) continue;
            int points = 0, outside = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; i + j < n; j++)
                    for (int k = 0; i + j + k < n; k++)
                    {
                        double p = (i + 0.25) / n, q = (j + 0.25) / n, s = (k + 0.25) / n, u = 1 - p - q - s;
                        points++;
                        if (Outside(p * a.X + q * b.X + s * c.X + u * d.X, p * a.Y + q * b.Y + s * c.Y + u * d.Y,
                            p * a.Z + q * b.Z + s * c.Z + u * d.Z)) outside++;
                    }
            extra += size * outside / points;
        }
        return (volume, extra);

        Vec P(int i) => new(m.X[i], m.Y[i], m.Z[i]);
        static double Dot(Vec a, Vec b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        static Vec Cross(Vec a, Vec b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    }

    private readonly record struct Vec(double X, double Y, double Z)
    {
        public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    }

    private static int VerticesOffTheSurface(TetMesh m)
    {
        var domain = DomainExpression.Parse(m.Settings.Constraints, m.Settings.Meshes);
        int count = 0;
        for (int v = 0; v < m.VertexCount; v++)
            for (ulong rest = m.VertexFlags[v]; rest != 0; rest &= rest - 1)
            {
                int k = System.Numerics.BitOperations.TrailingZeroCount(rest);
                if (k < TetMesh.BoxXMin && Math.Abs(domain.EvaluateLeaf(k, m.X[v], m.Y[v], m.Z[v])) > 1e-9) { count++; break; }
            }
        return count;
    }

    [Theory]
    [MemberData(nameof(MeshTests.CasesAndModes), MemberType = typeof(MeshTests))]
    public async Task Clean_meshes_are_returned_as_they_are(string name, bool quality)
    {
        var c = MeshTests.Cases.Single(k => k.Name == name);
        var m = await TetMesher.BuildAsync(MeshTests.Settings(c, quality));
        var r = await TetMesher.RepairAsync(m);
        Assert.Equal(RepairOutcome.NothingToDo, r.Outcome);
        Assert.Same(m, r.Mesh);
    }

    [Fact]
    public async Task Repair_is_deterministic_and_leaves_the_given_mesh_alone()
    {
        var m = await TetMesher.BuildAsync(SlitSettings(12, false));
        var (x, tets) = ((double[])m.X.Clone(), (int[])m.Tetrahedra.Clone());
        var a = await TetMesher.RepairAsync(m);
        var b = await TetMesher.RepairAsync(m);
        Assert.Equal(a.Mesh.X, b.Mesh.X);
        Assert.Equal(a.Mesh.Tetrahedra, b.Mesh.Tetrahedra);
        Assert.Equal(x, m.X);
        Assert.Equal(tets, m.Tetrahedra);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TetMesher.RepairAsync(m, null, new CancellationToken(true)));
    }

    [Fact]
    public async Task An_invalid_solid_is_never_made_worse()
    {
        // two overlapping balls in one triangle mesh, without the winding number: the sign jumps inside the material
        var (p, q) = (TriangleMeshes.Sphere(0.5, 4, -0.25), TriangleMeshes.Sphere(0.5, 4, 0.25));
        double[] v = [.. p.Vertices, .. q.Vertices];
        int[] t = [.. p.Triangles, .. q.Triangles.Select(i => i + p.VertexCount)];
        var s = new MeshSettings
        {
            CheckEachStage = true, Constraints = "sdf(two) < 0", RevealSmallFeatures = true, RevealCurvature = true,
            Meshes = new Dictionary<string, TriangleMeshDistance> { ["two"] = new(v, t) }, DivisionsX = 12, DivisionsY = 12, DivisionsZ = 12,
        };
        var m = await TetMesher.BuildAsync(s);
        var r = await TetMesher.RepairAsync(m);
        Assert.False(r.Before.IsClean);
        if (r.Outcome == RepairOutcome.Refused) Assert.Same(m, r.Mesh);
        Assert.True(r.Mesh.Statistics.MinQuality >= 0.5 * m.Statistics.MinQuality);
        Assert.Equal(0, r.Mesh.Statistics.Inverted);
        Assert.True(r.After.OutsideTetrahedra <= r.Before.OutsideTetrahedra);
    }
}
