namespace Metaxa.Meshing;

/// <summary>
/// Input of <see cref="TetMesher.AdaptAsync"/>: refinement of a finished mesh to a given function g(x, y, z), the first
/// step of FEM adaptivity. A tetrahedron is refined where g is not close to its linear interpolation from the 4 vertices:
/// the error at the centroid, |g(c) − mean of g at the vertices|, and with <see cref="Midpoints"/> also at the 6 edge
/// midpoints, |g(m) − (g(a) + g(b)) / 2| (the centroid alone misses saddles such as x² − y², where the vertex terms
/// cancel). A tetrahedron whose largest error is above <see cref="Tolerance"/> × (max g − min g) gets its longest edge
/// split, as in the curvature refinement (conforming bisection, new boundary vertices projected onto the exact surfaces,
/// curves and corners, quality improvement around them). Rounds repeat until nothing is marked or a limit is reached.
/// <see cref="SurfaceFunctions"/> adds functions given on surfaces (e.g. boundary data of FEM): a boundary triangle of
/// surface s is measured the same way (its centroid, with <see cref="Midpoints"/> its 3 edge midpoints) against the
/// linear interpolation of that surface's function, relative to its range over the surface, and its longest edge is split
/// when it is above the tolerance. <see cref="Function"/> may then be empty.
/// </summary>
public sealed record AdaptSettings
{
    /// <summary>The function g(x, y, z), in the syntax of the constraints (sdf(...) of the domain's meshes is allowed).</summary>
    public string Function { get; init; } = "";

    /// <summary>Functions on surfaces, by surface id (0..63, as <see cref="TetMesh.FaceSurface"/>), in the same syntax.</summary>
    public IReadOnlyDictionary<int, string>? SurfaceFunctions { get; init; }

    /// <summary>Largest allowed interpolation error, relative to the range of g over the mesh.</summary>
    public double Tolerance { get; init; } = 0.02;

    /// <summary>Also measure the error at the 6 edge midpoints (finds saddles; about 2.5× the evaluations).</summary>
    public bool Midpoints { get; init; }

    /// <summary>Most mark-and-split rounds.</summary>
    public int Rounds { get; init; } = 6;

    /// <summary>Edges up to this fraction of the cell size are not split (1/16: four halvings).</summary>
    public double MinEdgeFraction { get; init; } = 1.0 / 16;

    /// <summary>No more splits once the mesh has this many vertices.</summary>
    public int MaxVertices { get; init; } = 300_000;

    /// <summary>
    /// New boundary vertices go onto the exact surfaces, curves and corners (the default). Off: they stay at the edge
    /// midpoints (on the old facets) and are not moved later, for a comparison with the exact geometry.
    /// </summary>
    public bool ProjectBoundary { get; init; } = true;

    /// <summary>Throws <see cref="ArgumentException"/> when the settings are not usable.</summary>
    public void Validate()
    {
        bool surfaces = SurfaceFunctions is { Count: > 0 };
        if (string.IsNullOrWhiteSpace(Function) && !surfaces)
            throw new ArgumentException("Enter the function g(x, y, z).");
        if (surfaces && SurfaceFunctions!.Keys.Any(s => s < 0 || s > 63))
            throw new ArgumentException("Surface ids must be 0 to 63.");
        if (!(Tolerance > 0 && Tolerance < 1))
            throw new ArgumentException("The tolerance must be between 0 and 1.");
        if (Rounds < 1 || Rounds > 20)
            throw new ArgumentException("Rounds must be 1 to 20.");
        if (!(MinEdgeFraction > 0 && MinEdgeFraction <= 1))
            throw new ArgumentException("The smallest edge must be between 0 and 1 cell.");
        if (MaxVertices < 1)
            throw new ArgumentException("The vertex limit must be positive.");
    }
}

/// <summary>
/// Result of <see cref="TetMesher.MeasureAdaptationAsync"/>: the range of g over the vertices and sample points, the
/// largest interpolation error relative to that range, the tetrahedra a round of adaptation would refine now (above the
/// tolerance and with an edge above the smallest), and the tetrahedra where g is undefined (NaN) somewhere. Errors: the
/// indicator of every tetrahedron relative to the range (NaN where undefined), e.g. for colouring the mesh by it.
/// With surface functions also the boundary triangles above the tolerance (MarkedTriangles; with an edge above the
/// smallest) and the largest triangle error relative to its surface's range (MaxSurfaceError). Without g (only surface
/// functions) Min and Max are NaN, Marked is 0 and Errors is null.
/// </summary>
public sealed record AdaptReport(double Min, double Max, double MaxError, int Marked, int Tetrahedra, int Undefined, double[]? Errors = null,
    int MarkedTriangles = 0, double MaxSurfaceError = 0);
