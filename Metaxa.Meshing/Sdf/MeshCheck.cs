namespace Metaxa.Meshing.Sdf;

/// <summary>
/// The result of <see cref="MeshCheck.CheckAsync"/>: is a triangle mesh a valid solid for <c>sdf(name)</c>?
/// </summary>
/// <param name="Topology">Pieces, χ, genus, open and non-manifold edges and vertices of the triangle surface.</param>
/// <param name="Samples">Lattice cells along the longest side of the sampled box.</param>
/// <param name="SignChanges">Lattice edges whose ends have opposite signs (the surface crosses them).</param>
/// <param name="SignJumps">
/// Of those, edges where |g(a)| + |g(b)| exceeds the edge length, on the edge or on a bisected part of it: impossible for a true signed distance (it changes by
/// at most the distance moved and is zero where the sign changes). The sign jumps there without a surface: the mesh has
/// overlapping or self-intersecting parts, inner shells, or wrongly oriented triangles.
/// </param>
/// <param name="JumpExamples">A few midpoints of such edges, for the message.</param>
public sealed record MeshCheckResult(SurfaceTopology Topology, int Samples, int SignChanges, int SignJumps,
    IReadOnlyList<(double X, double Y, double Z)> JumpExamples)
{
    /// <summary>Closed, manifold and with a consistent sign: the signed distance is a valid leaf.</summary>
    public bool IsValidSolid => Topology.IsClosedManifold && SignJumps == 0;
}

/// <summary>
/// Checks a triangle mesh before it is used as <c>sdf(name)</c>. A separate step, not part of any build: the mesher
/// trusts the mesh. The topology comes from the triangles; the sign is sampled on a lattice of cubic cells over the
/// bounding box (5 % margin) with about <c>points</c> points, whatever the shape (a tall thin figure gets finer cells
/// than a cube: the Michelin man's overlaps in the hands were missed with a fixed 48 cells along the longest side),
/// plus a few bisections of each edge the surface crosses.
/// </summary>
public static class MeshCheck
{
    /// <summary>Bisections of each edge where the sign changes (a few extra queries per crossing).</summary>
    private const int BisectSteps = 8;

    public static async Task<MeshCheckResult> CheckAsync(TriangleMesh mesh, TriangleMeshDistance sdf, int points = 100_000,
        Func<double, Task>? progress = null, CancellationToken cancellationToken = default)
    {
        var topology = SurfaceTopology.Of(mesh.VertexCount, mesh.Triangles);
        var (lo, hi) = (sdf.Min, sdf.Max);
        double size = Math.Max(hi.X - lo.X, Math.Max(hi.Y - lo.Y, hi.Z - lo.Z));
        if (!(size > 0)) return new MeshCheckResult(topology, 0, 0, 0, []);
        double margin = 0.05 * size;
        double sx = hi.X - lo.X + 2 * margin, sy = hi.Y - lo.Y + 2 * margin, sz = hi.Z - lo.Z + 2 * margin;
        double h = Math.Max(Math.Cbrt(sx * sy * sz / Math.Max(points, 8)), (size + 2 * margin) / 400);   // cubic cells, at most 400 along a side
        int samples = (int)Math.Round((size + 2 * margin) / h);
        int nx = Math.Max(1, (int)Math.Ceiling((hi.X - lo.X + 2 * margin) / h));
        int ny = Math.Max(1, (int)Math.Ceiling((hi.Y - lo.Y + 2 * margin) / h));
        int nz = Math.Max(1, (int)Math.Ceiling((hi.Z - lo.Z + 2 * margin) / h));
        double x0 = (lo.X + hi.X - nx * h) / 2, y0 = (lo.Y + hi.Y - ny * h) / 2, z0 = (lo.Z + hi.Z - nz * h) / 2;

        // two planes of values at a time: the edges within plane i and between planes i-1 and i
        var previous = new double[(ny + 1) * (nz + 1)];
        var current = new double[(ny + 1) * (nz + 1)];
        int changes = 0, jumps = 0;
        var examples = new List<(double, double, double)>();

        // A sign change on an edge of length l: a true surface has |g(a)| + |g(b)| <= l on the edge and on every part
        // of it that still holds the change. A jump at distance d from the surface keeps |g(a)| + |g(b)| near 2d while
        // the part shrinks: BisectSteps bisections find jumps down to d of about l / 2^(BisectSteps+1), however thin
        // the overlapping layer is (the lattice alone missed the Michelin man's at 48 cells).
        void Edge(double a, double b, double ax, double ay, double az, double bx, double by, double bz)
        {
            if (!(a * b < 0)) return;
            changes++;
            double l = h;
            for (int step = 0; ; step++)
            {
                if (Math.Abs(a) + Math.Abs(b) > l * (1 + 1e-9))
                {
                    jumps++;
                    if (examples.Count < 5) examples.Add(((ax + bx) / 2, (ay + by) / 2, (az + bz) / 2));
                    return;
                }
                if (step == BisectSteps) return;
                double mx = (ax + bx) / 2, my = (ay + by) / 2, mz = (az + bz) / 2, m = sdf.Signed(mx, my, mz);
                if (!double.IsFinite(m)) return;
                if (m * a < 0) (bx, by, bz, b) = (mx, my, mz, m);
                else (ax, ay, az, a) = (mx, my, mz, m);
                l /= 2;
                if (m == 0) return;
            }
        }

        for (int i = 0; i <= nx; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double x = x0 + i * h;
            for (int j = 0; j <= ny; j++)
                for (int k = 0; k <= nz; k++)
                    current[j * (nz + 1) + k] = sdf.Signed(x, y0 + j * h, z0 + k * h);
            for (int j = 0; j <= ny; j++)
                for (int k = 0; k <= nz; k++)
                {
                    double g = current[j * (nz + 1) + k], y = y0 + j * h, z = z0 + k * h;
                    if (i > 0) Edge(previous[j * (nz + 1) + k], g, x - h, y, z, x, y, z);
                    if (j > 0) Edge(current[(j - 1) * (nz + 1) + k], g, x, y - h, z, x, y, z);
                    if (k > 0) Edge(current[j * (nz + 1) + k - 1], g, x, y, z - h, x, y, z);
                }
            (previous, current) = (current, previous);
            if (progress is not null) await progress((double)(i + 1) / (nx + 1));
        }
        return new MeshCheckResult(topology, samples, changes, jumps, examples);
    }
}
