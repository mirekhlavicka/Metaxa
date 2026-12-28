# Examples

The examples of the Domain panel are data, read by the app at start-up (`Services/Examples.cs`). Adding or changing one
needs no recompiling: edit the files here (or in `publish/wwwroot/examples` of a published app) and reload the page.

- `index.json`: the example files in menu order, e.g. `["hollow-ball-with-three-bores.json", "torus.json"]`. A file not listed is not shown. The first one is the example the app starts with (with its own box, divisions and options).
- One file per example. Comments (`//`, `/* */`) and trailing commas are allowed; an unknown property is an error (so a
  misspelt option is reported, not ignored). Files that cannot be read are listed in the Domain panel and skipped.

## An example file

```jsonc
{
  "name": "Hollow ball with three bores",      // required, unique (case ignored); also the address ?example=<name>
  "constraints": "x*x + y*y + z*z < 1 and ...", // the inequalities; "" = the whole box; "\n" for line breaks
  "half": 1.05,                                // the box [-half, half]³ (default 1) ...
  "min": [-1, -1, -0.5], "max": [1, 1, 0.5],   // ... or any box (not both)
  "divisions": 20,                             // cells per side (default 16), or per axis: [20, 20, 10] ...
  "cellSize": 0.1,                             // ... or the cell size: divisions per axis = round(side / cellSize) (not both)
  "quality": true,                             // turns on "quality mesh"
  "reveal": true,                              // turns on "reveal small features"
  "halvings": 3,                               //   its smallest cell h/2^halvings (1..4; 0/absent = leave the choice alone)
  "curvature": true,                           //   and "also strongly curved surfaces"
  "mesh": "bunny",                             // uses sdf(bunny): turns on "scale to the cube", selects the mesh
  "winding": true,                             //   and sets "inside by winding number"
  "function": "tanh(20*x)",                    // g for the Adapt tool; its levels are shown after the build
  "adaptTolerance": 0.01,                      // the Adapt tool's (or the Poisson / heat panel's) tolerance; 0/absent = unchanged
  "scaleMeshes": false,                        //   with "mesh": leaves the meshes in the units of their files (default true)
  "refine": { "tolerance": 0.03, "rounds": 2, "minEdge": 0.25 },    // the Refine tool's settings; absent = unchanged
  "adapt": { "tolerance": 0.02, "rounds": 6, "minEdge": 0.0625, "maxVertices": 300000,     // the Adapt tool's; also
             "midpoints": false, "projectBoundary": true },         // in "poisson" (with "toSource", "toBoundary") and "heat"
  "refineFirst": true,                         // with poisson or heat: the panel advises a curvature refinement before Solve
  "poisson": {                                 // a problem for the FEM Poisson tool: -div(k grad u) = f
    "conductivity": 1,                         // k (default 1)
    "source": "40*exp(-50*(x*x + z*z))",       // f (default "0")
    "elements": "p2",                          // as for heat
    "conditions": [                            // surfaces not named are Neumann 0 (insulated)
      { "surface": "x = 0.9", "kind": "dirichlet", "value": "0" },     // u = g
      { "surface": "z = -1", "kind": "neumann", "value": "1" },        // k du/dn = g (outward normal; g > 0 = heat flows in)
      { "surface": "y*y + z*z = 0.16", "kind": "robin", "value": "0", "alpha": 2 }   // k du/dn + alpha u = g
    ]
  },
  "heat": {                                    // or a problem for the FEM heat tool: c du/dt = div(k grad u) + f, from t = 0
    "capacity": 1, "conductivity": 1,          // c and k (default 1)
    "initial": "exp(-40*(x*x + y*y + z*z))",   // u at t = 0 (default "0"; may not use t)
    "source": "if(t < 0.1, 5, 0)",             // f (default "0"); f and the values of the conditions may use t
    "endTime": 0.4,                            // default 1
    "frames": 160,                             // frames of the animation (default 100; 20 a second at speed 1x)
    "stepsPerFrame": 4,                        // time steps per frame (default 1)
    "elements": "p2",                          // p1, p2 (curved boundary) or p2straight; absent = the user's choice stays
    "conditions": [ ]                          // as for poisson
  }
}
```

Only `name` is required. A file may have both `poisson` and `heat` (it then belongs to the heat group). Files saved by the app ("Your inputs" in the Examples panel, `Services/SavedInputs.cs`)
have this format, so one can be added here as it is; opened there, a file stands for all inputs (what it does not mention
goes back to the default), while an example leaves such options alone. Formulas are not checked here: a bad one shows up as an error when the example is built.

## The menu

The group (submenu) follows from the content: `heat` → "FEM: heat equation", else `poisson` → "FEM: Poisson equation", else `mesh` → "Triangle meshes",
else `reveal` → "Small features", else `function` → "Adaptation to a function", else a name ending in "(refine)" →
"For curvature refinement", else the top level. Names in a submenu end with the group's suffix, " (heat)", " (Poisson)",
" (mesh)", " (reveal)", " (adapt)", " (refine)", which the submenu leaves out.

