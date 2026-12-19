namespace Metaxa.Meshing;

/// <summary>Input of <see cref="TetMesher"/>: the box, its divisions and the inequalities.</summary>
public sealed record MeshSettings
{
    public double XMin { get; init; } = -1;
    public double XMax { get; init; } = 1;
    public double YMin { get; init; } = -1;
    public double YMax { get; init; } = 1;
    public double ZMin { get; init; } = -1;
    public double ZMax { get; init; } = 1;

    /// <summary>Number of cells of the background mesh along each axis.</summary>
    public int DivisionsX { get; init; } = 16;
    public int DivisionsY { get; init; } = 16;
    public int DivisionsZ { get; init; } = 16;

    /// <summary>Inequalities with and / or (see <see cref="DomainExpression"/>). Empty = the whole box.</summary>
    public string Constraints { get; init; } = "";

    /// <summary>Triangle meshes the inequalities may use as <c>sdf(name, x, y, z)</c> (signed distance, negative inside), by name.</summary>
    public IReadOnlyDictionary<string, Sdf.TriangleMeshDistance>? Meshes { get; init; }

    /// <summary>
    /// Reveal small features: before cutting, the background mesh is searched for surfaces hidden inside a tetrahedron
    /// (all its vertices on one side, e.g. a ball smaller than a cell), and such tetrahedra are refined by bisection of
    /// the longest edge, so the cut sees the feature. Off by default: the fast mesh stays as it is.
    /// </summary>
    public bool RevealSmallFeatures { get; init; }

    /// <summary>How many times the background edges may be halved there (1: h/2, 2: h/4, 3: h/8, 4: h/16).</summary>
    public int RevealHalvings { get; init; } = 2;

    /// <summary>
    /// With <see cref="RevealSmallFeatures"/>: also refine tetrahedra the surface crosses where it bends too much for
    /// their size (the leaf at the edge midpoints against the linear interpolation of the ends).
    /// </summary>
    public bool RevealCurvature { get; init; }

    // ---- tuning (defaults are fine for normal use) ----

    /// <summary>A root closer than this fraction of the edge to an end vertex moves (snaps) that vertex instead of cutting.</summary>
    public double SnapFraction { get; init; } = 0.35;

    /// <summary>Gauss-Seidel smoothing passes at the end (0 = none).</summary>
    public int SmoothingPasses { get; init; } = 6;

    /// <summary>
    /// Quality mesh: smoothing also improves the boundary triangles (their worst and mean quality; a surface vertex may
    /// also move to the area-weighted centroid of its triangles). Better boundary for FEM, but meshing takes about
    /// 1.3-1.5× longer. Off = the fast mesh, for quickly seeing the domain.
    /// </summary>
    public bool QualityMesh { get; init; }

    /// <summary>Rounds of flips (edge removal, 2-3 flips) around bad tetrahedra, each followed by smoothing (0 = none).</summary>
    public int FlipRounds { get; init; } = 3;

    /// <summary>
    /// Flips and collapses work on tetrahedra with mean ratio below this. Higher gives better worst tetrahedra but takes
    /// longer and removes more vertices near the boundary (0.6: about 1.5x the time of 0.4; 0.7: about 2x).
    /// </summary>
    public double ImproveBelow { get; init; } = 0.6;

    /// <summary>
    /// How many times per surface a tetrahedron lying flat on the surface (all 4 vertices on it) may be repaired
    /// by splitting its longest edge, followed by another cut.
    /// </summary>
    public int RepairRounds { get; init; } = 3;

    /// <summary>
    /// Debugging and tests: after every stage (background mesh, reveal, pruning, each cut and repair, inside / outside,
    /// placement, smoothing, each flip round, refinement and adaptation splits) check that every tetrahedron has a positive
    /// volume, and throw <see cref="InvalidOperationException"/> naming the stage that broke it. A pass costs about
    /// 0.5 ms per 100 000 tetrahedra (native), well below 1 % of a build. Off in the app.
    /// </summary>
    public bool CheckEachStage { get; init; }

    /// <summary>Throws <see cref="ArgumentException"/> when the settings are not usable.</summary>
    public void Validate()
    {
        if (!(XMin < XMax) || !(YMin < YMax) || !(ZMin < ZMax))
            throw new ArgumentException("Every interval must have min < max.");
        if (!double.IsFinite(XMin) || !double.IsFinite(XMax) || !double.IsFinite(YMin) || !double.IsFinite(YMax)
            || !double.IsFinite(ZMin) || !double.IsFinite(ZMax))
            throw new ArgumentException("The intervals must be finite.");
        if (DivisionsX < 1 || DivisionsY < 1 || DivisionsZ < 1)
            throw new ArgumentException("Divisions must be at least 1.");
        if ((long)DivisionsX * DivisionsY * DivisionsZ > 4_000_000)
            throw new ArgumentException("Too many cells (at most 4 000 000).");
        if (!(SnapFraction >= 0 && SnapFraction < 0.5))
            throw new ArgumentException("SnapFraction must be in [0, 0.5).");
        if (RevealHalvings < 1 || RevealHalvings > 4)
            throw new ArgumentException("RevealHalvings must be 1 to 4.");
        if (!(ImproveBelow >= 0 && ImproveBelow <= 1))
            throw new ArgumentException("ImproveBelow must be in [0, 1].");
    }
}

/// <summary>
/// Progress callback: phase name and a fraction 0..1 of that phase. It is called often (every few thousand
/// elements); a UI uses it to give the browser's single thread a chance to repaint.
/// </summary>
public delegate ValueTask MeshProgress(string phase, double fraction);
