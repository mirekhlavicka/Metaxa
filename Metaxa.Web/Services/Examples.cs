using Metaxa.FEM;

namespace Metaxa.Web.Services;

/// <summary>
/// A domain example: its constraints, the divisions of the cube [-Half, Half]³; Reveal: it has features smaller than a
/// cell, and picking it turns on "reveal small features"; Mesh: it uses sdf of that mesh, fitted to [-1, 1]³ (picking it
/// turns on "scale to the cube" and sets "inside by winding number" to Winding); Halvings: the smallest cell of reveal
/// (h/2^Halvings), 0 = leave the choice alone; Curvature: turns on reveal's "also strongly curved surfaces"; Quality: turns on "quality mesh".
/// Function: a function g for the Adapt tool (picking the example sets it, with AdaptTolerance if not 0, and shows its
/// levels after the build). Poisson: a problem for the FEM Poisson tool (picking the example sets it; it is solved after the
/// build and u is shown); its conditions name surfaces by the labels the mesher gives this domain.
/// </summary>
public sealed record Example(string Name, string Constraints, int Divisions, double Half = 1, bool Reveal = false, string? Mesh = null,
    bool Winding = false, int Halvings = 0, bool Curvature = false, bool Quality = false, string? Function = null, double AdaptTolerance = 0,
    PoissonProblem? Poisson = null)
{
    /// <summary>Where the example menu shows it: general examples at the top level, the others in a submenu.</summary>
    public ExampleGroup Group => Poisson is not null ? ExampleGroup.Poisson
        : Mesh is not null ? ExampleGroup.Mesh
        : Reveal ? ExampleGroup.Reveal
        : Function is not null ? ExampleGroup.Adapt
        : Name.EndsWith("(refine)", StringComparison.Ordinal) ? ExampleGroup.Refine
        : ExampleGroup.General;

    /// <summary>The name without the group's suffix (" (refine)", " (reveal)", " (mesh)", " (adapt)", " (Poisson)"), for the submenu, which already says it.</summary>
    public string ShortName => Group == ExampleGroup.General ? Name : Name[..Name.LastIndexOf(" (", StringComparison.Ordinal)];
}

/// <summary>The groups of the example menu; all but General are submenus.</summary>
public enum ExampleGroup { General, Refine, Reveal, Mesh, Adapt, Poisson }

