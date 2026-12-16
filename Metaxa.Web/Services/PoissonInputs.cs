using Metaxa.FEM;
using Metaxa.Meshing;

namespace Metaxa.Web.Services;

/// <summary>A boundary condition row of the FEM Poisson panel (one surface, by its label text).</summary>
public sealed class ConditionRow
{
    public required string Surface { get; init; }
    public BoundaryKind Kind { get; set; } = BoundaryKind.Neumann;
    public string Value { get; set; } = "0";
    public double Alpha { get; set; } = 1;
}

/// <summary>
/// The FEM Poisson panel's inputs. Conditions are kept per surface label, so they survive rebuilds and refinement; a row
/// whose surface the current mesh lacks is kept (shown apart) until removed.
/// </summary>
public sealed class PoissonInputs
{
    public double Conductivity { get; set; } = 1;
    public string Source { get; set; } = "1";
    public List<ConditionRow> Rows { get; } = [];

    /// <summary>The finite elements (not reset by examples: a choice of the user).</summary>
    public Elements Elements { get; set; } = Elements.P1;

    public SolverSettings ToSolverSettings() => new() { Elements = Elements };

    // ---- adapting the mesh to the data (f and the boundary values)
    public bool AdaptToSource { get; set; } = true;
    public bool AdaptToBoundary { get; set; } = true;
    public double AdaptTolerance { get; set; } = 0.02;
    public int AdaptRounds { get; set; } = 6;
    public double AdaptMinEdgeFraction { get; set; } = 1.0 / 16;
    public int AdaptMaxVertices { get; set; } = 300_000;
    public bool AdaptMidpoints { get; set; }
    public bool AdaptProjectBoundary { get; set; } = true;

    /// <summary>
    /// The adaptation to f (in the volume) and to each surface's g (on its boundary triangles), for this mesh: surfaces by
    /// their ids. Constant data refine nothing. Throws <see cref="ArgumentException"/> when nothing is chosen.
    /// </summary>
    public AdaptSettings ToAdaptSettings(TetMesh mesh)
    {
        if (!AdaptToSource && !AdaptToBoundary) throw new ArgumentException("Choose what to adapt to: f, the boundary values, or both.");
        var surfaces = new Dictionary<int, string>();
        if (AdaptToBoundary)
            for (int s = 0; s < 64; s++)
                if (mesh.SurfaceLabels[s] is { } label && Find(label) is { } row && !string.IsNullOrWhiteSpace(row.Value))
                    surfaces[s] = row.Value;
        var settings = new AdaptSettings
        {
            Function = AdaptToSource ? Source : "",
            SurfaceFunctions = surfaces,
            Tolerance = AdaptTolerance,
            Rounds = AdaptRounds,
            MinEdgeFraction = AdaptMinEdgeFraction,
            MaxVertices = AdaptMaxVertices,
            Midpoints = AdaptMidpoints,
            ProjectBoundary = AdaptProjectBoundary,
        };
        settings.Validate();
        return settings;
    }

    /// <summary>Takes an example's problem: its f and k, and its conditions as the only rows (the rest are added as Neumann 0).</summary>
    public void Apply(PoissonProblem problem)
    {
        Conductivity = problem.Conductivity;
        Source = problem.Source;
        Rows.Clear();
        foreach (var c in problem.Conditions)
            Rows.Add(new ConditionRow { Surface = c.Surface, Kind = c.Kind, Value = c.Value, Alpha = c.Alpha });
    }

    /// <summary>Back to the start: f = 1, k = 1, no rows.</summary>
    public void Reset()
    {
        Conductivity = 1;
        Source = "1";
        Rows.Clear();
    }

    /// <summary>Adds a Neumann 0 row for each surface of the mesh that has none.</summary>
    public void SyncSurfaces(TetMesh mesh)
    {
        foreach (var label in mesh.SurfaceLabels)
            if (label is not null && Find(label) is null)
                Rows.Add(new ConditionRow { Surface = label });
    }

    public ConditionRow? Find(string label)
    {
        string key = PoissonSolver.Normalize(label);
        return Rows.FirstOrDefault(r => PoissonSolver.Normalize(r.Surface) == key);
    }

    /// <summary>Is the row's surface in the mesh?</summary>
    public static bool InMesh(ConditionRow row, TetMesh mesh)
    {
        string key = PoissonSolver.Normalize(row.Surface);
        return mesh.SurfaceLabels.Any(l => l is not null && PoissonSolver.Normalize(l) == key);
    }

    /// <summary>Do the rows for this mesh fix u (a Dirichlet or Robin surface)? Otherwise f and g must balance.</summary>
    public bool FixesU(TetMesh mesh) => Rows.Any(r => r.Kind != BoundaryKind.Neumann && InMesh(r, mesh));

    public PoissonProblem ToProblem(TetMesh mesh) => new()
    {
        Conductivity = Conductivity,
        Source = Source,
        Conditions = Rows.Where(r => InMesh(r, mesh))
            .Select(r => new BoundaryCondition { Surface = r.Surface, Kind = r.Kind, Value = r.Value, Alpha = r.Alpha })
            .ToList(),
    };
}
