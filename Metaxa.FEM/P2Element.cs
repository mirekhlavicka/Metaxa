namespace Metaxa.FEM;

/// <summary>
/// The quadratic (P2) tetrahedron and triangle: shape functions in barycentric coordinates, the isoparametric map from the
/// 10 (6) node positions, and quadrature rules. Local nodes: the 4 (3) vertices, then the edge midpoints in the order of
/// <see cref="TetEdges"/> (<see cref="TriEdges"/>).
/// </summary>
public static class P2Element
{
    /// <summary>Local edges of a tetrahedron: node 4 + k is the midpoint of edge k.</summary>
    public static readonly (int A, int B)[] TetEdges = [(0, 1), (0, 2), (0, 3), (1, 2), (1, 3), (2, 3)];

    /// <summary>Local edges of a triangle (a, b, c): node 3 + k is the midpoint of edge k.</summary>
    public static readonly (int A, int B)[] TriEdges = [(0, 1), (1, 2), (2, 0)];

    /// <summary>A quadrature point: weight as a fraction of the reference measure, and barycentric coordinates.</summary>
    public readonly record struct Point(double W, double L0, double L1, double L2, double L3);

    /// <summary>Keast's 11-point rule for the tetrahedron, exact for degree 4 (one negative weight); weights sum to 1.</summary>
    public static readonly Point[] Tet11 = BuildTet11();

    /// <summary>Dunavant's 6-point rule for the triangle, exact for degree 4 (L3 unused); weights sum to 1.</summary>
    public static readonly Point[] Tri6 =
    [
        new(0.223381589678011, 0.108103018168070, 0.445948490915965, 0.445948490915965, 0),
        new(0.223381589678011, 0.445948490915965, 0.108103018168070, 0.445948490915965, 0),
        new(0.223381589678011, 0.445948490915965, 0.445948490915965, 0.108103018168070, 0),
        new(0.109951743655322, 0.816847572980459, 0.091576213509771, 0.091576213509771, 0),
        new(0.109951743655322, 0.091576213509771, 0.816847572980459, 0.091576213509771, 0),
        new(0.109951743655322, 0.091576213509771, 0.091576213509771, 0.816847572980459, 0),
    ];

    private static Point[] BuildTet11()
    {
        var r = new List<Point> { new(-0.0789333333333333, 0.25, 0.25, 0.25, 0.25) };
        const double a1 = 0.0714285714285714, b1 = 0.785714285714286, w1 = 0.0457333333333333;
        r.Add(new(w1, b1, a1, a1, a1)); r.Add(new(w1, a1, b1, a1, a1)); r.Add(new(w1, a1, a1, b1, a1)); r.Add(new(w1, a1, a1, a1, b1));
        const double a2 = 0.399403576166799, b2 = 0.100596423833201, w2 = 0.149333333333333;
        Span<double> l = stackalloc double[4];
        foreach (var (i, j) in TetEdges)
        {
            for (int k = 0; k < 4; k++) l[k] = k == i || k == j ? a2 : b2;
            r.Add(new(w2, l[0], l[1], l[2], l[3]));
        }
        return [.. r];
    }

    /// <summary>
    /// The 10 shape functions at barycentric (l0..l3) and their derivatives with respect to the reference coordinates
    /// (ξ, η, ζ) = (l1, l2, l3).
    /// </summary>
    public static void TetShape(double l0, double l1, double l2, double l3, Span<double> n, Span<double> dxi, Span<double> deta, Span<double> dzeta)
    {
        Span<double> l = [l0, l1, l2, l3];
        // d l_i / d(ξ, η, ζ)
        ReadOnlySpan<double> gx = [-1, 1, 0, 0], gy = [-1, 0, 1, 0], gz = [-1, 0, 0, 1];
        for (int i = 0; i < 4; i++)
        {
            n[i] = l[i] * (2 * l[i] - 1);
            double d = 4 * l[i] - 1;
            dxi[i] = d * gx[i]; deta[i] = d * gy[i]; dzeta[i] = d * gz[i];
        }
        for (int k = 0; k < 6; k++)
        {
            var (a, b) = TetEdges[k];
            n[4 + k] = 4 * l[a] * l[b];
            dxi[4 + k] = 4 * (l[b] * gx[a] + l[a] * gx[b]);
            deta[4 + k] = 4 * (l[b] * gy[a] + l[a] * gy[b]);
            dzeta[4 + k] = 4 * (l[b] * gz[a] + l[a] * gz[b]);
        }
    }

