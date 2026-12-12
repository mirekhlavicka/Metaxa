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
  - `MeshTests`: 24 domains (`Cases`, including union and intersection of two spheres and 8 refinement examples), each in fast mode and with `QualityMesh`. Checks: no inverted tetrahedra; each face in at most 2 tetrahedra; boundary faces = faces of one tetrahedron; closed, consistently oriented boundary; outward orientation (divergence-theorem volume = tetrahedron volume); no unused vertices; face surfaces flagged on their vertices; vertices on their surfaces (< 1e-9); volume against exact values; quality floors (min > 0.4, no dihedral < 10° or > 165°; quality mode: no boundary angle < 20°, per case `MinBoundaryAngle`: the plate with a hole of about 1 cell radius has a few at 19.9°). Plus: no cut points inside the overlap of a union, pruning, determinism, cancellation, bad settings, empty domain.
  - `RefineTests`: refined meshes of several domains (curves, union, cone apex, NaN region, small holes, half ring, curved edges, both modes) pass the same validity checks, edges above the tolerance ≤ 1 %, volume at least as accurate; nothing to do on planes; determinism; a coarse torus halves its volume error.
  - `ExpressionTests`: compiled closures against NCalc, functions and constants, rejected formulas, the domain tree.
  - The floors sit a little below today's results: if a change trips them, look at the numbers before loosening them.
- `MeshChecks` holds the validity checks; a throwaway console app in the scratchpad is still handy for tables of numbers (quality, angles, times) across all cases.
- `MeshStatistics` also reports FEM-oriented numbers: tetrahedra with a dihedral angle below 10° or above 165°, and boundary-triangle quality and smallest angle (counts below 20° and 30°).
- The UI was checked with `playwright-core` driving the installed Edge (`channel: 'msedge'`).
- Shell: Git Bash on Windows. Python 3.13 (`python`) and Perl are available; Python is the easier choice for multi-line edits and number crunching.

## Library: Metaxa.Meshing

- **`Expressions/ExpressionCompiler`.** NCalc only parses: it calls `LogicalExpressionFactory.Create`. The resulting `LogicalExpression` tree is compiled into nested C# closures over `double` (`Function3`), with constants folded and pow 2/3/4/0.5/-1 unrolled. This is about 60–100× faster than `NCalc.Expression.Evaluate`.
  - `^` is rejected: NCalc reads it as xor. Use `pow` or `**`.
  - Comparisons are allowed only inside `if(...)` or `?:`.
  - Built-in functions are listed in the class comment, including sinh, cosh, tanh and cbrt, which NCalc lacks.
