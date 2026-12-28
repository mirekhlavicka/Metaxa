using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Metaxa.FEM;
using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace Metaxa.Web.Services;

/// <summary>
/// A domain example (read from wwwroot/examples, see README.md there): its constraints, box and divisions; Reveal: it has
/// features smaller than a cell, and picking it turns on "reveal small features"; Mesh: it uses sdf of that mesh, fitted to
/// [-1, 1]³ (picking it turns on "scale to the cube" and sets "inside by winding number" to Winding); Halvings: the smallest
/// cell of reveal (h/2^Halvings), 0 = leave the choice alone; Curvature: turns on reveal's "also strongly curved surfaces";
/// Quality: turns on "quality mesh". Function: a function g for the Adapt tool (picking the example sets it, with
/// AdaptTolerance if not 0, and shows its levels after the build). Poisson: a problem for the FEM Poisson tool (picking the
/// example sets it); its conditions name surfaces by the labels the mesher gives this domain. Heat: the same for the FEM
/// heat tool. RefineFirst: the FEM panel advises the curvature refinement before solving.
/// </summary>
public sealed record Example
{
    public required string Name { get; init; }
    public string Constraints { get; init; } = "";
    public double[] Min { get; init; } = [-1, -1, -1];
    public double[] Max { get; init; } = [1, 1, 1];
    public int[] Divisions { get; init; } = [16, 16, 16];
    public bool Reveal { get; init; }
    public string? Mesh { get; init; }
    public bool Winding { get; init; }
    public int Halvings { get; init; }
    public bool Curvature { get; init; }
    public bool Quality { get; init; }
    public string? Function { get; init; }
    public double AdaptTolerance { get; init; }
    public PoissonProblem? Poisson { get; init; }
    public HeatExample? Heat { get; init; }
    public bool RefineFirst { get; init; }

    // Mostly in the user's saved files (SavedInputs); null = unchanged.
    public bool ScaleMeshes { get; init; } = true;
    public Elements? PoissonElements { get; init; }
    public RefineFile? Refine { get; init; }
    public AdaptFile? Adapt { get; init; }
    public AdaptFile? PoissonAdapt { get; init; }
    public AdaptFile? HeatAdapt { get; init; }

    /// <summary>Where the example menu shows it: general examples at the top level, the others in a submenu.</summary>
    public ExampleGroup Group => Heat is not null ? ExampleGroup.Heat
        : Poisson is not null ? ExampleGroup.Poisson
        : Mesh is not null ? ExampleGroup.Mesh
        : Reveal ? ExampleGroup.Reveal
        : Function is not null ? ExampleGroup.Adapt
        : Name.EndsWith("(refine)", StringComparison.Ordinal) ? ExampleGroup.Refine
        : ExampleGroup.General;

    /// <summary>The name without the group's suffix (" (refine)", " (reveal)", " (mesh)", " (adapt)", " (Poisson)", " (heat)"), for the submenu, which already says it.</summary>
    public string ShortName
    {
        get
        {
            int i = Name.LastIndexOf(" (", StringComparison.Ordinal);
            return Group == ExampleGroup.General || i <= 0 ? Name : Name[..i];
        }
    }
}

/// <summary>A problem for the heat tool with its times (from 0); Elements null: the user's choice stays.</summary>
public sealed record HeatExample(HeatProblem Problem, double EndTime, int Frames, int StepsPerFrame, Elements? Elements = null);

/// <summary>The groups of the example menu; all but General are submenus.</summary>
public enum ExampleGroup { General, Refine, Reveal, Mesh, Adapt, Poisson, Heat }

/// <summary>
/// The examples offered in the Domain panel (and by name in the address: ?example=Torus). They are data, not code:
/// wwwroot/examples/index.json lists the example files in menu order, one JSON file per example (format in README.md
/// there). <see cref="LoadAsync"/> reads them once at start-up, so an example is added or changed without recompiling.
/// </summary>
public static class Examples
{
    public const string Folder = "examples/";

    private static readonly Example WholeBox = new() { Name = "Whole box", Divisions = [8, 8, 8] };

    /// <summary>The examples in menu order; never empty (the whole box when nothing could be read).</summary>
    public static Example[] All { get; private set; } = [WholeBox];

    /// <summary>Files that could not be read or are invalid ("file: message"); they are left out of the menu.</summary>
    public static IReadOnlyList<string> LoadErrors { get; private set; } = [];

