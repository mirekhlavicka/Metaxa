using Metaxa.FEM;
using Metaxa.Meshing;

namespace Metaxa.Web.Services;

/// <summary>
/// The FEM Poisson panel's inputs; the boundary conditions are in <see cref="BoundaryInputs"/>.
/// </summary>
public sealed class PoissonInputs : BoundaryInputs
{
    public double Conductivity { get; set; } = 1;
    public string Source { get; set; } = "1";

    /// <summary>The finite elements (not reset by examples: a choice of the user).</summary>
    public Elements Elements { get; set; } = Elements.P1;

    public SolverSettings ToSolverSettings() => new() { Elements = Elements };

    // ---- adapting the mesh to the data (f and the boundary values)
    public bool AdaptToSource { get; set; } = true;
    public bool AdaptToBoundary { get; set; } = true;

    /// <summary>
    /// The adaptation to f (in the volume) and to each surface's g (on its boundary triangles), for this mesh: surfaces by
    /// their ids. Constant data refine nothing. Throws <see cref="ArgumentException"/> when nothing is chosen.
    /// </summary>
    public override AdaptSettings ToAdaptSettings(TetMesh mesh)
    {
        if (!AdaptToSource && !AdaptToBoundary) throw new ArgumentException("Choose what to adapt to: f, the boundary values, or both.");
        var surfaces = new Dictionary<int, string>();
        if (AdaptToBoundary)
            for (int s = 0; s < 64; s++)
                if (mesh.SurfaceLabels[s] is { } label && Find(label) is { } row && !string.IsNullOrWhiteSpace(row.Value))
                    surfaces[s] = row.Value;
        return AdaptSettingsFor(AdaptToSource ? Source : "", surfaces);
    }

    /// <summary>Takes an example's problem: its f and k, and its conditions as the only rows (the rest are added as Neumann 0).</summary>
    public void Apply(PoissonProblem problem)
    {
        Conductivity = problem.Conductivity;
        Source = problem.Source;
        SetRows(problem.Conditions);
    }

    /// <summary>Back to the start: f = 1, k = 1, no rows.</summary>
    public void Reset()
    {
        Conductivity = 1;
        Source = "1";
        Rows.Clear();
    }

    public PoissonProblem ToProblem(TetMesh mesh) => new()
    {
        Conductivity = Conductivity,
        Source = Source,
        Conditions = ConditionsOn(mesh),
    };
}
