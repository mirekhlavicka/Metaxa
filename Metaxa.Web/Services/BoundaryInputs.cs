using Metaxa.FEM;
using Metaxa.Meshing;

namespace Metaxa.Web.Services;

/// <summary>A boundary condition row of a FEM panel (one surface, by its label text).</summary>
public sealed class ConditionRow
{
    public required string Surface { get; init; }
    public BoundaryKind Kind { get; set; } = BoundaryKind.Neumann;
    public string Value { get; set; } = "0";
    public double Alpha { get; set; } = 1;
}

/// <summary>
/// The boundary conditions of a FEM panel and the settings of its mesh adaptation (base of the Poisson and the heat
/// inputs). The conditions are kept per surface label, so
/// they survive rebuilds and refinement; a row whose surface the current mesh lacks is kept (shown apart) until removed.
/// </summary>
public abstract class BoundaryInputs
{
    public List<ConditionRow> Rows { get; } = [];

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

    /// <summary>The conditions on the surfaces of this mesh, for a solver.</summary>
    protected List<BoundaryCondition> ConditionsOn(TetMesh mesh) => Rows.Where(r => InMesh(r, mesh))
        .Select(r => new BoundaryCondition { Surface = r.Surface, Kind = r.Kind, Value = r.Value, Alpha = r.Alpha })
        .ToList();

    // ---- adapting the mesh to the problem's data

    public double AdaptTolerance { get; set; } = 0.02;
    public int AdaptRounds { get; set; } = 6;
    public double AdaptMinEdgeFraction { get; set; } = 1.0 / 16;
    public int AdaptMaxVertices { get; set; } = 300_000;
    public bool AdaptMidpoints { get; set; }
    public bool AdaptProjectBoundary { get; set; } = true;

    /// <summary>The adaptation to this problem's data on this mesh. Throws <see cref="ArgumentException"/> when it is not usable.</summary>
    public abstract AdaptSettings ToAdaptSettings(TetMesh mesh);

    protected AdaptSettings AdaptSettingsFor(string function, IReadOnlyDictionary<int, string>? surfaces = null)
    {
        var settings = new AdaptSettings
        {
            Function = function,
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

    protected void SetRows(IEnumerable<BoundaryCondition> conditions)
    {
        Rows.Clear();
        foreach (var c in conditions)
            Rows.Add(new ConditionRow { Surface = c.Surface, Kind = c.Kind, Value = c.Value, Alpha = c.Alpha });
    }
}
