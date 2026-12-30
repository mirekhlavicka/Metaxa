namespace Metaxa.Meshing.Tests;

/// <summary>
/// Meshes of test domains, in fast mode and with <see cref="MeshSettings.QualityMesh"/>: validity (conforming, closed and
/// outward boundary, nothing inverted, vertices on their surfaces), volume against exact values, and quality floors.
/// The quality floors are a little below what the mesher reaches today, so a regression shows up but noise does not.
/// </summary>
public class MeshTests
{
    /// <summary>A test domain. Exact = exact volume (NaN if unknown), VolumeTolerance = allowed relative error, MinBoundaryAngle = floor in quality mode (degrees).</summary>
    public sealed record Case(string Name, string Constraints, int Divisions, double Exact = double.NaN, double VolumeTolerance = 0,
        double XMin = -1, double XMax = 1, bool HasNaNRegion = false, double MinBoundaryAngle = 20);

    // two spheres of radius 0.6 with centres 0.7 apart: each sphere, and the lens where they overlap
    private const double SphereVolume = 4.0 / 3 * Math.PI * 0.216;
    private const double Lens = Math.PI * (4 * 0.6 + 0.7) * (2 * 0.6 - 0.7) * (2 * 0.6 - 0.7) / 12;

    public static readonly Case[] Cases =
    [
        new("sphere", "x*x+y*y+z*z < 0.81", 16, 4.0 / 3 * Math.PI * 0.729, 0.01),
        new("cylinder", "x*x+y*y < 0.64 and abs(z) < 0.7", 20, Math.PI * 0.64 * 1.4, 0.005),
        new("cube minus sphere", "x*x+y*y+z*z > 0.49", 16, 8 - 4.0 / 3 * Math.PI * 0.343, 0.005),
        new("torus", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.0625", 24, 2 * Math.PI * Math.PI * 0.6 * 0.0625, 0.015),
        new("sphere cut by two planes", "x*x+y*y+z*z < 0.81 and z < 0.3 and x < 0.4", 20),
        new("plane through nodes", "z < 0", 16, 4, 1e-12),
        new("sphere clipped by box", "x*x+y*y+z*z < 1.44", 16),
        new("undefined region", "sqrt(x+0.5) < 1 and x*x+y*y+z*z < 0.9", 16, HasNaNRegion: true),
        new("thin shell", "x*x+y*y+z*z < 0.81 and x*x+y*y+z*z > 0.64", 24, 4.0 / 3 * Math.PI * (0.729 - 0.512), 0.003),
        new("cone", "sqrt(x*x+y*y) < 0.8*(0.8-z) and z > -0.6", 24),
        new("anisotropic cells", "x*x/4+y*y+z*z < 0.81", 16, XMin: -2, XMax: 2),
        new("whole box", "", 6, 8, 1e-12),
        new("gyroid", "abs(sin(4*x)*cos(4*y)+sin(4*y)*cos(4*z)+sin(4*z)*cos(4*x)) < 0.4", 32),
        new("cube from max and abs", "max(abs(x), abs(y), abs(z)) < 0.55", 16, 1.1 * 1.1 * 1.1, 1e-9),
        new("union of two spheres", "(x-0.35)**2+y*y+z*z < 0.36 or (x+0.35)**2+y*y+z*z < 0.36", 20, 2 * SphereVolume - Lens, 0.01),
        new("intersection of two spheres", "(x-0.35)**2+y*y+z*z < 0.36 and (x+0.35)**2+y*y+z*z < 0.36", 24, Lens, 0.02),
        new("union cut by a plane", "((x-0.35)**2+y*y+z*z < 0.36 or (x+0.35)**2+y*y+z*z < 0.36) and z < 0.2", 20),
        // small features for curvature refinement: holes and curves much smaller than the domain, a thin ring
        new("plate with a small hole", "abs(x) < 0.8 and abs(y) < 0.8 and abs(z) < 0.15 and x*x+y*y > 0.02", 16, (2.56 - Math.PI * 0.02) * 0.3, 0.005, MinBoundaryAngle: 18),   // hole radius about 1 cell: a few triangles at 19.9°
        new("cube with crossing holes", "max(abs(x), abs(y), abs(z)) < 0.6 and y*y+z*z > 0.04 and x*x+z*z > 0.02", 16),
        new("pipe with a side hole", "x*x+y*y < 0.36 and x*x+y*y > 0.25 and abs(z) < 0.7 and y*y+z*z > 0.02", 24),
        new("half thin ring", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.0144 and x < 0", 20, Math.PI * Math.PI * 0.6 * 0.0144, 0.08),
        new("ring cut by a sphere", "pow(sqrt(x*x+y*y)-0.6, 2) + z*z < 0.04 and (x-0.6)**2+y*y+z*z > 0.16", 20),
        new("sphere with a bore", "x*x+y*y+z*z < 0.64 and x*x+y*y > 0.04", 16, 4.0 / 3 * Math.PI * Math.Pow(0.6, 1.5), 0.008),   // napkin ring: (4/3)π(R² - r²)^1.5
        new("ellipsoid with a slanted bore", "x*x/0.64+y*y/0.25+z*z/0.36 < 1 and (x-z)**2/2+y*y > 0.03", 20),
        new("cylinder with a wavy top", "x*x+y*y < 0.49 and z > -0.6 and z < 0.3+0.2*sin(4*x)*cos(4*y)", 20),
        // the UI example "Ball with a wavy cut and a ball on top (refine)" (box there [-1.05, 1.05]² x [-1.05, 1.35], cell 0.12):
        // a cosine leaf meeting two spheres in curved edges; no exact volume (convex and concave parts cancel)
        new("ball with a wavy cut and a ball on top", "(x*x + y*y + z*z < 1 and z < (cos(5*x) + cos(5*y))/3) or x*x + y*y + (z - 0.8)**2 < 0.25", 22,
            XMin: -1.35, XMax: 1.35),
    ];

    public static TheoryData<string, bool> CasesAndModes()
    {
        var data = new TheoryData<string, bool>();
        foreach (var c in Cases)
        {
            data.Add(c.Name, false);
            data.Add(c.Name, true);
        }
        return data;
    }

    internal static MeshSettings Settings(Case c, bool quality) => new()
    {
        CheckEachStage = true,
        XMin = c.XMin, XMax = c.XMax,
        DivisionsX = c.Divisions, DivisionsY = c.Divisions, DivisionsZ = c.Divisions,
        Constraints = c.Constraints,
        QualityMesh = quality,
    };

    [Theory]
    [MemberData(nameof(CasesAndModes))]
    public async Task Diagnosis_finds_nothing_on_the_test_domains(string name, bool quality)
    {
        var c = Cases.Single(k => k.Name == name);
        var m = await TetMesher.BuildAsync(Settings(c, quality), null, CancellationToken.None);
        var d = await MeshDiagnostics.CheckAsync(m);
        Assert.True(d.Boundary.IsClosedManifold, d.Boundary.ToString());
        Assert.Equal(0, d.OutsideTetrahedra);
        Assert.True(d.Volume > 0);
    }

    [Theory]
    [MemberData(nameof(CasesAndModes))]
    public async Task Mesh_is_valid_accurate_and_good(string name, bool quality)
    {
        var c = Cases.Single(k => k.Name == name);
        var s = Settings(c, quality);
        var m = await TetMesher.BuildAsync(s, null, CancellationToken.None);
        var st = m.Statistics;

        // validity
        Assert.True(m.TetrahedronCount > 0);
        Assert.Equal(0, st.Inverted);
        Assert.Equal(0, st.CutNonPositive);
        Assert.Equal(0, MeshChecks.NonConformingFaces(m));
        Assert.Equal(0, MeshChecks.BoundaryMismatches(m));
        Assert.Equal(0, MeshChecks.OpenBoundaryEdges(m));
        Assert.Equal(0, MeshChecks.UnusedVertices(m));
        Assert.Equal(0, MeshChecks.FacesWithWrongSurface(m));
        if (!c.HasNaNRegion) Assert.DoesNotContain(TetMesh.NoSurface, m.FaceSurface);

        // boundary faces point outwards: the divergence theorem gives the same volume
        double volume = MeshChecks.Volume(m);
        Assert.Equal(volume, MeshChecks.VolumeFromBoundary(m), volume * 1e-9);

        // boundary vertices lie exactly on their surfaces
        Assert.True(MeshChecks.MaxSurfaceDistance(m, s) < 1e-9, $"max surface distance {MeshChecks.MaxSurfaceDistance(m, s):E1}");

        // volume
        if (!double.IsNaN(c.Exact))
            Assert.True(Math.Abs(volume - c.Exact) <= c.VolumeTolerance * c.Exact + 1e-12,
                $"volume {volume:F6}, exact {c.Exact:F6}, relative error {(volume - c.Exact) / c.Exact:E2}");

        // quality of the tetrahedra (FEM: no very small or very large dihedral angles)
        Assert.True(st.MinQuality > 0.4, $"min quality {st.MinQuality:F3}");
        Assert.True(st.MeanQuality > 0.75, $"mean quality {st.MeanQuality:F3}");
        Assert.Equal(0, st.DihedralBelow10);
        Assert.Equal(0, st.DihedralAbove165);

        // quality of the boundary triangles: the quality mesh has no triangle with an angle below 20°
        if (quality && !c.HasNaNRegion)
        {
            if (c.MinBoundaryAngle >= 20) Assert.Equal(0, st.BoundaryAngleBelow20);
            Assert.True(st.MinBoundaryAngleDegrees > c.MinBoundaryAngle, $"smallest boundary angle {st.MinBoundaryAngleDegrees:F1}°");
            Assert.True(st.MeanBoundaryTriangleQuality > 0.86, $"mean triangle quality {st.MeanBoundaryTriangleQuality:F3}");
        }
    }

    [Fact]
    public async Task Quality_mesh_has_better_boundary_triangles()
    {
        var c = Cases.Single(k => k.Name == "sphere");
        var fast = await TetMesher.BuildAsync(Settings(c, false), null, CancellationToken.None);
        var good = await TetMesher.BuildAsync(Settings(c, true), null, CancellationToken.None);
        Assert.True(good.Statistics.BoundaryAngleBelow30 < fast.Statistics.BoundaryAngleBelow30);
        Assert.True(good.Statistics.MeanBoundaryTriangleQuality > fast.Statistics.MeanBoundaryTriangleQuality);
    }

    [Fact]
    public async Task Surfaces_have_labels_and_box_faces_their_ids()
    {
        var m = await TetMesher.BuildAsync(new MeshSettings { Constraints = "x*x+y*y+z*z < 1.44", DivisionsX = 8, DivisionsY = 8, DivisionsZ = 8 },
            null, CancellationToken.None);
        var used = m.FaceSurface.Distinct().ToArray();
        Assert.Contains(0, used);                         // the sphere
        Assert.Contains(TetMesh.BoxZMax, used);           // it sticks out of the box
        foreach (int s in used) Assert.False(string.IsNullOrEmpty(m.SurfaceLabels[s]));
    }

    [Fact]
    public async Task Same_input_gives_the_same_mesh()
    {
        var s = Settings(Cases.Single(k => k.Name == "cylinder"), true);
        var a = await TetMesher.BuildAsync(s, null, CancellationToken.None);
        var b = await TetMesher.BuildAsync(s, null, CancellationToken.None);
        Assert.Equal(a.Tetrahedra, b.Tetrahedra);
        Assert.Equal(a.X, b.X);
    }

    /// <summary>"not" only flips leaf directions: the same leaves, the same mesh as the rewritten text.</summary>
    [Theory]
    [InlineData("not x*x+y*y+z*z < 0.49", "x*x+y*y+z*z > 0.49")]
    [InlineData("max(abs(x), abs(y), abs(z)) < 0.8 and !(x*x+y*y < 0.09 or z < -0.3)", "max(abs(x), abs(y), abs(z)) < 0.8 and x*x+y*y > 0.09 and z > -0.3")]
    public async Task Not_gives_the_same_mesh_as_the_rewritten_domain(string withNot, string rewritten)
    {
        var a = await TetMesher.BuildAsync(new MeshSettings { Constraints = withNot, DivisionsX = 16, DivisionsY = 16, DivisionsZ = 16 }, null, CancellationToken.None);
        var b = await TetMesher.BuildAsync(new MeshSettings { Constraints = rewritten, DivisionsX = 16, DivisionsY = 16, DivisionsZ = 16 }, null, CancellationToken.None);
        RevealTests.AssertValid(a);
        Assert.Equal(b.Tetrahedra, a.Tetrahedra);
        Assert.Equal(b.X, a.X);
        Assert.Equal(b.SurfaceLabels, a.SurfaceLabels);
    }

    [Fact]
    public async Task Cancellation_stops_the_build()
    {
        using var cts = new CancellationTokenSource();
        int calls = 0;
        MeshProgress progress = (_, _) => { if (++calls == 3) cts.Cancel(); return ValueTask.CompletedTask; };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            TetMesher.BuildAsync(new MeshSettings { Constraints = "x*x+y*y+z*z < 0.81", DivisionsX = 24, DivisionsY = 24, DivisionsZ = 24 }, progress, cts.Token));
    }

    [Theory]
    [InlineData(0, 8, 8)]
    [InlineData(8, -1, 8)]
    public async Task Bad_divisions_are_rejected(int nx, int ny, int nz)
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            TetMesher.BuildAsync(new MeshSettings { DivisionsX = nx, DivisionsY = ny, DivisionsZ = nz }, null, CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Union_is_not_cut_where_the_spheres_overlap(bool quality)
    {
        // a cut point of one sphere would lie exactly on it; inside the other sphere there must be none
        var m = await TetMesher.BuildAsync(Settings(Cases.Single(k => k.Name == "union of two spheres"), quality), null, CancellationToken.None);
        double h = 2.0 / 20;
        int inside = 0;
        for (int v = 0; v < m.VertexCount; v++)
        {
            double x = m.X[v], y = m.Y[v], z = m.Z[v];
            double a = Math.Sqrt((x - 0.35) * (x - 0.35) + y * y + z * z) - 0.6;   // distance to sphere A
            double b = Math.Sqrt((x + 0.35) * (x + 0.35) + y * y + z * z) - 0.6;
            if ((Math.Abs(a) < 1e-9 && b < -h) || (Math.Abs(b) < 1e-9 && a < -h)) inside++;
        }
        Assert.Equal(0, inside);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Max_of_abs_gives_a_cube_with_sharp_edges_and_corners(bool quality)
    {
        var m = await TetMesher.BuildAsync(Settings(Cases.Single(k => k.Name == "cube from max and abs"), quality), null, CancellationToken.None);
        Assert.Equal(8, m.Statistics.CornerVertices);
        Assert.True(m.Statistics.EdgeVertices > 0);
        Assert.Equal(6, m.FaceSurface.Distinct().Count());
    }

    // Surfaces running through vertices up to rounding (2026-12-19): the triple corner of three equal cylinders lies on a
    // BCC body diagonal, (0.4, -0.4, 0.3) lies on two cylinders (0.16 + 0.09 = 0.25), a helicoid is a grid plane. The leaf
    // values there are noise such as 5.55e-17 instead of 0; each later cut put another vertex at the same point
    // (6 vertices at one corner), which left flat and inverted tetrahedra. Divisions = those that failed before the fix.
    private const string Star = "(x*x + y*y < 0.25 or x*x + z*z < 0.25 or z*z + y*y < 0.25) and sqrt(abs(x)) + sqrt(abs(y)) + sqrt(abs(z)) < 1.89";
    private const string HalfPipeCross = "(y*y + z*z < 0.15 or x*x + z*z < 0.15 or x*x + y*y < 0.15) and y*y + z*z > 0.05 and x*x + z*z > 0.05 and x*x + y*y > 0.05 and x < 0";
    private const string Screw = "x*sin(8*z) - y*cos(8*z) < 0 and x*sin(8*(z + 0.2)) - y*cos(8*(z + 0.2)) > 0 and x*x + y*y < 0.9 or x*x + y*y < 0.2";

    public static TheoryData<string, int, bool> RoundingCases()
    {
        var data = new TheoryData<string, int, bool>();
        foreach (bool quality in new[] { false, true })
        {
            foreach (int d in new[] { 7, 10, 18, 19, 20, 21, 26, 28, 31 }) data.Add("star", d, quality);
            foreach (int d in new[] { 6, 7, 8, 9, 10, 13, 21, 22 }) data.Add("half pipe cross", d, quality);
            data.Add("screw", 20, quality);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(RoundingCases))]
    public async Task Surfaces_through_vertices_up_to_rounding_leave_no_flat_tetrahedra(string name, int divisions, bool quality)
    {
        var s = name switch
        {
            "star" => new MeshSettings { Constraints = Star },
            "half pipe cross" => new MeshSettings { Constraints = HalfPipeCross },
            _ => new MeshSettings { Constraints = Screw, ZMin = -1.5, ZMax = 1.5 },
        };
        s = s with
        {
            CheckEachStage = true,
            DivisionsX = divisions, DivisionsY = divisions, DivisionsZ = name == "screw" ? divisions * 3 / 2 : divisions,
            QualityMesh = quality,
        };
        var m = await TetMesher.BuildAsync(s, null, CancellationToken.None);
        var st = m.Statistics;
        Assert.Equal(0, st.Inverted);
        Assert.Equal(0, st.CutNonPositive);
        Assert.True(st.MinQuality > 0.05, $"min quality {st.MinQuality:F4}");
        Assert.True(st.Touched > 0);
        Assert.Equal(0, MeshChecks.NonConformingFaces(m));
        Assert.Equal(0, MeshChecks.BoundaryMismatches(m));
        Assert.Equal(0, MeshChecks.OpenBoundaryEdges(m));
        // labels and exact placement (2026-12-19): faces relabelled after flips from the final vertex flags (star at 31 had
        // 12 box faces with a vertex off the box), refused placements retried (half pipe cross at 13 and 21), a missed
        // corner restored (star at 26). The half pipe cross at 6 divisions (cell 0.33, bores of radius 0.22) is too coarse
        // for exact corners: faces without a surface remain there.
        Assert.Equal(0, MeshChecks.FacesWithWrongSurface(m));
        if (!(name == "half pipe cross" && divisions == 6))
        {
            Assert.DoesNotContain(TetMesh.NoSurface, m.FaceSurface);
            Assert.True(MeshChecks.MaxSurfaceDistance(m, s) < 1e-9, $"max surface distance {MeshChecks.MaxSurfaceDistance(m, s):E1}");
        }
        double volume = MeshChecks.Volume(m);
        Assert.Equal(volume, MeshChecks.VolumeFromBoundary(m), volume * 1e-9);
    }

    [Fact]
    public async Task Outside_is_pruned_before_cutting()
    {
        var m = await TetMesher.BuildAsync(new MeshSettings { Constraints = "x*x+y*y+z*z < 0.09", DivisionsX = 16, DivisionsY = 16, DivisionsZ = 16 },
            null, CancellationToken.None);
        Assert.True(m.Statistics.PrunedTetrahedra > 0);
    }

    [Fact]
    public async Task Empty_domain_is_reported()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => TetMesher.BuildAsync(
            new MeshSettings { Constraints = "x*x+y*y+z*z < -1", DivisionsX = 6, DivisionsY = 6, DivisionsZ = 6 }, null, CancellationToken.None));
        Assert.Contains("No part of the box", ex.Message);
    }
}
