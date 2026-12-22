using System.Globalization;

namespace Metaxa.Meshing.Tests;

/// <summary>
/// Curvature refinement (<see cref="TetMesher.RefineAsync"/>) of finished meshes: the refined mesh must be as valid as a
/// built one, follow the surfaces within the tolerance, and be at least as accurate in volume.
/// </summary>
public class RefineTests
{
    private static readonly RefineSettings Refine = new() { Tolerance = 0.015, Rounds = 3 };

    private static MeshSettings Settings(MeshTests.Case c, bool quality) => new()
    {
        CheckEachStage = true,
        XMin = c.XMin, XMax = c.XMax,
        DivisionsX = c.Divisions, DivisionsY = c.Divisions, DivisionsZ = c.Divisions,
        Constraints = c.Constraints,
        QualityMesh = quality,
    };

    private static Task<TetMesh> Build(string name, bool quality = false)
        => TetMesher.BuildAsync(Settings(MeshTests.Cases.Single(k => k.Name == name), quality), null, CancellationToken.None);

    [Theory]
    [InlineData("torus", false)]
    [InlineData("torus", true)]
    [InlineData("cylinder", false)]
    [InlineData("union of two spheres", false)]
    [InlineData("union of two spheres", true)]
    [InlineData("cone", false)]
    [InlineData("thin shell", false)]               // already within the tolerance: nothing to split
    [InlineData("undefined region", false)]
    [InlineData("anisotropic cells", true)]
    [InlineData("plate with a small hole", false)]
    [InlineData("plate with a small hole", true)]
    [InlineData("cube with crossing holes", false)]
    [InlineData("pipe with a side hole", true)]
    [InlineData("half thin ring", false)]
    [InlineData("ring cut by a sphere", true)]
    [InlineData("ellipsoid with a slanted bore", false)]
    [InlineData("cylinder with a wavy top", true)]
    [InlineData("ball with a wavy cut and a ball on top", true)]
    public async Task Refined_mesh_is_valid_and_follows_the_surfaces(string name, bool quality)
    {
        var c = MeshTests.Cases.Single(k => k.Name == name);
        var before = await Build(name, quality);
        var deviationBefore = await TetMesher.MeasureDeviationAsync(before, Refine);
        var m = await TetMesher.RefineAsync(before, Refine);
        var st = m.Statistics;

        // validity, as for a built mesh
        Assert.Equal(0, st.Inverted);
        Assert.Equal(0, MeshChecks.NonConformingFaces(m));
        Assert.Equal(0, MeshChecks.BoundaryMismatches(m));
        Assert.Equal(0, MeshChecks.OpenBoundaryEdges(m));
        Assert.Equal(0, MeshChecks.UnusedVertices(m));
        Assert.Equal(0, MeshChecks.FacesWithWrongSurface(m));
        if (!c.HasNaNRegion) Assert.DoesNotContain(TetMesh.NoSurface, m.FaceSurface);
        double volume = MeshChecks.Volume(m);
        Assert.Equal(volume, MeshChecks.VolumeFromBoundary(m), volume * 1e-9);
        Assert.True(MeshChecks.MaxSurfaceDistance(m, m.Settings) < 1e-9, $"max surface distance {MeshChecks.MaxSurfaceDistance(m, m.Settings):E1}");

        // it refined, and the boundary now follows the surfaces (edges at the smallest length are not counted)
        if (deviationBefore.EdgesAboveTolerance > 0) Assert.True(st.RefineSplits > 0);   // collapses may remove vertices too
        var after = await TetMesher.MeasureDeviationAsync(m, Refine);
        Assert.True(after.EdgesAboveTolerance <= 0.01 * after.EdgesMeasured,
            $"{after.EdgesAboveTolerance} of {after.EdgesMeasured} edges above the tolerance (before {deviationBefore.EdgesAboveTolerance})");
        Assert.NotNull(st.MaxSurfaceDeviation);

        // the volume is at least as accurate
        if (!double.IsNaN(c.Exact))
        {
            double errorBefore = Math.Abs(MeshChecks.Volume(before) - c.Exact), errorAfter = Math.Abs(volume - c.Exact);
            Assert.True(errorAfter <= errorBefore * 1.05 + 1e-12, $"volume error {errorBefore:E2} before, {errorAfter:E2} after");
        }

        // quality floors (bisection costs a little; see the numbers before loosening)
        Assert.True(st.MinQuality > 0.35, $"min quality {st.MinQuality:F3}");
        Assert.Equal(0, st.DihedralBelow10);
        Assert.Equal(0, st.DihedralAbove165);
    }