/// <summary>The examples offered in the Domain panel (and by name in the address: ?example=Torus).</summary>
public static class Examples
{
    public static readonly Example[] All =
    [
        new("Sphere", "x*x + y*y + z*z < 0.8", 16),
        new("Cylinder with flat ends", "x*x + y*y < 0.6 and abs(z) < 0.7", 20),
        new("Cube with a spherical hole", "x*x + y*y + z*z > 0.45", 16),
        new("Torus", "pow(sqrt(x*x + y*y) - 0.6, 2) + z*z < 0.06", 24),
        new("Two spheres (union)", "(x - 0.35)**2 + y*y + z*z < 0.36 or (x + 0.35)**2 + y*y + z*z < 0.36", 20),
        new("Sphere cut by two planes", "x*x + y*y + z*z < 0.8 and z < 0.3 and x < 0.4", 20),
        new("Cone", "sqrt(x*x + y*y) < 0.7*(0.8 - z) and z > -0.6", 24),
        new("Hollow sphere", "x*x + y*y + z*z < 0.81 and x*x + y*y + z*z > 0.49", 24),
        new("Pipe tee", "(y*y + z*z < 0.16 and abs(x) < 0.9) or (x*x + y*y < 0.16 and z > 0 and z < 0.9)", 24),
        new("Bracket with a hole", "((x < -0.2 or z < -0.4) and (x + 0.6)**2 + (z - 0.3)**2 > 0.05) and abs(y) < 0.5 and x > -0.9 and z > -0.9 and x < 0.9 and z < 0.7", 24),
        new("Gyroid (heavy)", "abs(sin(4*x)*cos(4*y) + sin(4*y)*cos(4*z) + sin(4*z)*cos(4*x)) < 0.4", 32),
        new("Cube with sharp edges (max, abs)", "max(abs(x), abs(y), abs(z)) < 0.6 and x*x + y*y + z*z > 0.5", 20),
        new("Cube with three crossing bores (not)", "max(abs(x), abs(y), abs(z)) < 0.7 and not (x*x + y*y < 0.12 or y*y + z*z < 0.07 or x*x + z*z < 0.04)", 20),
        new("Sphere cut by a curved surface, with a rod", "(\n    x**2 + y**2 + z**2 < 1 &&\n    x + y < z**2\n) ||\n(\n    x**2 + z**2 < 0.25\n)", 24),
        new("Plate with a small hole (refine)", "abs(x) < 0.8 and abs(y) < 0.8 and abs(z) < 0.15 and x*x + y*y > 0.02", 16),
        new("Cube with two small crossing holes (refine)", "max(abs(x), abs(y), abs(z)) < 0.6 and y*y + z*z > 0.04 and x*x + z*z > 0.02", 16),
        new("Pipe with a small side hole (refine)", "x*x + y*y < 0.36 and x*x + y*y > 0.25 and abs(z) < 0.7 and y*y + z*z > 0.02", 24),
        new("Half of a thin ring (refine)", "pow(sqrt(x*x + y*y) - 0.6, 2) + z*z < 0.0144 && x < 0", 20),
        new("Ring cut by a sphere (refine)", "pow(sqrt(x*x + y*y) - 0.6, 2) + z*z < 0.04 and (x - 0.6)**2 + y*y + z*z > 0.16", 20),
        new("Sphere with a narrow bore (refine)", "x*x + y*y + z*z < 0.64 and x*x + y*y > 0.04", 16),
        new("Ellipsoid with a slanted bore (refine)", "x*x/0.64 + y*y/0.25 + z*z/0.36 < 1 and (x - z)**2/2 + y*y > 0.03", 20),
        new("Cylinder with a wavy top (refine)", "x*x + y*y < 0.49 and z > -0.6 and z < 0.3 + 0.2*sin(4*x)*cos(4*y)", 20),
        new("Ball with a small ball on its surface (reveal)", "x*x + y*y + z*z < 0.98 or (x - 0.62)**2 + (y - 0.55)**2 + (z - 0.58)**2 < 0.0016", 16, Reveal: true),
        new("Tiny balls (reveal)", "(x - 0.33)**2 + (y - 0.21)**2 + (z - 0.17)**2 < 0.0025 or (x + 0.41)**2 + (y - 0.37)**2 + (z + 0.29)**2 < 0.0016", 16, Reveal: true),
        new("Thin plate with a thin rod (reveal)", "((z - 0.03)**2 < 0.000625 and abs(x) < 0.7 and abs(y) < 0.7) or ((x - 0.03)**2 + (y - 0.02)**2 < 0.0009 and abs(z) < 0.7)", 16, Reveal: true),
        new("Bunny (mesh)", "sdf(bunny) < 0", 24, 1.05, Mesh: "bunny"),
        new("Bear (mesh)", "sdf(bear) < 0", 24, 1.05, Mesh: "bear"),
        new("Bunny with a spherical bite (mesh)", "sdf(bunny) < 0 and (x - 0.1)**2 + (y + 0.55)**2 + (z + 0.3)**2 > 0.16", 24, 1.05, Mesh: "bunny"),
        new("Bear in a hollow ball, cut open (mesh)", "(sdf(bear, x, y+0.2, z) < 0 or (x*x + y*y + z*z < 1.1 and x*x + y*y + z*z > 0.9 and y > -0.3))", 32, 1.1, Mesh: "bear"),
        new("Bunny and bear (mesh)", "sdf(bunny, x - 0.2, y, z) < 0.05 || sdf(bear) < 0", 28, 1.3, Mesh: "bunny"),
        new("Thick bunny shell (mesh)", "abs(sdf(bunny)) < 0.03 and z < 0.4", 32, 1.05, Mesh: "bunny"),
        new("Michelin man, overlapping parts (mesh)", "sdf(michelinman) < -0.005", 30, 1.05, Reveal: true, Mesh: "michelinman", Winding: true, Halvings: 3, Curvature: true, Quality: true),
        // adaptation to a function: g changes fastest at curved surfaces and curved sharp edges, so most new vertices
        // are boundary vertices that go onto the exact surfaces and curves (a boundary layer exp(k·leaf), or a layer along
        // an edge exp(-k·(f1² + f2²)) with both leaves scaled to about a distance); on the sides the camera sees (+x, -y, +z)
        new("Half ball, peak at its sharp edge (adapt)", "x*x + y*y + z*z < 0.8 and x < 0", 16,
            Function: "exp(-40*(x**2 + (y + 1)**2 + z*z))", AdaptTolerance: 0.002),
        new("Ellipsoid, boundary layer (adapt)", "x*x/0.64 + y*y/0.25 + z*z/0.36 < 1", 16,
            Function: "exp(4*(x*x/0.64 + y*y/0.25 + z*z/0.36 - 1) + 1.5*x)", AdaptTolerance: 0.01),
        new("Cylinder with a wavy top, layer under the top (adapt)", "x*x + y*y < 0.49 and z > -0.6 and z < 0.3 + 0.2*sin(4*x)*cos(4*y)", 20,
            Function: "exp(12*(z - 0.3 - 0.2*sin(4*x)*cos(4*y)))", AdaptTolerance: 0.01),
        new("Pipe tee, layer along the joint (adapt)", "(y*y + z*z < 0.16 and abs(x) < 0.9) or (x*x + y*y < 0.16 and z > 0 and z < 0.9)", 24,
            Function: "exp(-200*((y*y + z*z - 0.16)**2 + (x*x + y*y - 0.16)**2))", AdaptTolerance: 0.015),
        new("Sphere with a bore, layer along the rims (adapt)", "x*x + y*y + z*z < 0.64 and x*x + y*y > 0.04", 20,
            Function: "exp(-300*(((x*x + y*y + z*z - 0.64)/1.6)**2 + ((x*x + y*y - 0.04)/0.4)**2))", AdaptTolerance: 0.01),
        new("Ellipsoid with a slanted bore, layer at the bore (adapt)", "x*x/0.64 + y*y/0.25 + z*z/0.36 < 1 and (x - z)**2/2 + y*y > 0.03", 20,
            Function: "exp(-60*((x - z)**2/2 + y*y - 0.03))", AdaptTolerance: 0.01),
        new("Sphere cut by a curved surface, layer along the edge (adapt)", "x**2 + y**2 + z**2 < 1 && x + y < z**2", 20,
            Function: "exp(-30*((x*x + y*y + z*z - 1)**2/4 + (x + y - z*z)**2/2))", AdaptTolerance: 0.01),
        new("Two balls, front through the neck (adapt)", "(x - 0.35)**2 + y*y + z*z < 0.3 or (x + 0.35)**2 + y*y + z*z < 0.3", 20,
            Function: "tanh(20*x)", AdaptTolerance: 0.01),
        // FEM Poisson: −∇·(k∇u) = f; Neumann k ∂u/∂n = g with the outward normal (g > 0 = heat flows in); surfaces not
        // named are insulated. Labels as the mesher writes them (spaces and case do not matter).
        // Chosen for several surfaces with sharp edges and for data that need adaptation (AdaptTolerance goes to the Poisson
        // panel's "Adapt the mesh to the data"): f with a peak near the boundary, or boundary values with a hot spot.
        // Peaks sit on the sides the default camera sees (+x, -y, +z).
        new("Bracket: heat source at the inner corner, cold bolt hole (Poisson)", "((x < -0.2 or z < -0.4) and (x + 0.6)**2 + (z - 0.3)**2 > 0.05) and abs(y) < 0.5 and x > -0.9 and z > -0.9 and x < 0.9 and z < 0.7", 24,
            AdaptTolerance: 0.01, Poisson: Problem("40*exp(-50*((x + 0.35)**2 + (z + 0.55)**2))",
                D("(x + 0.6)**2 + (z - 0.3)**2 = 0.05", "0"), R("x = 0.9", "0", 2))),
        new("Pipe tee: hot jet entering one end (Poisson)", "(y*y + z*z < 0.16 and abs(x) < 0.9) or (x*x + y*y < 0.16 and z > 0 and z < 0.9)", 24,
            AdaptTolerance: 0.003, Poisson: Problem("0",
                D("-(x) = 0.9", "exp(-60*(y*y + z*z))"), D("x = 0.9", "0"), D("z = 0.9", "0"),
                R("y*y + z*z = 0.16", "0", 1), R("x*x + y*y = 0.16", "0", 1))),
        new("Cube with three cooling bores, hot spot at a corner (Poisson)", "max(abs(x), abs(y), abs(z)) < 0.7 and not (x*x + y*y < 0.12 or y*y + z*z < 0.07 or x*x + z*z < 0.04)", 20,
            AdaptTolerance: 0.01, Poisson: Problem("60*exp(-40*((x - 0.55)**2 + (y + 0.55)**2 + (z - 0.55)**2))",
                D("x*x + y*y = 0.12", "0"), D("y*y + z*z = 0.07", "0"), D("x*x + z*z = 0.04", "0"))),
        new("Cylinder with a wavy top, hot spot on the top (Poisson)", "x*x + y*y < 0.49 and z > -0.6 and z < 0.3 + 0.2*sin(4*x)*cos(4*y)", 20,
            AdaptTolerance: 0.003, Poisson: Problem("0",
                D("z = 0.3 + 0.2*sin(4*x)*cos(4*y)", "exp(-20*(x*x + (y + 0.3)**2))"), D("z = -0.6", "0"))),
        new("Ellipsoid heated through a slanted bore (Poisson)", "x*x/0.64 + y*y/0.25 + z*z/0.36 < 1 and (x - z)**2/2 + y*y > 0.03", 20,
            AdaptTolerance: 0.01, Poisson: Problem("0",
                N("(x - z)**2/2 + y*y = 0.03", "6*exp(-30*(x + z)**2)"), R("x*x/0.64 + y*y/0.25 + z*z/0.36 = 1", "0", 1))),
        new("Sphere cut by a curved surface, with a rod: heat along the sharp edge (Poisson)", "(\n    x**2 + y**2 + z**2 < 1 &&\n    x + y < z**2\n) ||\n(\n    x**2 + z**2 < 0.25\n)", 24,
            AdaptTolerance: 0.01, Poisson: Problem("30*exp(-20*((x*x + y*y + z*z - 1)**2/4 + (x + y - z*z)**2/2))",
                D("y = -1", "1"), D("y = 1", "0"), R("x + y = z**2", "0", 2))),
        new("Pipe heated around a side hole (Poisson)", "x*x + y*y < 0.36 and x*x + y*y > 0.25 and abs(z) < 0.7 and y*y + z*z > 0.02", 24,
            AdaptTolerance: 0.003, Poisson: Problem("0",
                D("x*x + y*y = 0.25", "exp(-15*(y*y + z*z))"), R("x*x + y*y = 0.36", "0", 3), R("y*y + z*z = 0.02", "0", 3))),
        new("Insulated cube with a cavity: a source and a sink (Poisson)", "max(abs(x), abs(y), abs(z)) < 0.6 and x*x + y*y + z*z > 0.5", 20,
            AdaptTolerance: 0.01,     // pure Neumann: f is odd and the domain symmetric, so the sources balance; u has mean 0
            Poisson: Problem("20*(exp(-30*((x - 0.45)**2 + (y + 0.45)**2 + (z - 0.45)**2)) - exp(-30*((x + 0.45)**2 + (y - 0.45)**2 + (z + 0.45)**2)))")),
        new("Bunny with a cold bite, heat source at its rim (Poisson)", "sdf(bunny) < 0 and (x - 0.1)**2 + (y + 0.55)**2 + (z + 0.3)**2 > 0.16", 24, 1.05, Mesh: "bunny",
            AdaptTolerance: 0.01, Poisson: Problem("1 + 30*exp(-30*((x - 0.1)**2 + (y + 0.15)**2 + (z + 0.3)**2))",
                D("(x - 0.1)**2 + (y + 0.55)**2 + (z + 0.3)**2 = 0.16", "0"))),
        new("Whole box", "", 8),
    ];

