# Implementation since the paper draft (2026-12-11)

Working notes for a later paper session. The sections in `paper/sections/` were drafted on 2026-12-11 and describe
the build pipeline as it was then. Since then three features were added to the code. **Incorporated into the paper on 2026-12-14** (see `paper/CLAUDE.md`, Status); keep this file as the fact sheet.
This file states exactly what the code does (with file names), the parameter values and the measured numbers, so the
paper can be updated from it. Read the code before writing: the root `CLAUDE.md` has the same facts in short form,
and the code comments are authoritative.

Timing conventions: "native" = desktop .NET JIT, warm (as `scripts/Experiments`); "AOT" = the published
Blazor WebAssembly app (AOT + SIMD) in Edge. The interpreted dev server is 10–50× slower and was never used for numbers.

Contents:
1. Curvature refinement (a posteriori, a post-processing step) — `TetMesher.Refine.cs`
2. Reveal small features (a priori refinement of the background mesh) — `TetMesher.Reveal.cs`
3. SDF leaves: signed distance to a triangle mesh — `Sdf/`, `Expressions/GradientCompiler.cs`, `TetMesher.Apriori.cs`
4. Where it could go in the paper, and references to check
5. Negation `not` / `!` in the domain text — `DomainExpression.cs`
6. Invalid solids and the mesh check — `Sdf/MeshCheck.cs`, `Sdf/TriangleMeshDistance.cs`, `MeshDiagnostics.cs`
7. Adaptation to a function — `TetMesher.Adapt.cs`

Sections 5–7 were incorporated into the paper on 2026-12-16 (domain.tex, adaptation.tex, results.tex).

---

## 1. Curvature refinement (a posteriori)

`TetMesher.RefineAsync(mesh, RefineSettings)`, `TetMesher.Refine.cs`. A separate step on a finished mesh (the UI's
Refine tool), not part of the build. `TetMesh.Settings` keeps the build settings, so the leaves are available again.
`MeasureDeviationAsync` only measures (worst chord deviation δ/L on surfaces and on curves, and the number of edges
a refinement would split).

- **Measure.** Each boundary edge gets the surfaces of its two boundary triangles: the same surface = a surface edge,
  different surfaces = a curve edge. Its midpoint is projected exactly (`Project`, the same min-norm Newton method as
  in the build: one surface, or the curve of two). The edge is split if
  - δ > `Tolerance` · L (relative tolerance, δ = distance of the midpoint from its projection, L = edge length),
  - L > `MinEdgeFraction` · h,
  - and δ < L/2.

  A triangle whose edges are all fine but whose centre deviates by more than 4/3 · tolerance · L gets its longest
  edge split.
- **Split.** Edge bisection in all tetrahedra around the edge (conforming by itself), with longest-edge propagation
  only to edges at least `PropagateRatio` = 1.25× longer. Strict LEPP gave about 2× the vertices, spread into the
  regular interior, and 1.5× worse worst tetrahedra. The new vertex is projected onto the edge's surface(s). A split
  that would invert a tetrahedron is skipped.
- **Improvement with the approximation protected.** Smoothing and flips run around the new vertices, always
  triangle-aware (boundary triangle quality counts, as in quality mode, also in fast mode):
  - boundary 2-2 flips only if the new edge is within the tolerance;
  - collapses only if each new boundary edge deviates by less than half the tolerance, or by no more than the edges it
    replaces (`CollapseKeepsChords`; with only "within the tolerance" the cylinder lost volume accuracy);
  - curve vertices move only if their curve edges stay within the tolerance or do not get worse (checked moves, not
    fixed vertices);
  - move limits follow the local edge length.

  The flips start only in the refined region (the new vertices and their neighbours, growing with what each flip
  round touched). Last in each round come angle flips: the 2-2 flip of a boundary edge on one surface, if the smallest
  angle of its two triangles rises by ≥ 1° and the tetrahedra do not get worse.
- **Results** (tolerance 0.02, 3 rounds, fast / quality mode):

  | | worst tet | smallest boundary angle | triangles < 30° |
  |---|---|---|---|
  | torus | 0.52 / 0.49 | 23.2° / 22.7° | 265 / 376 |
  | gyroid | – | 22.3° / 21.4° | 568 / 481 |

  Before the triangle-aware stage the torus in fast mode had 18.4° and 565 triangles below 30°; the gyroid 15.7° and
  1758. The remaining weak spot: bisection halves equilateral triangles into 30-60-90 triangles, so angles of 22–30°
  remain.
- **Cost** (tolerance 0.03, 2 rounds): torus native 0.38 s against a 0.09 s build; AOT about 1 s against 0.21 s.
- **Volume error is not a fair measure** when convex and concave surfaces cancel. The hollow hemisphere ("bowl") and
  the sphere with a bore get a larger net volume error after refinement, because only the strongly curved surface is
  refined. For the bowl the inner surface gap goes 8.1e-3 → 4.4e-3, while the outer stays at −8e-3.
- **Examples** (tests and UI, marked "refine"): plate with a small hole, cube with two crossing holes of different radii
  (equal radii give two ellipses crossing at 4 singular points: a degenerate curve, where refinement made 5° triangles),
  pipe with a small side hole, half of a thin ring (6 % volume error before refinement), ring cut by a sphere, sphere
  with a narrow bore, ellipsoid with a slanted bore, cylinder with a wavy top.
- Tests: `RefineTests`.

## 2. Reveal small features (a priori refinement of the background mesh)

`MeshSettings.RevealSmallFeatures` (off by default), `RevealHalvings` (1–4: smallest edge h/2 … h/16, default 2 =
h/4), `RevealCurvature` (sub-option). Code: `TetMesher.Reveal.cs`. Runs after the leaves are evaluated at the
background vertices and **before pruning**, which would otherwise delete the tetrahedra around a hidden feature.

**Problem.** A feature that lies inside one cell without crossing any edge (a ball smaller than a cell, a thin plate
or rod between grid planes) has the same leaf sign at all vertices, so the lattice method never sees it.

**Refinement.** Bisection of the longest edge with closure (Rivara):
- a tetrahedron around the edge whose own longest edge is a different one gets that edge split first;
- edge lengths are rounded to a fixed grid (quantum h² · 1e-9) and ties are broken by the edge key, so the order is
  strict and the result deterministic;
- no edge shorter than h / 2^`RevealHalvings` is split.

It runs on a dynamic mesh: flat linked lists of the tetrahedra around each vertex. (A `List<int>` per vertex was slow and
kept the WebAssembly GC busy.) A worklist checks every tetrahedron once and new ones as they appear. Global levels
instead made a thin rod refine one band per level: 51 levels, 1.9 s → 0.17 s with the worklist.

**Marks** (a tetrahedron is refined if one of them holds):
- **Hidden surface.** A leaf has the same sign at all 4 vertices, and it would matter if it were undecided there
  (three-valued `Classify` with that leaf set to "unknown"). Then:
  1. a filter without evaluation: |g| / slope < 2 L, with the slope from the stored values along the vertex's edges;
  2. at the most promising vertex only, the gradient (cached), requiring |g|/|∇g| < L;
  3. up to 4 Newton steps from it, each going 1.5× the Newton step and kept inside the tetrahedron. Plain Newton from
     outside a convex g never crosses the zero; the 1.5× overshoot does. A predicted zero outside the tetrahedron
     ends the search without an evaluation.

  The tetrahedron is marked if a sign change is found.
- **Unresolved feature** (a global pass when the worklist is empty, stored values only). Take the components of
  same-sign vertices. A component is unresolved if it has no "deep" vertex (one whose linear edge roots are all at least
  0.5 of the edge away) or is a single vertex: the cut's snapping would remove it. Without this mark the hidden ball
  first got 2 inside vertices and then vanished. |g|/|∇g| does not work here: the gradient vanishes at the centre of
  g = d² − r²; at the middle of a 0.05 plate it said 0.25.