    /// <summary>
    /// The UI example "Sixteen rings around a circle": neighbouring rings meet in curves that bend with a radius of about
    /// half a cell. Curve edges there have midpoints 0.35–0.4 L off the curve, and before the rescue rule the refinement
    /// dropped the worst tetrahedron from 0.52 to 0.11 (dihedral angle 1.8°).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refinement_keeps_the_quality_where_curves_bend_tighter_than_a_cell(bool quality)
    {
        var rings = Enumerable.Range(0, 16).Select(i =>
        {
            string c = Math.Cos(i * Math.PI / 8).ToString("R", CultureInfo.InvariantCulture);
            string s = Math.Sin(i * Math.PI / 8).ToString("R", CultureInfo.InvariantCulture);
            return $"(sqrt(({c}*x + {s}*y - 0.7)**2 + z*z) - 0.4)**2 + (-{s}*x + {c}*y)**2 < 0.04";
        });
        var m = await TetMesher.BuildAsync(new MeshSettings
        {
            CheckEachStage = true,
            XMin = -1.4, XMax = 1.4, YMin = -1.4, YMax = 1.4, ZMin = -1, ZMax = 1,
            DivisionsX = 43, DivisionsY = 43, DivisionsZ = 31,
            Constraints = string.Join(" or ", rings),
            QualityMesh = quality,
        });
        var r = await TetMesher.RefineAsync(m, new RefineSettings());
        var st = r.Statistics;
        Assert.Equal(0, st.Inverted);
        Assert.Equal(0, MeshChecks.NonConformingFaces(r));
        Assert.Equal(0, MeshChecks.OpenBoundaryEdges(r));
        Assert.Equal(0, MeshChecks.FacesWithWrongSurface(r));
        Assert.True(MeshChecks.MaxSurfaceDistance(r, r.Settings) < 1e-9);
        Assert.True(st.MinQuality > 0.7 * m.Statistics.MinQuality, $"min quality {m.Statistics.MinQuality:F3} -> {st.MinQuality:F3}");
        Assert.Equal(0, st.DihedralBelow10);
        var after = await TetMesher.MeasureDeviationAsync(r, new RefineSettings());
        Assert.True(after.EdgesAboveTolerance <= 0.01 * after.EdgesMeasured, $"{after.EdgesAboveTolerance} of {after.EdgesMeasured} edges above the tolerance");
    }

    [Fact]
    public async Task The_projector_gives_the_surface_normals()
    {
        var m = await Build("sphere cut by two planes");                 // x*x+y*y+z*z < 0.81 and z < 0.3 and x < 0.4, box ±1
        var p = new TetMesher.Projector(m);
        int checkedVertices = 0;
        for (int v = 0; v < m.VertexCount; v++)
        {
            ulong f = m.VertexFlags[v];
            if (f == 0) continue;
            for (int s = 0; s < 64; s++)
            {
                if ((f & (1UL << s)) == 0) continue;
                Assert.True(p.Gradient(s, m.X[v], m.Y[v], m.Z[v], out double gx, out double gy, out double gz));
                double len = Math.Sqrt(gx * gx + gy * gy + gz * gz);
                var (ex, ey, ez) = s switch
                {
                    0 => (m.X[v], m.Y[v], m.Z[v]),                       // the sphere: radial
                    1 => (0.0, 0.0, 1.0),                                // z < 0.3
                    2 => (1.0, 0.0, 0.0),                                // x < 0.4
                    _ => throw new InvalidOperationException($"surface {s}"),
                };
                double elen = Math.Sqrt(ex * ex + ey * ey + ez * ez);
                double cos = (gx * ex + gy * ey + gz * ez) / (len * elen);
                Assert.True(Math.Abs(Math.Abs(cos) - 1) < 1e-6, $"vertex {v}, surface {s}: cos {cos}");
                checkedVertices++;
            }
        }
        Assert.True(checkedVertices > 500, $"{checkedVertices} checked");
    }

    [Fact]
    public async Task Accurate_mesh_is_left_as_it_is()
    {
        var m = await Build("cube from max and abs");          // planes only: nothing to refine
        var r = await TetMesher.RefineAsync(m, new RefineSettings());
        Assert.Equal(m.VertexCount, r.VertexCount);
        Assert.Equal(0, r.Statistics.RefineSplits);
    }

    [Fact]
    public async Task Refinement_is_deterministic()
    {
        var m = await Build("torus");
        var a = await TetMesher.RefineAsync(m, Refine);
        var b = await TetMesher.RefineAsync(m, Refine);
        Assert.Equal(a.X, b.X);
        Assert.Equal(a.Tetrahedra, b.Tetrahedra);
    }

    [Fact]
    public async Task Refinement_reduces_the_volume_error_of_a_coarse_torus()
    {
        var c = MeshTests.Cases.Single(k => k.Name == "torus");
        var coarse = await TetMesher.BuildAsync(Settings(c, false) with { DivisionsX = 14, DivisionsY = 14, DivisionsZ = 14 });
        var refined = await TetMesher.RefineAsync(coarse, new RefineSettings { Tolerance = 0.01, Rounds = 3 });
        double before = Math.Abs(MeshChecks.Volume(coarse) - c.Exact) / c.Exact;
        double after = Math.Abs(MeshChecks.Volume(refined) - c.Exact) / c.Exact;
        Assert.True(after < 0.5 * before, $"relative volume error {before:E2} before, {after:E2} after");
    }

    [Theory]
    [InlineData(0, 2, 0.25)]
    [InlineData(0.6, 2, 0.25)]
    [InlineData(0.03, 0, 0.25)]
    [InlineData(0.03, 2, 0)]
    public async Task Bad_refine_settings_are_rejected(double tolerance, int rounds, double minEdge)
    {
        var m = await Build("sphere");
        await Assert.ThrowsAsync<ArgumentException>(() => TetMesher.RefineAsync(m,
            new RefineSettings { Tolerance = tolerance, Rounds = rounds, MinEdgeFraction = minEdge }));
    }
}
