using Xunit.Abstractions;

namespace Metaxa.Meshing.Tests;

/// <summary>
/// Adaptation to a function (<see cref="TetMesher.AdaptAsync"/>): the adapted mesh must be as valid as a built one, keep
/// new boundary vertices on the exact surfaces, and approximate the function better.
/// </summary>
public class AdaptTests(ITestOutputHelper output)
{
    private const string Front = "tanh(20*(x*x + y*y + z*z - 0.3))";            // a steep spherical front
    private const string Peak = "exp(-40*((x - 0.3)**2 + (y - 0.2)**2 + z*z))";  // a narrow peak
    private const string Saddle = "x*x - y*y";                                   // the centroid test misses it
    private const string Plane = "tanh(15*x)";                                   // a front crossing the boundary

    private static Task<TetMesh> Build(string name, bool quality = false)
    {
        var c = MeshTests.Cases.Single(k => k.Name == name);
        return TetMesher.BuildAsync(new MeshSettings
        {
            XMin = c.XMin, XMax = c.XMax,
            DivisionsX = c.Divisions, DivisionsY = c.Divisions, DivisionsZ = c.Divisions,
            Constraints = c.Constraints,
            QualityMesh = quality,
        });
    }

    private static void AssertValid(TetMesh m, bool nanRegion = false, bool onSurfaces = true)
    {
        Assert.Equal(0, m.Statistics.Inverted);
        Assert.Equal(0, MeshChecks.NonConformingFaces(m));
        Assert.Equal(0, MeshChecks.BoundaryMismatches(m));
        Assert.Equal(0, MeshChecks.OpenBoundaryEdges(m));
        Assert.Equal(0, MeshChecks.UnusedVertices(m));
        if (!nanRegion) Assert.DoesNotContain(TetMesh.NoSurface, m.FaceSurface);
        double volume = MeshChecks.Volume(m);
        Assert.Equal(volume, MeshChecks.VolumeFromBoundary(m), volume * 1e-9);
        if (onSurfaces)
        {
            Assert.Equal(0, MeshChecks.FacesWithWrongSurface(m));
            Assert.True(MeshChecks.MaxSurfaceDistance(m, m.Settings) < 1e-9, $"max surface distance {MeshChecks.MaxSurfaceDistance(m, m.Settings):E1}");
        }
    }

    [Theory]
    [InlineData("sphere", Front, false, false)]
    [InlineData("sphere", Front, true, true)]
    [InlineData("torus", Peak, false, false)]
    [InlineData("cylinder", Peak, false, true)]
    [InlineData("union of two spheres", Front, true, false)]
    [InlineData("cube with crossing holes", Saddle, true, false)]
    [InlineData("undefined region", Peak, false, false)]
    public async Task Adapted_mesh_is_valid_and_approximates_better(string name, string g, bool midpoints, bool quality)
    {
        var c = MeshTests.Cases.Single(k => k.Name == name);
        var adapt = new AdaptSettings { Function = g, Tolerance = g == Saddle ? 0.003 : 0.02, Midpoints = midpoints, Rounds = 5 };
        var before = await Build(name, quality);
        var r0 = await TetMesher.MeasureAdaptationAsync(before, adapt);
        var m = await TetMesher.AdaptAsync(before, adapt);
        var r1 = await TetMesher.MeasureAdaptationAsync(m, adapt);
        var st = m.Statistics;
        output.WriteLine($"{name}, {g}: vertices {before.VertexCount} -> {m.VertexCount}, splits {st.AdaptSplits} in {st.AdaptRounds} rounds, "
            + $"error {r0.MaxError:F4} -> {r1.MaxError:F4}, marked {r0.Marked} -> {r1.Marked}, worst tet {st.MinQuality:F2}, {st.AdaptMilliseconds:F0} ms");

        AssertValid(m, c.HasNaNRegion);
        Assert.True(st.AdaptSplits > 0);
        Assert.Equal(0, st.RefineSplits);
        Assert.True(r1.MaxError < 0.5 * r0.MaxError, $"error {r0.MaxError} -> {r1.MaxError}");
        Assert.True(st.MinQuality > 0.25, $"worst tetrahedron {st.MinQuality}");
        if (!double.IsNaN(c.Exact)) Assert.True(Math.Abs(MeshChecks.Volume(m) - c.Exact) <= Math.Abs(MeshChecks.Volume(before) - c.Exact) * 1.05 + 1e-12);
    }

