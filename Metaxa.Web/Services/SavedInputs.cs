using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Metaxa.FEM;

namespace Metaxa.Web.Services;

/// <summary>
/// The user's inputs as a JSON file in the format of the examples (wwwroot/examples/README.md), so a saved file can also
/// be added to the examples. Written: the domain, the function g, the Poisson and the heat problem when they are used
/// (differ from the start), the refinement and adaptation settings when changed. Not written: what was done with them
/// (refined, adapted, solved), the view, and the user's own mesh files. Only text: where it is kept (a download now,
/// Google Drive later) is up to the caller.
/// </summary>
public static class SavedInputs
{
    /// <summary>Far above any real file; a wrong file chosen by mistake is refused before it is read.</summary>
    public const long MaxFileBytes = 1 << 20;

    // Readable formulas (< and > instead of \u003C) and only the properties that say something.
    private static readonly JsonTypeInfo<ExampleFile> FileType = (JsonTypeInfo<ExampleFile>)new JsonSerializerOptions(ExampleJson.Default.Options)
    {
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    }.GetTypeInfo(typeof(ExampleFile));

    /// <summary>The file's text. Throws <see cref="FormatException"/> when an input is wrong (the file could not be opened again).</summary>
    public static string Write(string name, DomainInputs domain, RefineInputs refine, AdaptInputs adapt, bool functionShown, PoissonInputs poisson, HeatInputs heat)
    {
        var file = new ExampleFile
        {
            Name = name.Trim(),
            Constraints = domain.Constraints ?? "",
            Quality = domain.QualityMesh,
            RefineFirst = domain.RefineFirst,
            Refine = Changed(RefineFile.Of(refine), RefineFile.Of(new())),
            Adapt = Changed(AdaptFile.Of(adapt), AdaptFile.Of(new AdaptInputs())),
            Function = functionShown || adapt.Function != new AdaptInputs().Function ? adapt.Function : null,
            Poisson = PoissonOf(poisson),
            Heat = HeatOf(heat),
        };
        if (file.Poisson is null && file.Heat is null) file.RefineFirst = false;

        double h = domain.Max[0];
        if (domain.Max.All(v => v == h) && domain.Min.All(v => v == -h)) file.Half = h;
        else (file.Min, file.Max) = ([.. domain.Min], [.. domain.Max]);
        file.SetDivisions(domain.Divisions);

        if (domain.RevealSmallFeatures)
            (file.Reveal, file.Halvings, file.Curvature) = (true, domain.RevealHalvings, domain.RevealCurvature);

        var meshes = MeshLibrary.NamesIn(domain.Constraints ?? "");
        if (meshes.Count > 0)
        {
            file.Mesh = meshes.Contains(domain.MeshName) ? domain.MeshName : meshes.First();
            file.Winding = domain.WindingMeshes;
            if (!domain.ScaleMeshes) file.ScaleMeshes = false;
        }

        file.ToExample(ownFile: true);      // the checks of opening it
        string json = JsonSerializer.Serialize(file, FileType);
        // [x, y, z] on one line (the serializer writes a line per number); a string cannot match, it has no raw line breaks
        return Regex.Replace(json, @"\[\n[-\d\s,.eE+]*\]", m => "[" + Regex.Replace(m.Value[1..^1].Trim(), @"\s+", " ") + "]") + "\n";
    }

    /// <summary>Reads a saved (or an example) file. Throws <see cref="FormatException"/> with a message for the user.</summary>
    public static Example Read(string fileName, byte[] utf8)
    {
        ExampleFile file;
        try
        {
            ReadOnlySpan<byte> text = utf8;
            if (text.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) text = text[3..];     // a BOM from some editors
            file = JsonSerializer.Deserialize(text, ExampleJson.Default.ExampleFile) ?? throw new FormatException("the file is empty (null)");
        }
        catch (JsonException e)
        {
            throw new FormatException(DataFiles.Message(e), e);
        }
        if (string.IsNullOrWhiteSpace(file.Name)) file.Name = Path.GetFileNameWithoutExtension(fileName);
        return file.ToExample(ownFile: true);
    }