    /// <summary>The submenus, in menu order, with their titles.</summary>
    public static readonly (ExampleGroup Group, string Title)[] Submenus =
    [
        (ExampleGroup.Refine, "For curvature refinement"),
        (ExampleGroup.Reveal, "Small features (reveal)"),
        (ExampleGroup.Mesh, "Triangle meshes (sdf)"),
        (ExampleGroup.Adapt, "Adaptation to a function"),
        (ExampleGroup.Poisson, "FEM: Poisson equation"),
        (ExampleGroup.Heat, "FEM: heat equation"),
    ];

    /// <summary>The example of this name (case-insensitive), or null.</summary>
    public static Example? ByName(string? name)
        => string.IsNullOrWhiteSpace(name) ? null
         : All.FirstOrDefault(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The name of the example with exactly these constraints, or "" (own text).</summary>
    public static string NameOf(string constraints) => All.FirstOrDefault(x => x.Constraints == constraints)?.Name ?? "";

    // ------------------------------------------------------------------ loading

    /// <summary>
    /// Reads index.json and every file it lists (all at once). The browser revalidates them (no stale copies after an
    /// edit). Bad files are reported in <see cref="LoadErrors"/> and skipped.
    /// </summary>
    public static async Task LoadAsync(HttpClient http)
    {
        var errors = new List<string>();
        string[] files;
        try
        {
            files = await DataFiles.GetAsync(http, Folder + "index.json", ExampleJson.Default.StringArray) ?? [];
        }
        catch (Exception e)
        {
            LoadErrors = [$"index.json: {DataFiles.Message(e)}"];
            return;
        }

        var read = await Task.WhenAll(files.Select(async file =>
        {
            try
            {
                var data = await DataFiles.GetAsync(http, Folder + file, ExampleJson.Default.ExampleFile)
                           ?? throw new FormatException("the file is empty (null)");
                return (Example: data.ToExample(), Error: (string?)null);
            }
            catch (Exception e)
            {
                return (Example: (Example?)null, Error: $"{file}: {DataFiles.Message(e)}");
            }
        }));

        var list = new List<Example>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < read.Length; i++)
        {
            if (read[i].Error is { } error) errors.Add(error);
            else if (!names.Add(read[i].Example!.Name)) errors.Add($"{files[i]}: the name \"{read[i].Example!.Name}\" is already used by another example");
            else list.Add(read[i].Example!);
        }
        if (list.Count > 0) All = [.. list];
        LoadErrors = errors;
    }

}

/// <summary>Fetching the files under wwwroot that can be edited without recompiling (examples, meshes).</summary>
internal static class DataFiles
{
    public static async Task<T?> GetAsync<T>(HttpClient http, string file, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        using var response = await SendAsync(http, file);
        return await response.Content.ReadFromJsonAsync(type);
    }

    public static async Task<byte[]> GetBytesAsync(HttpClient http, string file, CancellationToken ct)
    {
        using var response = await SendAsync(http, file, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, string file, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, file);
        request.SetBrowserRequestCache(BrowserRequestCache.NoCache);     // revalidate: an edited file is seen after a reload
        var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return response;
        response.Dispose();
        throw new HttpRequestException($"not found ({(int)response.StatusCode})");
    }

    public static string Message(Exception e) => e switch
    {
        JsonException j => j.LineNumber is long line ? $"not valid JSON near line {line + 1}, position {j.BytePositionInLine + 1}" : "not valid JSON",
        _ => e.Message,
    };
}

// ------------------------------------------------------------------ the file format

/// <summary>One example file as written (README.md in wwwroot/examples); <see cref="ToExample"/> checks it.</summary>
internal sealed class ExampleFile
{
    public string? Name { get; set; }
    public string? Constraints { get; set; }
    public double? Half { get; set; }
    public double[]? Min { get; set; }
    public double[]? Max { get; set; }
    public JsonElement? Divisions { get; set; }     // n or [nx, ny, nz]
    public double? CellSize { get; set; }
    public bool Quality { get; set; }
    public bool Reveal { get; set; }
    public int Halvings { get; set; }
    public bool Curvature { get; set; }
    public string? Mesh { get; set; }
    public bool Winding { get; set; }
    public bool? ScaleMeshes { get; set; }
    public string? Function { get; set; }
    public double AdaptTolerance { get; set; }
    public AdaptFile? Adapt { get; set; }
    public RefineFile? Refine { get; set; }
    public PoissonFile? Poisson { get; set; }
    public HeatFile? Heat { get; set; }
    public bool RefineFirst { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    public void SetDivisions(int[] n) => Divisions = n[0] == n[1] && n[0] == n[2]
        ? JsonSerializer.SerializeToElement(n[0], ExampleJson.Default.Int32)
        : JsonSerializer.SerializeToElement(n, ExampleJson.Default.Int32Array);

    private static int[] ReadDivisions(JsonElement? value)
    {
        if (value is not { } v) return [16, 16, 16];
        JsonElement[] items = v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray()] : [v, v, v];
        var n = new int[3];
        if (items.Length != 3) throw new FormatException("\"divisions\" must be a number or [x, y, z]");
        for (int a = 0; a < 3; a++)
            if (items[a].ValueKind != JsonValueKind.Number || !items[a].TryGetInt32(out n[a]) || n[a] < 1)
                throw new FormatException("\"divisions\" must be whole numbers, at least 1");
        return n;
    }

