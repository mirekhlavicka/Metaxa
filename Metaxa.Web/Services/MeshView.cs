using System.Runtime.InteropServices;
using Metaxa.Meshing;

namespace Metaxa.Web.Services;

public enum ClipAxis { None, X, Y, Z }

public enum ColorMode { Surface, Quality }

/// <summary>
/// Turns a <see cref="TetMesh"/> into triangles for the renderer. With a clip plane only the tetrahedra whose
/// centroid lies below it are kept, and the faces between kept and dropped tetrahedra show the inside of the mesh.
/// Face neighbours are found once per mesh, so moving the clip plane is a single pass over the tetrahedra.
/// </summary>
public sealed class MeshView
{
    private readonly TetMesh _mesh;
    private readonly int[] _across;        // per tetrahedron face (t * 4 + f): neighbour tetrahedron, or -1
    private readonly int[] _surface;       // per tetrahedron face: surface id of a boundary face, else -1
    private readonly float[] _quality;     // per tetrahedron
    private readonly double[] _cx, _cy, _cz;

    public MeshView(TetMesh mesh)
    {
        _mesh = mesh;
        int nt = mesh.TetrahedronCount;
        var tets = mesh.Tetrahedra;

        _across = new int[nt * 4];
        _surface = new int[nt * 4];
        Array.Fill(_across, -1);
        Array.Fill(_surface, -1);

        var open = new Dictionary<(int, int, int), int>(nt * 2);
        for (int t = 0; t < nt; t++)
        {
            for (int f = 0; f < 4; f++)
            {
                var key = Key(tets[t * 4 + (f + 1) % 4], tets[t * 4 + (f + 2) % 4], tets[t * 4 + (f + 3) % 4]);
                if (open.Remove(key, out int other))
                {
                    _across[t * 4 + f] = other >> 2;
                    _across[other] = t;
                }
                else open[key] = t * 4 + f;
            }
        }

        var bf = mesh.BoundaryFaces;
        for (int i = 0; i < mesh.BoundaryFaceCount; i++)
            if (open.TryGetValue(Key(bf[i * 3], bf[i * 3 + 1], bf[i * 3 + 2]), out int code))
                _surface[code] = mesh.FaceSurface[i];

        _quality = new float[nt];
        _cx = new double[nt]; _cy = new double[nt]; _cz = new double[nt];
        for (int t = 0; t < nt; t++)
        {
            _quality[t] = (float)mesh.Quality(t);
            int a = tets[t * 4], b = tets[t * 4 + 1], c = tets[t * 4 + 2], d = tets[t * 4 + 3];
            _cx[t] = 0.25 * (mesh.X[a] + mesh.X[b] + mesh.X[c] + mesh.X[d]);
            _cy[t] = 0.25 * (mesh.Y[a] + mesh.Y[b] + mesh.Y[c] + mesh.Y[d]);
            _cz[t] = 0.25 * (mesh.Z[a] + mesh.Z[b] + mesh.Z[c] + mesh.Z[d]);
        }
    }

    private static (int, int, int) Key(int a, int b, int c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        return (a, b, c);
    }

    /// <summary>Faces drawn per surface id (with the current clip).</summary>
    public int[] SurfaceFaceCounts { get; } = new int[64];

