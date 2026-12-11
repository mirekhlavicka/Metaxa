# Full-text check of Bagley et al. 2016 and Netgen CSG (Schöberl 1997 + source code)

Status of access (session 2026-12-11):

| Item | Full text obtained? | Route |
|---|---|---|
| Bagley, Sastry, Whitaker 2016 (Procedia Eng. 163) | **NO** | doi.org redirects to linkinghub.elsevier.com -> sciencedirect.com, which returns HTTP 403. The ResearchGate full-text URL returns 403. The SCI Utah publication page guessed (`sci.utah.edu/publications/Bag2016a/`) is 404. core.ac.uk is behind a Cloudflare challenge. Unpaywall refuses the generic e-mail address (HTTP 422, "Please use your own email address"). Semantic Scholar lists `openAccessPdf: https://doi.org/10.1016/j.proeng.2016.11.042, status GOLD`, which leads back to the same ScienceDirect 403. One curl call with a browser User-Agent was blocked by the session's permission system and **not retried**. |
| Schöberl 1997 (CVS 1, 41–52) | **NO** (journal version) | The Semantic Scholar OA link `asc.tuwien.ac.at/~schoeberl/wiki/publications/netgen.pdf` now redirects to the TU Wien home page (dead). A copy at `spec.cs.miami.edu/.../netgen_org.pdf` failed with "certificate rejected" (TLS); not bypassed. |
| Schöberl, JKU Linz Tech. Report 95-3 (Aug 1995), "An Automatic Mesh Generator using Geometric Rules for Two and Three Space Dimensions" (precursor of the 1997 paper) | **YES**, read pages 1–6 | https://numa.jku.at/media/filer_public/05/2f/052f12de-1409-4a3f-a798-80c3aaacca7b/tr95-3.pdf |
| Netgen CSG source (NGSolve/netgen, master, libsrc/csg and libsrc/meshing) | **YES**, read directly | https://github.com/NGSolve/netgen/tree/master/libsrc/csg |

So: **everything below about Bagley et al. beyond title/venue/licence is NOT confirmed from full text.** Netgen statements are confirmed from the source code and from the 1995 precursor report, not from the 1997 journal text itself.

## Bagley, Sastry, Whitaker 2016: input, lattice, feature handling, output, quality

### Takeaway
The full text could not be retrieved through any allowed route, so none of the method questions (input form, Boolean tree, lattice, snapping rules, curve/corner placement, labels, volume vs surface output, quality, timings, limitations) can be answered from the paper itself. Only the bibliographic data and one abstract sentence are confirmed.

