using System.Numerics;

namespace Metaxa.Meshing;

public static partial class TetMesher
{
    /// <summary>
    /// Projection of points onto the exact surfaces of a mesh's domain (leaves and box faces), for users of a finished mesh
    /// such as curved (isoparametric) finite elements: one surface = onto it, two = onto their intersection curve, three =
    /// the corner. The same min-norm Newton method the mesher uses for its boundary vertices.
    /// </summary>
    public sealed class Projector
    {
        private readonly Builder _b;

        public Projector(TetMesh mesh)
        {
            var s = mesh.Settings;
            var domain = string.IsNullOrWhiteSpace(s.Constraints) ? null : DomainExpression.Parse(s.Constraints, s.Meshes);
            _b = new Builder(domain, s, null, CancellationToken.None);
        }

        /// <summary>
        /// Moves the point onto all surfaces whose bits are set in <paramref name="surfaces"/> (1 to 3 of them). False if
        /// the projection did not converge (the point is left unchanged) or the mask is empty or has more than 3 bits.
        /// </summary>
        public bool Project(ulong surfaces, ref double x, ref double y, ref double z)
        {
            int n = BitOperations.PopCount(surfaces);
            if (n < 1 || n > 3) return false;
            Span<int> ids = stackalloc int[3];
            int k = 0;
            for (ulong rest = surfaces; rest != 0; rest &= rest - 1) ids[k++] = BitOperations.TrailingZeroCount(rest);
            return _b.ProjectPublic(ids[..n], ref x, ref y, ref z);
        }
    }

    private sealed partial class Builder
    {
        public bool ProjectPublic(ReadOnlySpan<int> surfaces, ref double x, ref double y, ref double z) => Project(surfaces, ref x, ref y, ref z);
    }
}