    /// <summary>The submenus, in menu order, with their titles.</summary>
    public static readonly (ExampleGroup Group, string Title)[] Submenus =
    [
        (ExampleGroup.Refine, "For curvature refinement"),
        (ExampleGroup.Reveal, "Small features (reveal)"),
        (ExampleGroup.Mesh, "Triangle meshes (sdf)"),
        (ExampleGroup.Adapt, "Adaptation to a function"),
        (ExampleGroup.Poisson, "FEM: Poisson equation"),
    ];

    private static PoissonProblem Problem(string source, params BoundaryCondition[] conditions) => new() { Source = source, Conditions = conditions };
    private static BoundaryCondition D(string surface, string value) => new() { Surface = surface, Kind = BoundaryKind.Dirichlet, Value = value };
    private static BoundaryCondition N(string surface, string value) => new() { Surface = surface, Kind = BoundaryKind.Neumann, Value = value };
    private static BoundaryCondition R(string surface, string value, double alpha) => new() { Surface = surface, Kind = BoundaryKind.Robin, Value = value, Alpha = alpha };

    /// <summary>The example of this name (case-insensitive), or null.</summary>
    public static Example? ByName(string? name)
        => string.IsNullOrWhiteSpace(name) ? null
         : All.FirstOrDefault(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The name of the example with exactly these constraints, or "" (own text).</summary>
    public static string NameOf(string constraints) => All.FirstOrDefault(x => x.Constraints == constraints)?.Name ?? "";
}