    /// <param name="ownFile">
    /// A file of the user's: its mesh may be one of the user's own, not in the list (now); a build reports it when it is missing.
    /// </param>
    public Example ToExample(bool ownFile = false)
    {
        Unknown.ThrowIfAny("");
        Refine?.Unknown.ThrowIfAny("refine.");
        Adapt?.Unknown.ThrowIfAny("adapt.");
        Poisson?.Adapt?.Unknown.ThrowIfAny("poisson.adapt.");
        Heat?.Adapt?.Unknown.ThrowIfAny("heat.adapt.");
        if (string.IsNullOrWhiteSpace(Name)) throw new FormatException("\"name\" is missing");
        string name = Name.Trim();

        double[] min, max;
        if (Half is not null)
        {
            if (Min is not null || Max is not null) throw new FormatException("give either \"half\" or \"min\" and \"max\", not both");
            if (!(Half > 0)) throw new FormatException("\"half\" must be positive");
            min = [-Half.Value, -Half.Value, -Half.Value];
            max = [Half.Value, Half.Value, Half.Value];
        }
        else if (Min is not null || Max is not null)
        {
            if (Min is not { Length: 3 } || Max is not { Length: 3 }) throw new FormatException("\"min\" and \"max\" must both be [x, y, z]");
            for (int a = 0; a < 3; a++)
                if (!(Min[a] < Max[a]) || !double.IsFinite(Min[a]) || !double.IsFinite(Max[a]))
                    throw new FormatException("\"min\" must be below \"max\" on every axis");
            (min, max) = (Min, Max);
        }
        else (min, max) = ([-1, -1, -1], [1, 1, 1]);

        int[] divisions;
        if (CellSize is not null)
        {
            if (Divisions is not null) throw new FormatException("give either \"divisions\" or \"cellSize\", not both");
            if (!(CellSize > 0)) throw new FormatException("\"cellSize\" must be positive");
            divisions = [.. Enumerable.Range(0, 3).Select(a => Math.Max(1, (int)Math.Round((max[a] - min[a]) / CellSize.Value)))];
        }
        else divisions = ReadDivisions(Divisions);

        if (Halvings is < 0 or > 4) throw new FormatException("\"halvings\" must be 1 to 4 (0 = leave the choice alone)");
        if (!ownFile && Mesh is not null && !MeshLibrary.All.Any(m => m.Name == Mesh))
            throw new FormatException($"unknown \"mesh\" \"{Mesh}\" (known: {string.Join(", ", MeshLibrary.All.Select(m => m.Name))})");
        if (AdaptTolerance < 0) throw new FormatException("\"adaptTolerance\" must not be negative");

        if (RefineFirst && Poisson is null && Heat is null) throw new FormatException("\"refineFirst\" needs \"poisson\" or \"heat\"");

        return new Example
        {
            Name = name,
            Constraints = Constraints ?? "",
            Min = min,
            Max = max,
            Divisions = divisions,
            Quality = Quality,
            Reveal = Reveal,
            Halvings = Halvings,
            Curvature = Curvature,
            Mesh = Mesh,
            Winding = Winding,
            Function = string.IsNullOrWhiteSpace(Function) ? null : Function,
            AdaptTolerance = AdaptTolerance,
            Poisson = Poisson?.ToProblem(),
            Heat = Heat?.ToExample(),
            RefineFirst = RefineFirst,
            ScaleMeshes = ScaleMeshes ?? true,
            PoissonElements = ElementNames.Read(Poisson?.Elements, "poisson.elements"),
            Refine = Refine,
            Adapt = Adapt,
            PoissonAdapt = Poisson?.Adapt,
            HeatAdapt = Heat?.Adapt,
        };
    }
}