- **Curvature** (sub-option; tetrahedra the surface crosses). The 6 edge-midpoint second differences give the Hessian
  (a 6×6 solve). Its tangential part, divided by the gradient of the linear interpolation, is the surface curvature κ.
  Refine if κ L / 8 > 0.05. The second difference of g itself is not usable: it flagged flat plates of (z − c)² < t²
  (23k vertices). Midpoint values are kept per edge and reused when that edge is split.

**Evaluations are kept low on purpose**, so that an expensive leaf (an SDF, section 3) stays affordable. They are
counted (`RevealEvaluations`; a finite-difference gradient counts 3).

**Results** (16 divisions; "curvature" = with the sub-option):

| Case | Without reveal | With reveal | With curvature |
|---|---|---|---|
| hidden ball r = 0.04 (cell 0.125) | lost | 82 % of the volume | 89 % |
| tiny balls (volume error) | – | −41 % | −10 % |
| thin rod (volume error) | – | −12 % | −7.6 % |
| plate thinner than a cell | – | exact | – |
| half thin ring, thin torus (volume error) | 6.3 % | – | 0.8 % |
| plate with a small hole (volume error) | 1.6e-3 | – | 2.4e-4 |

- Sphere, gyroid, unions and a thin shell: unchanged (bit-identical, no splits).
- A small ball (r 0.04) sticking 0.06 out of a ball of r 0.99: lost without reveal. With it, the intersection curve is
  meshed and the volume grows by 2.8e-4 (the exact bump is 2.33e-4; the rest is the big sphere refined around it).
- Worst tetrahedron ≥ 0.46; mean quality drops to about 0.75 in strongly graded meshes.

**Cost** (AOT):
- gyroid 1.4 → 1.75 s;
- hidden ball 0.03 → 0.12 s;
- torus with curvature 0.09 → 0.21 s;
- plate with a rod, with curvature: 1.5 s (20k vertices);
- natively 10–30 % of the build when nothing is found.

**Known limit.** Smoothing still uses the global h for its move limits (0.5 h). That is safe, because moves are kept
only if quality improves, but the limits are loose in refined regions.

Tests: `RevealTests`.

## 3. SDF leaves: signed distance to a triangle mesh

A leaf may contain `sdf(name, x, y, z)`: the signed distance to a closed triangle mesh, negative inside. `sdf(name)`
is short for `sdf(name, x, y, z)`. The coordinates may be any expressions, so the mesh can be moved, rotated or
scaled. Each sdf inequality is an ordinary leaf:
- meshes and formulas combine with and / or, e.g. `sdf(bunny, x - 0.2, y, z) < 0.05 || sdf(bear) < 0`;
- `abs(sdf(bunny)) < 0.03` is a shell around the surface;
- the curve between two different leaves is an exact sharp feature, as for formula leaves.

The meshes come from `MeshSettings.Meshes` (name → `TriangleMeshDistance`).

### 3.1 Distance query: a C# port of TriangleMeshDistance

`Metaxa.Meshing/Sdf/TriangleMeshDistance.cs` ports the header-only C++ library TriangleMeshDistance (José Antonio
Fernández Fernández, MIT licence, the notice is kept; github.com/InteractiveComputerGraphics/TriangleMeshDistance).

The algorithm is unchanged:
- **Tree:** a bounding-sphere hierarchy. Each split sorts the triangles by the coordinate of their first vertex along
  the longest axis of their bounding box and splits at the median. A node's sphere: centre = mean of the triangle
  vertices, radius = distance to the farthest vertex.
- **Distance to a triangle:** Ericson's closest-point routine, which also gives the nearest entity (a vertex, an edge or
  the face).
- **Sign:** the sign of (p − q) · n, where q is the nearest point and n the angle-weighted pseudonormal of the nearest
  entity (Bærentzen and Aanæs). It is correct for a closed, consistently oriented mesh.

Changes in the port:
- flat arrays instead of objects, with the triangle coordinates copied in leaf order;
- an iterative traversal with an explicit stack, visiting the nearer child first;
- the nearest point is returned;
- **warm start:** each query first measures the triangle that was nearest in the previous query. Queries come in
  spatially coherent sequences (grid rows, one vertex during smoothing), so this bounds the search tightly from the
  start. Results are identical; build time −30 %.

**Gradient** (`SignedGradient`): ∇d = (p − q)/d, from the same query.
- If q lies inside a face, the gradient is the face normal (exact even at d ≈ 0).
- On an edge or a vertex it is (p − q)/d, or the pseudonormal when d < 1e-9 × the mesh size (the direction is only
  rounding noise there).
- At the medial axis the gradient jumps, as it should.

**Platform.** The original C++ cannot be used through C++/CLI in WebAssembly, which is how the author's earlier .NET
Framework project used it. It can, however, be compiled into the .NET WebAssembly runtime (Emscripten, through
`NativeFileReference`, called by P/Invoke). Measured in the same AOT app with both versions on the same points, with
identical results:

| Mesh | Triangles | C# port, near / anywhere (µs) | C++ in WebAssembly, near / anywhere (µs) |
|---|---|---|---|
| sphere | 1,280 | 0.68 / 1.64 | 0.58 / 1.43 |
| sphere | 20,480 | 1.29 / 5.5 | 1.10 / 4.9 |
| torus | 20,480 | 1.25 / 4.6 | 1.08 / 3.9 |
| sphere | 327,680 | 4.8 / 26.8 | 4.3 / 25.0 |

"Near" = within 0.05 of the surface, "anywhere" = uniform in [−1, 1]³. So the port is 10–17 % slower per query. The
P/Invoke call per point costs nothing measurable. Native .NET (JIT) gives the same times as AOT WebAssembly. The
port was chosen: one code base for the browser, tests and desktop, and the gradient comes for free.

### 3.2 Exact gradients by forward differentiation

`Expressions/GradientCompiler.cs` (partial of `ExpressionCompiler`). `CompileLeaf(formula, meshes)` returns
`CompiledLeaf(F, Gradient, IsDistance)`. For a formula that uses sdf, the same parsed tree is also compiled into
closures that carry the value and its gradient (`Dual`: value, ∂x, ∂y, ∂z). This covers all operators and built-in
functions, with the chain rule through the sdf arguments.

Formulas without sdf get no gradient and keep the mesher's finite differences. This is deliberate: exact gradients for
them would change today's meshes (and the paper's numbers).

In the mesher (`TetMesher.cs`), a leaf with an exact gradient gives the value and the gradient in one evaluation. This
is used by Newton projection (`Project`), `SurfaceGradients` (the chord method in smoothing), `DistanceTo` and reveal's
Newton steps. Otherwise a forward-difference gradient costs 3 extra evaluations.

Measured on the bunny at 32 divisions: queries 285k → 193k, but the build only −8 % (AOT). Smoothing already used the
chord method, which takes one gradient per vertex visit and then one evaluation per step.

### 3.3 Distance leaves and the far-vertex bound

**Distance leaves** (`IsDistance`): the leaf is sdf of the point itself, or of a rigid motion of it, plus or minus
constants, possibly negated. Then |g| is the distance to g = 0 and g is 1-Lipschitz: |g(p) − g(q)| ≤ |p − q|.

A **rigid motion** is recognised when:
- the three sdf arguments use only + − × ÷, numbers, x, y, z and functions of constants (no `if`, no function of a
  variable); and
- at 6 fixed points they form one and the same affine map whose matrix is orthogonal (tolerance 1e-12).

That covers shifts (`x - 0.2`), rotations (`cos(0.5)*x - sin(0.5)*y`, …) and axis swaps. Scaling (`2*x`) and rounded
coefficients (`0.707*x`) are not recognised. That is safe: such leaves are only treated as ordinary leaves.

**Far-vertex bound** (`EvaluateDistanceAsync`, `TetMesher.Apriori.cs`, distance leaves only):
1. The background vertices are visited in grid order.
2. A vertex p takes the best lower bound |g(u)| − |p − u| over its already known neighbours u: the previous corner in
   x, y and z; for a cell centre, the 8 corners of its cell and the previous centre.
3. If the bound exceeds `FarMargin` × the longest cell side, p keeps the bound, with u's sign, and is not evaluated.
   `FarMargin` is 1, or 2 (`RevealFarMargin`) with reveal, whose prefilter looks 2 edges far.