- **`DomainExpression`.** The same parser as in 2D. A leaf is g = L − R; inside means g < 0 for `<` and g > 0 for `>` (the leaf keeps its sign, the tree node remembers the direction). There is no `not`. Identical leaves are shared. At most 58 leaves: bits 58..63 of the vertex flags are the box faces (`TetMesh.BoxXMin`…).
- **`TetMesher`** (partial: `.Apriori`, `.Cut`, `.Finish`, `.Quality`, `.Flips`). The pipeline is described in the class comment:
  1. BCC background mesh. Box faces are exact grid planes, and half octahedra at the box give 2 tetrahedra each.
     - Apriori (`TetMesher.Apriori.cs`, like `ResolveMeshApriori` in the old `Ineq3DMesh`): all leaves are evaluated at the background vertices; every tetrahedron is classified with three-valued logic (`DomainExpression.Classify`: inside / outside / undecided from the leaf signs at its vertices, plus the mask of leaves the answer depends on; a leaf below an "or" with an inside child or an "and" with an outside child does not matter). Tetrahedra outside with no relevant leaf in their one-ring are deleted before cutting (`PrunedTetrahedra`).
  2. Per leaf:
     - Only the "core" tetrahedra, where leaf k is relevant, are cut; the classification is redone before each leaf and after snapping (with all leaves kept current at every vertex: new and moved vertices get all leaves evaluated, and a value of exactly 0 for a later leaf sets its flag). So the parts of a surface inside a union (or outside an intersection) are not cut.
     - Non-core tetrahedra that share a cut edge ("passive") are split by `BisectSplit`: their cut edges are bisected one by one in descending (larger id, smaller id) order, which gives the same face diagonals as the templates (smallest id), so the mesh stays conforming.
     - Illinois regula falsi roots on edges whose end signs differ.
     - Snapping when the root is within `SnapFraction` (0.35; 0.25 gave clearly worse meshes) of an end vertex: the vertex's flags must be a subset of the other end's flags, volume must stay above 0.1× the old volume, and no earlier leaf may change sign. (Snapping a surface vertex onto the curve with the new surface, when its edge leaves its surface, was tried: rare and no gain.)
     - Batch cut into tet + pyramid / tet + prism / 2 prisms. Every quadrilateral takes the diagonal through its smallest vertex id, which keeps the mesh conforming.
     - Repair of tetrahedra lying flat on the surface (longest-edge split, then cut again).
  3. Classification by the tree. A tetrahedron's centroid decides when its vertices give no answer.
  4. Boundary faces get the surface their 3 vertices share. Vertex flags are rebuilt from the boundary faces: 1 bit = face, 2 bits = edge, 3 or more = corner.
  5. Placement and smoothing:
     - exact placement with a min-norm Newton method (`Project`: 1 surface, a 2-surface curve, or a 3-surface corner); smoothing uses `ProjectChord` (gradients taken once per vertex visit, 1 evaluation per step, falls back to `Project`), which made smoothing about 5× faster;
     - Gauss-Seidel smoothing over an active set, where a move is kept only if the worst mean ratio around the vertex improves; with `QualityMesh` (off by default, a checkbox in the UI, about 1.3× slower) the boundary triangles count too (4√3·area / Σl²): a boundary vertex also tries the area-weighted centroid of its triangles, and when everything around it is above `ImproveBelow` but a triangle is below 0.8 it maximises the mean of its triangles instead;
     - flips (`TetMesher.Flips.cs`, `FlipRounds` rounds, each followed by smoothing of the touched vertices) around tetrahedra below `ImproveBelow` (default 0.6): edge removal of interior edges with 3..7 tetrahedra (best ring triangulation by dynamic programming; n = 3 is the 3-2 flip), 2-3 flips of interior faces, and boundary flips (the 2-2 flip of two boundary triangles on one surface bending < 20°, which re-triangulates the fan around the edge; a fan of one tetrahedron is a flat cap and is removed), and edge collapse v → w (only if the surfaces of v are a subset of those of w; link condition Lk(v) ∩ Lk(w) = Lk(vw) with a virtual vertex for the boundary; changed boundary triangles tilt < 25°; unused vertices are compacted afterwards). An operation is done only if the worst quality of the replaced tetrahedra rises. Boundary faces are recomputed when boundary flips or collapses happened. With `QualityMesh` the flips also work on tetrahedra lying on a boundary triangle below 0.8 (`Badness`: min of tet quality / `ImproveBelow` and triangle quality / 0.8, below 1 = to improve), and boundary flips and collapses count the old and new boundary triangles in their gain.
- **Curvature refinement** (`TetMesher.Refine.cs`, `RefineSettings`): a post-processing step on a finished mesh, run from the UI's Refine tool (`TetMesher.RefineAsync(mesh, refine)`; `TetMesh.Settings` keeps the build settings for it). `MeasureDeviationAsync` reports the worst chord deviation δ/L on surfaces and curves and how many edges would be split; it is not part of the build (about 400 ms on the gyroid).
  - Measure: each boundary edge gets the surfaces of its two boundary triangles (same = surface edge, different = curve edge); its midpoint is projected (`Project`) and split if δ > `Tolerance`·L (relative, agreed with the user), L above `MinEdgeFraction`·h, δ < L/2. A triangle with all edges fine but its centre off by more than 4/3·tolerance·L gets its longest edge split.
  - Split: edge bisection in all tetrahedra around the edge (conforming by itself), with longest-edge propagation only to edges ≥ 1.25× longer (`PropagateRatio`; strict LEPP gave about 2× the vertices into the regular interior, 1.5 worse worst tetrahedra). The new vertex goes onto the edge's surfaces; a split that would invert something is skipped.
  - Then smoothing and flips around the new vertices with the approximation protected (`_refine` set in `QualityStage`), always triangle-aware (`TriangleAware`: boundary triangles count as with `QualityMesh`, also in fast mode): boundary flips only if the new edge is within the tolerance; collapses only if each new boundary edge deviates below half the tolerance or no more than the edges it replaces (`CollapseKeepsChords`; with only "within the tolerance" the cylinder lost volume accuracy), unused vertices are renumbered at the end; curve vertices move only if their curve edges stay within it or do not get worse (agreed with the user: checked moves, not fixed vertices); move limits follow the local edge length.
  - The flips (`FlipAsync(round, region)`) and the angle flips start only in the region of the refinement: the new vertices and their neighbours, growing with what each flip round touched. Over the whole mesh they re-did quality-mode work on the untouched surface of a fast mesh: gyroid refinement 1.2 s → 0.54 s native, and its fast-mode triangles below 30° went back from 358 to 881 (the unrefined surface keeps fast-mode quality, as it should).
  - Speed (tolerance 0.03, 2 rounds, warm): torus native 0.38 s, build 0.09 s; in Edge with AOT about 1 s against a 0.21 s build (gyroid 4–5 s before the region limit), in the interpreted dev server 11 s. The cost is the triangle-aware stage: bisection halves equilateral triangles into 30-60-90 triangles of quality 0.75, below `TriangleGood` 0.8, so every bisected boundary triangle gets a flip attempt (torus flips round 1: 137 ms vs 20 ms without). It buys the quality (torus triangles below 30° 565 → 173, gyroid no triangle below 20°). The checked collapses cost nothing measurable (without them: same time or slower). Profile with the progress phases (the harness times each phase label) and a warm-up run.
  - Last in each round, angle flips (`AngleFlips`, up to 3 passes): the 2-2 flip of every boundary edge on one surface is done if the smallest angle of its two triangles rises by ≥ 1° and the tetrahedra do not get worse (or stay above `ImproveBelow`). Bisection leaves 30° angles (a halved equilateral triangle); triangle-aware smoothing and the collapses gave most of the gain, the angle flips a little more (torus triangles below 30° 316 → 297). Smoothing after the angle flips undid part of them.
  - Results (tolerance 0.02, 3 rounds, fast / quality mode): torus worst tetrahedron 0.52 / 0.49, smallest boundary angle 23.2° / 22.7°, 265 / 376 triangles below 30° (before the triangle-aware stage: 18.4°, 565 in fast mode); gyroid 22.3° / 21.4°, 568 / 481 below 30° (before: 15.7°, 1758). The remaining weak spot is still those bisection angles of 22–30°.
  - Refinement examples (in the tests and the UI, marked "refine"): small features (plate with a small hole, cube with two crossing holes of different radii (equal radii give two ellipses crossing at 4 singular points: a degenerate curve, refinement then made 5° triangles), pipe with a small side hole) and curved surfaces meeting in curved edges (half of a thin ring (6 % volume error before refinement), ring cut by a sphere, sphere with a narrow bore, ellipsoid with a slanted bore, cylinder with a wavy top).
  - The volume error is not a good refinement measure when convex and concave surfaces cancel: the bowl (hollow hemisphere) and the sphere with a bore get a larger net error after refinement because only the strongly curved surface is refined (the bowl: inner surface gap 8.1e-3 → 4.4e-3, outer barely changes at -8e-3). They are not in the refinement volume check.
