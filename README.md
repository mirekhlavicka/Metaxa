# Metaxa - tetrahedral mesher for 3D domains given by inequalities

Type a domain such as `x*x + y*y + z*z < 0.8 and z < 0.3` and get a conforming, good-quality
tetrahedral mesh of it, fully in the browser (Blazor WebAssembly + ThreeJS), hostable on any static web server.
Triangle meshes (STL, PLY) can be part of the domain too: `sdf(bunny) < 0 and z > -0.5`.
On the mesh, the Poisson equation (steady heat) and the heat equation (in time, with an animation of the solution) can
be solved with P1 or P2 finite elements (P2 also curved to the exact boundary), with Dirichlet, Neumann or Robin
conditions per surface. The mesh can be exported to STL, PLY, VTU (ParaView) and MSH (Gmsh). Your inputs can be saved to a file or to your own Google Drive; there is no server.

**Live demo: https://mirekhlavicka.github.io/Metaxa/**

Licence: MIT (see `LICENSE`). The sample meshes in `Metaxa.Web/wwwroot/meshes` are not covered: they come from
third parties, for testing only.

* `Metaxa.Meshing` - class library, no UI, depends only on NuGet `NCalc`. Usable from any .NET 11 app.
* `Metaxa.FEM` - finite elements on its meshes (Poisson and heat equation, P1 / P2, implicit time steps (BDF2),
  conjugate gradients with incomplete Cholesky); depends only on `Metaxa.Meshing`.
* `Metaxa.Web` - Blazor WebAssembly (AOT + SIMD in Release) with ThreeJS 0.186.0 served from this site
  (`wwwroot/lib/three`, MIT licence) via `importmap`, and a CodeMirror 6 formula editor bundled into
  `wwwroot/lib/codemirror/formula-editor.js` (MIT). No npm, no CDN at run time (only saving to Google Drive loads
  Google's sign-in script, on the first use).
* Single threaded on purpose (WebAssembly); the UI stays responsive and a build can be cancelled.

## Running

* Visual Studio 2026 (or .NET 11 SDK, see `global.json`): open `Metaxa.slnx`, press F5 (profiles `http`, `https`, `IIS Express`).
* Command line:

```bash
dotnet run --project Metaxa.Web --launch-profile http                 # http://localhost:5151
dotnet publish Metaxa.Web/Metaxa.Web.csproj -c Release -o publish    # AOT, needs: dotnet workload install wasm-tools
dotnet test Metaxa.Meshing.Tests -c Release                           # tests of the library, about 35 s
dotnet test Metaxa.FEM.Tests -c Release                               # tests of the FEM library, about 30 s
```

The formula editor's bundle is committed; only after changing its source `tools/formula-editor/editor.mjs` (the
formula language, colours, the API the Blazor component calls) rebuild it with Node.js:
`cd tools/formula-editor && npm install && npm run build`. The icons are drawn from the start example by
`python tools/icons/make_icons.py` (needs `numpy`).

The dev server (F5, Ctrl+F5, `dotnet run`) always runs interpreted, even in Release, and meshing is many times
slower; AOT happens only on publish. `run-aot.cmd` publishes with AOT (about 2 minutes) and serves the result on
http://localhost:5180 (Python's `http.server`); `run-aot.cmd serve` serves the last publish again. Use it for big
meshes and timings; publish again after a code change.

* GitHub Pages: `.github/workflows/deploy.yml` publishes on every push to `master` / `main`
  (Settings → Pages → Source: GitHub Actions) to https://mirekhlavicka.github.io/Metaxa/.
  The `<base href>` is set to the repository name.
* Google Drive: the OAuth client ID is in `Metaxa.Web/wwwroot/appsettings.json`. It is public by design (there is no
  secret); Google accepts it only from the addresses registered for it: the live demo, `http://localhost:5151`,
  `http://localhost:5180` and `https://localhost:44391` (IIS Express). To host the app elsewhere, create your own Google
  Cloud project (Drive API enabled, scope `drive.file`, a client ID of type "Web application" with your address as a
  JavaScript origin) and put its ID there, or remove the ID: the app then does not offer Google Drive. Adapt
  `wwwroot/privacy.html` too.

