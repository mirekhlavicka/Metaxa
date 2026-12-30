namespace Metaxa.Meshing;

/// <summary>The result of <see cref="MeshDiagnostics.CheckAsync"/>.</summary>
/// <param name="Boundary">Pieces, χ, genus and pinches (non-manifold edges and vertices) of the boundary surface.</param>
/// <param name="OutsideTetrahedra">
/// Spikes and bridges: tetrahedra whose centroid lies outside the domain by more than a quarter of their longest edge (a
/// tetrahedron of a resolved surface is off by its chord error only, far less), or outside at all with vertices at two
/// opposite walls: they fill a gap narrower than themselves.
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
        int n = mesh.TetrahedronCount;
        double size = Math.Max(s.XMax - s.XMin, Math.Max(s.YMax - s.YMin, s.ZMax - s.ZMin));
        var probe = domain is null ? null : new DomainProbe(domain, 1e-6 * size);      // step of the central differences
        var t4 = mesh.Tetrahedra;
        var (x, y, z) = (mesh.X, mesh.Y, mesh.Z);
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
            if (probe is null) continue;
            bool bridge = probe.IsBridge(x, y, z, a, b, c, d, out double ratio);
            worstRatio = Math.Max(worstRatio, ratio);
            if (!bridge) continue;
            count++;
            outsideVolume += vol;
            worst.Add((ratio, (x[a] + x[b] + x[c] + x[d]) / 4, (y[a] + y[b] + y[c] + y[d]) / 4, (z[a] + z[b] + z[c] + z[d]) / 4));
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
