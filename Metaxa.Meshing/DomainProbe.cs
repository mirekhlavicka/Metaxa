namespace Metaxa.Meshing;

/// <summary>
/// Questions about points of a domain for the check and the repair of a finished mesh: outside or not, how far, which leaf bounds the
/// domain there, and whether a tetrahedron spans an empty gap between two opposite walls.
/// </summary>
internal sealed class DomainProbe(DomainExpression domain, double step)
{
    /// <summary>Unit gradients pointing against each other more than this (120°) belong to opposite walls.</summary>
    private const double Opposite = -0.5;

    /// <summary>A centroid outside by less than this fraction of the longest edge is taken for a chord, not for a gap.</summary>
    private const double GapFraction = 0.01;

    private readonly double[] _distance = new double[domain.LeafCount];
    private readonly sbyte[] _category = new sbyte[domain.LeafCount];

    /// <summary>One evaluation per leaf, no gradients. An undefined leaf counts as outside of it, as in the mesher.</summary>
    public bool IsOutside(double x, double y, double z)
    {
        for (int k = 0; k < _category.Length; k++)
        {
            double g = domain.EvaluateLeaf(k, x, y, z);
            _category[k] = double.IsNaN(g) ? (sbyte)2 : g < 0 ? (sbyte)-1 : (sbyte)1;
        }
        return !domain.IsInside(_category);
    }

    private (double X, double Y, double Z) Gradient(int k, double x, double y, double z)
    {
        if (domain.HasGradient(k))
        {
            var g = domain.EvaluateLeafGradient(k, x, y, z);
            return (g.X, g.Y, g.Z);
        }
        double inv = 1 / (2 * step);
        return ((domain.EvaluateLeaf(k, x + step, y, z) - domain.EvaluateLeaf(k, x - step, y, z)) * inv,
                (domain.EvaluateLeaf(k, x, y + step, z) - domain.EvaluateLeaf(k, x, y - step, z)) * inv,
                (domain.EvaluateLeaf(k, x, y, z + step) - domain.EvaluateLeaf(k, x, y, z - step)) * inv);
    }

    /// <summary>
    /// The distance estimate from the domain (&gt; 0 outside, NaN where undefined) and the leaf that bounds the domain there (-1 if
    /// undefined). A vanishing gradient (a ridge) gives no estimate and counts as far.
    /// </summary>
    public double Outside(double x, double y, double z, out int leaf)
    {
        for (int k = 0; k < _distance.Length; k++)
        {
            double g = domain.EvaluateLeaf(k, x, y, z);
            var (gx, gy, gz) = Gradient(k, x, y, z);
            double n = Math.Sqrt(gx * gx + gy * gy + gz * gz);
            _distance[k] = n > 0 ? g / n : g == 0 ? 0 : Math.CopySign(double.PositiveInfinity, g);
        }
        double outside = domain.OutsideDistance(_distance);
        leaf = -1;
        double best = double.PositiveInfinity;
        for (int k = 0; k < _distance.Length; k++)
        {
            double diff = Math.Abs(Math.Abs(_distance[k]) - Math.Abs(outside));
            if (diff < best) { best = diff; leaf = k; }
        }
        return outside;
    }

