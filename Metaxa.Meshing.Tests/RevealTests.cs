namespace Metaxa.Meshing.Tests;

/// <summary>
/// Revealing small features (<see cref="MeshSettings.RevealSmallFeatures"/>): features smaller than a background cell
/// must appear in the mesh, the mesh must be as valid as any other, and domains without such features must not change.
/// </summary>
public class RevealTests
{
    // a ball of radius 0.04 (a cell is 0.125) with no background vertex inside, beside a big ball
    private const string HiddenBall = "x*x+y*y+z*z < 0.3 or (x-0.62)**2+(y-0.55)**2+(z-0.58)**2 < 0.0016";
    private static readonly double SmallBallVolume = 4.0 / 3 * Math.PI * 0.000064;

    private static MeshSettings Settings(string constraints, int divisions, bool reveal, bool quality = false, bool curvature = false) => new()
    {
        CheckEachStage = true,
        DivisionsX = divisions, DivisionsY = divisions, DivisionsZ = divisions,
        Constraints = constraints,
        QualityMesh = quality,
        RevealSmallFeatures = reveal,
        RevealCurvature = curvature,
    };

    private static Task<TetMesh> Build(string constraints, int divisions, bool reveal, bool quality = false, bool curvature = false)
        => TetMesher.BuildAsync(Settings(constraints, divisions, reveal, quality, curvature), null, CancellationToken.None);

    internal static void AssertValid(TetMesh m)
    {
        var st = m.Statistics;
        Assert.Equal(0, st.Inverted);
        Assert.Equal(0, MeshChecks.NonConformingFaces(m));
        Assert.Equal(0, MeshChecks.BoundaryMismatches(m));
        Assert.Equal(0, MeshChecks.OpenBoundaryEdges(m));
        Assert.Equal(0, MeshChecks.UnusedVertices(m));
        Assert.Equal(0, MeshChecks.FacesWithWrongSurface(m));
        Assert.DoesNotContain(TetMesh.NoSurface, m.FaceSurface);
        double volume = MeshChecks.Volume(m);
        Assert.Equal(volume, MeshChecks.VolumeFromBoundary(m), volume * 1e-9);
        Assert.True(MeshChecks.MaxSurfaceDistance(m, m.Settings) < 1e-9);
        Assert.True(st.MinQuality > 0.4, $"min quality {st.MinQuality:F3}");
        Assert.Equal(0, st.DihedralBelow10);
        Assert.Equal(0, st.DihedralAbove165);
    }

