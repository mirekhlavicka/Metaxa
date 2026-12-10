# Metaxa - tetrahedral mesher for 3D domains given by inequalities

Type a domain such as `x*x + y*y + z*z < 0.8 and z < 0.3` and get a conforming, good-quality
tetrahedral mesh of it, fully in the browser (Blazor WebAssembly + ThreeJS), hostable on any static web server.
It is the 3D step towards FEM (heat and wave equations) on tetrahedral meshes; nothing is solved yet.

**Live demo: https://mirekhlavicka.github.io/Metaxa/**

* `Metaxa.Meshing` - class library, no UI, depends only on NuGet `NCalc`. Usable from any .NET 11 app.
* `Metaxa.Web` - Blazor WebAssembly (AOT + SIMD in Release) with ThreeJS 0.186.0 served from this site
  (`wwwroot/lib/three`, MIT licence) via `importmap`. No npm, no CDN at run time.
* Single threaded on purpose (WebAssembly); the UI stays responsive and a build can be cancelled.

## Running

* Visual Studio 2026 (or .NET 11 SDK, see `global.json`): open `Metaxa.slnx`, press F5 (profiles `http`, `https`, `IIS Express`).
* Command line:

```bash
dotnet run --project Metaxa.Web --launch-profile http                 # http://localhost:5151
dotnet publish Metaxa.Web/Metaxa.Web.csproj -c Release -o publish    # AOT, needs: dotnet workload install wasm-tools
dotnet test Metaxa.Meshing.Tests -c Release                           # tests of the library, about 10 s
```

Debug runs interpreted and meshing is many times slower; use the published (Release, AOT) app for big meshes.

* GitHub Pages: `.github/workflows/deploy.yml` publishes on every push to `master` / `main`
  (Settings → Pages → Source: GitHub Actions) to https://mirekhlavicka.github.io/Metaxa/.
  The `<base href>` is set to the repository name.

## Using the app

* **Box** X/Y/Z min and max and the **divisions** per axis. "Cubic cells (from x)" sets the Y and Z divisions
  so that the cells are cubes.
* **Inequalities** - one domain expression, see below. Empty = the whole box. "Examples" fills in ready-made
  domains (sphere, cylinder, torus, union of spheres, cone, hollow sphere, pipe tee, bracket with a hole, gyroid...).
* **Build mesh** / **Cancel**, with progress of each phase.
* **View**: clip plane along x, y or z (by tetrahedron centroid, so the inside of the mesh is visible), colours by
  surface (with legend) or by quality, wireframe. Mouse: rotate, zoom, pan.
* **Statistics**: vertices, tetrahedra, boundary faces, vertices on curves and corners, min / mean quality,
  dihedral angles, and counts of the individual operations (snaps, cuts, flips, collapses), time.

## Domain expressions

* Inequalities `<`, `>`, `<=`, `>=` between expressions of x, y, z, combined with `and`, `or` and brackets
  (`&&`, `||` also work). There is no `not`: write the opposite inequality instead. Each inequality `L < R` is one **surface** of the domain (a leaf), at most 58.
* Operators `+ - * / %`, power `pow(a, b)` or `a ** b`. `^` is not power (NCalc reads it as xor) and is rejected.
* Functions (case-insensitive): `abs sign sqrt cbrt exp ln log log10 pow sin cos tan asin acos atan atan2
  sinh cosh tanh floor ceiling round truncate min max ieeeremainder if(cond, a, b)`, `cond ? a : b`, constants `pi`, `e`.
  Comparisons are allowed only inside `if` / `?:`.
* Where an expression is undefined (NaN, e.g. `sqrt` of a negative number) the point is outside.

Examples:

```
x*x + y*y < 0.6 and abs(z) < 0.7                                  cylinder with flat ends
(x - 0.35)**2 + y*y + z*z < 0.36 or (x + 0.35)**2 + y*y + z*z < 0.36    two spheres
x*x + y*y + z*z < 0.81 and x*x + y*y + z*z > 0.49                 hollow sphere
abs(sin(4*x)*cos(4*y) + sin(4*y)*cos(4*z) + sin(4*z)*cos(4*x)) < 0.4    gyroid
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

Tuning (defaults are fine): `SnapFraction`, `SmoothingPasses`, `FlipRounds`, `ImproveBelow`, `RepairRounds`.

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

Quality is the mean ratio (1 = regular tetrahedron). Typical results: minimum 0.55-0.6, mean about 0.92, no inverted
tetrahedra, boundary vertices on their surfaces to about 1e-16.

## Known limits

* `min`, `max` and `abs` that form a whole side of an inequality are split into separate inequalities automatically
  (`max(abs(x), abs(y), abs(z)) < 0.5` is a cube with sharp edges and corners). Elsewhere, such as `abs(x) + y < 1`,
  the edge they make is rounded; write it as separate inequalities.
* An edge whose function changes sign twice along it is not detected (use more divisions).
* Faces at the border of an undefined (NaN) region have no surface and their vertices are not moved.