    [Fact]
    public async Task Midpoints_find_the_saddle()
    {
        var before = await Build("cube with crossing holes");
        var centre = await TetMesher.MeasureAdaptationAsync(before, new AdaptSettings { Function = Saddle, Tolerance = 0.003 });
        var both = await TetMesher.MeasureAdaptationAsync(before, new AdaptSettings { Function = Saddle, Tolerance = 0.003, Midpoints = true });
        output.WriteLine($"centroid {centre.MaxError:F4} ({centre.Marked}), with midpoints {both.MaxError:F4} ({both.Marked})");
        // the errors per tetrahedron (for colouring): relative to the range, the largest is MaxError
        Assert.Equal(before.TetrahedronCount, both.Errors!.Length);
        Assert.Equal(both.MaxError, both.Errors.Where(e => !double.IsNaN(e)).Max(), 12);
        Assert.Equal(both.Undefined, both.Errors.Count(double.IsNaN));
        Assert.True(both.Errors.Count(e => e > 0.003) >= both.Marked);
        Assert.True(both.MaxError > 2 * centre.MaxError);
        Assert.True(both.Marked > centre.Marked);
    }

    [Fact]
    public async Task Without_projection_new_boundary_vertices_stay_on_the_facets()
    {
        var before = await Build("sphere");
        var adapt = new AdaptSettings { Function = Plane, Tolerance = 0.02, Rounds = 4, ProjectBoundary = false };
        var exact = await TetMesher.AdaptAsync(before, adapt with { ProjectBoundary = true });
        var flat = await TetMesher.AdaptAsync(before, adapt);
        AssertValid(flat, onSurfaces: false);
        double sphere = 4.0 / 3 * Math.PI * 0.729;
        double errExact = Math.Abs(MeshChecks.Volume(exact) - sphere), errFlat = Math.Abs(MeshChecks.Volume(flat) - sphere);
        output.WriteLine($"volume error: projected {errExact:E2}, at midpoints {errFlat:E2}; surface distance {MeshChecks.MaxSurfaceDistance(flat, flat.Settings):E2}");
        Assert.True(MeshChecks.MaxSurfaceDistance(flat, flat.Settings) > 1e-4);
        Assert.True(errExact < errFlat);
    }

    [Fact]
    public async Task Limits_and_trivial_functions()
    {
        var before = await Build("sphere");
        var constant = await TetMesher.AdaptAsync(before, new AdaptSettings { Function = "3" });
        Assert.Equal(0, constant.Statistics.AdaptSplits);
        Assert.Equal(before.X, constant.X);
        var linear = await TetMesher.AdaptAsync(before, new AdaptSettings { Function = "2*x - y + 0.5*z" });
        Assert.Equal(0, linear.Statistics.AdaptSplits);

        var capped = await TetMesher.AdaptAsync(before, new AdaptSettings { Function = Front, Tolerance = 0.001, MaxVertices = before.VertexCount + 500 });
        Assert.InRange(capped.VertexCount, before.VertexCount + 1, before.VertexCount + 500);

        var one = await TetMesher.AdaptAsync(before, new AdaptSettings { Function = Front, Rounds = 1 });
        Assert.Equal(1, one.Statistics.AdaptRounds);
        var coarse = await TetMesher.AdaptAsync(before, new AdaptSettings { Function = Front, Tolerance = 0.001, MinEdgeFraction = 1 });
        var fine = await TetMesher.AdaptAsync(before, new AdaptSettings { Function = Front, Tolerance = 0.001, MinEdgeFraction = 0.25 });
        Assert.True(coarse.VertexCount < fine.VertexCount);
    }

    [Fact]
    public async Task Adaptation_is_deterministic()
    {
        var before = await Build("torus");
        var adapt = new AdaptSettings { Function = Peak, Midpoints = true };
        var a = await TetMesher.AdaptAsync(before, adapt);
        var b = await TetMesher.AdaptAsync(before, adapt);
        Assert.Equal(a.X, b.X);
        Assert.Equal(a.Tetrahedra, b.Tetrahedra);
    }

    [Fact]
    public async Task Bad_functions_and_settings_are_rejected()
    {
        var m = await Build("sphere");
        await Assert.ThrowsAsync<ArgumentException>(() => TetMesher.AdaptAsync(m, new AdaptSettings { Function = "" }));
        await Assert.ThrowsAsync<ArgumentException>(() => TetMesher.AdaptAsync(m, new AdaptSettings { Function = "x +* y" }));
        await Assert.ThrowsAsync<ArgumentException>(() => TetMesher.MeasureAdaptationAsync(m, new AdaptSettings { Function = "x", Tolerance = 0 }));
        await Assert.ThrowsAsync<ArgumentException>(() => TetMesher.AdaptAsync(m, new AdaptSettings { Function = "x", Rounds = 0 }));
        Assert.Throws<ArgumentException>(() => TetMesher.EvaluateFunction(m, "foo(x)"));
        var v = TetMesher.EvaluateFunction(m, "x + 2*y");
        Assert.Equal(m.X[5] + 2 * m.Y[5], v[5], 12);
    }
}