    /// <summary>Volume of the tetrahedra with their centroid within <paramref name="r"/> of the point.</summary>
    private static double VolumeNear(TetMesh m, double x, double y, double z, double r)
    {
        double sum = 0;
        var t = m.Tetrahedra;
        for (int i = 0; i < m.TetrahedronCount; i++)
        {
            int a = t[i * 4], b = t[i * 4 + 1], c = t[i * 4 + 2], d = t[i * 4 + 3];
            double cx = (m.X[a] + m.X[b] + m.X[c] + m.X[d]) / 4 - x;
            double cy = (m.Y[a] + m.Y[b] + m.Y[c] + m.Y[d]) / 4 - y;
            double cz = (m.Z[a] + m.Z[b] + m.Z[c] + m.Z[d]) / 4 - z;
            if (cx * cx + cy * cy + cz * cz < r * r)
                sum += Geometry.Volume6(m.X[a], m.Y[a], m.Z[a], m.X[b], m.Y[b], m.Z[b], m.X[c], m.Y[c], m.Z[c], m.X[d], m.Y[d], m.Z[d]) / 6;
        }
        return sum;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_ball_smaller_than_a_cell_appears(bool quality)
    {
        var without = await Build(HiddenBall, 16, reveal: false, quality);
        Assert.Equal(0, VolumeNear(without, 0.62, 0.55, 0.58, 0.08));

        var m = await Build(HiddenBall, 16, reveal: true, quality);
        AssertValid(m);
        Assert.True(m.Statistics.RevealConfirmed > 0);
        Assert.True(m.Statistics.RevealSplits > 0);
        double small = VolumeNear(m, 0.62, 0.55, 0.58, 0.08);
        Assert.True(small > 0.6 * SmallBallVolume && small < 1.2 * SmallBallVolume, $"small ball volume {small:E3} of {SmallBallVolume:E3}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_small_ball_on_a_big_one_appears_with_its_curve(bool curvature)
    {
        // the small ball (r = 0.04) sticks out of the big one (r = 0.99) by 0.06: 2.33e-4 of it lies outside
        const string bump = "x*x+y*y+z*z < 0.98 or (x-0.62)**2+(y-0.55)**2+(z-0.58)**2 < 0.0016";
        const double outside = 2.3318e-4;
        var without = await Build(bump, 16, reveal: false);
        Assert.Equal(0, without.Statistics.EdgeVertices);

        var m = await Build(bump, 16, reveal: true, curvature: curvature);
        AssertValid(m);
        Assert.True(m.Statistics.EdgeVertices > 0, "no intersection curve");
        double added = MeshChecks.Volume(m) - MeshChecks.Volume(without);
        Assert.True(added > 0.8 * outside && added < 1.6 * outside, $"added volume {added:E3}, bump {outside:E3}");
    }

    [Fact]
    public async Task Balls_that_miss_every_vertex_are_meshed()
    {
        const string balls = "(x-0.33)**2+(y-0.21)**2+(z-0.17)**2 < 0.0025 or (x+0.41)**2+(y-0.37)**2+(z+0.29)**2 < 0.0016";
        double exact = 4.0 / 3 * Math.PI * (0.000125 + 0.000064);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Build(balls, 16, reveal: false));

        var m = await Build(balls, 16, reveal: true);
        AssertValid(m);
        Assert.True(MeshChecks.Volume(m) > 0.5 * exact, $"volume {MeshChecks.Volume(m):E3} of {exact:E3}");
    }

    [Theory]
    [InlineData("(z-0.03)**2 < 0.000625 and abs(x) < 0.7 and abs(y) < 0.7", 1.4 * 1.4 * 0.05, 1e-6)]    // plate 0.05 thick
    [InlineData("(x-0.03)**2+(y-0.02)**2 < 0.0009 and abs(z) < 0.7", Math.PI * 0.0009 * 1.4, 0.2)]        // rod of radius 0.03
    public async Task Thin_parts_are_meshed(string constraints, double exact, double tolerance)
    {
        var m = await Build(constraints, 16, reveal: true);
        AssertValid(m);
        double volume = MeshChecks.Volume(m);
        Assert.True(Math.Abs(volume - exact) <= tolerance * exact, $"volume {volume:E4}, exact {exact:E4}");
    }

    [Theory]
    [InlineData("sphere")]
    [InlineData("torus")]
    [InlineData("gyroid")]
    [InlineData("union of two spheres")]
    [InlineData("cone")]
    [InlineData("thin shell")]
    [InlineData("plate with a small hole")]
    public async Task Domains_without_hidden_features_do_not_change(string name)
    {
        var c = MeshTests.Cases.Single(k => k.Name == name);
        MeshSettings With(bool reveal) => new()
        {
            CheckEachStage = true,
            XMin = c.XMin, XMax = c.XMax,
            DivisionsX = c.Divisions, DivisionsY = c.Divisions, DivisionsZ = c.Divisions,
            Constraints = c.Constraints,
            RevealSmallFeatures = reveal,
        };
        var off = await TetMesher.BuildAsync(With(false), null, CancellationToken.None);
        var on = await TetMesher.BuildAsync(With(true), null, CancellationToken.None);
        Assert.Equal(0, on.Statistics.RevealSplits);
        Assert.Equal(off.X, on.X);
        Assert.Equal(off.Tetrahedra, on.Tetrahedra);
    }

    [Theory]
    [InlineData("half thin ring", false, 0.02)]
    [InlineData("half thin ring", true, 0.02)]
    [InlineData("plate with a small hole", false, 0.001)]
    public async Task The_curvature_criterion_resolves_strongly_curved_surfaces(string name, bool quality, double tolerance)
    {
        var c = MeshTests.Cases.Single(k => k.Name == name);
        MeshSettings With(bool curvature) => new()
        {
            CheckEachStage = true,
            XMin = c.XMin, XMax = c.XMax,
            DivisionsX = c.Divisions, DivisionsY = c.Divisions, DivisionsZ = c.Divisions,
            Constraints = c.Constraints,
            QualityMesh = quality,
            RevealSmallFeatures = curvature,
            RevealCurvature = curvature,
        };
        var plain = await TetMesher.BuildAsync(With(false), null, CancellationToken.None);
        var m = await TetMesher.BuildAsync(With(true), null, CancellationToken.None);
        AssertValid(m);
        Assert.True(m.Statistics.RevealBent > 0);
        double before = Math.Abs(MeshChecks.Volume(plain) - c.Exact) / c.Exact, after = Math.Abs(MeshChecks.Volume(m) - c.Exact) / c.Exact;
        Assert.True(after < tolerance && after < before, $"volume error {before:E2} -> {after:E2}");
    }

    [Theory]
    [InlineData("sphere")]
    [InlineData("gyroid")]
    [InlineData("union of two spheres")]
    [InlineData("thin shell")]
    public async Task The_curvature_criterion_leaves_resolved_surfaces_alone(string name)
    {
        var c = MeshTests.Cases.Single(k => k.Name == name);
        var m = await TetMesher.BuildAsync(new MeshSettings
        {
            CheckEachStage = true,
            XMin = c.XMin, XMax = c.XMax,
            DivisionsX = c.Divisions, DivisionsY = c.Divisions, DivisionsZ = c.Divisions,
            Constraints = c.Constraints,
            RevealSmallFeatures = true,
            RevealCurvature = true,
        }, null, CancellationToken.None);
        Assert.Equal(0, m.Statistics.RevealSplits);
    }

    [Fact]
    public async Task A_flat_plate_with_a_quadratic_leaf_is_not_refined_for_curvature()
    {
        // (z − c)² < t² bends along every edge, but its surfaces are planes: only the thin-part refinement may split
        const string plate = "(z-0.03)**2 < 0.000625 and abs(x) < 0.7 and abs(y) < 0.7";
        var without = await Build(plate, 16, reveal: true);
        var with = await Build(plate, 16, reveal: true, curvature: true);
        AssertValid(with);
        Assert.True(with.VertexCount < 1.5 * without.VertexCount, $"vertices {without.VertexCount} -> {with.VertexCount}");
        Assert.Equal(1.4 * 1.4 * 0.05, MeshChecks.Volume(with), 1e-9);
    }

    [Fact]
    public async Task Revealing_is_deterministic()
    {
        var a = await Build(HiddenBall, 16, reveal: true);
        var b = await Build(HiddenBall, 16, reveal: true);
        Assert.Equal(a.X, b.X);
        Assert.Equal(a.Tetrahedra, b.Tetrahedra);
    }

    [Fact]
    public void Halvings_are_validated()
    {
        Assert.Throws<ArgumentException>(() => (Settings(HiddenBall, 16, true) with { RevealHalvings = 0 }).Validate());
        Assert.Throws<ArgumentException>(() => (Settings(HiddenBall, 16, true) with { RevealHalvings = 5 }).Validate());
    }
}