### Cited Findings
- Bibliographic record confirmed via Crossref content negotiation: Bagley, Brigham; Sastry, Shankar P.; Whitaker, Ross T., "A Marching-tetrahedra Algorithm for Feature-preserving Meshing of Piecewise-smooth Implicit Surfaces", Procedia Engineering 163 (2016) 162–174, Elsevier, DOI 10.1016/j.proeng.2016.11.042 — [Crossref via doi.org](https://doi.org/10.1016/j.proeng.2016.11.042)
- ScienceDirect PII is S1877705816333471 (from the doi.org redirect Location header) — [doi.org](https://doi.org/10.1016/j.proeng.2016.11.042)
- Semantic Scholar classifies it as open access "GOLD" — [Semantic Scholar API](https://api.semanticscholar.org/graph/v1/paper/DOI:10.1016/j.proeng.2016.11.042?fields=title,openAccessPdf,externalIds)
- Search-engine summary (secondary, not read by me on the publisher page): licence CC BY-NC-ND 4.0; authors at the University of Utah SCI Institute; keywords "marching tetrahedra, feature preserving, surface meshing"; abstract sentence that feature-preserving meshing of piecewise-smooth implicit surfaces "has been a challenge since the marching cubes technique was introduced in the 1980s" — [ResearchGate entry (403 for direct fetch)](https://researchgate.net/publication/310779360_A_Marching-tetrahedra_Algorithm_for_Feature-preserving_Meshing_of_Piecewise-smooth_Implicit_Surfaces)
- It is cited by Baktash, Gillespie, Crane, "Subgrid Marching Tetrahedra" (ACM TOG 2026), per the SIGGRAPH history archive reference list — [SIGGRAPH history](https://history.siggraph.org/?p=164236) (the Crane PDF exceeded the fetch size limit, so how they characterise Bagley was not read).

### Inferences
- The keyword "surface meshing" (if the search summary is accurate) suggests the main output is a surface triangle mesh rather than a labelled volume tetrahedral mesh; this is an inference from a keyword, NOT a confirmed fact. It must be checked in the full text before the paper claims anything about it.
- The title words "piecewise-smooth implicit surfaces" suggest the input is several implicit functions whose zero sets meet at sharp features; whether a Boolean tree is kept, and how corners/curves are positioned, is unknown.

### Gaps
- All method details (input/Boolean representation, BCC or other lattice, warping/snapping rule, positioning of curve and corner vertices, vertex labels, volume mesh or not, dihedral-angle results, timings, smoothing/flips, stated limitations) — full text not accessible (403 / Cloudflare / Unpaywall e-mail policy). **Recommended fix for the user:** open https://www.sciencedirect.com/science/article/pii/S1877705816333471 in a normal browser (it is gold OA, so "Download PDF" should work without login) and save the PDF into `paper/research_notes/`; or allow an Unpaywall call with the user's own e-mail address. The PDF can then be read locally with PyMuPDF.

## Netgen CSG: primitives, arbitrary functions?

### Takeaway
Netgen's CSG input is a fixed set of hand-coded primitive classes (half-space, sphere, cylinder, cone, elliptic cylinder/cone, ellipsoid, torus, orthobrick, polyhedron, plus curve-based extrusion/revolution/gencyl/tube and spline surfaces) combined with `and`/`or`/`not`; there is **no primitive for a user-supplied arbitrary implicit function** in the .geo parser, because each primitive must implement its own box-in-solid test, value, gradient and Hessian-norm bound.

### Cited Findings
- .geo keywords in the parser token table: `algebraic3d`, `solid`, `tlo`, `or`, `and`, `not`, `singular`, `edge`, `face`, `point`, `identify`, `closesurfaces`, `periodic`, `boundarycondition`, `define`, `constant`; primitives `plane`, `sphere`, `cylinder`, `cone`, `ellipticcone`, `ellipticcylinder`, `ellipsoid`, `orthobrick`, `polyhedron`, `torus`, `tube`, `gencyl`, `extrusion`, `revolution`; transforms `translate`, `multitranslate`, `rotate`, `multirotate` — [csgparser.cpp, lines 12–57](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/csgparser.cpp)
- Primitive classes in `algprim.hpp`: `QuadraticSurface` (base), `Plane`, `Sphere`, `Cylinder`, `EllipticCylinder`, `Ellipsoid`, `Cone`, `EllipticCone`, and `Torus : OneSurfacePrimitive` — [algprim.hpp](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/algprim.hpp)
- Other surface types in libsrc/csg: `brick`, `polyhedra`, `extrusion`, `revolution`, `gencyl`, `splinesurface`, `spline3d`, `curve2d` — [libsrc/csg directory listing](https://github.com/NGSolve/netgen/tree/master/libsrc/csg)
- Abstract `Surface` interface requires `CalcFunctionValue`, `CalcGradient`, `HesseNorm` (pure virtual) — i.e. each surface is an implicit function with a known bound on second derivatives — [surface.hpp, lines 113–135](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/surface.hpp)
- `Primitive::BoxInSolid(const BoxSphere<3>&)` is pure virtual and is hand-implemented per primitive (`Plane`, `Sphere`, `Ellipsoid`, `Cylinder`, `EllipticCylinder`, `Cone`, `EllipticCone`, `Torus`, at algprim.cpp lines 216, 542, 672, 1063, 1228, 1429, 1648, 1921) — [surface.hpp line 264](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/surface.hpp), [algprim.cpp](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/algprim.cpp)
- The Python CSG binding exposes the same kind of primitives (e.g. `EllipticCone`, `Polyhedron`, `SplineSurface`, `Solid`, `CSGeometry`); no general implicit-function primitive found among the `m.def`/`py::class_` lines — [python_csg.cpp](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/python_csg.cpp)
- 1995 precursor: primitives are solids "given by a simple inequality"; complex solids are formed by "the Boolean operations union, section and subtraction"; "In a computer a solid is represented by a binary tree. The leaves are the primitives." (TR 95-3, §2.1, pp. 2–3) — [Schöberl TR 95-3](https://numa.jku.at/media/filer_public/05/2f/052f12de-1409-4a3f-a798-80c3aaacca7b/tr95-3.pdf)

### Inferences
- In principle, a C++ developer could add a new `Surface`/`Primitive` subclass for an arbitrary function, but they would have to supply a correct `BoxInSolid` and `HesseNorm` bound; this is not available to .geo users. So "arbitrary closed-form leaf functions given as text" is a real difference from Netgen CSG.
- Netgen's primitives are mostly quadrics (plus torus), for which `BoxInSolid` and special-point computations use closed-form geometry (e.g. explicit plane/sphere extremal points); Metaxa instead uses only sign evaluations at lattice vertices.

### Gaps
- Not verified whether recent Netgen/NGSolve versions offer an implicit-function primitive in other modules (e.g. OCC, or the "STL"/"meshing from level set" paths). Only libsrc/csg was inspected.

## Netgen CSG: box classification, reduced solids, special points and edges

### Takeaway
Netgen classifies the CSG tree on recursively bisected boxes with three-valued logic (IS_INSIDE / IS_OUTSIDE / DOES_INTERSECT) and builds a "reduced solid" per box; this is used to find special points (corners = crosspoints of 3 surfaces, plus extremal points on closed edges) by octree bisection + Newton, then edges are traced between special points with projection onto the intersection of two surfaces. This three-valued tree reduction is the closest prior art to Metaxa's per-tet classification with relevant-leaf mask, but it acts on an analysis octree, not on the mesh elements, and it is followed by an advancing-front mesher, not by lattice cutting.

### Cited Findings
- Three-valued combination rules in code: for intersection, `if (ina == IS_OUTSIDE || inb == IS_OUTSIDE) return IS_OUTSIDE;` otherwise intersect; for union, outside only if both outside; for complement, inside/outside swapped — [solid.hpp, lines 39–54](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/solid.hpp)
- Tree node types `TERM, TERM_REF, SECTION, UNION, SUB, ROOT`; method `Solid * GetReducedSolid (const BoxSphere<3> & box) const` and `RecGetReducedSolid(box, in)` — [solid.hpp lines 61, 183, 235](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/solid.hpp)
- `RecGetReducedSolid`: at a leaf `in = prim->BoxInSolid(box)`; a new reduced solid is created only `if (in == DOES_INTERSECT)`; at SECTION, `if (in1 == IS_OUTSIDE || in2 == IS_OUTSIDE)` the result is outside; at UNION, `if (in1 == IS_INSIDE || in2 == IS_INSIDE)` the result is inside — [solid.cpp, lines 1357–1538](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/solid.cpp)
- 1995 report: the box test answers "'no', 'yes' or 'maybe'"; "The answer 'maybe' is always correct, but it is only allowed if the distance of the box to the boundary is of the order of the diameter of the box" (TR 95-3, §2.3, p. 3); the local model is "'empty', 'full', or 'solid'", computed recursively over the tree with tables for ∩, ∪, \ (§3.1.1 "Localization", p. 6) — [TR 95-3](https://numa.jku.at/media/filer_public/05/2f/052f12de-1409-4a3f-a798-80c3aaacca7b/tr95-3.pdf)
- Special points: crosspoints are "isolated points, where three surfaces intersect"; edges without natural endpoints get "extremalpoints" (extremal x, y or z coordinate) (§3, pp. 4–5); computed by subdividing a bounding box into eight half-size boxes recursively and switching to Newton when close, with curvature and inter-surface angles deciding Newton convergence (§2.3 and §3.1, pp. 4–5) — [TR 95-3](https://numa.jku.at/media/filer_public/05/2f/052f12de-1409-4a3f-a798-80c3aaacca7b/tr95-3.pdf)
- A necessary condition for a crosspoint in a box is "at least three surfaces in the local model"; singular crosspoints (e.g. tangent surfaces) are explicitly not computed: "we make the user responsible to do the geometric modeling in a stable way" (§3.1.2, p. 6) — [TR 95-3](https://numa.jku.at/media/filer_public/05/2f/052f12de-1409-4a3f-a798-80c3aaacca7b/tr95-3.pdf)
- In code: `CalcSpecialPointsRec(sol, layer, box, level, ...)` recurses with `Solid * redsol = sol -> GetReducedSolid (sbox);`, uses `CrossPointNewtonConvergence`/`CrossPointNewton`, `EdgeNewtonConvergence`/`EdgeNewton`, `IsEdgeExtremalPoint`, `ExtremalPointNewton`; explicit (closed-form) special points for planes and at most one quadric, and special code for spheres and revolution faces (`ComputeExtremalPoints`) — [specpoin.cpp, lines 175–660, 1322–1532](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/specpoin.cpp)
- Edge points are projected onto the intersection curve of two surfaces with `ProjectToEdge(surf1, surf2, p)` throughout edge following (`edgeflw.cpp` lines 693–1618) — [edgeflw.cpp](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/edgeflw.cpp)
- `ProjectToEdge` is a min-norm Gauss–Newton step on two surfaces: it builds the 2×2 Gram matrix of the gradients `a1, a2`, solves for `lam`, and updates `hp -= lam(0) * a1 + lam(1) * a2`, at most 10 iterations; if the normals are nearly parallel it projects onto one surface only — [surface.cpp, lines 542–576](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/surface.cpp)
- One-surface projection `Surface::Project`: up to 10 steps `p -= (val / Abs2 (n)) * n`, stop when |f| < 1e-12 — [surface.cpp, lines 125–138](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/surface.cpp)

### Inferences
- Netgen's `ProjectToEdge` is the same min-norm Newton idea as Metaxa's `Project` for 2 surfaces (and `Surface::Project` for 1 surface). Metaxa should not claim the projection itself as new; the 3-surface corner case in Metaxa replaces Netgen's separate crosspoint search.
- Key difference in how features are found: Netgen finds corners globally by octree bisection over the whole bounding box (reduced solid per box) before meshing and then traces edges; Metaxa never searches for features explicitly — curves and corners appear from the surface-set intersection rule (S(a) ∩ S(b)) ∪ {k} during per-leaf lattice cutting.

### Gaps
- The 1997 journal text was not read, so the exact wording of the published version (and whether it adds to TR 95-3 on CSG) is unconfirmed; TR 95-3 pages 7–23 (rules, free meshing, examples) were not reviewed in detail.

## Netgen: overall pipeline and mesh optimisation with projection

### Takeaway
Pipeline in code: FindPoints (special points) -> FindEdges (edge following) -> MeshSurface (2D advancing front per surface, points mapped to the surface) -> surface optimisation -> MeshVolume (3D advancing front) -> OptimizeVolume. Surface optimisation keeps points on surfaces/edges by projection; volume smoothing moves only interior points.

### Cited Findings
- `GenerateMesh` stages: `FindPoints` (line 727), `FindEdges` (745), `MeshSurface` (782), surface optimisation (MESHCONST_OPTSURFACE, 823), `MeshVolume` (835), `OptimizeVolume` (865) — [genmesh.cpp](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/genmesh.cpp)
- Abstract of the 1997 paper (search-result summary, abstract level only): geometry from CSG, 3D meshing split into subproblems, surface and volume meshing by the advancing front method, emphasis on "the abstract structure of the element generation rules" — [Springer DOI](https://www.doi.org/10.1007/S007910050004)
- 1995 report: "A given boundary mesh is extended into the domain"; moving-front method where one step "cuts off one (or a few) elements from the remaining domain" (Abstract and §1, p. 2) — [TR 95-3](https://numa.jku.at/media/filer_public/05/2f/052f12de-1409-4a3f-a798-80c3aaacca7b/tr95-3.pdf)
- CSG geometry provides `ProjectPoint(surfind, p)`, `ProjectPointGI`, `ProjectPointEdge(surfind, surfind2, p)` (calls `ProjectToEdge`), `PointBetween` and `PointBetweenEdge` (new points at edge midpoints projected to surface/edge, used in refinement) — [csgeom.cpp, lines 76–139](https://github.com/NGSolve/netgen/blob/master/libsrc/csg/csgeom.cpp)
- 2D surface smoothing projects moved points: `geo.ProjectPointEdge(ld.surfi, ld.surfi2, pp1)` and `moveisok = geo.ProjectPointGI(ld.surfi, mesh[pi], ngi)` — [smoothing2.cpp, lines 504, 1059](https://github.com/NGSolve/netgen/blob/master/libsrc/meshing/smoothing2.cpp)
- Surface edge swapping/combining uses `geo.PointBetween(mesh[pi1], mesh[pi2], 0.5, ...)` — [improve2.cpp, line 807](https://github.com/NGSolve/netgen/blob/master/libsrc/meshing/improve2.cpp)
- 3D smoothing (`ImproveMesh`) skips non-interior points: `if ((*this)[pi].Type() != INNERPOINT) continue;` (also line 1241 `== INNERPOINT`); classes `Opti3SurfaceMinFunction`/`Opti3EdgeMinFunction` that project onto surface/edge exist under `#ifdef SOLIDGEOM` but no call site was found in smoothing3.cpp — [smoothing3.cpp, lines 734–918, 1241, 1353](https://github.com/NGSolve/netgen/blob/master/libsrc/meshing/smoothing3.cpp)

### Inferences
- In Netgen, the surface mesh is fixed before the volume mesh is built; volume optimisation (smoothing and swaps) does not move boundary points. Metaxa instead smooths boundary vertices in 3D with projection onto 1/2/3 surfaces and does boundary flips/collapses constrained by surface sets — a genuine difference in the volume-optimisation stage, though Netgen does project in its 2D surface optimisation.
- Surface ids: Netgen stores per surface element a face descriptor/surface index and per edge segment two surface numbers (`SurfNr(0)`, `SurfNr(1)`, edgeflw.cpp / genmesh.cpp lines 217–223), i.e. labels come from the explicit feature pipeline; Metaxa derives labels from vertex surface-set bit masks. (Inference from the code calls seen; storage details not fully audited.)

### Gaps
- Quality numbers and timings for Netgen CSG were not obtained (1997 text not read).

## Comparison table (Metaxa vs Bagley 2016 vs Netgen CSG)

"[abstract/unknown]" = not confirmed from full text.

| Aspect | Metaxa (this work) | Bagley, Sastry, Whitaker 2016 | Netgen CSG (Schöberl 1997; source) |
|---|---|---|---|
| Input form | Text inequalities with arbitrary closed-form leaf functions g_k combined by and/or | Several implicit functions describing a piecewise-smooth surface [abstract/title only; exact form unknown] | Fixed primitives (half-space, sphere, cylinder, cone, elliptic cyl./cone, ellipsoid, torus, orthobrick, polyhedron, extrusion, revolution, gencyl, tube, spline surface) with and/or/not (csgparser.cpp) |
| Boolean tree kept | Yes, classified per tet (three-valued + relevant-leaf mask) | Unknown | Yes: binary tree; three-valued per box, `GetReducedSolid` (solid.cpp) |
| Arbitrary functions | Yes (compiled expressions) | Presumably yes (implicit functions) [unknown] | No for users; each primitive needs hand-coded `BoxInSolid`, gradient, `HesseNorm` |
| Background / construction | BCC lattice, cut per leaf | Marching tetrahedra on a tet lattice (title) [lattice type unknown] | No lattice; octree only for special-point search; advancing front for surface and volume |
| How features are found | Implicitly: surface sets (S(a)∩S(b))∪{k} on cut edges create curve and corner vertices | Unknown | Explicit: crosspoints (3 surfaces) and extremal points by octree bisection + Newton, then edge following |
| Exactness of feature vertices | Min-norm Newton projection onto 1/2/3 zero sets | Unknown | Newton (CrossPointNewton, EdgeNewton); `ProjectToEdge` = min-norm Gauss–Newton on 2 surfaces |
| Labels | Vertex surface-set bit flags; boundary faces labelled by shared surface | Unknown | Surface index per face, two surface numbers per edge segment |
| Volume mesh | Yes, labelled tet mesh | Unknown (keyword "surface meshing" hints at surface output — unconfirmed) | Yes (3D advancing front) |
| Improvement with projection | 3D smoothing incl. boundary vertices with projection; flips; boundary flips; collapses constrained by surface sets | Unknown | 2D surface smoothing/swapping with projection (smoothing2.cpp, improve2.cpp); 3D smoothing moves only interior points |
| Quality | min mean ratio ~0.55–0.6, no dihedral < 10° or > 165° (project tests) | Unknown | Not obtained |

## Confirmed BibTeX (from Crossref via doi.org content negotiation)

```bibtex
@article{Bagley2016,
  title   = {A Marching-tetrahedra Algorithm for Feature-preserving Meshing of Piecewise-smooth Implicit Surfaces},
  author  = {Bagley, Brigham and Sastry, Shankar P. and Whitaker, Ross T.},
  journal = {Procedia Engineering},
  volume  = {163},
  pages   = {162--174},
  year    = {2016},
  publisher = {Elsevier},
  issn    = {1877-7058},
  doi     = {10.1016/j.proeng.2016.11.042},
  note    = {25th International Meshing Roundtable}
}

@article{Schoeberl1997,
  title   = {{NETGEN} An advancing front {2D/3D}-mesh generator based on abstract rules},
  author  = {Sch{\"o}berl, Joachim},
  journal = {Computing and Visualization in Science},
  volume  = {1},
  number  = {1},
  pages   = {41--52},
  year    = {1997},
  month   = jul,
  publisher = {Springer},
  issn    = {1433-0369},
  doi     = {10.1007/s007910050004}
}

@techreport{Schoeberl1995TR,
  title       = {An Automatic Mesh Generator using Geometric Rules for Two and Three Space Dimensions},
  author      = {Sch{\"o}berl, Joachim},
  institution = {Johannes Kepler University Linz, Institut f{\"u}r Mathematik},
  number      = {95-3},
  year        = {1995},
  month       = aug,
  url         = {https://numa.jku.at/media/filer_public/05/2f/052f12de-1409-4a3f-a798-80c3aaacca7b/tr95-3.pdf}
}
```
The `note` field (25th IMR) on Bagley2016 is from the task description, not from Crossref. The tech report's number and month come from the TR 95-3 title page and the search listing ("TR 95-3, August 1995"). The digits on the title page were garbled when the text was extracted.