A bound computed from a bound is still a bound. So `_g` of a distance leaf at a far background vertex is a lower bound
of |g| with the correct sign.

**Why no decision changes:**
- an edge with a sign change has both ends within one edge length of the surface, so their values are exact;
- the same holds for every tetrahedron the surface may cross;
- classification and pruning use signs only;
- reveal's prefilter discards vertices more than 2 edges away anyway.

Test: the mesh of `sdf(ball) < 0` is bit-identical to that of `sdf(ball) + 0*x < 0` (the same values, but not
recognised as a distance, so every vertex is evaluated), in both modes. The skipped count is in
`MeshStatistics.FarSkipped`.

Measured (native, both variants alternated in one process, median of 5):

| Mesh | 16 divisions | 32 divisions |
|---|---|---|
| bunny | −13 % | −35 % |
| bear | −31 % | −50 % |
| ball (STL) | −14 % | −23 % |
| hippopotamus | −8 % | −27 % |

A moved bunny recognised as a distance (the bunny-and-bear union): −23 %.

### 3.4 Input: STL, fitting to the unit cube

- `Sdf/Stl.cs` reads binary and ASCII STL. A file is binary if 84 + 50 n equals its size (ASCII files start with
  "solid", but so do some binary ones).
- Identical corner coordinates are merged into one vertex, which the pseudonormals need. Degenerate triangles are
  dropped. The facet normals are ignored: the orientation is the vertex order.
- `TriangleMesh.FitToCube()` centres the bounding box at the origin and scales uniformly so that the longest side spans
  [−1, 1]. The UI's "scale to the cube [-1, 1]³" applies it to every mesh used in a formula, each by its own box.
  This lets meshes combine with formulas written for the unit cube.

### 3.5 Where the time goes, and results

Query distribution (bunny, 23k triangles, 32 divisions, before the far-vertex bound and the exact gradients):

| Phase | Queries | Build time |
|---|---|---|
| evaluating the background vertices (mostly far points, about 4.6 µs each) | 14 % | 37 % |
| cutting | 13 % | – |
| placement and smoothing | 72 % | – |

Builds in AOT now (meshes fitted to [−1, 1]³; the box is the bounding box plus 5 %):

| Mesh | Triangles | 16 divisions | 32 divisions |
|---|---|---|---|
| bunny | 23,220 | 0.09 s | 0.31 s |
| bear | 39,186 | 0.07 s | 0.29 s |
| ball (STL) | 7,170 | 0.10 s | 0.48 s |
| hippopotamus | 50,000 | 0.05 s | 0.20 s |
| icosphere | 20,480 | 0.05 s | 0.27 s |
| analytic sphere (same radius) | – | 0.03 s | 0.21 s |

With 24 divisions and a box of ±1.05 (first build, AOT, excluding the download): polar bear (4.5k triangles) 0.33 s,
teddy bear (17k) 0.30 s, cat (91k) 0.35 s, penguin (225k) 0.66 s, Shrek head (4.9k) 0.45 s, pear (139k) 0.73 s.

- Mesh quality is as for formula domains: worst tetrahedron 0.52–0.64.
- The volume approaches the STL's own volume as the divisions grow. For the bunny: 23,334 at 16 divisions and 23,771
  at 32, against 23,911 for the STL (unscaled units).

### 3.6 Limits

- The mesh surface is polyhedral. Its creases are not features: only curves between different leaves are. They are
  resolved at the cell size.
- Open meshes: the distance is right, but the sign is unreliable near the holes. `IsClosed` reports this.
- Parts thinner than a cell need reveal, as for any leaf.

Tests: `SdfTests` (Metaxa.Meshing.Tests).

---

## 4. For the paper

Possible places:
- **Domain section:** sdf as a leaf type (meshes combined with formulas by the same Boolean tree).
- **Implementation:** the port, warm start, and forward-mode gradients for sdf leaves only.
- **Results:** a mesh example, the timing table, the far-vertex bound.
- **Background / cutting section:** reveal, as a pre-step of the lattice. It belongs before pruning in the pipeline
  figure.
- **A new subsection or a "post-processing" paragraph:** curvature refinement. The conclusion currently names local
  refinement as future work: update it.
- **Conclusion:** the paper names "browser (WebAssembly) timing factor" as an open `\todo`. Native JIT and AOT
  WebAssembly were close for the SDF queries (1.1 µs both), but whole builds were not compared systematically.

References to verify and add (none invented here; check them before citing):
- **TriangleMeshDistance** (software, GitHub, InteractiveComputerGraphics, José Antonio Fernández Fernández, 2021,
  MIT).
- **Bærentzen and Aanæs**, "Signed distance computation using the angle weighted pseudonormal", IEEE TVCG 11(3),
  2005, pp. 243–253: the sign test.
- **Ericson**, *Real-Time Collision Detection*, 2005: the closest-point routine.
- **Rivara**, longest-edge bisection, e.g. "Mesh refinement processes based on the generalized bisection of simplices",
  SIAM J. Numer. Anal. 1984, and the LEPP papers: reveal and curvature refinement.
- **Forward-mode automatic differentiation** (dual numbers): a standard reference, e.g. Griewank and Walther,
  *Evaluating Derivatives*, 2008.
- **Lipschitz bounds of distance functions:** the same idea as sphere tracing (Hart 1996, "Sphere tracing", The Visual
  Computer): the far-vertex bound is the grid analogue.

---

## 5. Negation `not` / `!` (added 2026-12-14, after the paper update)

**Paper differs:** `sections/domain.tex` (around line 18) says that there is no negation because ¬(L < R) is L > R. The
grammar now has `not` (also `!`). It adds no node type and no leaf, so the tree $\Tree$, the classification and
everything after parsing are unchanged; only the grammar paragraph needs updating.

- **Grammar.** `not` binds more strongly than `and` (`&&`), and `and` more strongly than `or` (`||`): `A or not B and C`
  = `A or ((not B) and C)`. Forms: `not A`, `!A`, `not (A or B)`, `!!A`, `NOT(...)` (case-insensitive). After the
  text is split at the top-level `or`s and then `and`s, a part that starts with `!` (but not `!=`) or the whole word
  `not` (not `nothing`) is negated. A `!` inside brackets of a formula (`if(!(x < 0), x, -x)`) is NCalc's logical not
  and is left alone. `x != 1` is still rejected.