    /// <summary>
    /// Is the tetrahedron a bridge or a spike? Its centroid is outside, and either far (more than
    /// <see cref="MeshDiagnostics.OutsideFraction"/> of the longest edge), or its vertices are at two opposite walls of one leaf:
    /// then it fills a gap narrower than itself, where a centroid is never far from the domain.
    /// </summary>
    /// <param name="ratio">The centroid's distance outside over the longest edge (0 if inside).</param>
    public bool IsBridge(double[] x, double[] y, double[] z, int a, int b, int c, int d, out double ratio)
    {
        ratio = 0;
        double cx = (x[a] + x[b] + x[c] + x[d]) / 4, cy = (y[a] + y[b] + y[c] + y[d]) / 4, cz = (z[a] + z[b] + z[c] + z[d]) / 4;
        if (!IsOutside(cx, cy, cz)) return false;              // most tetrahedra end here
        double distance = Outside(cx, cy, cz, out _);
        if (!(distance > 0)) return false;                     // NaN: an undefined region, not judged here
        ReadOnlySpan<int> v = [a, b, c, d];
        double longest = 0;
        for (int i = 0; i < 4; i++)
            for (int j = i + 1; j < 4; j++)
            {
                double dx = x[v[i]] - x[v[j]], dy = y[v[i]] - y[v[j]], dz = z[v[i]] - z[v[j]];
                longest = Math.Max(longest, dx * dx + dy * dy + dz * dz);
            }
        longest = Math.Sqrt(longest);
        ratio = distance / longest;
        if (ratio > MeshDiagnostics.OutsideFraction) return true;
        if (ratio < GapFraction) return false;

        Span<int> leaf = stackalloc int[4];
        Span<double> n = stackalloc double[12];
        for (int i = 0; i < 4; i++)
        {
            (n[3 * i], n[3 * i + 1], n[3 * i + 2]) = Outward(x[v[i]], y[v[i]], z[v[i]], GapFraction * longest, out leaf[i]);
            for (int j = 0; j < i; j++)
                if (leaf[i] >= 0 && leaf[i] == leaf[j]
                    && n[3 * i] * n[3 * j] + n[3 * i + 1] * n[3 * j + 1] + n[3 * i + 2] * n[3 * j + 2] < Opposite) return true;
        }
        return false;
    }

    /// <summary>
    /// The outward unit direction at the wall nearest to a point of the mesh, and its leaf (-1 if there is none to trust: a step
    /// <paramref name="eps"/> beyond the wall must be outside; where triangles of overlapping shells cross each other it may not be).
    /// </summary>
    private (double X, double Y, double Z) Outward(double x, double y, double z, double eps, out int leaf)
    {
        double distance = Outside(x, y, z, out leaf);
        if (leaf < 0 || !double.IsFinite(distance)) { leaf = -1; return default; }
        double old = _distance[leaf];
        _distance[leaf] = old + eps;
        double sign = domain.OutsideDistance(_distance) >= distance ? 1 : -1;      // a leaf "g > 0" is outside where g is small
        _distance[leaf] = old;
        var (gx, gy, gz) = Gradient(leaf, x, y, z);
        double len = sign * Math.Sqrt(gx * gx + gy * gy + gz * gz);
        (gx, gy, gz) = (gx / len, gy / len, gz / len);
        double step = Math.Max(0, -distance) + eps;
        if (double.IsFinite(gx + gy + gz) && IsOutside(x + step * gx, y + step * gy, z + step * gz)) return (gx, gy, gz);
        leaf = -1;
        return default;
    }

    /// <summary>
    /// Does the segment from a point on the surface (t = 0) to another point (t = 1) start through an empty gap and enter the domain
    /// again? Then <paramref name="entry"/> is the parameter where it does (1: only at the end).
    /// </summary>
    public bool CrossesGap(double ax, double ay, double az, double bx, double by, double bz, out double entry)
    {
        entry = 0;
        bool Out(double t) => IsOutside(ax + t * (bx - ax), ay + t * (by - ay), az + t * (bz - az));
        if (!Out(0.05)) return false;                          // it starts inside its own wall
        double lo = 0.05, hi = 1;
        foreach (double t in (ReadOnlySpan<double>)[0.15, 0.3, 0.45, 0.6, 0.75, 0.9])
            if (Out(t)) lo = t; else { hi = t; break; }
        if (hi == 1) { entry = 1; return true; }
        for (int i = 0; i < 20; i++) { double m = 0.5 * (lo + hi); if (Out(m)) lo = m; else hi = m; }
        entry = hi;
        return true;
    }
}