- Everything is single-threaded (WebAssembly), with structure-of-arrays and int ids. Edge keys use `PairKey.Comparer`, because the default long hash collides badly. Progress goes through the `MeshProgress` callback, which is where the UI yields.
- `TetMesh` is the result:
  - tetrahedra are positively oriented;
  - boundary faces point outwards and carry their surface ids;
  - each vertex has its flags;
  - `SurfaceLabels` holds the text of each surface;
  - `Statistics` holds the numbers of the run.

## Web: Metaxa.Web

- `App.razor` is the only page (no router) and only the shell: the tool rail (left; a bottom bar on phones) with Domain, Refine, View and Build, the closable panel frame, the view with the status over it, and the work: `BuildAsync`, `RunAsync` (progress through `TimeSlicer` inside the `MeshProgress` callback, Cancel, errors), `ShowMeshAsync`, refinement (check, refine, back: only the first unrefined mesh is kept), drawing (`Redraw` merges slider events). It owns the mesh and the shared state (`_building`, `_error`).
- `Components/`: one component per panel, `DomainPanel`, `RefinePanel`, `ViewPanel`. A panel edits its input object, which the shell passes in (`DomainInputs`, `RefineInputs`, `ViewOptions` in `Services/`; the library's `MeshSettings` and `RefineSettings` are init-only records, so the inputs make them with `ToSettings()`), and raises `EventCallback`s; the shell does the work. Shared pieces: `Section` (the collapsible `<details class="sec">`; `Open` only sets the first state, so what the user opened or closed is kept) and `NumberInput<T>` (invariant culture, ignores text that is no finite number, other attributes go to the input). All panels stay rendered and are only hidden, so section state survives switching tools. A new tool (FEM) gets a `Tool` value, a rail button and a panel component.
  - String parameters need `@`: `Error="@_error"`; `Error="_error"` passes the text "_error" (found by the refactor check).
  - On phones (`isNarrow`, max-width 760px) the panel is a bottom sheet over the view, starts closed, closes on Build and Refine and opens again on an error; a landscape phone docks it beside the view. Progress, errors and a mesh summary are shown over the view, so they are visible with the panel closed.
  - The panels re-render with the shell on every progress tick (input objects are reference types); cheap today, add `ShouldRender` if a panel gets heavy.
- `Services/SceneInterop` (scoped service) is the only caller of `wwwroot/js/scene.js`; every call catches `JSException` (BL0016): drawing calls return the error text, the others fall back quietly. `Services/Examples` holds the example list (`ByName`, `NameOf`).
- Shareable address: picking an example sets `?example=<name>` (`setQueryParam` in `scene.js`, `history.replaceState`: no reload, no history entry); on start a known name (case-insensitive) loads that example and is rewritten to its exact name, an unknown one is removed. Editing the constraints to text that is no example removes it; box and divisions are not in the address (the example's own are used).
- `Services/MeshView` holds the face neighbours of the tetrahedra once per mesh. It builds the triangles to draw, either with a clip plane by tetrahedron centroid or without one. Colours are by surface or by quality (mean ratio).
- `wwwroot/js/scene.js` only renders. Coordinates are math coordinates with z up. The camera uses `TrackballControls` (free rotation, vendored next to three). Its functions are `resetView`, `isNarrow`, `setBox`, `setTriangles(positionBytes, colorBytes)` (non-indexed, 9 floats per triangle), `setWireframe`, `dispose`, and `getQueryParam` / `setQueryParam` for the address.
- ThreeJS 0.186.0 is vendored in `wwwroot/lib/three` and mapped by the second importmap in `index.html`. Keep the empty first importmap: .NET fills it in.
- JS interop calls are wrapped in try/catch (in `SceneInterop`), because the .NET 11 analyzer BL0016 requires it.

## Known limits / next steps

- `min`, `max` and `abs` forming a whole side of an inequality are split into separate leaves by the parser (`DomainExpression.ParseComparison`, also nested), so their edges stay sharp. Elsewhere (e.g. `abs(x) + y < 1`) they stay inside one leaf and an edge they make on the boundary gets rounded.
- An edge whose function changes sign twice along it is not detected.
- Faces at the edge of an undefined (NaN) region have no surface (`NoSurface`), and their vertices are kept fixed.
- Flips and collapses work on tetrahedra below `ImproveBelow` (0.6): the typical minimum mean ratio is about 0.55–0.6 (gyroid 0.47), mean about 0.92. 0.7 gives about 0.6–0.65 at about 1.4× the time.
- Boundary triangles: fast mode has a smallest angle of about 20–25° and hundreds of triangles below 30°; `QualityMesh` gives about 27–35°, almost none below 30°, mean triangle quality about 0.92–0.96, but 2–9 % fewer vertices than fast mode (collapses), so a slightly larger volume error. Limiting how far a collapse may move the surface was tried (distance of the removed vertex from the new triangles below 0.02–0.1 h): no effect at 0.05 h and above, and at 0.02 h it saves only part of those vertices and costs boundary quality, so it was dropped. Curve vertices in quality mode are already evenly spaced (neighbouring curve edges differ 1.03–1.24× on average).
- Speed of the default (fast) mesh is crucial: it is for a first look at the domain. Improvements that cost time go behind `QualityMesh`.

Next steps (agreed with the user 2026-12-11, in this order, starting the week of 2026-12-14):
1. ~~Refactor the UI into components~~: done 2026-12-12 (see the web section; App.razor 833 → about 400 lines). Checked with Playwright: the earlier scripts plus `refactor.mjs` (section state, field errors, number inputs, clip redraw, refinement settings, the cancel message).
   - Refinement speed, profiled 2026-12-12 (the first worry was partly a measurement mistake: the dev server is interpreted, about 11x slower than AOT, and the first refinement in a process includes the JIT). See the refinement section.
2. **A priori check of the background mesh** for each leaf function (see below).
3. **FEM** (heat, wave), later with adaptation to the initial value etc.

Earlier list:
- Curvature refinement: the a posteriori part is done (see the library section).
- **Next: a priori refinement of the background mesh** (agreed with the user 2026-12-11; only a note so far). Goal: reveal small features the grid misses, e.g. a small ball united with a big ball: no background vertex inside the small ball, so it disappears. Ideas to work out:
  - Detection per background tetrahedron and leaf, before cutting: the leaf value at the centre (and edge midpoints) against linear interpolation of the vertex values; a sign change at a sample point that the vertices do not show = a hidden feature. Optionally a gradient bound (|g| at a vertex < |∇g|·h means the surface may pass nearby). Only relevant leaves (the apriori classification) need it.
  - Refinement of the BCC mesh: rather than red-green (red 1:8 needs a diagonal choice, green closure in 3D has many templates and quality degrades over levels), consider newest-vertex / Maubach–Kossaczký bisection: BCC tetrahedra bisect into a bounded number of similarity classes, conformity by recursive closure; it is related to the existing `BisectSplit`. Grading and how many levels deep (limit like `MinEdgeFraction`) are open.
  - Cutting, snapping and smoothing then run on a non-uniform background mesh: check what assumes a uniform h (`_h`, `SnapFraction`, move limits, `MinEdgeFraction`) and make it local.
1. FEM preparation: vertex renumbering (Reverse Cuthill–McKee), export to VTK or Gmsh `.msh`.
2. Later if needed: warnings for under-resolved thin parts, P2 elements with midside nodes on the surfaces, graded meshes.
