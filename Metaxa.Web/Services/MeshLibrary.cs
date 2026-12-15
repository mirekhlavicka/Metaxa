using System.Text.RegularExpressions;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Web.Services;

/// <summary>
/// A triangle mesh the inequalities can use as sdf(name): a file in wwwroot/meshes, or (with <paramref name="Data"/>)
/// a file of the user's, read in the browser and kept until the page is reloaded.
/// </summary>
public sealed record MeshEntry(string Name, string File, string Description, TriangleMesh? Data = null)
{
    public bool IsUser => Data is not null;
}

/// <summary>A loaded mesh: its distance function and what the panel shows about it.</summary>
public sealed record LoadedMesh(MeshEntry Entry, TriangleMesh Mesh, TriangleMeshDistance Sdf, bool Fitted)
{
    /// <summary>The result of the Check button, kept with the mesh (the check is a separate step, never part of a build).</summary>
    public MeshCheckResult? Check { get; set; }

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
/// (one copy as in the file, one fitted to the cube [-1, 1]³), and the user's own STL files (<see cref="AddUser"/>),
/// read in the browser only: nothing is uploaded, and they are gone after a reload. Scoped: one per app.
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
        new("michelinman", "meshes/michelinman.stl", "Michelin man (12 MB; overlapping parts: inside by winding number)"),
    ];

    /// <summary>Largest STL file the user may add (WebAssembly memory: the file, its parsed copy and the tree).</summary>
    public const long MaxUserFileBytes = 200L * 1024 * 1024;

    private readonly Dictionary<(string Name, bool Fit, bool Winding), LoadedMesh> _loaded = [];
    private readonly List<MeshEntry> _user = [];

    /// <summary>The built-in meshes, then the user's.</summary>
    public IEnumerable<MeshEntry> Entries => All.Concat(_user);

    // sdf ( name  or  sdf ( 'name'  (the compiler checks the rest)
    private static readonly Regex SdfCall = new(@"\bsdf\s*\(\s*['""]?([A-Za-z_]\w*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public MeshEntry? Find(string name) => Entries.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Adds the user's STL file (binary or ASCII) under a name made from the file name (see <see cref="ToIdentifier"/>),
    /// unique among all meshes. Throws <see cref="FormatException"/> if it is no STL.
    /// </summary>
    public MeshEntry AddUser(string fileName, byte[] data)
    {
        var mesh = Stl.Read(data);
        string name = Unique(ToIdentifier(Path.GetFileNameWithoutExtension(fileName)));
        var entry = new MeshEntry(name, fileName, $"your file {fileName} ({Size(data.Length)})", mesh);
        _user.Add(entry);
        return entry;
    }

    /// <summary>Renames one of the user's meshes; returns the error text, or null when done.</summary>
    public string? RenameUser(string name, string newName)
    {
        int i = _user.FindIndex(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return $"'{name}' is not one of your meshes.";
        newName = newName.Trim();
        if (newName == _user[i].Name) return null;
        if (ToIdentifier(newName) != newName.ToLowerInvariant() || newName.Length == 0)
            return "A name must start with a letter and contain only letters, digits and _ (not and, or, if, true, false).";
        if (!string.Equals(newName, name, StringComparison.OrdinalIgnoreCase) && Find(newName) is not null)
            return $"There is already a mesh '{newName}'.";
        Forget(_user[i].Name);
        _user[i] = _user[i] with { Name = newName };
        return null;
    }

    /// <summary>Removes one of the user's meshes.</summary>
    public void RemoveUser(string name)
    {
        Forget(name);
        _user.RemoveAll(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private void Forget(string name)
    {
        foreach (var key in _loaded.Keys.Where(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)).ToList())
            _loaded.Remove(key);
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase) { "and", "or", "not", "if", "in", "true", "false" };

    /// <summary>A file name as a name usable in sdf(name): lower case, letters, digits and _, starting with a letter.</summary>
    public static string ToIdentifier(string text)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in text.ToLowerInvariant())
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9')) sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
        }
        string name = sb.ToString().Trim('_');
        if (name.Length == 0) return "mesh";
        if (char.IsDigit(name[0])) name = "m_" + name;
        if (Reserved.Contains(name)) name += "_mesh";
        return name;
    }

    private string Unique(string name)
    {
        if (Find(name) is null) return name;
        for (int k = 2; ; k++)
            if (Find($"{name}_{k}") is null) return $"{name}_{k}";
    }

    private static string Size(long bytes) => bytes >= 1 << 20
        ? (bytes / 1048576.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " MB"
        : (bytes / 1024.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " kB";

    /// <summary>The mesh, fetched and prepared on first use. Throws <see cref="FormatException"/> for an unknown name.</summary>
    /// <param name="winding">Inside / outside by the winding number (<see cref="TriangleMeshDistance.UsesWindingNumber"/>).</param>
    public async Task<LoadedMesh> GetAsync(string name, bool fit, bool winding = false, CancellationToken ct = default)
    {
        var entry = Find(name) ?? throw new FormatException(
            $"There is no mesh '{name}': available are {string.Join(", ", Entries.Select(m => m.Name))}.");
        if (_loaded.TryGetValue((entry.Name, fit, winding), out var known)) return known;
        var mesh = entry.Data;
        if (mesh is null)
        {
            byte[] data;
            try
            {
                data = await http.GetByteArrayAsync(entry.File, ct);
            }
            catch (HttpRequestException ex)
            {
                throw new InvalidOperationException($"The mesh '{entry.Name}' could not be loaded: {ex.Message}", ex);
            }
            mesh = Stl.Read(data);
        }
        if (fit) mesh = mesh.FitToCube();
        var loaded = new LoadedMesh(entry, mesh, new TriangleMeshDistance(mesh.Vertices, mesh.Triangles, winding), fit);
        _loaded[(entry.Name, fit, winding)] = loaded;
        return loaded;
    }

    /// <summary>The meshes the constraints name in sdf(...), by name, for <see cref="Metaxa.Meshing.MeshSettings.Meshes"/>; null if none.</summary>
    public async Task<IReadOnlyDictionary<string, TriangleMeshDistance>?> ForConstraintsAsync(string constraints, bool fit, bool winding, CancellationToken ct = default)
    {
        Dictionary<string, TriangleMeshDistance>? result = null;
        foreach (Match m in SdfCall.Matches(constraints ?? ""))
        {
            string name = m.Groups[1].Value;
            if (result?.ContainsKey(name) == true) continue;
            result ??= new(StringComparer.OrdinalIgnoreCase);
            result[name] = (await GetAsync(name, fit, winding, ct)).Sdf;
        }
        return result;
    }
}
