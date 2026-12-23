using Metaxa.FEM;
using Metaxa.Meshing;

namespace Metaxa.Web.Services;

/// <summary>
/// The edge nodes of a P2 solution: their positions (on the exact surfaces for curved elements) and values, and the 6 edges
/// of each tetrahedron.
/// </summary>
public sealed record QuadraticField(double[] X, double[] Y, double[] Z, int[] TetEdges, double[] U);

/// <summary>
/// What the colour mode Solution draws: the values at the vertices of a mesh (for P2 also at the edge nodes), their range and the legend's title; for the heat equation one frame of <paramref name="Heat"/>.
/// </summary>
public sealed record ShownSolution(TetMesh Mesh, double[] U, QuadraticField? Quadratic, double Min, double Max, string Title,
    HeatSolution? Heat = null, int Frame = 0)
{
    /// <summary>The range the colours cover.</summary>
    public (double Low, double High) Range(ViewOptions options)
    {
        if (options.Range == ColorRange.Manual) return (options.RangeLow, options.RangeHigh);
        var (low, high) = Heat is not null && options.Range == ColorRange.All ? Heat.TotalRange : (Min, Max);
        // a frame constant up to the solver's tolerance: one colour, not magnified noise
        return high - low < 1e-6 * Math.Max(Math.Abs(low), Math.Abs(high)) ? (low, low) : (low, high);
    }
}