- **No new node:** `Node.Negate()` returns the negated subtree: and ↔ or with negated children (De Morgan), and a leaf
  flips its direction δ (`<` ↔ `>`). The leaf function g is **not** negated. Negating g would make −g a different
  leaf with the same zero set: a second copy of the surface, with its own label and bit. Flipping δ keeps one shared
  leaf, as `<` and `>` already did. (The author's earlier project negated the function instead.)
- **Undefined points.** A leaf is false wherever g is NaN, for either direction. So `not` is the complement within the
  region where the leaves are defined: `not sqrt(x) < 0.5` is x > 0.25, and x < 0 stays outside.
- **Boundaries.** ¬(g < 0) is g ≥ 0. `<=` and `>=` were already read as `<` and `>`, and the zero set is the surface
  itself, so nothing changes.
- **Tests** (`ExpressionTests`, `MeshTests`):
  - 12 forms agree with their text rewritten without `not`, at 4000 random points away from the surfaces;
  - `not` shares the leaf and its label;
  - NaN behaviour;
  - rejected forms (`not`, `x < 1 and !`, `x != 1`, `!x`);
  - two domains give bit-identical meshes with and without `not`
    (`not x*x+y*y+z*z < 0.49` against `x*x+y*y+z*z > 0.49`, and a cube with `!(bore or z < -0.3)`).

## 6. Invalid solids and the mesh check (2026-12-15, not in the paper)

- Defect: spikes and bridges in meshes of some STL models (the user's Michelin man hand, 30 divisions, quality mode,
  reveal h/8 with the curvature criterion). Cause: the STL is closed (every edge in 2 triangles) but has overlapping or
  self-intersecting parts; the sign of the nearest triangle's angle-weighted pseudonormal then jumps inside the model,
  e.g. −0.031 → +0.031 within one tetrahedron of edge 0.03 with no zero. The cut takes the jump for a surface and
  reveal's curvature criterion refines down to it: 435 tetrahedra with the centroid outside by more than a quarter of
  their longest edge, 403 of them with a vertex clearly inside; boundary 2 pieces, χ = −15, 32 non-manifold edges.
  Without reveal: right topology, 2 non-manifold edges.
- Certificate: the signed distance g is 1-Lipschitz and zero where it changes sign, so an edge ab with g(a) g(b) < 0
  has |g(a)| + |g(b)| ≤ |ab|; more is a sign jump. `MeshCheck.CheckAsync`: lattice of cubic cells over the bounding
  box + 5 %, sized to about 100 000 points (h = cbrt(box volume / points)), each crossing edge bisected up to 8 times
  keeping the sign change (a jump at distance d from the surface keeps the sum near 2d while the part halves, so
  jumps down to d ≈ h/512 are found). Results: bear 59 jumps of 6 248 crossings, Michelin man 12 of 6 996; bunny,
  polarbear, teddy, cat, penguin, shrek, pear 0. With 48 cells along the longest side and no bisection the Michelin man
  showed none (tall thin box, small overlaps in the hands). Native 0.25–1.8 s.
- Topology of a triangle surface (`SurfaceTopology`): V − E + F, pieces by union-find, genus (2·pieces − χ)/2 when
  closed and manifold, non-manifold vertices from the link of each vertex (union-find of its triangles over shared
  edges). All 9 sample STLs are one piece of genus 0.
- Narrow gaps (tried and removed): two sheets closer than a cell are joined when a lattice vertex between them is
  snapped onto one; a lattice edge with two roots (in-out-in) is not seen. Sphere tracing of same-sign edges plus
  refining "squeezed" vertices fixed gaps down to about a quarter of a cell but not below the smallest refined cell,
  at 2–10× the cost; not kept. Literature to check: Hart 1996 (sphere tracing), Stander & Hart 1997, Plantinga &
  Vegter 2004, Snyder 1992, Duff 1992, Keeter 2020 (interval arithmetic), Jacobson et al. 2013 and Barill et al. 2018
  (winding numbers).
- Mesh diagnosis (`MeshDiagnostics.CheckAsync`, separate step): boundary topology plus tetrahedra whose centroid is
  outside the domain by more than 0.25 × the longest edge. Distance to the domain: CSG composition of leaf estimates
  g/|∇g| (and = max, or = min; the leaf's direction flips the sign). Clean on all 25 test domains in both modes (no
  centroid outside at all); Michelin man with reveal h/8 + curvature: 430 tetrahedra, worst 11.5 × the edge.
- Winding-number sign (option per `TriangleMeshDistance`, UI checkbox): inside where w > 1/2. Fast evaluation on the
  distance tree: dipole term A·(c − p)/|c − p|³ for children farther than 2 sphere radii, exact solid angles below
  (error 0.05–0.09 against the exact sum). Key observation that makes it nearly free: w is constant in the empty ball
  B(p, d), so w(p) is the value beside the nearest point on p's side of the nearest triangle; that per-triangle value
  (outer side; inner side + 1) is measured once with 7 samples, triangles crossed by another sheet fall back to exact
  evaluation, and an edge/vertex nearest point uses its pseudonormal only if its vertex stars are clean (well-shaped
  triangles, equal values). Buried triangles (outer value not 0) are skipped by the distance search, so g is the
  distance to the solid's boundary. Bear 59 jumps → 0, Michelin man 12 → 0; meshes clean except tiny cavities below
  the smallest cell; builds about 2× without reveal. Literature to verify: Jacobson, Kavan, Sorkine-Hornung 2013
  (generalized winding numbers); Barill, Dickson, Schmidt, Levin, Jacobson 2018 (fast winding numbers); Van Oosterom &
  Strackee 1983 (solid angle of a triangle).
- Tried and removed: closing enclosed cavities below 2 smallest cells (little gain: Michelin man pinched edges
  32 → 26) and repairing pinches by filling or opening tetrahedra (exposed faces with vertices inside the material,
  not projectable). Touching parts (slits narrowing to zero) are left to the formula: sdf(m) < −0.005 separates
  them, sdf(m) < 0.01 fuses them.
- UI example "Michelin man, overlapping parts" (michelinman.stl, 12 MB): sdf(michelinman) < −0.005, 30 divisions,
  box ±1.05, quality mesh, reveal h/8 + curvature, winding number: one piece, genus 0, clean diagnosis (AOT 14.5 s in
  fast mode). Without the winding number the same formula is genus 0 too, but 456 tetrahedra lie outside the model
  (most inside the body); the bear needs the winding number at any offset (33–163 tetrahedra outside without it).

## 7. Adaptation to a function (2026-12-15, not in the paper; the conclusion announces it)

- `TetMesher.AdaptAsync(mesh, AdaptSettings)` (`TetMesher.Adapt.cs`): refines a finished mesh for a given function g
  (a formula of the same grammar; sdf allowed). Indicator per tetrahedron: e_T = |g(c_T) − (1/4) Σ g(v_i)| (centroid);
  optionally max over the 6 edges of |g(m_e) − (g(a) + g(b))/2| (the centroid alone misses saddles: for x² − y² on the
  cube with holes the largest centroid error is 0.0042 of the range against 0.0092 with the midpoints). Marking:
  e_T > tol · (max g − min g), the range over all points evaluated in the round; undefined (NaN) tetrahedra are never
  marked. Each marked tetrahedron's longest edge is split (each edge once, largest error first, ties by edge key), with
  longest-edge propagation (ratio 1.25) as in the curvature refinement, so the mesh stays conforming. Limits: smallest
  edge h/16, 6 rounds, 300 000 vertices (defaults; tol 0.02).
- New boundary vertices are projected onto the leaf surfaces, curves and corners exactly as in the curvature
  refinement (the edge's surfaces from its boundary triangles, min-norm Newton). Option `ProjectBoundary = false`
  leaves them at the edge midpoint (on the old facet, never moved): the comparison case. Sphere (r = 0.9, 16 div),
  g = tanh(15x), tol 0.02, 4 rounds: volume error 1.35e-2 projected vs 1.53e-2 at midpoints; with projection all
  boundary vertices stay on the exact surface (< 1e-9).
- After each round: smoothing, flips and angle flips around the new vertices (the curvature refinement's quality stage,
  boundary chords protected at δ/L = 0.03), but no edge collapses (they would remove the vertices just added).
- Numbers (native .NET, tol 0.02, 5 rounds): sphere 16 div, g = tanh(20(r² − 0.3)): 4 031 → 27 541 vertices, largest
  error/range 0.142 → 0.032, worst tetrahedron (mean ratio) 0.42, 1.3 s; union of two spheres with midpoints 4 321 →
  45 586, 0.184 → 0.033; torus with a narrow Gaussian peak 3 670 → 3 850 vertices, 0.086 → 0.020, 41 ms; cylinder with
  the peak 0.095 → 0.020; saddle on the cube with crossing holes 2 625 → 8 964, 0.0092 → 0.0030 (tol 0.003), worst
  tetrahedron 0.38.
- Drawing (web): the levels of g as in the 2D project: per-vertex value normalised to 0..1, quantised to 16 levels in
  the fragment shader (viridis), contour lines from fwidth, on the boundary and on the clip cut.
  Colour by the indicator: each tetrahedron by (its error / range) / tolerance on a log scale 0.01..10 (blue below,
  light at the tolerance, red above = refined next); corner-front example before 947 of 12 107 tetrahedra above,
  after 296 of 61 442.

- Showcase examples (UI submenu "Adaptation to a function"; g built from the leaf functions so it changes fastest at
  curved surfaces and curved sharp edges): boundary layer exp(k·leaf), layer along an edge exp(−k(f1² + f2²)). Native,
  per example: vertices before → after, new surface / curve vertices, largest error/range before → after, volume
  difference projected − midpoint placement: ellipsoid layer 1 511 → 14 362, +2 314 / 0, 0.126 → 0.012, 6.0e-3
  (0.6 % of the volume); wavy-top cylinder 3 757 → 20 049, +2 426 / +72, 0.131 → 0.011; pipe tee joint 6 064 →
  26 311, +2 364 / +72, 0.148 → 0.018; sphere with a bore, rims 5 054 → 15 655, +2 343 / +130, 0.251 → 0.038;
  ellipsoid with a slanted bore 2 665 → 25 385, +2 196 / +27, 0.153 → 0.017, −2.4e-3; sphere cut by a curved surface,
  edge 6 833 → 14 167, +1 546 / +86, 0.117 → 0.012; half ball, peak at the sharp edge 2 256 → 4 527, +424 / +19,
  2.4e-4. Worst tetrahedron 0.40–0.53 (pipe tee at tol 0.02: 0.24). Candidates for the paper's comparison figure.

## FEM step 1: P1 Poisson (2026-12-16, `Metaxa.FEM`)

- −∇·(k∇u) = f, k constant; conditions per surface (leaf or box face, keyed by label text): Dirichlet u = g,
  Neumann k∂u/∂n = g, Robin k∂u/∂n + αu = g; default Neumann 0 (also faces at an undefined region).
- P1 on the mesh vertices; Dirichlet vertices (flag of any Dirichlet surface) eliminated; stiffness exact; load 4-point
  degree-2 rule per tetrahedron; boundary data 3-point degree-2 rule per triangle; Robin mass exact. Pure Neumann: mean of
  the discrete right side subtracted, one unknown pinned, u shifted to ∫u = 0; mismatch reported.
- Own solver (WebAssembly, single thread): CSR, reverse Cuthill–McKee, CG with IC(0) (diagonal shift on breakdown),
  tolerance 1e-10 relative. CSparse.NET Cholesky only as a test reference (agreement 1e-12).
- Manufactured u = sin x e^y cos z (−Δu = u), 8 / 16 / 32 divisions (fast mode), L² and H¹-seminorm errors (Keast 11-point):
  - sphere r 0.9, Dirichlet: unknowns 307 / 2 733 / 23 413; L² 4.34e-3, 1.10e-3, 2.69e-4; H¹ 0.163, 0.0817, 0.0408; CG 11 / 20 / 37.
  - sphere cut by z > −0.3, Neumann on the sphere, Dirichlet on the plane: L² 5.65e-3, 1.43e-3, 3.64e-4; H¹ 0.142, 0.0710, 0.0357; CG 17 / 30 / 57.
  - sphere, Robin α = 3: L² 4.44e-3, 1.11e-3, 2.71e-4; H¹ 0.161, 0.0814, 0.0407; CG 16 / 27 / 52.
  - cylinder r 0.8, |z| < 0.7, Dirichlet ends, Neumann side: L² 5.91e-3, 1.23e-3, 3.13e-4; H¹ 0.164, 0.0777, 0.0388; CG 16 / 27 / 53.
  - rates L² 1.97–2.26, H¹ 0.98–1.07.
- All 25 mesher test domains (u = e^x sin y + z², Dirichlet everywhere), fast and quality mode: CG 4–26 iterations;
  gyroid 12 000 unknowns: assembly 90 ms, solve 4 ms (native). Jacobi about 3× the iterations of IC(0).

## FEM step 5: adapting the mesh to the data (2026-12-16)

- `AdaptSettings.SurfaceFunctions`: functions on surfaces (boundary data). Per boundary triangle of such a surface the
  interpolation error at its centroid (optionally its 3 edge midpoints) relative to that surface's range; its longest edge
  is split if above the tolerance. Same bisection, projection and quality stage as the volume adaptation; one edge list
  ordered by error / limit.
- Poisson: adapt to f (tetrahedra) and to each surface's g (triangles). Comparison (manufactured u = sin x e^y cos z,
  coarse mesh of 8 divisions, adapted to f and the boundary data, tolerance 0.002, 4 rounds, smallest edge h/8; L² error
  of P1, projected new boundary vertices / at edge midpoints on the old facets):
  - sphere, Dirichlet: 808 / 785 vertices, 3.921e-3 / 3.922e-3 (equal);
  - cylinder, Dirichlet ends + Neumann side: 1 539 / 1 589, 4.642e-3 / 4.667e-3;
  - sphere, Robin α 3: 920 / 866, 4.131e-3 / 4.486e-3 (−8 %);
  - sphere cut by a plane, Neumann on the sphere: 925 / 954, 4.294e-3 / 5.145e-3 (−17 %).
  - Reading: Dirichlet data are imposed at the vertices either way; a flux through a curved surface needs its true area
    and normals. To strengthen for the paper: a convergence series (several rounds / tolerances) and P2.

## FEM step 6: P2 elements, straight and curved (2026-12-16)

- Nodes: vertices + edge midpoints. `P2Straight`: midpoints on the straight edges (the domain is the mesh polyhedron). `P2Curved`: the midpoint of each boundary edge is projected onto the exact geometry with the mesher's min-norm Newton method: onto the surface of its boundary faces, or onto the intersection curve when its two boundary faces lie on different surfaces (sharp edges). Interior edges stay straight, also when both ends are on the boundary.
- Isoparametric map from the 10 nodes on every tetrahedron (affine when straight); stiffness and load by Keast's 11-point rule (degree 4); boundary data and the Robin mass on the 6-node triangle by Dunavant's 6-point rule (degree 4). Dirichlet values at vertices and at the edge nodes of Dirichlet faces.
- Validity: det J of a curved tetrahedron checked at the 11 quadrature points, its vertices and edge midpoints; below 0.1 × the straight det J its curved edges are made straight again (iterated). Sphere r = 0.9 with a bore r = 0.2, 8 divisions (h = 0.25): 40 of 1 011 curved edges straightened; all 25 mesher test domains: at most 64.
- Same solver (CSR, RCM, IC(0)-CG, tolerance 1e-10).
- Convergence (manufactured solutions, 4/8/16 divisions, fast mode; L² and H¹-seminorm errors over the discrete (curved) domain, Keast 11 points):

| case | P1 L² @16 | P2 straight L² @16 (rates L²/H¹) | P2 curved L² @16 (rates L²/H¹) |
|---|---|---|---|
| sphere r = 0.9, u = (0.81 − r²)eˣ, u = 0 on the sphere | 9.04e-3 | 6.00e-3 (2.00 / 1.40) | 7.08e-5 (3.07 / 2.06) |
| sphere ∩ z > −0.3, u = sin x eʸ cos z, Neumann on the sphere, Dirichlet on the plane | 1.43e-3 | 4.10e-4 (1.84 / 1.55) | 1.78e-5 (3.13 / 2.13) |
| sphere, Robin α = 3 | 1.11e-3 | 2.43e-4 (2.01 / 1.41) | 2.07e-5 (3.03 / 2.07) |
| cylinder r = 0.8, |z| < 0.7, Dirichlet ends, Neumann side | 1.23e-3 | 1.76e-4 (2.01 / 1.80) | 1.85e-5 (3.22 / 2.24) |

  Unknowns at 16 div: P1 2 700–4 000, P2 21 000–29 000; IC(0) CG iterations P1 20–30, P2 38–64.
- Caveat for the paper: with the analytic u imposed as Dirichlet data everywhere (sphere, u = sin x eʸ cos z), straight P2 reaches rate 3 too (1.91e-5 vs curved 2.14e-5 at 16 div), because the data are exact on the polyhedral faces as well; real Dirichlet data are known only on the true boundary, hence the zero-Dirichlet case above.
- All mesher test domains (25, both modes), u = eˣ sin y + z², Dirichlet everywhere: curved P2 valid everywhere, CG 12–51, relative L² error 2–400× below P1 on the same mesh. Gyroid: 127 361 unknowns, 2.78M nonzeros, assembly 1.6 s + solve 0.17 s native (P1: 12 026 unknowns, 0.23 s).


## In the paper (2026-12-18)

FEM steps 1, 5 and 6 are now in the paper: `sections/fem.tex` and `sec:results-fem`, with fresh numbers from the
Experiments mode `fem` (data/femconv.csv, femdomains.csv, femadapt.csv). The adaptation comparison there is a tolerance
sweep (0.008..0.0005, 8 rounds, smallest edge h/16) instead of the single tolerance of the unit test, and it adds P2:
curved P2 on projected meshes against straight P2 on midpoint meshes (curved P2 on midpoint meshes breaks: vertices on
the old facets, edge nodes on the true surface).

## Examples as data, and old samples worth showing (2026-12-18, for a revision of the paper)

The user's note for the paper: **an advantage of the algorithm is that it supports arbitrary nonlinear leaf functions,
not only quadrics and planes.** Most examples in the paper today are spheres, cylinders and planes; this should be
shown better. After the migration of the old project's samples (`../Ineq3DOnline`) is complete, the paper needs a
revision: tests, figures and tables from the new examples.

- The web app's examples are now JSON files (`Metaxa.Web/wwwroot/examples`, one file per example, `index.json` = menu
  order, format in `README.md` there); converted old samples use 30 divisions and the quality mesh.
