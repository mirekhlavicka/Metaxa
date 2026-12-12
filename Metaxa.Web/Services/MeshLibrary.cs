using System.Text.RegularExpressions;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Web.Services;

/// <summary>A triangle mesh the inequalities can use as sdf(name): its file in wwwroot/meshes and a description.</summary>
public sealed record MeshEntry(string Name, string File, string Description);

/// <summary>A loaded mesh: its distance function and what the panel shows about it.</summary>
public sealed record LoadedMesh(MeshEntry Entry, TriangleMeshDistance Sdf, bool Fitted)
{
    public string Info
    {
        get
        {
            var (lo, hi) = (Sdf.Min, Sdf.Max);
            string R(double v) => v.ToString("G3", System.Globalization.CultureInfo.InvariantCulture);
            return $"{Sdf.TriangleCount:N0} triangles{(Sdf.IsClosed ? "" : ", not closed (inside / outside unreliable near the holes)")}; "
                 + $"box [{R(lo.X)}, {R(hi.X)}] × [{R(lo.Y)}, {R(hi.Y)}] × [{R(lo.Z)}, {R(hi.Z)}]";
        }
    }
}

/// <summary>
/// The meshes for sdf(name, x, y, z): STL files in wwwroot/meshes, fetched when a build first names them and kept
/// (one copy as in the file, one fitted to the cube [-1, 1]³). Scoped: one per app.
/// </summary>
public sealed class MeshLibrary(HttpClient http)
{
    public static readonly MeshEntry[] All =
    [
        new("bunny", "meshes/bunny.stl", "Stanford bunny"),
        new("bear", "meshes/bear.stl", "Bear"),
        new("polarbear", "meshes/polarbear.stl", "Polar bear"),
        new("teddy", "meshes/teddy.stl", "Teddy bear"),
        new("cat", "meshes/cat.stl", "Cat (4.6 MB)"),
        new("penguin", "meshes/penguin.stl", "Penguin (11 MB)"),
        new("shrek", "meshes/shrek.stl", "Shrek head"),
        new("pear", "meshes/pear.stl", "Pear (7 MB)"),
    ];

    private readonly Dictionary<(string, bool), LoadedMesh> _loaded = [];

    // sdf ( name  or  sdf ( 'name'  (the compiler checks the rest)
    private static readonly Regex SdfCall = new(@"\bsdf\s*\(\s*['""]?([A-Za-z_]\w*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static MeshEntry? Find(string name) => All.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The mesh, fetched and prepared on first use. Throws <see cref="FormatException"/> for an unknown name.</summary>
    public async Task<LoadedMesh> GetAsync(string name, bool fit, CancellationToken ct = default)
    {
        var entry = Find(name) ?? throw new FormatException(
            $"There is no mesh '{name}': available are {string.Join(", ", All.Select(m => m.Name))}.");
        if (_loaded.TryGetValue((entry.Name, fit), out var known)) return known;
        byte[] data;
        try
        {
            data = await http.GetByteArrayAsync(entry.File, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException($"The mesh '{entry.Name}' could not be loaded: {ex.Message}", ex);
        }
        var mesh = Stl.Read(data);
        if (fit) mesh = mesh.FitToCube();
        var loaded = new LoadedMesh(entry, new TriangleMeshDistance(mesh.Vertices, mesh.Triangles), fit);
        _loaded[(entry.Name, fit)] = loaded;
        return loaded;
    }

    /// <summary>The meshes the constraints name in sdf(...), by name, for <see cref="Metaxa.Meshing.MeshSettings.Meshes"/>; null if none.</summary>
    public async Task<IReadOnlyDictionary<string, TriangleMeshDistance>?> ForConstraintsAsync(string constraints, bool fit, CancellationToken ct = default)
    {
        Dictionary<string, TriangleMeshDistance>? result = null;
        foreach (Match m in SdfCall.Matches(constraints ?? ""))
        {
            string name = m.Groups[1].Value;
            if (result?.ContainsKey(name) == true) continue;
            result ??= new(StringComparer.OrdinalIgnoreCase);
            result[name] = (await GetAsync(name, fit, ct)).Sdf;
        }
        return result;
    }
}
