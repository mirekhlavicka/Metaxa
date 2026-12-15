namespace Metaxa.Meshing;

/// <summary>The result of <see cref="MeshDiagnostics.CheckAsync"/>.</summary>
/// <param name="Boundary">Pieces, χ, genus and pinches (non-manifold edges and vertices) of the boundary surface.</param>
/// <param name="OutsideTetrahedra">
/// Tetrahedra whose centroid lies outside the domain by more than a quarter of their longest edge: spikes and bridges
/// (a tetrahedron of a resolved surface is off by its chord error only, far less).
/// </param>
/// <param name="OutsideVolume">Their volume.</param>
/// <param name="Volume">The volume of the mesh.</param>
/// <param name="Examples">Centroids of the worst of them (largest distance over edge), for the message.</param>
/// <param name="WorstRatio">The largest distance of a centroid outside the domain over its tetrahedron's longest edge (0 if none is outside).</param>
public sealed record MeshDiagnosis(SurfaceTopology Boundary, int OutsideTetrahedra, double OutsideVolume, double Volume,
    IReadOnlyList<(double X, double Y, double Z)> Examples, double WorstRatio)
{
    /// <summary>A closed manifold boundary and no tetrahedron clearly outside.</summary>
    public bool IsClean => Boundary.IsClosedManifold && OutsideTetrahedra == 0;
}

/// <summary>
/// Checks a finished mesh against its domain: a separate step, never part of a build (it evaluates the leaves once at
/// every centroid, and the gradient where a centroid is outside).
/// </summary>
public static class MeshDiagnostics
{
    /// <summary>A centroid this far outside, relative to the tetrahedron's longest edge, marks a spike or bridge.</summary>
    public const double OutsideFraction = 0.25;

    public static async Task<MeshDiagnosis> CheckAsync(TetMesh mesh, Func<double, Task>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var boundary = SurfaceTopology.OfBoundary(mesh);
        var s = mesh.Settings;
        var domain = string.IsNullOrWhiteSpace(s.Constraints) ? null : DomainExpression.Parse(s.Constraints, s.Meshes);
        int n = mesh.TetrahedronCount, leaves = domain?.LeafCount ?? 0;
        double size = Math.Max(s.XMax - s.XMin, Math.Max(s.YMax - s.YMin, s.ZMax - s.ZMin));
        double step = 1e-6 * size;                           // central differences for leaves without an exact gradient
        var t4 = mesh.Tetrahedra;
        var (x, y, z) = (mesh.X, mesh.Y, mesh.Z);
        var value = new double[leaves];
        var outside = new double[leaves];
        var cat = new sbyte[leaves];
        int count = 0;
        double outsideVolume = 0, volume = 0, worstRatio = 0;
        var worst = new List<(double Ratio, double X, double Y, double Z)>();
        int report = Math.Max(1, n / 50);
        for (int t = 0; t < n; t++)
        {
            if (t % report == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (progress is not null) await progress((double)t / n);
            }
            int a = t4[4 * t], b = t4[4 * t + 1], c = t4[4 * t + 2], d = t4[4 * t + 3];
            double vol = Geometry.Volume6(x[a], y[a], z[a], x[b], y[b], z[b], x[c], y[c], z[c], x[d], y[d], z[d]) / 6;
            volume += vol;
            if (domain is null) continue;
            double cx = (x[a] + x[b] + x[c] + x[d]) / 4, cy = (y[a] + y[b] + y[c] + y[d]) / 4, cz = (z[a] + z[b] + z[c] + z[d]) / 4;
            for (int k = 0; k < leaves; k++)
            {
                value[k] = domain.EvaluateLeaf(k, cx, cy, cz);
                cat[k] = double.IsNaN(value[k]) ? (sbyte)2 : value[k] < 0 ? (sbyte)-1 : (sbyte)1;
            }
            if (domain.IsInside(cat)) continue;               // most centroids: one evaluation per leaf
            for (int k = 0; k < leaves; k++)
            {
                double gx, gy, gz;
                if (domain.HasGradient(k))
                {
                    var g = domain.EvaluateLeafGradient(k, cx, cy, cz);
                    (gx, gy, gz) = (g.X, g.Y, g.Z);
                }
                else
                {
                    gx = (domain.EvaluateLeaf(k, cx + step, cy, cz) - domain.EvaluateLeaf(k, cx - step, cy, cz)) / (2 * step);
                    gy = (domain.EvaluateLeaf(k, cx, cy + step, cz) - domain.EvaluateLeaf(k, cx, cy - step, cz)) / (2 * step);
                    gz = (domain.EvaluateLeaf(k, cx, cy, cz + step) - domain.EvaluateLeaf(k, cx, cy, cz - step)) / (2 * step);
                }
                double len = Math.Sqrt(gx * gx + gy * gy + gz * gz);
                // a vanishing gradient (the centre of x² + y² + z² - r², a ridge): no estimate, count it as far
                outside[k] = len > 0 ? value[k] / len : value[k] == 0 ? 0 : Math.CopySign(double.PositiveInfinity, value[k]);
            }
            double distance = domain.OutsideDistance(outside);
            if (!(distance > 0)) continue;                    // NaN: an undefined region, not judged here
            double longest = 0;
            ReadOnlySpan<int> v = [a, b, c, d];
            for (int i = 0; i < 4; i++)
                for (int j = i + 1; j < 4; j++)
                {
                    double dx = x[v[i]] - x[v[j]], dy = y[v[i]] - y[v[j]], dz = z[v[i]] - z[v[j]];
                    longest = Math.Max(longest, dx * dx + dy * dy + dz * dz);
                }
            longest = Math.Sqrt(longest);
            worstRatio = Math.Max(worstRatio, distance / longest);
            if (distance <= OutsideFraction * longest) continue;
            count++;
            outsideVolume += vol;
            worst.Add((distance / longest, cx, cy, cz));
            if (worst.Count > 64)
            {
                worst.Sort((p, q) => q.Ratio.CompareTo(p.Ratio));
                worst.RemoveRange(5, worst.Count - 5);
            }
        }
        worst.Sort((p, q) => q.Ratio.CompareTo(p.Ratio));
        var examples = worst.Take(5).Select(w => (w.X, w.Y, w.Z)).ToList();
        if (progress is not null) await progress(1);
        return new MeshDiagnosis(boundary, count, outsideVolume, volume, examples, worstRatio);
    }
}
