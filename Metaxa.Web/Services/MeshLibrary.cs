using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Metaxa.Meshing.Sdf;

namespace Metaxa.Web.Services;

/// <summary>
/// A triangle mesh the inequalities can use as sdf(name): a file in wwwroot/meshes, or (with <paramref name="Data"/>)
/// a file of the user's, read in the browser and kept until the page is reloaded; <paramref name="Bytes"/> is that file as
/// it was, for saving it to Google Drive.
/// </summary>
public sealed record MeshEntry(string Name, string File, string Description, TriangleMesh? Data = null, byte[]? Bytes = null)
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
/// The meshes for sdf(name, x, y, z): STL and PLY files in wwwroot/meshes (listed in index.json there), fetched when a build first names them and kept
/// (one copy as in the file, one fitted to the cube [-1, 1]³), and the user's own files (<see cref="AddUser"/>),
/// read in the browser and gone after a reload (only saving inputs to Google Drive uploads those they use). Scoped: one per app.
/// </summary>
public sealed class MeshLibrary(HttpClient http)
{
    public const string Folder = "meshes/";

    /// <summary>The built-in meshes in list order; empty if index.json could not be read.</summary>
    public static MeshEntry[] All { get; private set; } = [];

    /// <summary>Entries of index.json that are invalid ("entry 3: message"); they are left out.</summary>
    public static IReadOnlyList<string> LoadErrors { get; private set; } = [];

    /// <summary>The mesh selected at the start ("" if there is none).</summary>
    public static string DefaultName => All.Length > 0 ? All[0].Name : "";

    /// <summary>
    /// Reads wwwroot/meshes/index.json (format in README.md there), so a mesh is added without recompiling. Only the
    /// list: the mesh files are fetched when used. To be called before <see cref="Examples.LoadAsync"/>, which checks the
    /// mesh names.
    /// </summary>
    public static async Task LoadAsync(HttpClient http)
    {
        MeshFile?[] files;
        try
        {
            files = await DataFiles.GetAsync(http, Folder + "index.json", ExampleJson.Default.MeshFileArray) ?? [];
        }
        catch (Exception e)
        {
            LoadErrors = [$"index.json: {DataFiles.Message(e)}"];
            return;
        }

        var (list, errors) = (new List<MeshEntry>(), new List<string>());
        for (int i = 0; i < files.Length; i++)
        {
            try
            {
                var entry = (files[i] ?? throw new FormatException("empty (null)")).ToEntry();
                if (list.Any(m => string.Equals(m.Name, entry.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new FormatException($"the name \"{entry.Name}\" is already used by another mesh");
                list.Add(entry);
            }
            catch (FormatException e)
            {
                errors.Add($"entry {i + 1}: {e.Message}");
            }
        }
        All = [.. list];
        LoadErrors = errors;
    }

    /// <summary>Largest mesh file the user may add (WebAssembly memory: the file, its parsed copy and the tree).</summary>
    public const long MaxUserFileBytes = 200L * 1024 * 1024;

    private readonly Dictionary<(string Name, bool Fit, bool Winding), LoadedMesh> _loaded = [];
    private readonly List<MeshEntry> _user = [];

    /// <summary>The built-in meshes, then the user's.</summary>
    public IEnumerable<MeshEntry> Entries => All.Concat(_user);

    // sdf ( name  or  sdf ( 'name'  (the compiler checks the rest)
    private static readonly Regex SdfCall = new(@"\bsdf\s*\(\s*['""]?([A-Za-z_]\w*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The meshes the constraints name in sdf(...).</summary>
    public static HashSet<string> NamesIn(string constraints)
        => new(SdfCall.Matches(constraints).Select(m => m.Groups[1].Value), StringComparer.OrdinalIgnoreCase);

    public MeshEntry? Find(string name) => Entries.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Adds the user's STL or PLY file (binary or ASCII) under a name made from the file name (see <see cref="ToIdentifier"/>),
    /// unique among all meshes. Throws <see cref="FormatException"/> if it is neither.
    /// </summary>
    public MeshEntry AddUser(string fileName, byte[] data)
    {
        var mesh = TriangleMeshFile.Read(data);
        string name = Unique(ToIdentifier(Path.GetFileNameWithoutExtension(fileName)));
        var entry = new MeshEntry(name, fileName, $"your file {fileName} ({Size(data.Length)})", mesh, data);
        _user.Add(entry);
        return entry;
    }

    /// <summary>
    /// Adds a mesh file saved with inputs under its own name (the file name). Another mesh of the user's that has the name
    /// now is kept under a new one, which is returned (else null). Throws <see cref="FormatException"/> for a bad file.
    /// </summary>
    public string? AddSaved(string fileName, byte[] data)
    {
        TriangleMeshFile.Read(data);                      // a bad file must not rename anything
        string name = ToIdentifier(Path.GetFileNameWithoutExtension(fileName));
        string? renamed = null;
        if (Find(name) is { IsUser: true } own) RenameUser(own.Name, renamed = Unique(name));
        AddUser(fileName, data);
        return renamed;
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

    public static string Size(long bytes) => bytes >= 1 << 20
        ? (bytes / 1048576.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " MB"
        : (bytes / 1024.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " kB";

    /// <summary>The mesh, fetched and prepared on first use. Throws <see cref="FormatException"/> for an unknown name.</summary>
    /// <param name="winding">Inside / outside by the winding number (<see cref="TriangleMeshDistance.UsesWindingNumber"/>).</param>
    public async Task<LoadedMesh> GetAsync(string name, bool fit, bool winding = false, CancellationToken ct = default)
    {
        var entry = Find(name) ?? throw new FormatException(
            $"There is no mesh '{name}': available are {string.Join(", ", Entries.Select(m => m.Name))}. A mesh of your own must be added again after a reload (Domain, Meshes), under this name.");
        if (_loaded.TryGetValue((entry.Name, fit, winding), out var known)) return known;
        var mesh = entry.Data;
        if (mesh is null)
        {
            byte[] data;
            try
            {
                data = await DataFiles.GetBytesAsync(http, entry.File, ct);
            }
            catch (HttpRequestException ex)
            {
                throw new InvalidOperationException($"The mesh '{entry.Name}' could not be loaded: {ex.Message}", ex);
            }
            mesh = TriangleMeshFile.Read(data);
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

/// <summary>One entry of wwwroot/meshes/index.json as written; <see cref="ToEntry"/> checks it.</summary>
internal sealed class MeshFile
{
    public string? Name { get; set; }
    public string? File { get; set; }
    public string? Description { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    public MeshEntry ToEntry()
    {
        Unknown.ThrowIfAny("");
        if (string.IsNullOrWhiteSpace(Name)) throw new FormatException("\"name\" is missing");
        string name = Name.Trim();
        if (MeshLibrary.ToIdentifier(name) != name.ToLowerInvariant())
            throw new FormatException($"the name \"{name}\" cannot be used in sdf(name) (for example \"{MeshLibrary.ToIdentifier(name)}\" can)");
        if (string.IsNullOrWhiteSpace(File)) throw new FormatException($"\"file\" of \"{name}\" is missing");
        return new MeshEntry(name, MeshLibrary.Folder + File.Trim(), string.IsNullOrWhiteSpace(Description) ? name : Description.Trim());
    }
}