    /// <summary>The 6 shape functions of the triangle at barycentric (la, lb, lc) and their derivatives along s = lb, t = lc.</summary>
    public static void TriShape(double la, double lb, double lc, Span<double> n, Span<double> ds, Span<double> dt)
    {
        Span<double> l = [la, lb, lc];
        ReadOnlySpan<double> gs = [-1, 1, 0], gt = [-1, 0, 1];
        for (int i = 0; i < 3; i++)
        {
            n[i] = l[i] * (2 * l[i] - 1);
            double d = 4 * l[i] - 1;
            ds[i] = d * gs[i]; dt[i] = d * gt[i];
        }
        for (int k = 0; k < 3; k++)
        {
            var (a, b) = TriEdges[k];
            n[3 + k] = 4 * l[a] * l[b];
            ds[3 + k] = 4 * (l[b] * gs[a] + l[a] * gs[b]);
            dt[3 + k] = 4 * (l[b] * gt[a] + l[a] * gt[b]);
        }
    }

    /// <summary>
    /// The map at a point of a tetrahedron with node positions (px, py, pz)[10]: the physical point, det J, and the
    /// physical gradients of the 10 shape functions (written into gx, gy, gz). Returns det J (≤ 0: the curved element is
    /// inverted there).
    /// </summary>
    public static double TetMap(ReadOnlySpan<double> px, ReadOnlySpan<double> py, ReadOnlySpan<double> pz,
        ReadOnlySpan<double> dxi, ReadOnlySpan<double> deta, ReadOnlySpan<double> dzeta,
        Span<double> gx, Span<double> gy, Span<double> gz)
    {
        // J = [∂x/∂ξ ∂x/∂η ∂x/∂ζ; ∂y/... ; ∂z/...]
        double j00 = 0, j01 = 0, j02 = 0, j10 = 0, j11 = 0, j12 = 0, j20 = 0, j21 = 0, j22 = 0;
        for (int i = 0; i < 10; i++)
        {
            j00 += px[i] * dxi[i]; j01 += px[i] * deta[i]; j02 += px[i] * dzeta[i];
            j10 += py[i] * dxi[i]; j11 += py[i] * deta[i]; j12 += py[i] * dzeta[i];
            j20 += pz[i] * dxi[i]; j21 += pz[i] * deta[i]; j22 += pz[i] * dzeta[i];
        }
        double c00 = j11 * j22 - j12 * j21, c01 = j12 * j20 - j10 * j22, c02 = j10 * j21 - j11 * j20;
        double c10 = j02 * j21 - j01 * j22, c11 = j00 * j22 - j02 * j20, c12 = j01 * j20 - j00 * j21;
        double c20 = j01 * j12 - j02 * j11, c21 = j02 * j10 - j00 * j12, c22 = j00 * j11 - j01 * j10;
        double det = j00 * c00 + j01 * c01 + j02 * c02;
        // ∇_ref N = Jᵀ ∇N, so ∇N = J⁻ᵀ ∇_ref N; J⁻¹ = Cᵀ / det (C the cofactor matrix), so J⁻ᵀ = C / det
        double inv = 1 / det;
        for (int i = 0; i < 10; i++)
        {
            double a = dxi[i], b = deta[i], c = dzeta[i];
            gx[i] = (c00 * a + c01 * b + c02 * c) * inv;
            gy[i] = (c10 * a + c11 * b + c12 * c) * inv;
            gz[i] = (c20 * a + c21 * b + c22 * c) * inv;
        }
        return det;
    }
}
