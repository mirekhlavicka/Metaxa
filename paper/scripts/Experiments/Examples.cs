// The web application's examples (Metaxa.Web/wwwroot/examples, one JSON file per example), read by name, so the paper
// measures the same domains with the same box, resolution and options as the app shows.
using System.Text.Json;
using Metaxa.FEM;
using Metaxa.Meshing;

static class Examples
{
    public static readonly string Dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../Metaxa.Web/wwwroot/examples"));

    static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    static Dictionary<string, JsonElement>? _byName;

    static Dictionary<string, JsonElement> ByName()
    {
        if (_byName != null) return _byName;
        _byName = new(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.GetFiles(Dir, "*.json"))
        {
            if (Path.GetFileName(file) == "index.json") continue;
            var e = JsonDocument.Parse(File.ReadAllText(file), Options).RootElement;
            _byName[e.GetProperty("name").GetString()!] = e;
        }
        return _byName;
    }

    public static JsonElement Json(string name) =>
        ByName().TryGetValue(name, out var e) ? e : throw new ArgumentException($"no example named '{name}' in {Dir}");

    /// <summary>The example's mesh settings (fast mode; the case's own quality flag is kept in <see cref="Case.Quality"/>).</summary>
    public static MeshSettings Settings(JsonElement e)
    {
        double? Num(string p) => e.TryGetProperty(p, out var v) ? v.GetDouble() : null;
        bool Flag(string p) => e.TryGetProperty(p, out var v) && v.GetBoolean();
        double[] min = [-1, -1, -1], max = [1, 1, 1];
        if (Num("half") is { } half) { min = [-half, -half, -half]; max = [half, half, half]; }
        if (e.TryGetProperty("min", out var mn))
        {
            min = [.. mn.EnumerateArray().Select(v => v.GetDouble())];
            max = [.. e.GetProperty("max").EnumerateArray().Select(v => v.GetDouble())];
        }
        int[] div;
        if (Num("cellSize") is { } cell) div = [.. Enumerable.Range(0, 3).Select(a => Math.Max(1, (int)Math.Round((max[a] - min[a]) / cell)))];
        else { int n = (int)(Num("divisions") ?? 16); div = [n, n, n]; }
        int halvings = (int)(Num("halvings") ?? 0);
        return new MeshSettings
        {
            XMin = min[0], XMax = max[0], YMin = min[1], YMax = max[1], ZMin = min[2], ZMax = max[2],
            DivisionsX = div[0], DivisionsY = div[1], DivisionsZ = div[2],
            Constraints = e.GetProperty("constraints").GetString()!,
            RevealSmallFeatures = Flag("reveal"), RevealCurvature = Flag("curvature"),
            RevealHalvings = halvings > 0 ? halvings : 2,
        };
    }

    /// <summary>A test case from an example; <paramref name="label"/> is the short name used in the tables.</summary>
    public static Case Case(string name, string label, double exact = double.NaN)
    {
        var e = Json(name);
        var s = Settings(e);
        return new Case(label, s.Constraints, Math.Max(s.DivisionsX, Math.Max(s.DivisionsY, s.DivisionsZ)), exact, s.XMin, s.XMax)
        {
            Example = name,
            Base = s,
            Quality = e.TryGetProperty("quality", out var q) && q.GetBoolean(),
        };
    }

    /// <summary>The example's Poisson problem (source, conductivity, conditions by surface label).</summary>
    public static PoissonProblem Poisson(string name)
    {
        var p = Json(name).GetProperty("poisson");
        return new PoissonProblem { Source = Str(p, "source", "0"), Conductivity = Num(p, "conductivity", 1), Conditions = Conditions(p) };
    }

    /// <summary>The example's heat problem and its times and elements.</summary>
    public static (HeatProblem Problem, HeatSettings Settings) Heat(string name)
    {
        var p = Json(name).GetProperty("heat");
        return (new HeatProblem
        {
            Capacity = Num(p, "capacity", 1), Conductivity = Num(p, "conductivity", 1), Source = Str(p, "source", "0"),
            Initial = Str(p, "initial", "0"), Conditions = Conditions(p),
        }, new HeatSettings
        {
            EndTime = Num(p, "endTime", 1), Frames = (int)Num(p, "frames", 100), StepsPerFrame = (int)Num(p, "stepsPerFrame", 1),
            Elements = Str(p, "elements", "p1") == "p2" ? Elements.P2Curved : Elements.P1,
        });
    }

    static string Str(JsonElement e, string k, string d) => e.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.Number ? v.GetDouble().ToString("R") : v.GetString()! : d;
    static double Num(JsonElement e, string k, double d) => e.TryGetProperty(k, out var v) ? v.GetDouble() : d;

    static List<BoundaryCondition> Conditions(JsonElement p) =>
        [.. p.GetProperty("conditions").EnumerateArray().Select(c => new BoundaryCondition
        {
            Surface = c.GetProperty("surface").GetString()!,
            Kind = Str(c, "kind", "neumann").ToLowerInvariant() switch
            {
                "dirichlet" => BoundaryKind.Dirichlet, "robin" => BoundaryKind.Robin, _ => BoundaryKind.Neumann,
            },
            Value = Str(c, "value", "0"),
            Alpha = c.TryGetProperty("alpha", out var a) ? a.GetDouble() : 1,
        })];
}