## Conventions

- Poisson and heat conditions name surfaces by the labels the mesher gives them (spaces and case do not matter), e.g.
  `-(z) = 0.7` for `abs(z) < 0.7`. A label written differently (other numbers) silently matches nothing: build the
  example and check that no condition is listed apart as missing.
- Peaks and fronts sit on the sides the default camera sees (+x, −y, +z).
- Adaptation examples: g changes fastest at curved surfaces and curved sharp edges, so most new vertices are boundary
  vertices that go onto the exact surfaces and curves (a boundary layer exp(k·leaf), or a layer along an edge
  exp(−k·(f1² + f2²)) with both leaves scaled to about a distance).
- Poisson examples: several surfaces with sharp edges and data that need adaptation (f with a peak near the boundary,
  or boundary values with a hot spot).
- Heat examples: times about L²/k over the distance L the heat has to travel; 100 to 200 frames; more steps per frame
  where the data jump in time. They only fill in the heat panel, the user solves.
- `"refineFirst"`: where the boundary is coarse for its curvature (the Refine tool's check: more than about 15 % of the
  edges above the tolerance 0.03) and the elements are P1. Curved P2 follows the exact surfaces by itself, and on a
  refined mesh it gets slow. The refinement is a button beside Solve; it never runs by itself.

## Converting examples from the old project (Ineq3DOnline)

The old `GetIneqMesh()` returns an `IneqMesh` whose `IneqTree` combines leaves with `&` (and) and `|` (or); helpers
are in `../Ineq3DOnline/Ineq3DOnline/Models/Tools/IneqLib.cs`. Translation, as done on 2026-12-18:

- A leaf `(x, y, z) => f`, `(# f)` or a formula of `IneqTreeParser.FromFormula` means **f < 0**: write it as a readable
  inequality (`-x*x - y*y + 0.05` → `x*x + y*y > 0.05`). `!(# f)` and `.Not()` → f > 0. The old parser's `^` is a power:
  write `**` (ours reads `^` as xor). `pow(abs(x), 0.5)` → `sqrt(abs(x))`. Brackets keep the old tree; `and` binds
  stronger than `or`. Commented-out parts stay out.
- Helpers (read their code when a new one appears):
  - `Ball(x0, y0, z0, r, p = 2, outside)`: (|x−x0|^p + |y−y0|^p + |z−z0|^p)^(1/p) < r → `abs(x - x0)**p + ... < r^p`
    (no root; `abs` only for odd p); outside → `>`.
  - `Balls(n, R, r, p)`: or of n such balls at R (cos 2πk/n, sin 2πk/n, 0).
  - `Cylinder(p1, p2, r, d)`: distance from the line p1 p2 below r **and** |(p − midpoint)·n| < d, **d = half-length**
    (default |p2 − p1|/2) → `|p − a|² − ((p − a)·n)² < r²` and `abs(n·p − n·m) < d` (`abs` as a whole side = two sharp
    end caps).
  - `Torus(x0, y0, z0, r, R, nx, ny, nz)`: (R − v)² + vp² < r², vp = (p − c)·n, v = distance from the axis.
  - `Toruses1(n, RR, R, r)`: n tori at RR (cos θ, sin θ, 0), axis (−sin θ, cos θ, 0) →
    `(sqrt((c*x + s*y - RR)**2 + z*z) - R)**2 + (-s*x + c*y)**2 < r*r` (c = cos θ, s = sin θ).
- Generate repetitive leaves with a script (6 decimals) and check them at points (on the surface the value is 0).
- Box: `X0..Z1` → `half` or `min` / `max`. The box always clips here (`Boxed` makes no difference). Sample the domain's
  extent: if it touches or passes the old box (a ball of radius 1 in ±1, a tip on a face, a cap on a face), widen the
  box slightly (±1.05, ±1.1) and say so in a comment.
- Divisions: not from `D`. Measure a few resolutions natively (worst tetrahedron, smallest boundary angle, topology:
  pieces / genus, volume against a finer mesh) and take the fewest that keep topology and quality: simple quadrics
  about 16, thin rods / small balls 20–24, only very nonlinear leaves (twisted helicoids) 30; with reveal + curvature
  10 can be enough. Non-cubic box: `cellSize` = longest side / N. Avoid resolutions that leave flat or inverted
  tetrahedra (a known mesher bug). `"quality": true`.
- `PrepareBackgroundMeshBeforeApriory` with `RefineTetrahedralMesh` near surfaces → `"reveal": true` with
  `"curvature": true` and `"halvings"` (two refinements ≈ h/4); compare against a fine reference.
- A comment in the file says what the old example was and every change made (box, divisions, interpretation).
- Menu: general by default; thin features that the Refine tool improves → name "(refine)"; Poisson problems → name
  "(Poisson)" with conditions on the mesher's surface labels (build once and list the labels; box faces are
  `x = -1.05` etc.). Interesting Poisson data: hot / cold ends (Dirichlet), cooling (Robin), a source or a hot spot
  or band in the boundary data, so adaptation has work to do.