- Converted so far (native, quality mode; time, vertices, worst mean ratio, smallest boundary angle, topology):
  (measured at 30 divisions; the app's examples now use fewer, 2026-12-18: hollow ball 16, superballs 20, star 16,
  frame 20, hearts 16 on the longest side, pipe cross 16, bumpy spheres 10, screws 30; re-measure for the paper)
  - Hollow ball with three bores (spherical shell, three bores off-axis): 0.52 s, 13 467, 0.60, 27.0°, genus 2.
  - Superball with a bore and a ring of small superballs (|x|⁵ + |y|⁵ + |z|⁵ < r⁵, union of 9 superballs): 0.92 s,
    17 439, 0.60, 27.0°, genus 1. **Non-quadric leaves (degree 5).**
  - Three cylinders cut by a star (sqrt|x| + sqrt|y| + sqrt|z| < 1.89: not differentiable on the coordinate planes,
    its creases are inside one leaf and get rounded at the cell size): 0.54 s, 21 794, 0.57, 26.5°, genus 0.
    **Non-smooth, non-polynomial leaf.**
  - Tetrahedral frame (4 balls, 6 rods with arbitrary axis directions and flat end caps; 22 leaves): 1.4 s, 8 654,
    0.54, 24.8°, genus 3.
  - Half heart on three legs, with a superball hole: (2z² + y² + x² − 1)³ < (0.1z² + y²) x³ (**degree-6 algebraic
    surface**), z < 0, three legs, minus a degree-4 superball; non-cubic box 30 × 28 × 23: 0.29 s, 6 475, 0.60, 30.5°,
    genus 0.
  - Heart cut flat, with a paraboloid spike: (2x² + y² + z² − 1)³ < (0.1x² + y²) z³ and x < 0.25, or
    y² + (z − 0.2)² < 0.05 (1 − x) and x > 0 (paraboloid tip at x = 1; box widened to 1.1, the tip touched the old
    box face); 24 × 28 × 30: 0.34 s, 10 195, 0.60, 27.3°, genus 0.
  - Two bumpy spheres (reveal): r² < (cos 12x + cos 12y + cos 12z)/6 + 0.6 or the same with sin (trigonometric,
    strongly curved leaves); one solid with 4 enclosed cavities (boundary of 5 pieces, genus 0 each); box ±1.1, 30 div,
    quality: no reveal 0.49 s, 16 438 vertices, volume error -0.70 % (reference: 90 div + reveal h/4 + curvature);
    reveal alone identical (nothing hidden); reveal + curvature h/2: 2.7 s, 43 376, -0.17 %, worst 0.46;
    h/4: 3.4 s, 53 891, -0.15 %, worst 0.50, smallest boundary angle 21.0°; h/8: 3.5 s, 55 750, -0.15 %.
    Shows the curvature criterion of reveal on a non-quadric surface.
  - Poisson: half of a pipe cross (3 pipes and 3 bores, x < 0), hot end, cold ends, Robin ends and bore, a heat
    source in a wall; u 0..1; P1 57 CG iterations.
