using Metaxa.FEM;
using Metaxa.Meshing;

namespace Metaxa.Web.Services;

/// <summary>The FEM heat panel's inputs; the boundary conditions are in <see cref="BoundaryInputs"/>.</summary>
public sealed class HeatInputs : BoundaryInputs
{
    public double Capacity { get; set; } = 1;
    public double Conductivity { get; set; } = 1;
    public string Source { get; set; } = "0";
    public string Initial { get; set; } = "exp(-10*((x - 0.5)**2 + y*y + z*z))";

    /// <summary>The time runs from 0 to here.</summary>
    public double EndTime { get; set; } = 0.1;
    public int Frames { get; set; } = 100;
    public int StepsPerFrame { get; set; } = 1;

    /// <summary>The finite elements: the user's choice, unless an example brings its own; the next one gives it back.</summary>
    public Elements Elements { get; set; } = Elements.P1;
    private Elements? _ownElements;

    private void TakeElements(Elements? fromExample)
    {
        if (_ownElements is { } own) Elements = own;
        _ownElements = fromExample is null ? null : Elements;
        if (fromExample is { } e) Elements = e;
    }

    /// <summary>
    /// Smaller limits than for Poisson: the system is solved in every time step. The tolerance: a spreading peak on a mesh
    /// of 7 062 vertices adapted with 0.005 is as accurate as on a uniform one of 28 446 (0.02 gains only about half).
    /// </summary>
    public HeatInputs()
    {
        AdaptTolerance = 0.005;
        AdaptMinEdgeFraction = 1.0 / 8;
        AdaptMaxVertices = 50_000;
    }

    /// <summary>
    /// The adaptation to the initial value only: data that move in time would need the mesh fine everywhere they pass
    /// (the user's decision, 2026-12-23).
    /// </summary>
    public override AdaptSettings ToAdaptSettings(TetMesh mesh) => string.IsNullOrWhiteSpace(Initial)
        ? throw new ArgumentException("Enter the initial value u₀.") : AdaptSettingsFor(Initial);

    /// <summary>Takes an example's problem and times; its conditions become the only rows (the rest are added as Neumann 0).</summary>
    public void Apply(HeatExample example)
    {
        var p = example.Problem;
        (Capacity, Conductivity, Source, Initial) = (p.Capacity, p.Conductivity, p.Source, p.Initial);
        (EndTime, Frames, StepsPerFrame) = (example.EndTime, example.Frames, example.StepsPerFrame);
        SetRows(p.Conditions);
        TakeElements(example.Elements);
    }

    /// <summary>Back to the start: the default problem, no rows (the adaptation settings stay).</summary>
    public void Reset()
    {
        var start = new HeatInputs();
        (Capacity, Conductivity, Source, Initial) = (start.Capacity, start.Conductivity, start.Source, start.Initial);
        (EndTime, Frames, StepsPerFrame) = (start.EndTime, start.Frames, start.StepsPerFrame);
        Rows.Clear();
        TakeElements(null);
    }

    public HeatProblem ToProblem(TetMesh mesh) => new()
    {
        Capacity = Capacity,
        Conductivity = Conductivity,
        Source = Source,
        Initial = Initial,
        Conditions = ConditionsOn(mesh),
    };

    public HeatSettings ToSettings() => new() { EndTime = EndTime, Frames = Frames, StepsPerFrame = StepsPerFrame, Elements = Elements };
}