    /// <summary>
    /// Triangles to draw: positions and colours (9 floats per triangle each) as raw bytes for scene.js.
    /// <paramref name="clip"/> is 0..1 across the box along <paramref name="axis"/>; <paramref name="flip"/> keeps the other side.
    /// </summary>
    public (byte[] Positions, byte[] Colors, int Triangles) Build(ClipAxis axis, double clip, bool flip, ColorMode mode, MeshSettings box)
    {
        int nt = _mesh.TetrahedronCount;
        var keep = new bool[nt];
        double[]? c = axis switch { ClipAxis.X => _cx, ClipAxis.Y => _cy, ClipAxis.Z => _cz, _ => null };
        var (lo, hi) = axis switch
        {
            ClipAxis.X => (box.XMin, box.XMax),
            ClipAxis.Y => (box.YMin, box.YMax),
            ClipAxis.Z => (box.ZMin, box.ZMax),
            _ => (0.0, 1.0),
        };
        double cut = lo + clip * (hi - lo);
        for (int t = 0; t < nt; t++)
            keep[t] = c is null || (flip ? c[t] >= cut : c[t] <= cut);

        Array.Clear(SurfaceFaceCounts);
        var positions = new List<float>();
        var colors = new List<float>();
        var tets = _mesh.Tetrahedra;
        var (x, y, z) = (_mesh.X, _mesh.Y, _mesh.Z);

        for (int t = 0; t < nt; t++)
        {
            if (!keep[t]) continue;
            for (int f = 0; f < 4; f++)
            {
                int nb = _across[t * 4 + f];
                if (nb >= 0 && keep[nb]) continue;     // inner face of the kept part

                int opposite = tets[t * 4 + f];
                int a = tets[t * 4 + (f + 1) % 4], b = tets[t * 4 + (f + 2) % 4], d = tets[t * 4 + (f + 3) % 4];
                if (Geometry.Volume6(x[a], y[a], z[a], x[b], y[b], z[b], x[d], y[d], z[d], x[opposite], y[opposite], z[opposite]) > 0)
                    (b, d) = (d, b);    // outward

                int surface = _surface[t * 4 + f];
                if (surface >= 0) SurfaceFaceCounts[surface]++;
                var (r, g, bl) = mode == ColorMode.Quality
                    ? QualityColor(_quality[t])
                    : surface >= 0 ? SurfaceColor(surface) : (0.62f, 0.64f, 0.67f);   // cut faces: grey

                foreach (int v in (ReadOnlySpan<int>)[a, b, d])
                {
                    positions.Add((float)x[v]); positions.Add((float)y[v]); positions.Add((float)z[v]);
                    colors.Add(r); colors.Add(g); colors.Add(bl);
                }
            }
        }
        return (ToBytes(positions), ToBytes(colors), positions.Count / 9);
    }

    private static byte[] ToBytes(List<float> values) => MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(values)).ToArray();

    // ------------------------------------------------------------------ colours (linear RGB, as three.js expects)

    private static readonly (float R, float G, float B)[] LeafPalette =
    [
        (0.93f, 0.45f, 0.18f), (0.20f, 0.55f, 0.90f), (0.35f, 0.78f, 0.38f), (0.85f, 0.30f, 0.60f),
        (0.95f, 0.78f, 0.20f), (0.55f, 0.40f, 0.90f), (0.20f, 0.80f, 0.80f), (0.90f, 0.30f, 0.30f),
    ];

    /// <summary>Colour of a surface: leaves cycle through a palette, the box faces are muted blue-greys.</summary>
    public static (float R, float G, float B) SurfaceColor(int surface)
    {
        if (surface >= TetMesh.BoxXMin)
        {
            float shade = 0.30f + 0.04f * (surface - TetMesh.BoxXMin);
            return (shade, shade + 0.06f, shade + 0.14f);
        }
        var (r, g, b) = LeafPalette[surface % LeafPalette.Length];
        return (r * r, g * g, b * b);     // sRGB-ish → linear
    }

    public static string SurfaceCss(int surface)
    {
        var (r, g, b) = SurfaceColor(surface);
        return $"rgb({ToSrgb(r)}, {ToSrgb(g)}, {ToSrgb(b)})";
    }

    private static int ToSrgb(float linear) => (int)Math.Round(255 * Math.Sqrt(Math.Clamp(linear, 0, 1)));

    private static readonly (float R, float G, float B)[] QualityStops =
    [
        (0.843f, 0.188f, 0.153f), (0.988f, 0.553f, 0.349f), (0.996f, 0.878f, 0.545f), (0.851f, 0.937f, 0.545f), (0.102f, 0.596f, 0.314f),
    ];

    /// <summary>Red (bad, quality 0) … green (regular tetrahedron, quality 1), linear RGB.</summary>
    public static (float R, float G, float B) QualityColor(float q)
    {
        float t = Math.Clamp(q, 0, 1) * (QualityStops.Length - 1);
        int i = Math.Min((int)t, QualityStops.Length - 2);
        float f = t - i;
        var (a, b) = (QualityStops[i], QualityStops[i + 1]);
        float r = a.R + (b.R - a.R) * f, g = a.G + (b.G - a.G) * f, bl = a.B + (b.B - a.B) * f;
        return (r * r, g * g, bl * bl);
    }
}