- **The user's pick (2026-12-18): "Screw on a pipe: hot fluid in the bore, cold casing with a band heater (Poisson)" is a very
  good example for the paper** (FEM section; file `Metaxa.Web/wwwroot/examples/screw-on-a-pipe-hot-fluid-cold-casing-poisson.json`).
  Domain: helical blade between two helicoids x sin 8z − y cos 8z < 0 < x sin 8(z + 0.2) − y cos 8(z + 0.2) (non-polynomial
  leaves), inside x² + y² < 0.9, trimmed at the ends ((z < 1.1 or x < 0) and (z > −1.1 or y < 0)), joined to a pipe
  0.05 < x² + y² < 0.1; box ±1 × ±1 × ±1.4, 21 × 21 × 30, quality: 8 481 vertices, worst 0.50, smallest boundary angle
  20.2°, one piece, genus 1. Poisson (f = 0): bore Robin α = 5 with fluid temperature T = 0.2 + 0.8 exp(−1.2 (z + 1.4))
  (g = αT); blade rim (casing) Dirichlet u = 0.8 exp(−40 (z − 0.5)²) (cold casing with a band heater); both blade faces
  Robin α = 0.5, g = 0; ends and trimmed faces insulated. P1: u 0..0.865, 32 CG iterations; near the pipe u falls from
  about 0.8 (bottom) to 0.23 (top), across the blade to the casing; at the band the blade tips reach 0.72 and heat
  flows inward. Boundary-data error on the rim 0.077 of its range: 241 rim triangles above tolerance 0.01, so
  adaptation to the boundary values refines along one turn of the helical rim, with new vertices projected onto the
  exact helicoid/cylinder curve: shows exact geometry + FEM data adaptation on a non-quadric domain.
  The sister example "Screw on a rod: a heat sink with a hot spot in the blade (Poisson)" (same helicoids, rod
  x² + y² < 0.2, box z ±1.51; flat ends cut the blade in a 7.5° wedge at the rim, worst tetrahedron 0.27) is weaker.
- **The user's pick (2026-12-18): "Torus with eight rings threaded on it (refine)" is good for the paper, section on
  curvature refinement** (file `Metaxa.Web/wwwroot/examples/torus-with-eight-rings-threaded-on-it-refine.json`).
  From the old project (`Toruses1(8, 0.7, 0.2, 0.1) | Torus(0, 0, 0, 0.15, 0.7, 0, 0, 1)`): a torus (R 0.7, tube 0.15)
  with 8 rings (R 0.2, tube 0.1) centred at 0.7 (cos θ, sin θ, 0), θ = k·45°, axis (−sin θ, cos θ, 0) tangent to the big
  circle: (sqrt((c x + s y − 0.7)² + z²) − 0.2)² + (−s x + c y)² < 0.01; union of 9 tori (quartic leaves), the rings
  fused into collars around the tube (one piece, genus 1). Box ±1.05 × ±1.05 × ±0.5, 24 × 24 × 11, quality mesh.
  Default refinement (tolerance 0.03, 2 rounds), native; volume against 80 div + reveal h/4 + curvature (0.583938):
  vertices 3 225 → 23 446; max deviation surface / curve 0.160 / 0.090 → 0.055 / 0.030 (edges above 3 823 → 1 532);
  volume −4.33 % → −0.14 %; worst tetrahedron 0.58 → 0.40; smallest boundary angle 29.0° → 11.4°; 2.0 s.
  From 20 × 20 × 10: −6.55 % → −0.29 %, 12.3°; from 16 × 16 × 8: −10.53 % → −0.50 %, 17.7°. For comparison, reveal +
  curvature (h/4) from 12 × 12 × 6 gives −0.11 % (relative to 60 div with reveal) with 27 432 vertices in 3.1 s.
  Weak point to look at before the paper: the 11° boundary angles after refinement (probably at the ring–torus curves).
- **The user's pick (2026-12-18): the half heart is a good candidate** for the paper (figure and test case).
- Other candidates: the heart, the superballs and the star (non-quadric, non-smooth leaves) for figures and
  for the test set (volume can be measured against a fine reference mesh where there is no closed form).

