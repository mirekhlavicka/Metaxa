namespace Metaxa.FEM;

/// <summary>Kind of a boundary condition on one surface.</summary>
public enum BoundaryKind
{
    /// <summary>k ∂u/∂n = g (flux into the domain is −g; g = 0 is insulated). The default on surfaces without a condition.</summary>
    Neumann,

    /// <summary>u = g.</summary>
    Dirichlet,

    /// <summary>k ∂u/∂n + α u = g.</summary>
    Robin,
}

/// <summary>
/// A boundary condition on one surface of the mesh, given by its label text (<see cref="Metaxa.Meshing.TetMesh.SurfaceLabels"/>,
/// e.g. "x*x + y*y + z*z = 0.81" or "z = -1"; spaces do not matter). The label survives rebuilds and refinement, an id would not.
/// </summary>
public sealed record BoundaryCondition
{
    public required string Surface { get; init; }
    public BoundaryKind Kind { get; init; } = BoundaryKind.Neumann;

    /// <summary>g(x, y, z) as a formula: the value (Dirichlet), the flux k ∂u/∂n (Neumann) or the right side (Robin).</summary>
    public string Value { get; init; } = "0";

    /// <summary>α ≥ 0 of a Robin condition, a constant.</summary>
    public double Alpha { get; init; } = 1;
}

/// <summary>
/// −∇·(k ∇u) = f in the domain, with a condition per surface; surfaces without one are Neumann 0 (insulated).
/// Without any Dirichlet or Robin part the solution exists only if ∫f + ∫g = 0; then the constant is fixed by a zero mean.
/// </summary>
public sealed record PoissonProblem
{
    /// <summary>Conductivity k &gt; 0 (a constant for now).</summary>
    public double Conductivity { get; init; } = 1;

    /// <summary>The right side f(x, y, z) as a formula.</summary>
    public string Source { get; init; } = "0";

    public IReadOnlyList<BoundaryCondition> Conditions { get; init; } = [];
}

/// <summary>Linear solver settings.</summary>
public sealed record SolverSettings
{
    /// <summary>The finite elements: linear, or quadratic with straight or curved (isoparametric) boundary edges.</summary>
    public Elements Elements { get; init; } = Elements.P1;

    public Preconditioner Preconditioner { get; init; } = Preconditioner.IncompleteCholesky;

    /// <summary>Stop when ‖r‖ ≤ tolerance · ‖b‖.</summary>
    public double Tolerance { get; init; } = 1e-10;

    public int MaxIterations { get; init; } = 10_000;

    /// <summary>Reverse Cuthill–McKee ordering of the unknowns (better locality and incomplete Cholesky).</summary>
    public bool Reorder { get; init; } = true;

    /// <summary>Tests only: solve the reduced system A x = b with this instead of conjugate gradients.</summary>
    internal Func<SparseMatrix, double[], double[]>? DirectSolver { get; init; }
}

public enum Preconditioner { None, Jacobi, IncompleteCholesky }

/// <summary>
/// P1: linear, nodes at the vertices. P2Straight: quadratic, nodes also at the edge midpoints on the straight edges (the
/// boundary stays the polyhedron of the mesh). P2Curved: as P2Straight, but the midpoint of an edge on the boundary lies on
/// the exact surface (or curve between two surfaces), and tetrahedra with such an edge are mapped isoparametrically.
/// </summary>
public enum Elements { P1, P2Straight, P2Curved }

/// <summary>The result: u at every vertex of the mesh, and numbers of the run.</summary>
public sealed record PoissonSolution
{
    /// <summary>u at the vertices.</summary>
    public required double[] U { get; init; }

    public Elements Elements { get; init; }

    /// <summary>P2: the mesh edges (2 vertex ids each), their midpoint nodes (positions, curved on the boundary) and u there.</summary>
    public int[] Edges { get; init; } = [];
    public double[] EdgeX { get; init; } = [];
    public double[] EdgeY { get; init; } = [];
    public double[] EdgeZ { get; init; } = [];
    public double[] EdgeU { get; init; } = [];

    /// <summary>P2: the 6 edge ids of each tetrahedron, in the order of <see cref="P2Element.TetEdges"/>.</summary>
    public int[] TetEdges { get; init; } = [];

    /// <summary>P2Curved: boundary edges whose midpoint was moved onto the exact geometry.</summary>
    public int CurvedEdges { get; init; }

    /// <summary>P2Curved: boundary edges left straight because bending them would make a tetrahedron (nearly) inverted.</summary>
    public int StraightenedEdges { get; init; }
    public int Unknowns { get; init; }
    public long NonZeros { get; init; }
    public int Iterations { get; init; }

    /// <summary>‖r‖ / ‖b‖ at the end.</summary>
    public double RelativeResidual { get; init; }
    public bool Converged { get; init; }

    /// <summary>No Dirichlet or Robin part: u is fixed up to a constant (made mean zero).</summary>
    public bool PureNeumann { get; init; }

    /// <summary>Pure Neumann: (∫f + ∫g) / (∫|f| + ∫|g|) of the discrete data, 0 when compatible. Otherwise 0.</summary>
    public double CompatibilityMismatch { get; init; }

    /// <summary>Surface labels named in the conditions that the mesh does not have.</summary>
    public IReadOnlyList<string> UnmatchedSurfaces { get; init; } = [];

    public double AssemblyMilliseconds { get; init; }
    public double SolveMilliseconds { get; init; }
}