    /// <summary>A file name like those of the examples: "Pipe tee (heat)" → pipe-tee-heat.json.</summary>
    public static string FileName(string name, string extension = ".json")
    {
        string s = string.Join('-', Regex.Split(name.ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(p => p.Length > 0));
        return (s.Length == 0 ? "metaxa" : s.Length > 80 ? s[..80] : s) + extension;
    }

    private static T? Changed<T>(T value, T start) where T : class => value.Equals(start) ? null : value;

    private static PoissonFile? PoissonOf(PoissonInputs p)
    {
        var start = new PoissonInputs();
        var conditions = Conditions(p);
        var adapt = Changed(AdaptFile.Of(p), AdaptFile.Of(start));
        if (conditions is null && adapt is null && p.Source == start.Source && p.Conductivity == start.Conductivity && p.Elements == start.Elements)
            return null;
        return new()
        {
            Conductivity = p.Conductivity,
            Source = p.Source,
            Elements = ElementNames.Write(p.Elements),
            Conditions = conditions,
            Adapt = adapt,
        };
    }

    private static HeatFile? HeatOf(HeatInputs h)
    {
        var start = new HeatInputs();
        var conditions = Conditions(h);
        var adapt = Changed(AdaptFile.Of(h), AdaptFile.Of(start));
        if (conditions is null && adapt is null
            && (h.Capacity, h.Conductivity, h.Source, h.Initial) == (start.Capacity, start.Conductivity, start.Source, start.Initial)
            && (h.EndTime, h.Frames, h.StepsPerFrame, h.Elements) == (start.EndTime, start.Frames, start.StepsPerFrame, start.Elements))
            return null;
        return new()
        {
            Capacity = h.Capacity,
            Conductivity = h.Conductivity,
            Initial = h.Initial,
            Source = h.Source,
            EndTime = h.EndTime,
            Frames = h.Frames,
            StepsPerFrame = h.StepsPerFrame,
            Elements = ElementNames.Write(h.Elements),
            Conditions = conditions,
            Adapt = adapt,
        };
    }

    /// <summary>The rows that say something: Neumann 0 is what a surface without a condition gets.</summary>
    private static ConditionFile[]? Conditions(BoundaryInputs inputs)
    {
        var rows = inputs.Rows.Where(r => r.Kind != BoundaryKind.Neumann || !(string.IsNullOrWhiteSpace(r.Value) || r.Value.Trim() == "0"))
            .Select(r => new ConditionFile
            {
                Surface = r.Surface,
                Kind = r.Kind.ToString().ToLowerInvariant(),
                Value = r.Value,
                Alpha = r.Kind == BoundaryKind.Robin ? r.Alpha : null,
            }).ToArray();
        return rows.Length == 0 ? null : rows;
    }
}

/// <summary>The finite elements as written in the files.</summary>
internal static class ElementNames
{
    public static string Write(Elements e) => e switch
    {
        Elements.P2Curved => "p2",
        Elements.P2Straight => "p2straight",
        _ => "p1",
    };

    /// <summary>null when the file says nothing.</summary>
    public static Elements? Read(string? text, string property) => text?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "p1" => Elements.P1,
        "p2" => Elements.P2Curved,
        "p2straight" => Elements.P2Straight,
        _ => throw new FormatException($"\"{property}\" \"{text}\": use p1, p2 or p2straight"),
    };
}

/// <summary>Settings of the Refine tool in a file ("refine"); absent ones stay unchanged.</summary>
public sealed record RefineFile
{
    public double? Tolerance { get; init; }
    public int? Rounds { get; init; }
    public double? MinEdge { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    public static RefineFile Of(RefineInputs i) => new() { Tolerance = i.Tolerance, Rounds = i.Rounds, MinEdge = i.MinEdgeFraction };

    public void ApplyTo(RefineInputs i)
    {
        i.Tolerance = Tolerance ?? i.Tolerance;
        i.Rounds = Rounds ?? i.Rounds;
        i.MinEdgeFraction = MinEdge ?? i.MinEdgeFraction;
    }
}

/// <summary>
/// Settings of an adaptation in a file: "adapt" (the Adapt tool), "poisson.adapt" (with ToSource, ToBoundary) and
/// "heat.adapt"; absent ones stay unchanged.
/// </summary>
public sealed record AdaptFile
{
    public double? Tolerance { get; init; }
    public int? Rounds { get; init; }
    public double? MinEdge { get; init; }
    public int? MaxVertices { get; init; }
    public bool? Midpoints { get; init; }
    public bool? ProjectBoundary { get; init; }
    public bool? ToSource { get; init; }
    public bool? ToBoundary { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Unknown { get; set; }

    public static AdaptFile Of(AdaptInputs i) => new()
    {
        Tolerance = i.Tolerance, Rounds = i.Rounds, MinEdge = i.MinEdgeFraction, MaxVertices = i.MaxVertices,
        Midpoints = i.Midpoints, ProjectBoundary = i.ProjectBoundary,
    };

    public static AdaptFile Of(BoundaryInputs i) => new()
    {
        Tolerance = i.AdaptTolerance, Rounds = i.AdaptRounds, MinEdge = i.AdaptMinEdgeFraction, MaxVertices = i.AdaptMaxVertices,
        Midpoints = i.AdaptMidpoints, ProjectBoundary = i.AdaptProjectBoundary,
        ToSource = (i as PoissonInputs)?.AdaptToSource, ToBoundary = (i as PoissonInputs)?.AdaptToBoundary,
    };

    public void ApplyTo(AdaptInputs i)
    {
        i.Tolerance = Tolerance ?? i.Tolerance;
        i.Rounds = Rounds ?? i.Rounds;
        i.MinEdgeFraction = MinEdge ?? i.MinEdgeFraction;
        i.MaxVertices = MaxVertices ?? i.MaxVertices;
        i.Midpoints = Midpoints ?? i.Midpoints;
        i.ProjectBoundary = ProjectBoundary ?? i.ProjectBoundary;
    }

    public void ApplyTo(BoundaryInputs i)
    {
        i.AdaptTolerance = Tolerance ?? i.AdaptTolerance;
        i.AdaptRounds = Rounds ?? i.AdaptRounds;
        i.AdaptMinEdgeFraction = MinEdge ?? i.AdaptMinEdgeFraction;
        i.AdaptMaxVertices = MaxVertices ?? i.AdaptMaxVertices;
        i.AdaptMidpoints = Midpoints ?? i.AdaptMidpoints;
        i.AdaptProjectBoundary = ProjectBoundary ?? i.AdaptProjectBoundary;
        if (i is not PoissonInputs p) return;
        p.AdaptToSource = ToSource ?? p.AdaptToSource;
        p.AdaptToBoundary = ToBoundary ?? p.AdaptToBoundary;
    }
}