## Robustness: roots at a vertex up to rounding (2026-12-19)

- Defect: a vertex where leaf j is zero only up to rounding (e.g. g = −5.55e-17 at the triple corner of three equal
  cylinders x²+y², x²+z², y²+z² < 0.25, which lies on a BCC body diagonal from (0.3, −0.3, 0.3) to (0.4, −0.4, 0.4) at
  10 divisions) counted as strictly inside or outside. When leaf j was cut, the roots on the edges from that vertex lay
  about 1e-16 from it; snapping was refused (the vertex already lay on other surfaces: the flag-subset rule), so each such
  edge got a new vertex at the same point: 6 vertices at one point, 24 zero-volume tetrahedra right after the cut
  (before placement, smoothing or flips), 9 inverted at the end. Other cases: a grid corner on two cylinders
  ((0.4, −0.4, 0.3): 0.16 + 0.09 = 0.25), a helicoid that is a grid plane.
- Rule: a root within `RootTouchFraction` = 1e-8 × h (h = smallest cell side) of an end vertex marks that vertex as
  lying on the surface (flag set, g = 0, no move), before snapping. Afterwards the vertex never starts a cut of that
  leaf, exactly as for a vertex where g is exactly 0. This makes the cut points strictly interior to their edges
  (at least 1e-8 h from both ends), so every sub-tetrahedron of the templates has a volume far above rounding.
- Measured (native, divisions 6..32, fast and quality mode, 162 meshes of the star, the half pipe cross and the screw):
  before 21 meshes with a tetrahedron of mean ratio 0 or inverted, after none; worst mean ratio after: star 0.29,
  half pipe cross 0.10 (6 divisions, cell 0.33 against bore radius 0.22), screw 0.17 (7.5° wedges of the geometry).
  Touched vertices are common (sphere cut by two planes at 20 divisions: 415, because 0.3 is no grid value in floating
  point) but snapping used to handle them when the vertex had no other surface; the 25 test domains pass unchanged
  floors. Statistic `MeshStatistics.Touched`.
- For the paper: the validity argument of the cut (sub-tetrahedra of a positively oriented tetrahedron cut at interior
  edge points are positively oriented) needs the cut points to be bounded away from the vertices; this rule gives it.

## Labels, exact placement and missed corners (2026-12-19)

Found in sweeps of divisions 6..32 (star, half pipe cross, cube with three bores, screw; fast and quality mode),
checking face labels (`FacesWithWrongSurface`), faces without a surface and the distance of boundary vertices from
their surfaces (`MaxSurfaceDistance`):
- Relabelling after flips: faces replaced by boundary flips and collapses are labelled from the final vertex flags
  (those placement uses), no longer from the cut-stage flags. Before: star at 31 divisions, 12 faces labelled z = −1
  with a vertex not on it (a corner of cylinder, star surface and box face whose first faces did not include the box;
  placement moved it 5e-6 off the box).
- Placement retries: placement used to run once, before smoothing; a move leaving a neighbour below mean ratio 0.05
  (and below half its quality) or inverting it was refused, and the vertex stayed off its surface (half pipe cross at
  13 and 21 divisions: 8e-3 and 3e-3; three bores at 10: 1.6e-2). Now refused vertices are retried after smoothing with
  the same test, then accepted at any valid position (no tetrahedron inverts) before the flips, and retried after each
  flip round; the flips repair the tetrahedra around them. Worst mean ratio of all examples unchanged.
- Missed corners: when the cut makes no vertex at a point where 3 surfaces meet, three vertices on the three curves
  around it can form a boundary face with no common surface (star at 26 divisions). If the vertex flags of such a face
  name exactly 3 surfaces that meet (Newton from the centroid) within its longest edge, and placement can reach that
  point from the nearest vertex (Newton, move at most h/2), that vertex gets all 3 surfaces. 1 corner in the sweep.
- After: every sweep mesh exact on its surfaces (< 1e-9) and correctly labelled, except two under-resolved meshes at
  6 divisions (cell 0.33): the half pipe cross (bores of radius 0.22) and the screw (blade 0.2 thick).

## Orientation of the cut pieces and the stage check (2026-12-19)

- Every stage that changes the mesh now refuses invalid operations itself (snapping: volume ratio > 0.1; placement,
  smoothing: nothing inverts; flips, edge removal, collapses: new tetrahedra positive; reveal, refinement and flat
  repair: bisection with a vertex replaced in place). The cut was the exception: its pieces took their orientation
  from the sign of their computed volume, which hides a fold when that volume is rounding noise.
- Now each piece's orientation comes from the pattern: its vertices are parent vertices or cut points on parent edges,
  so it has barycentric coordinates in the parent; the determinant of these with every cut parameter set to ½ (exact
  in floating point) gives the sign. Justification: for 0 < τ < 1 no piece of the templates degenerates (a simulation
  of 50 000 random two-and-two cuts, the case with a non-planar quadrilateral, with τ from 1e-8 to 1 − 1e-8 and random
  vertex ids: the pieces always fill the parent exactly, smallest share 1e-24), so the sign of each piece is the same
  for all τ. With the touch rule (cut points at least 1e-8 h from the ends) the computed volumes are positive as well;
  counted in `MeshStatistics.CutNonPositive` (0 in all tests).
- `MeshSettings.CheckEachStage` (debugging, tests): all volumes positive after every stage, else an exception naming
  the stage. Cost: 0.5 ms per pass for 121k tetrahedra against a 650 ms build (native); no measurable difference.

## Quality theory for several leaves: what can be claimed (2026-12-19, for the paper)

