# CLAUDE.md

Guidance for Claude Code in this repository.

## What this is

A 3D tetrahedral mesher for domains given by inequalities in x, y, z, plus a client-side Blazor WebAssembly viewer. It is the 3D successor of the 2D mesher in `../ThreeChartDemo` and a rewrite of the older `../Ineq3DOnline/Ineq3DMesh`. FEM (heat or wave) on these meshes comes later.

- `Metaxa.Meshing/` is a class library with no UI. It depends only on NCalc 6.2.0.
- `Metaxa.Web/` is Blazor WebAssembly with ThreeJS. It references the library and only builds input settings and draws the result.

## Commands

```bash
dotnet build Metaxa.slnx
dotnet run --project Metaxa.Web --launch-profile http        # http://localhost:5151 (interpreted, meshing is slow)
dotnet publish Metaxa.Web/Metaxa.Web.csproj -c Release -o publish   # AOT + SIMD, about 2 min, needs wasm-tools
dotnet test Metaxa.Meshing.Tests -c Release                          # about 10 s; Release, Debug is much slower
```

- The SDK is pinned in `global.json` (.NET 11, `net11.0`).
- **Run the tests after every change to the mesher.** `Metaxa.Meshing.Tests` (xUnit v2):
  - `MeshTests`: 13 domains (`Cases`), each in fast mode and with `QualityMesh`. Checks: no inverted tetrahedra; each face in at most 2 tetrahedra; boundary faces = faces of one tetrahedron; closed, consistently oriented boundary; outward orientation (divergence-theorem volume = tetrahedron volume); no unused vertices; face surfaces flagged on their vertices; vertices on their surfaces (< 1e-9); volume against exact values; quality floors (min > 0.4, no dihedral < 10° or > 165°; quality mode: no boundary angle < 20°). Plus determinism, cancellation, bad settings, empty domain.
  - `ExpressionTests`: compiled closures against NCalc, functions and constants, rejected formulas, the domain tree.
  - The floors sit a little below today's results: if a change trips them, look at the numbers before loosening them.
- `MeshChecks` holds the validity checks; a throwaway console app in the scratchpad is still handy for tables of numbers (quality, angles, times) across all cases.
- `MeshStatistics` also reports FEM-oriented numbers: tetrahedra with a dihedral angle below 10° or above 165°, and boundary-triangle quality and smallest angle (counts below 20° and 30°).
- The UI was checked with `playwright-core` driving the installed Edge (`channel: 'msedge'`).
- Shell: Git Bash on Windows. There is no Python. Perl is available.

## Library: Metaxa.Meshing

- **`Expressions/ExpressionCompiler`.** NCalc only parses: it calls `LogicalExpressionFactory.Create`. The resulting `LogicalExpression` tree is compiled into nested C# closures over `double` (`Function3`), with constants folded and pow 2/3/4/0.5/-1 unrolled. This is about 60–100× faster than `NCalc.Expression.Evaluate`.
  - `^` is rejected: NCalc reads it as xor. Use `pow` or `**`.
  - Comparisons are allowed only inside `if(...)` or `?:`.
  - Built-in functions are listed in the class comment, including sinh, cosh, tanh and cbrt, which NCalc lacks.