## Using the app

The tool rail on the left (a bottom bar on phones) opens the panels **File**, **Examples**, **Domain**, **Refine**, **Adapt**,
**Poisson**, **Heat** and **View**; **Build** builds the mesh (or cancels a running build). Progress and errors are shown over the view,
and an amber warning if the mesh has nearly flat tetrahedra (a safety net; see Known limits). The logo (the ball at the top; not on phones) is a soft reset:
back to the Domain panel, colours by surface, no example in the address (inputs and mesh stay).

* **File** - your inputs: the domain and its options, the function g, the Poisson and the heat problem, and the
  refinement and adaptation settings (not the mesh, the solution or the view); and the export of the mesh.
  * *New* clears all inputs (also in the Domain panel); it asks first if there are unsaved changes.
  * *Save to a file* downloads them as JSON under the name you enter; drop such a file onto the panel (or click there) to
    open it and build its mesh. The format is that of the examples, so a saved file can be added to them.
  * *Google Drive* saves the same file to the folder "Metaxa" in your own Drive, together with your own STL / PLY files
    the inequalities use, and lists, opens and deletes (to the trash) what is saved there. The app asks only for access to
    the files it made itself, and the sign-in is kept in memory only (about an hour). See the
    [privacy policy](https://mirekhlavicka.github.io/Metaxa/privacy.html).
  * *Export the mesh* downloads the current mesh (refined, adapted or repaired) for other programs:

    | Format | Contents | For |
    |---|---|---|
    | STL | the boundary triangles (binary) | 3D printing, CAD |
    | PLY | the boundary in double precision, each triangle with the colour and the number of its surface | MeshLab |
    | VTU | the tetrahedra with their quality, the function g and the solution u if shown (heat: the shown time) | ParaView, VTK, PyVista |
    | MSH | the tetrahedra and the boundary triangles with a named group per surface (Gmsh 2.2, text) | Gmsh, other FEM programs |

    When a P2 solution is shown, VTU and MSH contain quadratic, curved tetrahedra. STL has no shared vertices: programs
    join equal points, so places opened by the repair (see View) may touch again.
* **Examples** - ready-made domains in collapsible groups: curvature refinement, small features (reveal), triangle
  meshes (sdf; the penguin with an egg is there to try the mesh repair), adaptation to a function, the Poisson equation and the heat equation (these bring their data and boundary conditions), and the
  general ones (a hollow ball with three bores, the start example; torus, unions, pipe tee, bracket with a hole,
  gyroid, a cube with bores cut by `not`, superballs, hearts (degree-6 surfaces), a Schwarz P-like surface, a pipe
  winding along a helix, rings and grooves around a torus...). A click loads the example and builds it at once, so
  one can click through them; an example of the Poisson, heat, adaptation or refinement group then opens that tool.
  Some Poisson and heat examples advise a curvature refinement before solving, with a button beside "Solve".
  Picking an example puts it into the address (`?example=Torus`), so a link opens that example.
  The examples are data, not code: `Metaxa.Web/wwwroot/examples` holds one JSON file per example and `index.json`
  with the order (format in `README.md` there). Adding or changing one needs no recompiling, only a reload;
  files that cannot be read are listed in the Examples panel.
* **Domain**
  * **Inequalities** - one domain expression, see below. Empty = the whole box. The line above it names the current
    example or opened file, with "New" and a link to the Examples panel. The formula editor colours functions, variables, numbers and keywords,
    colours brackets by depth and marks the bracket matching the one at the cursor; unknown names stand out. The
    button in its corner opens it large over the app (Escape or the button again closes it). The Adapt function g,
    the sources f and the initial value u₀ use the same editor.
  * **Meshes** - the triangle meshes available as `sdf(name)`: bunny, bear, polarbear, teddy, cat, penguin, shrek,
    pear, michelinman, penguinegg (michelinman has overlapping parts: its example turns on "inside by winding number"). "Scale to the cube [-1, 1]³" (on by default) moves and scales every mesh used in the formula so its
    longest side spans [-1, 1] (each by its own bounding box), so it combines with formulas written for the unit
    cube. "Info" shows a mesh's size and box, "Box from mesh" sets the box around it. "Check" tells whether the
    mesh is a valid solid: closed, its pieces and genus, and whether the inside / outside sign jumps somewhere
    (overlapping or self-intersecting parts, inner shells, flipped triangles), which gives spikes and bridges in the
    tetrahedral mesh. It takes a second or two and is not part of the build. "Inside by winding number" (off by
    default) decides inside / outside of the meshes by the generalized winding number instead of the nearest triangle:
    right for such meshes (overlapping parts count as one solid, inner shells are ignored), up to about 2× slower.
    Your own STL or PLY file (binary or ASCII) can be dropped onto the Meshes section or chosen with a click: it is read in
    the browser (and uploaded only if you save inputs that use it to your Google Drive), gets a name from its file name (renamable) and stays in the list until the
    page is reloaded.
  * **Box and divisions** - X/Y/Z min and max and the divisions per axis. "Cubic cells (from x)" sets the Y and Z
    divisions so that the cells are cubes.
  * **Options** - *quality mesh* (better boundary triangles for FEM, about 1.3× slower; off = a fast first look);
    *reveal small features* (features smaller than a cell, such as a small ball or a thin plate, are found and the
    background mesh is refined around them; smallest cell h/2 to h/16; optionally also strongly curved surfaces).
* **Refine** - curvature refinement of the built mesh: boundary edges whose chord deviates from the exact surface or
  curve by more than a relative tolerance are split, then the mesh is improved around them (where a curve bends
  tighter than a cell, the approximation is given up locally rather than the quality). "Check the deviation"
  measures it first, "Back to the unrefined mesh" undoes all refinements.
* **Adapt** - adaptation of the mesh to a function g(x, y, z) (the first step towards FEM): tetrahedra where g is not
  well approximated by linear interpolation (error at the centroid, optionally also at the edge midpoints, relative to
  the range of g) get their longest edge split; new boundary vertices go onto the exact surfaces (a switch leaves them at
  the edge midpoints for comparison). "Show the levels of g" colours the mesh by 16 levels of g with contour lines
  (also on the clip cut), with a scale over the view; "Show the error" colours each tetrahedron by its error relative
  to the tolerance (blue below, red above: what the next round refines); "Check the error" measures without changing the mesh; "Back"
  returns to the mesh before adaptation. Example functions: fronts, a narrow peak, a saddle, waves; the domain examples
  in "Adaptation to a function" bring their own g (peaks and fronts at sharp edges and curved surfaces).
* **Poisson** - the steady heat equation −∇·(k∇u) = f on the mesh: f as a formula, k a constant, and one row per
  surface of the mesh with Neumann (k ∂u/∂n = g; the default, g = 0 = insulated), Dirichlet (u = g) or Robin
  (k ∂u/∂n + αu = g), g a formula. Click a surface on the model to select its row (click beside the model, or "Clear
  the selection", to unselect); hovering a row highlights its surface. Elements: P1, P2 with curved boundary edges
  (on the exact surfaces) or P2 straight. "Solve" shows u by levels; "Adapt the mesh to the data" refines where f or
  the boundary values are not well resolved. Without any Dirichlet or Robin surface u is fixed up to a constant.
* **Heat** - the heat equation c ∂u/∂t = ∇·(k∇u) + f from the initial value u₀(x, y, z) at t = 0: k and c constants, the
  same conditions per surface and the same elements as for Poisson; f and the boundary values may use the time `t`, e.g.
  `sin(6*t)`. The solution is kept at a number of evenly spaced times (frames); more *steps per frame* make it more
  accurate in time without more memory. "Solve" shows u while it is computed; the bar over the view plays it (speed,
  loop) or moves to any time, also with a clip plane or isosurfaces. A cancelled run keeps the frames computed so far.
  "Adapt the mesh to the initial value" refines where u₀ is not well resolved; the mesh then stays the same for all times.
* **View**, in three sections:
  * *Display* - colours by surface (with legend), by quality, by the levels of g, by the error of g or by the
    solution u; wireframe; **feature curves** (the edges where two surfaces meet, as thick lines); **smooth shading**
    (normals from the gradients of the inequalities, so curved surfaces look round and sharp edges stay sharp) with
    a **gloss** slider (a white Blinn-Phong highlight, as ParaView's Specular); for levels of g and u a **continuous
    scale** instead of 16 levels (viridis) and contour lines; **the value under the cursor** (x, y, z and u, g, the
    quality or the error at the point, with the surface's name; on touch screens by a tap). All off by default.
    The colour range of a solution: all its values (for heat over all times, so colours compare), the shown frame only,
    or set by hand.
  * *Clip plane* - along x, y or z, or **facing the view** (the plane is taken from the camera once and stays when
    rotating, so the cut can be seen from the side). The cut shows either the tetrahedra whose centre is on the kept
    side (the default: the mesh inside is visible) or the exact plane (the surface clipped at it and the plane cut
    exactly through the tetrahedra, so the levels of a P1 solution on it are exact; P2 is evaluated with its
    quadratic shape functions; no wireframe on the cut, its outline drawn with the wireframe).
  * *Isosurfaces* of u or g - one level (slider or number) or 2-8 evenly spaced levels, with the model's surface
    transparent or hidden; marked on the legend bar. Exact for P1; a P2 solution is split into 8 tetrahedra.
  
  Small x / y / z arrows in the bottom-right corner of the view show its orientation. Statistics: vertices,
  tetrahedra, boundary faces, vertices on curves and corners, min / mean quality, dihedral angles, boundary triangle
  angles, counts of the individual operations, time. "Mesh check" (a separate step) reports the boundary's pieces,
  genus and pinches and the tetrahedra lying outside the domain (spikes, and bridges between two walls close to each
  other). If it finds some, "Repair the mesh" removes them; "Back to the mesh before the repair" undoes it. Mouse:
  rotate, zoom, pan.

## Domain expressions

* Inequalities `<`, `>`, `<=`, `>=` between expressions of x, y, z, combined with `and`, `or`, `not` and brackets
  (`&&`, `||`, `!` also work). `not` binds stronger than `and`, `and` stronger than `or`. Each inequality `L < R` is
  one **surface** of the domain (a leaf), at most 58; `not` does not add surfaces: `not (A and B)` is read as
  `not A or not B`, and `not L < R` as `L > R`. Where a formula is undefined the point stays outside, with or without
  `not` (the complement is taken within the region where the formulas are defined).
* Operators `+ - * / %`, power `pow(a, b)` or `a ** b`. `^` is not power (NCalc reads it as xor) and is rejected.
* Functions (case-insensitive): `abs sign sqrt cbrt exp ln log log10 pow sin cos tan asin acos atan atan2
  sinh cosh tanh floor ceiling round truncate min max ieeeremainder if(cond, a, b)`, `cond ? a : b`, constants `pi`, `e`.
  Comparisons are allowed only inside `if` / `?:`.
* Where an expression is undefined (NaN, e.g. `sqrt` of a negative number) the point is outside.
* `sdf(name, x, y, z)` - the signed distance to a triangle mesh (negative inside); `sdf(name)` is short for
  `sdf(name, x, y, z)`. The coordinates may be expressions: `sdf(bunny, x - 0.2, y, z) < 0.05` moves the mesh and
  thickens it by 0.05, `sdf(bear, cos(0.5)*x + sin(0.5)*y, -sin(0.5)*x + cos(0.5)*y, z) < 0` turns it about z,
  `abs(sdf(bunny)) < 0.03` is a shell. Meshes combine with each other and with formulas like any inequality.

Examples:

```
x*x + y*y < 0.6 and abs(z) < 0.7                                  cylinder with flat ends
(x - 0.35)**2 + y*y + z*z < 0.36 or (x + 0.35)**2 + y*y + z*z < 0.36    two spheres
x*x + y*y + z*z < 0.81 and x*x + y*y + z*z > 0.49                 hollow sphere
max(abs(x), abs(y), abs(z)) < 0.8 and not (x*x + y*y < 0.1 or z < 0)   half cube with a bore
max(abs(x), abs(y), abs(z)) < 0.7 and not (x*x + y*y < 0.12 or y*y + z*z < 0.07 or x*x + z*z < 0.04)
                                                                  cube with three crossing bores
abs(sin(4*x)*cos(4*y) + sin(4*y)*cos(4*z) + sin(4*z)*cos(4*x)) < 0.4    gyroid
sdf(bunny, x - 0.2, y, z) < 0.05 || sdf(bear) < 0                  a moved, thickened bunny and a bear
```

## Using the library

```csharp
using Metaxa.Meshing;

var mesh = await TetMesher.BuildAsync(new MeshSettings
{
    XMin = -1, XMax = 1, YMin = -1, YMax = 1, ZMin = -1, ZMax = 1,
    DivisionsX = 20, DivisionsY = 20, DivisionsZ = 20,
    Constraints = "x*x + y*y + z*z < 0.8 and z < 0.3",
}, progress: null, CancellationToken.None);

// mesh.X, Y, Z                   vertex coordinates
// mesh.Tetrahedra                4 vertex ids per tetrahedron, positively oriented
// mesh.BoundaryFaces             3 vertex ids per face, pointing outwards; mesh.FaceSurface = its surface id
// mesh.VertexFlags               bit per surface the vertex lies on (1 bit = surface, 2 = curve, 3+ = corner)
// mesh.SurfaceLabels             text of each surface; mesh.Statistics = numbers of the run
```

Options: `QualityMesh`, `RevealSmallFeatures` (with `RevealHalvings`, `RevealCurvature`).
Tuning (defaults are fine): `SnapFraction`, `SmoothingPasses`, `FlipRounds`, `ImproveBelow`, `RepairRounds`.

Curvature refinement of a finished mesh:

```csharp
var refined = await TetMesher.RefineAsync(mesh, new RefineSettings { Tolerance = 0.02 }, progress: null, CancellationToken.None);
```

Adaptation to a function (the error of linear interpolation relative to the range of g):

```csharp
var adapt = new AdaptSettings { Function = "tanh(20*(x*x + y*y + z*z - 0.3))", Tolerance = 0.02, Midpoints = true };
var report = await TetMesher.MeasureAdaptationAsync(mesh, adapt);    // MaxError, Marked, Min, Max
var adapted = await TetMesher.AdaptAsync(mesh, adapt);
double[] g = TetMesher.EvaluateFunction(adapted, adapt.Function);   // values at the vertices
```

Finite elements (project `Metaxa.FEM`); surfaces are named by their label, those without a condition are insulated:

```csharp
using Metaxa.FEM;

var heat = await HeatSolver.SolveAsync(mesh, new HeatProblem
{
    Initial = "exp(-40*(x*x + y*y + z*z))", Source = "0", Conductivity = 1, Capacity = 1,
    Conditions = [new BoundaryCondition { Surface = "z = 0.3", Kind = BoundaryKind.Dirichlet, Value = "sin(6*t)" }],
}, new HeatSettings { EndTime = 0.5, Frames = 100, Elements = Elements.P2Curved });
// heat.Frame(k)                  u at time heat.Time(k): the vertices, for P2 then the edge nodes
// PoissonSolver.SolveAsync       the same for the steady problem (PoissonProblem)
```

Check, repair and export:

```csharp
var check = await MeshDiagnostics.CheckAsync(mesh);                  // IsClean, Boundary (pieces, genus, pinches), OutsideTetrahedra
var repair = await TetMesher.RepairAsync(mesh);                      // Outcome (NothingToDo, Repaired, Refused), Mesh, Before, After
File.WriteAllBytes("mesh.stl", MeshExport.Stl(repair.Mesh));         // also Ply, Msh
double[] u = TetMesher.EvaluateFunction(repair.Mesh, "x*y + z");
File.WriteAllBytes("mesh.vtu", MeshExport.Vtu(repair.Mesh, nodeFields: [new MeshField("u", u)]));
```

Triangle meshes for `sdf(name)`:

```csharp
using Metaxa.Meshing.Sdf;

var bunny = TriangleMeshFile.Read(File.ReadAllBytes("bunny.stl")).FitToCube();      // STL or PLY; FitToCube is optional
var settings = new MeshSettings
{
    XMin = -1.05, XMax = 1.05, YMin = -1.05, YMax = 1.05, ZMin = -1.05, ZMax = 1.05,
    Constraints = "sdf(bunny) < 0 and z > -0.5",
    Meshes = new Dictionary<string, TriangleMeshDistance> { ["bunny"] = new(bunny.Vertices, bunny.Triangles) },
};
var check = await MeshCheck.CheckAsync(bunny, settings.Meshes["bunny"]);   // optional: IsValidSolid, Topology, SignJumps
```

## Algorithm

1. **Background mesh** - body-centred cubic (BCC) lattice: 12 well-shaped tetrahedra per cell. The box faces are
   exact grid planes (half octahedra at the box are split into 2 tetrahedra), so the box needs no cutting.
2. **Expressions** - NCalc only parses; the tree is compiled into C# closures over `double`
   (constants folded, small powers unrolled), 60-100× faster than NCalc evaluation.
3. **Cutting, one surface at a time** - on each edge whose end values differ in sign, the root is found by
   Illinois regula falsi. A root near an end vertex moves (snaps) that vertex instead, if that keeps the tetrahedra
   valid; otherwise the tetrahedra are split conformingly (tetrahedron + pyramid, tetrahedron + prism, 2 prisms,
   quadrilaterals split by the smallest-vertex-id rule). Tetrahedra lying flat on the surface are repaired by
   splitting their longest edge.
4. **Classification** of tetrahedra by the logical tree; boundary faces get their surface; each vertex gets flags
   telling on which surfaces, curves (2 surfaces) and corners (3) it lies.
5. **Exact placement** of boundary vertices on their surface / curve / corner by a min-norm Newton method.
6. **Smoothing** - Gauss-Seidel on an active set; surface and curve vertices move along their surface / curve.
   A move is kept only if the worst tetrahedron around the vertex improves.
7. **Flips and collapses** around tetrahedra below `ImproveBelow` (0.6): edge removal (3-7 tetrahedra around an
   interior edge, optimal re-triangulation by dynamic programming; 3-2 flip), 2-3 flips, boundary 2-2 flips on
   nearly flat surface, and edge collapse (only towards the same or a more constrained vertex, with the link
   condition). Each operation is done only if the worst replaced tetrahedron improves; then smoothing again.

Options and extras:

* **Reveal small features** (option) - before cutting, tetrahedra that may hide a surface (all vertices on one side,
  e.g. a ball smaller than a cell) are found with few evaluations (stored values, one gradient, Newton steps inside
  the tetrahedron), and the background mesh is refined there by longest-edge bisection with closure; optionally also
  where a surface bends strongly for the cell size.
* **Quality mesh** (option) - smoothing and flips also improve the boundary triangles.
* **Curvature refinement** (Refine tool) - a post-processing step: boundary edges whose chord deviates from the exact
  surface or curve are bisected, the new vertices are projected exactly, and the mesh is improved around them without
  losing the approximation, except where a tetrahedron falls below 0.75 of the worst quality before the refinement:
  there quality wins (curves that bend tighter than a cell).
* **Adaptation to a function** (Adapt tool) - the same bisection and improvement as the curvature refinement, driven by
  the interpolation error of a given function; new boundary vertices are projected onto the exact surfaces, curves and
  corners, so refining for the function never loses the geometry.
* **Repair** (View tool, Mesh check) - where two walls of one surface meet in a slit narrowing to zero, tetrahedra bridge
  it at any cell size. A bridge is a tetrahedron whose centre is outside the domain and far out for its size, or with
  vertices on two walls facing each other. The bridges are removed, vertices where parts only touch are doubled, pinched
  edges are opened, the uncovered vertices are placed on the surface, and the mesh around is improved. The result is
  used only if it is better; a mesh without such places stays as it is.
* **Triangle meshes as leaves** - `sdf(...)` uses a C# port of
  [TriangleMeshDistance](https://github.com/InteractiveComputerGraphics/TriangleMeshDistance) (sphere hierarchy,
  angle-weighted pseudonormals for the sign). Formulas with `sdf` get exact gradients by forward differentiation
  (value and gradient in one distance query). When a leaf is a true distance (`sdf` of a shifted or rotated point,
  plus a constant), background vertices far from its surface get a bound from their neighbours instead of a query,
  without changing the mesh. Builds of 20k-50k triangle meshes take about 0.1 s at 16 and 0.2-0.5 s at 32 divisions
  in the browser.

* **Finite elements** - P1, or P2 with the edge nodes of the boundary projected onto the exact surfaces and curves
  (isoparametric; an element that would fold is left straight). Conjugate gradients with an incomplete Cholesky
  preconditioner. Heat equation: BDF2 with a fixed step and the consistent mass matrix, one factorization for all steps.
  The curved boundary matters: on a ball with u = 0 on the surface, curved P2 on 283 vertices has a smaller error at the
  vertices than P1 on 12 435.

Quality is the mean ratio (1 = regular tetrahedron). Typical results: minimum 0.55-0.6, mean about 0.92, no inverted
tetrahedra, boundary vertices on their surfaces to about 1e-16.

## Known limits

* Mesh validity must hold for any input, quality cannot: domains with thin wedges (two surfaces meeting at a small
  angle), tangent surfaces or cusps force poor elements there. Flat and inverted tetrahedra at surfaces running
  exactly through grid points (fixed 2026-12-19) no longer occur in any example or test sweep; the app still warns
  (amber, over the view) if a tetrahedron is nearly flat. Under-resolved features (thinner than a cell) can leave
  vertices off their surfaces; more divisions or "reveal small features" help.

* `min`, `max` and `abs` that form a whole side of an inequality are split into separate inequalities automatically
  (`max(abs(x), abs(y), abs(z)) < 0.5` is a cube with sharp edges and corners). Elsewhere, such as `abs(x) + y < 1`,
  the edge they make is rounded; write it as separate inequalities.
* An edge whose function changes sign twice along it is not detected (use more divisions).
* Faces at the border of an undefined (NaN) region have no surface and their vertices are not moved.
* Triangle meshes for `sdf` must be closed and consistently oriented; for an open mesh the inside / outside sign is
  unreliable near the holes (the Info shows it). Overlapping or self-intersecting parts make the sign jump inside the
  model: the mesh then gets spikes and bridges there (Check finds it; turn on "inside by winding number" or repair the
  file with a boolean union of its parts). Parts of a model that touch or overlap (fingers) leave a slit narrowing to zero, which no cell size resolves:
  "Repair the mesh" cleans most of it (the bottom of the slit stays ragged at the cell size), or change the formula:
  `sdf(m) < 0.01` fuses slits narrower than 0.02, `sdf(m) < -0.005` separates barely touching parts. Creases of a triangle mesh are not sharp features of the tetrahedral
  mesh (only curves between different inequalities are); they are resolved at the cell size.

## Third-party code

* ThreeJS 0.186.0 (MIT), in `Metaxa.Web/wwwroot/lib/three`, with its TrackballControls and fat-line addons
  (`examples/jsm/lines`).
* CodeMirror 6 (MIT, Marijn Haverbeke and others), bundled into `Metaxa.Web/wwwroot/lib/codemirror/formula-editor.js`;
  the packages and the licence text are in `LICENSE.txt` there, the source of the bundle in `tools/formula-editor`.
* `Metaxa.Meshing/Sdf/TriangleMeshDistance.cs` is a C# port of
  [TriangleMeshDistance](https://github.com/InteractiveComputerGraphics/TriangleMeshDistance)
  by José Antonio Fernández Fernández (MIT licence; the notice is in the file).
