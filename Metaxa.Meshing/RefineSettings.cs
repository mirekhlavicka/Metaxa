namespace Metaxa.Meshing;

/// <summary>
/// Input of <see cref="TetMesher.RefineAsync"/>: curvature refinement of a finished mesh. Every boundary edge is checked:
/// its midpoint is projected onto the exact surface (or onto the curve, for an edge where two surfaces meet), and if the
/// distance δ is larger than <see cref="Tolerance"/> × the edge length L, the edge is split (bisected, with longest-edge
/// propagation into the tetrahedra around it) and the new vertex is put on the surface. δ/L = L / (8R) for a radius R,
/// so the tolerance limits how far the surface normal turns along one edge (about 8·δ/L radians).
/// </summary>
public sealed record RefineSettings
{
    /// <summary>Largest allowed chord deviation as a fraction of the edge length, δ/L (0.03: the normal turns about 14° per edge).</summary>
    public double Tolerance { get; init; } = 0.03;

    /// <summary>Check-and-split rounds; each one halves the edges that are still too coarse.</summary>
    public int Rounds { get; init; } = 2;

    /// <summary>
    /// Edges shorter than this fraction of the cell size are not split any more. It stops the refinement where the
    /// curvature has no bound: at a cone apex, or at an edge that abs, min or max make inside one inequality.
    /// </summary>
    public double MinEdgeFraction { get; init; } = 0.25;

    /// <summary>Throws <see cref="ArgumentException"/> when the settings are not usable.</summary>
    public void Validate()
    {
        if (!(Tolerance > 0 && Tolerance < 0.5))
            throw new ArgumentException("The tolerance must be between 0 and 0.5.");
        if (Rounds < 1 || Rounds > 6)
            throw new ArgumentException("Rounds must be 1 to 6.");
        if (!(MinEdgeFraction > 0 && MinEdgeFraction <= 1))
            throw new ArgumentException("The smallest edge must be between 0 and 1 cell.");
    }
}

/// <summary>
/// Result of <see cref="TetMesher.MeasureDeviationAsync"/>: worst chord deviation δ/L on surfaces and on curves, the number
/// of boundary edges a refinement would split now, and the number of boundary edges measured.
/// </summary>
public sealed record DeviationReport(double MaxSurface, double MaxCurve, int EdgesAboveTolerance, int EdgesMeasured);
