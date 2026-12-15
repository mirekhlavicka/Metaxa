using Metaxa.Meshing;

namespace Metaxa.Web.Services;

/// <summary>The Adapt panel's inputs; <see cref="ToSettings"/> makes the library's <see cref="AdaptSettings"/>.</summary>
public sealed class AdaptInputs
{
    public string Function { get; set; } = Examples[0].Formula;
    public double Tolerance { get; set; } = 0.02;
    public bool Midpoints { get; set; }
    public int Rounds { get; set; } = 6;
    public double MinEdgeFraction { get; set; } = 1.0 / 16;
    public int MaxVertices { get; set; } = 300_000;
    public bool ProjectBoundary { get; set; } = true;

    public AdaptSettings ToSettings() => new()
    {
        Function = Function,
        Tolerance = Tolerance,
        Midpoints = Midpoints,
        Rounds = Rounds,
        MinEdgeFraction = MinEdgeFraction,
        MaxVertices = MaxVertices,
        ProjectBoundary = ProjectBoundary,
    };

    /// <summary>Functions to try; written for the cube [-1, 1]³ of the examples.</summary>
    public static readonly (string Name, string Formula)[] Examples =
    [
        ("Steep spherical front", "tanh(20*(x*x + y*y + z*z - 0.3))"),
        ("Plane front", "tanh(15*(x + 0.3*y))"),
        ("Narrow peak", "exp(-40*((x - 0.3)**2 + (y - 0.2)**2 + z*z))"),
        ("Saddle (needs the midpoints)", "x*x - y*y"),
        ("Waves", "sin(6*x)*sin(6*y)*sin(6*z)"),
        ("Distance to a point (a kink)", "sqrt((x - 0.4)**2 + y*y + z*z)"),
    ];
}