Discussion with the user, 2026-12-19. **Scope (the user's decision): a single-leaf variant that would reproduce
isosurface stuffing and inherit its bound is not interesting for the paper. The paper treats several leaves under
additional assumptions.** Summary: validity is a theorem; quality has a proven *upper* bound set by the input geometry,
no proven lower bound, and is evaluated relative to the input geometry.

### 1. Validity: a theorem (no assumptions on the input)

Every stage keeps all tetrahedra positively oriented (computed volume > 0):
- BCC background: positive by construction (volumes of order h³).
- Cut: (a) touch rule: a root within 1e-8 h of an end vertex marks that vertex as on the surface (no new vertex), applied
  to all roots including those found after snapping, so every cut point has τ in [δ, 1 − δ], δ about 1e-8;
  (b) **the cut patterns are valid for all τ in (0, 1): exact computer-assisted proof**, `scripts/cut_validity_check.py`
  (multilinear argument: a piece's volume share is a multilinear polynomial in the τ's, positive on the open cube iff
  ≥ 0 at all corners of {0,1}ⁿ and > 0 at one; checked in rational arithmetic for all 50 sign patterns, all orders of
  parent ids and cut point ids, 6 048 configurations, 29 376 pieces; the oriented shares add up to 1 identically, so the
  pieces fill the parent exactly). This covers the two-and-two case with its non-planar quadrilateral and the
  smallest-id diagonal rule; (c) orientation of each piece from the pattern (sign at τ = ½, exact), not from the
  computed volume (`AddPiece`); the computed volume is only checked (`CutNonPositive`, 0 in all tests).
- Passive bisection, reveal, curvature refinement, adaptation, flat repair: a vertex replaced in place (orientation kept;
  a midpoint split of a positive tetrahedron is positive).
- Snapping: refused if a tetrahedron around the vertex shrinks below 0.1 of its volume.
- Placement, smoothing: a move is refused if any tetrahedron around the vertex would not stay positive.
- Flips, edge removal, collapses: done only if all new tetrahedra are positive (and better).
- Floating point: the guarantee is with respect to computed volumes (no exact predicates). `MeshSettings.CheckEachStage`
  checks all volumes after every stage in the tests (0.5 ms per pass for 121k tetrahedra).
History for the text: before 2026-12-19, rounding (a leaf value 5.55e-17 instead of 0 at a vertex) created coincident
vertices and inverted tetrahedra (star at 10 divisions: 9 inverted; 21 of 162 meshes in a sweep); see the sections above.

### 2. Upper bound set by the input: no mesh can do better (lemma, any conforming mesh)

- **Sharp edges.** Let two surfaces meet along a curve C of the boundary with interior dihedral angle θ(p) at p in C.
  In any tetrahedral mesh whose boundary contains a polyline of C, the tetrahedra around a boundary edge e of that
  polyline fill the wedge, so their dihedral angles at e add up to the discrete boundary angle θ_h(e), and at least one
  is ≤ θ_h(e). With vertices exactly on the surfaces and curves, θ_h(e) → θ(p) as h → 0. Hence
  **min dihedral angle ≤ min over C of θ + O(h)**. Small θ is the only restriction (for θ > π, re-entrant, several
  tetrahedra share the angle without limit).
- **Corners.** The same for solid angles: the tetrahedra at a corner vertex fill its solid angle, so the smallest solid
  angle of a tetrahedron is at most the corner's.
- **Boundary triangles.** At a corner, two curves on one surface meet at an angle φ in that surface; the boundary
  triangles at the corner vertex fill the sector, so **min boundary triangle angle ≤ φ**.
- **Tangency** (θ → 0: surfaces touching; two cylinders of equal radius crossing, whose intersection is a degenerate
  curve with 4 singular points) and **features thinner than a cell** make every bound vanish.
- Consequence: no absolute quality bound exists for arbitrary inequalities; a guarantee can only be relative to θ, φ and
  the resolution. Measured examples: the screw's 7.5° wedges (worst mean ratio 0.17–0.27), the cylinders of equal radius
  (5° triangles after refinement, `MeshTests` comment), the 10° test floor met because the test domains have no smaller
  angles.
- **Trade-off to state in the paper.** Stuffing reaches an unconditional bound because it does not conform to sharp
  edges (an edge inside one function is rounded). Metaxa keeps curves between leaves exact (and splits min/max/abs
  forming a whole side into leaves for that reason), and by the lemma must then pay with quality bounded by the input
  angles. Example: `max(abs(x), abs(y), abs(z)) < 0.55` as one stuffed function: guaranteed angles, rounded edges; as
  three leaves: exact edges, 90° wedges, measured quality.

### 3. Assumptions for statements about several leaves

- (A1) Regular surfaces: each leaf is C² near its zero set in the box, with ∇g ≠ 0 there. Box faces count as plane leaves.
- (A2) Transversality: along every boundary curve the two surfaces meet at an interior angle θ ≥ θ₀ > 0; at most three
  surfaces through a point, with linearly independent normals at corners; curves meet at corners at angles φ ≥ φ₀ > 0
  in each surface.
- (A3) Resolution: h small relative to curvature radii and to the distances between non-adjacent features (each lattice
  edge crosses each leaf at most once; no feature inside a cell; the conclusion already lists these failure modes).
- (A4) No undefined (NaN) region touching the boundary.

### 4. What holds under (A1)–(A4)

- **Proven:** validity (section 1); the upper bound min dihedral ≤ θ₀ + O(h), min boundary angle ≤ φ₀ (section 2).
- **Proven, monotonicity of the improvement stage** (from the acceptance rules in the code): every smoothing move, flip,
  edge removal and collapse is accepted only if the worst mean ratio of the tetrahedra it replaces rises, so in fast mode
  the global minimum mean ratio does not decrease *after the last placement*. Caveats: (i) the measure is the mean ratio,
  not the dihedral angle (a move raising the worst mean ratio can lower some dihedral angle elsewhere); (ii) quality mode
  also counts boundary triangles: a tetrahedron may drop (say 0.9 → 0.55) to lift a triangle at 0.5, and smoothing for
  the triangles' mean keeps tetrahedra only above `ImproveBelow` (0.6); so there the minimum is kept only down to
  min(start minimum over tetrahedra and triangles, 0.6); (iii) placement lowers quality on purpose (exactness first),
  including the fallback that places refused vertices at any valid position before the flips and after each flip round
  (2026-12-19; rare).
- **Not proven: a lower bound for Metaxa, even under (A1)–(A4).** The obstructions are algorithmic, not geometric:
  1. Conditional snapping: a vertex on surface A may not snap along an edge leaving A (and snaps that shrink a
     tetrahedron below 0.1 are refused), so a cut point can stay arbitrarily close to it (τ down to the 1e-8 touch
     limit): the cut alone has no positive lower bound on quality even for planes. Bagley2016 has the same rule ("The
     warping operation is forbidden for a vertex on an existing surface", pp. 166–167) and reports minimum triangle
     angles 0.13°–18.64° after smoothing (their Table 1, surface meshes); our improvement stage is what lifts this in
     practice.
  2. Sequential cutting: from the second leaf on, the cut works on pieces of earlier cuts, not on lattice
     tetrahedra; the stuffing case analysis covers lattice tetrahedra only.
  3. Diagonals by smallest vertex id (stuffing's proof is for its own stencils).
  4. Exact placement on curves and corners after the cut moves vertices by up to h/2.
  Even as h → 0 (locally planar configurations, a compact family under (A2)), a compactness argument fails because
  the algorithm is discontinuous (snap thresholds, refusals).
- **What a proof would need:** a cleaving-style cut: all leaves treated at once per lattice tetrahedron (cut points on
  edges, two-surface points on faces, three-surface points inside), generalised warping of lattice vertices onto
  those points, and stencils for one, two and three surfaces with a case analysis. Lattice cleaving (Bronson2012,
  Bronson2014) does this for multi-material domains with proven bounds; **its exact assumptions and numbers are still
  to be verified (related-work.md, open item 7) before the paper quotes them.** For the paper: future work.
- For reference only (not pursued, the user's decision): with one leaf and a domain inside the box, Metaxa would
  reproduce stuffing (10.7°–164.8°, Labelle2007PhD) only with stuffing's α_long = 0.24999 and α_short = 0.41189
  instead of SnapFraction 0.35, unconditional snapping (no 0.1 volume test), stuffing's stencils and diagonals,
  stuffing's treatment of tetrahedra with all vertices on the surface instead of the flat repair, no reveal, and an
  improvement stage that never lowers the minimum dihedral angle.

### 5. Results to show: quality relative to the input geometry (experiment, not run yet)

Proposed for the results section, so that "measured" becomes "follows the geometry":
- For each example satisfying (A1)–(A4) (candidates: star, three bores, half pipe cross at ≥ 7 divisions, pipe tee,
  bracket, ellipsoid with a slanted bore, sphere cut by a curved surface, half heart on three legs, screw on a pipe,
  torus with eight rings), compute from the final mesh:
  - θ_min: smallest interior dihedral angle between the two surfaces at curve vertices, θ = π − ∠(n₁, n₂) with the
    outward normals of the domain (n = ∇g for a `<` leaf, −∇g for a `>` leaf, negated by `not` accordingly);
  - φ_min: smallest angle between two curves at a corner, measured in each surface;
  - the mesh's min dihedral angle and min boundary triangle angle (`MeshStatistics.MinDihedralDegrees`,
    `MinBoundaryAngleDegrees`).
  Plot mesh angle against input angle (with the line y = x as the bound of section 2).
- Resolution sweep under (A2)–(A3): worst quality over divisions 6..32 stays bounded away from 0. Evidence already
  measured (2026-12-19, both modes, mean ratio): star ≥ 0.34 (fast) / 0.40 (quality), three bores ≥ 0.46 / 0.49, screw
  ≥ 0.17 (its 7.5° wedges, consistent with section 2); the half pipe cross at 6 divisions (0.10) violates (A3) (bores of
  radius 0.22, cell 0.33). Dihedral angles to be added.
- Wording for the Limitations paragraph (draft, to adapt in a paper session): "Validity is guaranteed: every stage keeps
  all tetrahedra positively oriented, and the cut patterns are valid for every position of the cut points (an exact
  check of all cases). Quality is not: where two surfaces meet at an angle θ, no mesh that keeps the edge can have
  all its dihedral angles above θ, so a bound can only be relative to the input. Under transversality and resolution
  assumptions we measure quality that follows the input angles, but we prove no lower bound; lattice cleaving shows how
  one could be obtained, at the price of treating all surfaces at once."
