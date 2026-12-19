namespace Metaxa.Meshing;

/// <summary>
/// The result of <see cref="TetMesher"/>: a conforming tetrahedral mesh of the domain.
///  - tetrahedra are positively oriented (<see cref="Geometry.Volume6"/> &gt; 0 unless degenerate);
///  - boundary faces are oriented with the normal pointing out of the domain;
///  - surfaces are numbered 0..63: 0..57 the leaves of the expression (g_k = 0), 58..63 the faces of the box
///    (<see cref="BoxXMin"/> ...). <see cref="VertexFlags"/> has bit s set when the vertex lies on the boundary
///    part of surface s: one bit = on a face of the domain, two bits = on an edge (where two surfaces meet),
///    three or more = a corner.
/// </summary>
public sealed class TetMesh
{
    public const int BoxXMin = 58, BoxXMax = 59, BoxYMin = 60, BoxYMax = 61, BoxZMin = 62, BoxZMax = 63;
    public const int NoSurface = -1;

    public required double[] X { get; init; }
    public required double[] Y { get; init; }
    public required double[] Z { get; init; }
    public required ulong[] VertexFlags { get; init; }

    /// <summary>4 vertex ids per tetrahedron.</summary>
    public required int[] Tetrahedra { get; init; }

    /// <summary>3 vertex ids per boundary face (outward normal).</summary>
    public required int[] BoundaryFaces { get; init; }

    /// <summary>Surface id of each boundary face, or <see cref="NoSurface"/>.</summary>
    public required int[] FaceSurface { get; init; }

    /// <summary>Text of each surface id (64 entries, null where unused), e.g. "x*x + y*y + z*z = 1" or "x = -1".</summary>
    public required string?[] SurfaceLabels { get; init; }

    public required MeshStatistics Statistics { get; init; }

    /// <summary>The settings the mesh was built with (the refinement needs the inequalities and the box).</summary>
    public required MeshSettings Settings { get; init; }

    public int VertexCount => X.Length;
    public int TetrahedronCount => Tetrahedra.Length / 4;
    public int BoundaryFaceCount => FaceSurface.Length;

    /// <summary>Mean ratio quality of tetrahedron t (1 = regular, -1 = inverted).</summary>
    public double Quality(int t)
    {
        int a = Tetrahedra[t * 4], b = Tetrahedra[t * 4 + 1], c = Tetrahedra[t * 4 + 2], d = Tetrahedra[t * 4 + 3];
        return Geometry.MeanRatio(X[a], Y[a], Z[a], X[b], Y[b], Z[b], X[c], Y[c], Z[c], X[d], Y[d], Z[d]);
    }
}

/// <summary>Numbers about the mesh and how it was made.</summary>
public sealed record MeshStatistics
{
    public int Vertices { get; init; }
    public int Tetrahedra { get; init; }
    public int BoundaryFaces { get; init; }
    public int EdgeVertices { get; init; }
    public int CornerVertices { get; init; }

    public double MinQuality { get; init; }
    public double MeanQuality { get; init; }
    public int BelowQuality01 { get; init; }
    public int BelowQuality03 { get; init; }
    public int Inverted { get; init; }
    public double MinDihedralDegrees { get; init; }
    public double MaxDihedralDegrees { get; init; }

    /// <summary>Tetrahedra with a dihedral angle below 10° (bad conditioning of the stiffness matrix).</summary>
    public int DihedralBelow10 { get; init; }

    /// <summary>Tetrahedra with a dihedral angle above 165° (bad accuracy of the gradient).</summary>
    public int DihedralAbove165 { get; init; }

    /// <summary>Boundary triangles: worst / mean quality (4√3·area / Σ l²), smallest angle, counts below 20° and 30°.</summary>
    public double MinBoundaryTriangleQuality { get; init; }
    public double MeanBoundaryTriangleQuality { get; init; }
    public double MinBoundaryAngleDegrees { get; init; }
    public int BoundaryAngleBelow20 { get; init; }
    public int BoundaryAngleBelow30 { get; init; }

    /// <summary>Vertices found on a surface because a root lay on them up to rounding (no move, no new vertex).</summary>
    public int Touched { get; init; }
    /// <summary>Corners the cut missed (a boundary face cutting them off), restored on the vertex nearest to them.</summary>
    public int CornersRestored { get; init; }
    /// <summary>Pieces of a cut whose computed volume was not positive (should be 0: the cut points stay strictly inside their edges).</summary>
    public int CutNonPositive { get; init; }
    public int Snapped { get; init; }
    public int CutPoints { get; init; }
    public int RepairSplits { get; init; }
    public int Flips23 { get; init; }
    public int Flips32 { get; init; }
    public int EdgeRemovals { get; init; }
    public int BoundaryFlips { get; init; }
    public int Collapses { get; init; }

    /// <summary>Background tetrahedra deleted before cutting (outside, no surface near them).</summary>
    public int PrunedTetrahedra { get; init; }

    /// <summary>
    /// Reveal small features: tetrahedra checked closer (near a surface), tetrahedra marked for refinement (a hidden
    /// surface, a feature with too few vertices, or, with the curvature criterion, a bending surface: RevealBent), edges
    /// split, time.
    /// </summary>
    public int RevealCandidates { get; init; }
    public int RevealConfirmed { get; init; }
    public int RevealBent { get; init; }
    public int RevealSplits { get; init; }
    public double RevealMilliseconds { get; init; }

    /// <summary>Leaf evaluations made by revealing small features (a gradient counts 3): the cost for an expensive leaf.</summary>
    public long RevealEvaluations { get; init; }

    /// <summary>Background vertices far from a distance leaf's surface (sdf of a mesh) that got a bound instead of an evaluation.</summary>
    public int FarSkipped { get; init; }

    /// <summary>
    /// Worst chord deviation δ/L of the boundary edges (distance of the edge midpoint from the exact surface divided by the
    /// edge length), on one surface and on curves where two surfaces meet. Measured by the refinement only (it costs about as
    /// much as a smoothing pass); null otherwise. See <see cref="TetMesher.MeasureDeviationAsync"/>.
    /// </summary>
    public double? MaxSurfaceDeviation { get; init; }
    public double? MaxCurveDeviation { get; init; }

    /// <summary>Curvature refinement (<see cref="TetMesher.RefineAsync"/>): edges split, rounds done, time; 0 when not refined.</summary>
    public int RefineSplits { get; init; }
    public int RefineRounds { get; init; }
    public double RefineMilliseconds { get; init; }

    /// <summary>Adaptation to a function (<see cref="TetMesher.AdaptAsync"/>): edges split, rounds done, time; 0 when not adapted.</summary>
    public int AdaptSplits { get; init; }
    public int AdaptRounds { get; init; }
    public double AdaptMilliseconds { get; init; }
    public double Milliseconds { get; init; }
}