- **`DomainExpression`.** The same parser as in 2D. A leaf is g = L − R; inside means g < 0 for `<` and g > 0 for `>` (the leaf keeps its sign, the tree node remembers the direction). There is no `not`. Identical leaves are shared. At most 58 leaves: bits 58..63 of the vertex flags are the box faces (`TetMesh.BoxXMin`…).
- **`TetMesher`** (partial: `.Cut`, `.Finish`, `.Quality`). The pipeline is described in the class comment:
  1. BCC background mesh. Box faces are exact grid planes, and half octahedra at the box give 2 tetrahedra each.
  2. Per leaf:
     - Illinois regula falsi roots on edges whose end signs differ.
     - Snapping when the root is within `SnapFraction` of an end vertex: the vertex's flags must be a subset of the other end's flags, volume must stay above 0.1× the old volume, and no earlier leaf may change sign.
     - Batch cut into tet + pyramid / tet + prism / 2 prisms. Every quadrilateral takes the diagonal through its smallest vertex id, which keeps the mesh conforming.
     - Repair of tetrahedra lying flat on the surface (longest-edge split, then cut again).
  3. Classification by the tree. A tetrahedron's centroid decides when its vertices give no answer.
  4. Boundary faces get the surface their 3 vertices share. Vertex flags are rebuilt from the boundary faces: 1 bit = face, 2 bits = edge, 3 or more = corner.
  5. Placement and smoothing:
     - exact placement with a min-norm Newton method (`Project`: 1 surface, a 2-surface curve, or a 3-surface corner);
     - Gauss-Seidel smoothing over an active set, where a move is kept only if the worst mean ratio around the vertex improves; with `QualityMesh` (off by default, a checkbox in the UI, about 1.3× slower) the boundary triangles count too (4√3·area / Σl²): a boundary vertex also tries the area-weighted centroid of its triangles, and when everything around it is above `ImproveBelow` but a triangle is below 0.8 it maximises the mean of its triangles instead;
     - flips (`TetMesher.Flips.cs`, `FlipRounds` rounds, each followed by smoothing of the touched vertices) around tetrahedra below `ImproveBelow` (default 0.6): edge removal of interior edges with 3..7 tetrahedra (best ring triangulation by dynamic programming; n = 3 is the 3-2 flip), 2-3 flips of interior faces, and boundary flips (the 2-2 flip of two boundary triangles on one surface bending < 20°, which re-triangulates the fan around the edge; a fan of one tetrahedron is a flat cap and is removed), and edge collapse v → w (only if the surfaces of v are a subset of those of w; link condition Lk(v) ∩ Lk(w) = Lk(vw) with a virtual vertex for the boundary; changed boundary triangles tilt < 25°; unused vertices are compacted afterwards). An operation is done only if the worst quality of the replaced tetrahedra rises. Boundary faces are recomputed when boundary flips or collapses happened. With `QualityMesh` the flips also work on tetrahedra lying on a boundary triangle below 0.8 (`Badness`: min of tet quality / `ImproveBelow` and triangle quality / 0.8, below 1 = to improve), and boundary flips and collapses count the old and new boundary triangles in their gain.
- Everything is single-threaded (WebAssembly), with structure-of-arrays and int ids. Edge keys use `PairKey.Comparer`, because the default long hash collides badly. Progress goes through the `MeshProgress` callback, which is where the UI yields.
- `TetMesh` is the result:
  - tetrahedra are positively oriented;
  - boundary faces point outwards and carry their surface ids;
  - each vertex has its flags;
  - `SurfaceLabels` holds the text of each surface;
  - `Statistics` holds the numbers of the run.

## Web: Metaxa.Web

- `App.razor` is the only page; there is no router. Inputs are the box and divisions per axis, and the inequalities with an examples list. It shows progress through `TimeSlicer` inside the `MeshProgress` callback, and `Cancel` cancels the build.
- `Services/MeshView` holds the face neighbours of the tetrahedra once per mesh. It builds the triangles to draw, either with a clip plane by tetrahedron centroid or without one. Colours are by surface or by quality (mean ratio).
- `wwwroot/js/scene.js` only renders. Coordinates are math coordinates with z up. Its functions are `setBox`, `setTriangles(positionBytes, colorBytes)` (non-indexed, 9 floats per triangle), `setWireframe` and `dispose`.
- ThreeJS 0.186.0 is vendored in `wwwroot/lib/three` and mapped by the second importmap in `index.html`. Keep the empty first importmap: .NET fills it in.
- JS interop calls are wrapped in try/catch, because the .NET 11 analyzer BL0016 requires it.

## Known limits / next steps

- Sharp edges inside one leaf (from abs, min or max) get rounded.
- An edge whose function changes sign twice along it is not detected.
- Faces at the edge of an undefined (NaN) region have no surface (`NoSurface`), and their vertices are kept fixed.
- Flips and collapses work on tetrahedra below `ImproveBelow` (0.6): the typical minimum mean ratio is about 0.55–0.6 (gyroid 0.47), mean about 0.92. 0.7 gives about 0.6–0.65 at about 1.4× the time.