internal sealed class PoissonFile
{
    public double? Conductivity { get; set; }
    public string? Source { get; set; }
    public string? Elements { get; set; }
    public ConditionFile[]? Conditions { get; set; }
    public AdaptFile? Adapt { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    public PoissonProblem ToProblem()
    {
        Unknown.ThrowIfAny("poisson.");
        double k = Conductivity ?? 1;
        if (!(k > 0) || !double.IsFinite(k)) throw new FormatException("\"poisson.conductivity\" must be positive");
        return new PoissonProblem
        {
            Conductivity = k,
            Source = string.IsNullOrWhiteSpace(Source) ? "0" : Source,
            Conditions = [.. (Conditions ?? []).Select(c => c.ToCondition())],
        };
    }
}

internal sealed class HeatFile
{
    public double? Capacity { get; set; }
    public double? Conductivity { get; set; }
    public string? Initial { get; set; }
    public string? Source { get; set; }
    public double? EndTime { get; set; }
    public int? Frames { get; set; }
    public int? StepsPerFrame { get; set; }
    public string? Elements { get; set; }
    public ConditionFile[]? Conditions { get; set; }
    public AdaptFile? Adapt { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    public HeatExample ToExample()
    {
        Unknown.ThrowIfAny("heat.");
        double c = Capacity ?? 1, k = Conductivity ?? 1, end = EndTime ?? 1;
        int frames = Frames ?? 100, steps = StepsPerFrame ?? 1;
        if (!(c > 0) || !double.IsFinite(c)) throw new FormatException("\"heat.capacity\" must be positive");
        if (!(k > 0) || !double.IsFinite(k)) throw new FormatException("\"heat.conductivity\" must be positive");
        if (!(end > 0) || !double.IsFinite(end)) throw new FormatException("\"heat.endTime\" must be positive");
        if (frames < 1) throw new FormatException("\"heat.frames\" must be at least 1");
        if (steps < 1) throw new FormatException("\"heat.stepsPerFrame\" must be at least 1");
        return new(new HeatProblem
        {
            Capacity = c,
            Conductivity = k,
            Initial = string.IsNullOrWhiteSpace(Initial) ? "0" : Initial,
            Source = string.IsNullOrWhiteSpace(Source) ? "0" : Source,
            Conditions = [.. (Conditions ?? []).Select(x => x.ToCondition())],
        }, end, frames, steps, ElementNames.Read(Elements, "heat.elements"));
    }
}

internal sealed class ConditionFile
{
    public string? Surface { get; set; }
    public string? Kind { get; set; }
    public string? Value { get; set; }
    public double? Alpha { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    public BoundaryCondition ToCondition()
    {
        Unknown.ThrowIfAny("conditions.");
        if (string.IsNullOrWhiteSpace(Surface)) throw new FormatException("a condition without \"surface\"");
        var kind = Kind?.Trim().ToLowerInvariant() switch
        {
            null or "" or "neumann" => BoundaryKind.Neumann,
            "dirichlet" => BoundaryKind.Dirichlet,
            "robin" => BoundaryKind.Robin,
            _ => throw new FormatException($"\"kind\" \"{Kind}\" of \"{Surface}\": use dirichlet, neumann or robin"),
        };
        if (Alpha is not null && kind != BoundaryKind.Robin) throw new FormatException($"\"alpha\" of \"{Surface}\" belongs to a robin condition only");
        double alpha = Alpha ?? 1;
        if (!(alpha >= 0) || !double.IsFinite(alpha)) throw new FormatException($"\"alpha\" of \"{Surface}\" must not be negative");
        return new BoundaryCondition
        {
            Surface = Surface,
            Kind = kind,
            Value = string.IsNullOrWhiteSpace(Value) ? "0" : Value,
            Alpha = alpha,
        };
    }
}

internal static class UnknownProperties
{
    /// <summary>
    /// Unknown properties are errors, so a misspelt option is reported instead of silently ignored. (Collected rather
    /// than refused by the serializer: in WebAssembly its messages are bare resource keys.)
    /// </summary>
    public static void ThrowIfAny(this Dictionary<string, JsonElement>? unknown, string prefix)
    {
        if (unknown is { Count: > 0 })
            throw new FormatException($"unknown property {string.Join(", ", unknown.Keys.Select(k => $"\"{prefix}{k}\""))} (see README.md)");
    }
}

/// <summary>Source-generated (trimming and AOT safe). Comments and trailing commas are allowed (hand-written files).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(ExampleFile))]
[JsonSerializable(typeof(MeshFile[]))]
internal sealed partial class ExampleJson : JsonSerializerContext;
