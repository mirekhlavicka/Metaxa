# Prior art: Delaunay-refinement, optimisation-based and CSG tetrahedral meshing of implicit / piecewise-smooth domains (CGAL Mesh_3, DistMesh, ODT/VTM, Netgen CSG, mmg level sets)

Verification status: **[V]** means the item was checked against a primary source during this session (the URL is given). **[M]** means the bibliographic data comes from memory/standard citation and was NOT re-checked online in this session. Check the DOI before it goes into `references.bib`.

## Q1. CGAL Mesh_3: implicit multi-domains (sign vectors), 1D features and protecting balls. How close is it to Metaxa's Boolean tree?

### Takeaway
CGAL's `Labeled_mesh_domain_3` with `Implicit_multi_domain_to_labeling_function_wrapper` defines subdomains by **sign vectors** of n implicit functions, which is a disjunctive normal form of the leaf signs. It is a flat labelling: there is no tree and no notion of which leaf bounds which part of the surface. Surface points come from **bisection to a tolerance** (`relative_error_bound`), so they are not exact. For implicit domains, **sharp 1D features are not detected**. The user must add the intersection curves by hand as polylines (`add_features`), and these are then protected by balls. Automatic feature detection exists only for polyhedral and labelled-image domains.

### Cited Findings
- The multi-domain wrapper is "a helper class to get a function with integer values labeling the components of a multidomain" defined by functions f_1..f_n. "Each component corresponds to a sign vector [s1, s2, ..., sn] where si is the sign of the function fi(p)". The example uses [-,-,+] and [+,-,+]. If only the functions are given, the position vectors are "built automatically so that the union of components equals the union of the functions". Sign vectors may be given as strings of '+'/'-'. Nothing more general than listing sign vectors (no Boolean expression interface) is documented. **[V]** — [CGAL ref: Implicit_multi_domain_to_labeling_function_wrapper](https://doc.cgal.org/latest/Mesh_3/classCGAL_1_1Implicit__multi__domain__to__labeling__function__wrapper.html)
- `Labeled_mesh_domain_3`: an intersection is detected when the two segment endpoints have different labels and is then located **by bisection**. Bisection stops when the segment is shorter than `relative_error_bound` (default 1e-3) times the diameter of the bounding object. The labelling function returns 0 outside and a != 0 inside subdomain a. Boundary facets are labelled by the pair <a,b>. `create_implicit_mesh_domain` takes the domain as "the domain where the function has negative values". **[V]** — [CGAL ref: Labeled_mesh_domain_3](https://doc.cgal.org/latest/Mesh_3/classCGAL_1_1Labeled__mesh__domain__3.html)
- The user manual example meshes two implicit spheres with balls. It says: "We add by hand the intersection of the spheres as a sharp feature" (`domain.add_features(...)` with a polyline). "Currently, 1-dimensional features may be defined as segments and polyline segments." **[V]** — [CGAL Mesh_3 User Manual](https://doc.cgal.org/latest/Mesh_3/index.html)
- Automatic feature detection is documented only for polyhedral domains (`detect_features()`, which "includes detection of borders") and labelled images (`Detect_features_in_image`, which computes polylines where three or more subdomains meet and where the bounding box meets the image surfaces). **[V]** — [CGAL Mesh_3 User Manual](https://doc.cgal.org/latest/Mesh_3/index.html)
- Protecting balls: balls are centred on sample points of the 1D features so that "no three balls intersect" and "no pair of balls centered on different 1-features intersect". Refinement does not insert points inside the balls, which ensures termination. Spacing is set by `edge_size`. **[V]** — [CGAL Mesh_3 User Manual](https://doc.cgal.org/latest/Mesh_3/index.html)
- Optimisers: ODT and Lloyd (global; "The Lloyd optimizer is known to be blind to the occurrence of slivers"), perturber, and exuder (sliver removal by weight pumping). By default only the perturber and exuder are on. **[V]** — [CGAL Mesh_3 User Manual](https://doc.cgal.org/latest/Mesh_3/index.html)

### Inferences
- A sign-vector labelling is equivalent in expressive power to any Boolean combination, because every Boolean formula has a DNF over leaf signs. But CGAL throws the structure away: (a) a domain point is classified, yet nothing records which leaf a boundary facet lies on, so facets are labelled only by subdomain pairs <a,b>. (b) There is no "relevance" pruning like Metaxa's three-valued classification. (c) Intersection curves of leaves are not derived. For the sphere-union example the user must compute the circle and pass it in. Metaxa obtains these curves automatically from the tree and keeps leaf ids per vertex. This is the clearest originality point against CGAL.
- CGAL surface vertices lie on the zero set only up to the bisection tolerance, and the optimisers move vertices with the oracle re-projecting by the same intersection mechanism. Metaxa's exact min-norm Newton projection onto 1–3 zero sets is a difference in accuracy, not in kind. CGAL's guarantees (provable topology/geometry approximation, termination with protecting balls, bounded radius-edge ratio) are stronger than anything Metaxa claims. The paper should say so.
- Mesh_3 for a union of two spheres without `add_features` produces a rounded/jagged intersection curve. This is a natural comparison figure for the paper (not done here).

### Gaps
- I did not confirm whether recent CGAL releases (6.x) added automatic feature detection for implicit (function-based) domains. The current manual mentions it only for images and polyhedra.
- The manual's bibliography entries were not readable from the fetched page (only keys such as cgal:cdr-drpsc-07, cgal:cdl-pdma-07, cgal:acyd-vtm-05, cgal:tsa-ps3dd-09, cgal:bo-pgsms-05 were visible). The full references below are therefore [M].

## Q2. Delaunay refinement theory for smooth and piecewise-smooth domains (Oudot–Rineau–Yvinec, Boissonnat–Oudot, Rineau–Yvinec, Cheng–Dey–Ramos/Levine, Dey–Levine, CDS book, CGALmesh)

### Takeaway
This is the theoretical basis of CGAL Mesh_3. Smooth surfaces are handled by restricted Delaunay refinement driven by an intersection oracle (Boissonnat–Oudot, Oudot–Rineau–Yvinec). Piecewise-smooth complexes are handled with **protecting balls around input 1D features and corners** (Cheng–Dey–Ramos, Cheng–Dey–Levine, Dey–Levine, Rineau–Yvinec IMR 2007). In all of these the sharp features (the 1-skeleton of the piecewise-smooth complex) are **part of the input**. None takes a Boolean tree of functions and derives the curves.

### Cited Findings
- The CGAL manual cites Boissonnat & Oudot [bo-pgsms-05], Oudot et al., Rineau & Yvinec, Cheng–Dey–Ramos [cdr-drpsc-07], Cheng–Dey–Levine [cdl-pdma-07], Dey–Levine, Alliez et al. VTM [acyd-vtm-05] and Tournois et al. [tsa-ps3dd-09] as the methods behind Mesh_3. **[V]** — [CGAL Mesh_3 User Manual](https://doc.cgal.org/latest/Mesh_3/index.html)
- Protecting balls on 1D features, as described in the manual, are the mechanism of these piecewise-smooth methods. **[V]** — [CGAL Mesh_3 User Manual](https://doc.cgal.org/latest/Mesh_3/index.html)

Bibliographic data (all **[M]**, not re-verified online in this session):
- J.-D. Boissonnat, S. Oudot. Provably good sampling and meshing of surfaces. *Graphical Models* 67(5):405–451, 2005. DOI 10.1016/j.gmod.2005.01.004.
- S. Oudot, L. Rineau, M. Yvinec. Meshing volumes bounded by smooth surfaces. *Proc. 14th International Meshing Roundtable*, Springer, 2005, pp. 203–219. DOI 10.1007/3-540-29090-7_12.
- L. Rineau, M. Yvinec. A generic software design for Delaunay refinement meshing. *Computational Geometry: Theory and Applications* 38(1–2):100–110, 2007. DOI 10.1016/j.comgeo.2006.11.008.
- L. Rineau, M. Yvinec. Meshing 3D domains bounded by piecewise smooth surfaces. *Proc. 16th International Meshing Roundtable*, Springer, 2008, pp. 443–460. DOI 10.1007/978-3-540-75103-8_25.
- S.-W. Cheng, T. K. Dey, E. A. Ramos. Delaunay refinement for piecewise smooth complexes. *Proc. 18th ACM-SIAM SODA*, 2007, pp. 1096–1105. Journal version: *Discrete & Computational Geometry* 43(1):121–166, 2010. DOI 10.1007/s00454-008-9109-3.
- S.-W. Cheng, T. K. Dey, J. A. Levine. A practical Delaunay meshing algorithm for a large class of domains. *Proc. 16th International Meshing Roundtable*, Springer, 2008, pp. 477–494. DOI 10.1007/978-3-540-75103-8_27.
- T. K. Dey, J. A. Levine. Delaunay meshing of piecewise smooth complexes without expensive predicates. *Algorithms* 2(4):1327–1349, 2009. DOI 10.3390/a2041327.
- S.-W. Cheng, T. K. Dey, J. R. Shewchuk. *Delaunay Mesh Generation*. CRC Press (Chapman & Hall/CRC Computer & Information Science Series), Boca Raton, 2012 (printed with copyright 2013 in some catalogues). ISBN 978-1-58488-730-0.
- C. Jamin, P. Alliez, M. Yvinec, J.-D. Boissonnat. CGALmesh: a generic framework for Delaunay mesh generation. *ACM Transactions on Mathematical Software* 41(4), Article 23, 2015. DOI 10.1145/2699463.

### Inferences
- In this literature the input is a piecewise-smooth complex (PSC) whose faces, curves and corners are given explicitly, or for CGAL, given as an oracle plus explicit polylines. Metaxa's contribution sits before that step: it derives the PSC (which leaf pairs and triples form curves and corners, and only where they are active on the boundary of the Boolean set) implicitly during cutting. The paper can position this as complementary.
- Metaxa gives no termination or topology guarantees. These works do (under sampling conditions). Be careful not to claim guarantees.

### Gaps
- I did not re-check the page ranges and DOIs of the IMR 2005/2007 papers, the SODA page range, or the exact CDS book year (2012 vs 2013). Verify on Springer/ACM/CRC before submission.
- Whether Cheng–Dey–Levine or Dey–Levine treat *implicit* PSCs given by several functions (rather than polygonal input) was not checked. As I recall, Dey–Levine's DelPSC takes the PSC as input with features explicit [M].

## Q3. DistMesh (Persson & Strang) and Persson's thesis: Boolean combination by min/max, projection and corners

### Takeaway
DistMesh combines signed distance functions with **min/max** (dunion = min, ddiff = max(d1, −d2), dintersect = max). This collapses the CSG tree into **one non-smooth scalar function**. Boundary points are pulled back with a **finite-difference gradient of that single function**. Corners must be given as **fixed points (`pfix`)**, and the paper says so explicitly for the rectangle and the polygon. Sharp edges in 3D are not resolved automatically.

### Cited Findings
- Calling syntax `distmesh2d(fd,fh,h0,bbox,pfix,varargin)`. "The fixed node positions are given as an array pfix". **[V]** — [Persson & Strang 2004, PDF](https://persson.berkeley.edu/pub/persson04mesh.pdf)
- Step 7: "If a point ends up outside the geometry after the update of p, it is moved back to the closest point on the boundary (using the distance function)". This uses a numerical gradient with step `deps=sqrt(eps)*h0`. **[V]** — [Persson & Strang 2004](https://persson.berkeley.edu/pub/persson04mesh.pdf)
- "The functions dunion, ddiff, and dintersect combine two geometries. They use the simplification ... a max or min that ignores 'closest corners'." Union: min(dA,dB). Difference: max(dA,−dB). Intersection: max(dA,dB). **[V]** — [Persson & Strang 2004](https://persson.berkeley.edu/pub/persson04mesh.pdf)
- "Since our distance function drectangle is incorrect at the corners, we fix those four nodes"; for the hexagon, "fix its six corners" with pfix. **[V]** — [Persson & Strang 2004](https://persson.berkeley.edu/pub/persson04mesh.pdf)
- The paper describes an n-dimensional generalisation with 3D and 4D examples. **[V]** — [Persson & Strang 2004](https://persson.berkeley.edu/pub/persson04mesh.pdf)
- Bibliographic data: SIAM Review 46(2):329–345, June 2004, DOI 10.1137/S0036144503429121. **[V]** — [Burkardt DistMesh page](https://people.math.sc.edu/Burkardt/m_src/distmesh/distmesh.html), [library record](https://vufind.katalog.k.utb.cz/SummonRecord/FETCH-LOGICAL-c322t-ca2b8393b21467ae790261be8d0696a067b827f937e4497bb89807039d0a649c3)
- P.-O. Persson, *Mesh Generation for Implicit Geometries*, PhD thesis, Massachusetts Institute of Technology, 2005. **[M]** (title and year from memory; MIT DSpace handle not checked)

### Inferences
- DistMesh is the closest "inequalities combined by min/max" analogue, and the contrast is instructive. Metaxa's parser deliberately splits min/max/abs at the top of an inequality into separate leaves (see CLAUDE.md), precisely so that the curve where two pieces meet stays a sharp, exactly projected feature instead of a kink of one function. DistMesh's projection onto a min/max function cannot land reliably on the kink, so corners need pfix and edges in 3D get rounded.
- DistMesh has no a priori quality guarantee. It is a force-equilibrium smoother with Delaunay retriangulation.

### Gaps
- I did not read Persson's thesis. It may treat sharp features in 3D in more detail. Check its chapter on implicit geometries before claiming DistMesh-family methods cannot do 3D edges.

## Q4. Variational / ODT tetrahedral meshing (Alliez et al. 2005, Chen & Xu 2004, Tournois et al. 2009): boundary and feature handling

### Takeaway
These are optimisation methods (ODT/CVT energies with Delaunay connectivity). They assume a boundary surface sampling or oracle. In Tournois et al. (and in CGAL), sharp features are kept by **protecting given feature edges**, not by deriving them. They are relevant to Metaxa's smoothing stage, not to feature extraction.

### Cited Findings
- CGAL Mesh_3 implements ODT and Lloyd smoothing (citing Alliez et al. [acyd-vtm-05] and Tournois et al. [tsa-ps3dd-09]). Lloyd is "blind to the occurrence of slivers". Perturber and exuder remove slivers. **[V]** — [CGAL Mesh_3 User Manual](https://doc.cgal.org/latest/Mesh_3/index.html)

Bibliographic data (**[M]**):
- P. Alliez, D. Cohen-Steiner, M. Yvinec, M. Desbrun. Variational tetrahedral meshing. *ACM Transactions on Graphics* 24(3):617–625, 2005 (Proc. SIGGRAPH 2005). DOI 10.1145/1073204.1073238.
- L. Chen, J. Xu. Optimal Delaunay triangulations. *Journal of Computational Mathematics* 22(2):299–308, 2004. (No DOI confirmed.)
- J. Tournois, C. Wormser, P. Alliez, M. Desbrun. Interleaving Delaunay refinement and optimization for practical isotropic tetrahedron mesh generation. *ACM Transactions on Graphics* 28(3), Article 75, 2009 (Proc. SIGGRAPH 2009). DOI 10.1145/1531326.1531381.

### Inferences
- Metaxa's smoothing (Gauss-Seidel, a move kept only if the worst mean ratio improves, with exact re-projection) plus flips/collapses is closer to classic local-optimisation pipelines (Freitag–Ollivier style, not covered here) than to ODT. A sentence of contrast with ODT/VTM is sufficient.

### Gaps
- I did not verify how Alliez et al. 2005 treat boundary vertices (as I recall, the boundary samples are kept on the input surface, with "sharp features" handled only in follow-up work) [M]. This was not checked.

## Q5. Netgen CSG: the closest prior art (CSG tree of implicit primitives, automatic corners and edges, surface ids, projection)

### Takeaway
**Netgen's CSG module is the most similar prior work and must be discussed prominently.** The domain is a CSG tree of solids built from primitives that are half-spaces of implicit functions (`Surface::CalcFunctionValue/CalcGradient/CalcHesse`). Corners ("special points") are found **automatically** by recursive octree subdivision with a three-valued box/solid test and Newton with Kantorovich-type convergence tests. Edges are found **automatically** by **implicit curve following** between special points, with projection onto the intersection of two surfaces. Each edge segment stores its two surface numbers (`surfnr1`, `surfnr2`) and in/out domains. Every surface has a `Project` (closest-point) method. Differences from Metaxa: Netgen uses a fixed **library of primitive classes** (plane, sphere, cylinder, cone, torus, ... plus some closed-form special cases) rather than arbitrary formula leaves. It is a boundary-first advancing-front pipeline (points, then edges, then surfaces, then volume), not lattice cutting. Feature curves are traced explicitly, whereas in Metaxa they emerge from per-leaf cutting.

### Cited Findings
- J. Schöberl, "NETGEN: An advancing front 2D/3D-mesh generator based on abstract rules", *Computing and Visualization in Science* 1:41–52, 1997, DOI 10.1007/s007910050004. The abstract says "The domain is provided by a Constructive Solid Geometry (CSG)". 3D meshing splits into special point calculation, edge following, surface meshing and volume meshing. **[V]** — [doi.org](https://www.doi.org/10.1007/S007910050004), [JKU research portal](https://research.jku.at/de/publications/netgen-an-advancing-front-2d3d-mesh-generator-based-on-abstract-r/), [MaRDI](https://portal.mardi4nfdi.de/wiki/Publication:1372827)
- The paper uses bisection based on geometric tests to find intersection points and Newton near a root. Edges are found by computing initial points and then implicit curve following. Closed edges (e.g. on a cylinder) get points of extreme coordinates as start points. **[V, via search snippets of the paper; full text not read]** — [search result for the paper](https://www.bohrium.com/paper-details/netgen-an-advancing-front-2d-3d-mesh-generator-based-on-abstract-rules/812464755947077634-12645)
- Source code `libsrc/csg/surface.hpp`. `Surface` has `CalcFunctionValue` ("Calculate implicit function value in point point"), `CalcGradient` ("gradient should be O(1) at surface"), `CalcHesse`, `Project` ("Project point p onto surface (closest point)") and `SkewProject`. `Primitive::BoxInSolid` returns "0 .. box outside solid, 1 .. box in solid, 2 .. can't decide (allowed, iff box is close to solid)", with enum `INSOLID_TYPE {IS_OUTSIDE, IS_INSIDE, DOES_INTERSECT}`. **[V]** — [netgen surface.hpp](https://raw.githubusercontent.com/NGSolve/netgen/master/libsrc/csg/surface.hpp)
- Source code `libsrc/csg/specpoin.cpp`. `CalcSpecialPointsRec` recursively subdivides a box into 8 children and uses `GetReducedSolid(box)` (the CSG tree reduced to the primitives that matter in the box) and the independent surfaces in the box. There are closed-form solutions for 3 planes, 2 planes + quadric, 3 spheres and similar cases. In general `CrossPointNewtonConvergence` (a Kantorovich-style bound) and `CrossPointNewton` find points where 3 surfaces meet, and `EdgeNewton` and `ExtremalPointNewton` find extremal points on 2-surface edges. `AnalyzeSpecialPoints` classifies points via tangential solids. **[V]** — [netgen specpoin.cpp](https://raw.githubusercontent.com/NGSolve/netgen/master/libsrc/csg/specpoin.cpp)
- Source code `libsrc/csg/edgeflw.cpp`. `FollowEdge` steps along t = grad1 × grad2 and re-projects with `ProjectToEdge` onto both surfaces. `AnalyzeEdge` decides which surfaces bound the edge with the rule "one side must be inside, the other must be outside" (tangential solids) and stores `surfnr1`, `surfnr2`, `domin`, `domout`. `FindClosedSurfaces` adds segments to closed smooth surfaces with no special point (e.g. a sphere). **[V]** — [netgen edgeflw.cpp](https://raw.githubusercontent.com/NGSolve/netgen/master/libsrc/csg/edgeflw.cpp)

### Inferences
- **Overlap with Metaxa's claimed novelty.** "Keeping the Boolean tree and leaf functions throughout", "sharp features obtained automatically from the tree" and "exact projection always available" are all present in Netgen CSG in some form: the CSG tree is kept, `GetReducedSolid` is a box-local tree reduction, and `BoxInSolid` is a three-valued inside/outside/undecided classification. Both are very close in spirit to Metaxa's `DomainExpression.Classify` with relevance masks. Edges and corners are found automatically, and points are projected onto surfaces and onto 2-surface edges by Newton. The paper must not claim these ideas as new without citing Netgen.
- **What remains distinct (to argue carefully):**
  1. Arbitrary analytic leaf functions parsed from text formulas, versus a fixed primitive library with per-class closed-form special cases. Subclassing `Surface` in C++ is possible, but standard `.geo`/Python CSG exposes primitives. This was not verified exhaustively; see Gaps.
  2. Feature curves are a by-product of per-leaf cutting of a BCC lattice. There is no curve tracing, no start-point search, and no special-point octree with Kantorovich tests.
  3. Volume-first (lattice cutting) versus boundary-first (advancing front).
  4. Metaxa's 3-surface corners are found implicitly by cutting, and its projection is a min-norm Gauss-Newton onto 1–3 zero sets, which also covers corners.
- Netgen's robustness depends on finding all special points. Its code throws "Problems in CalcSpecialPoints" at recursion level 100, and degenerate (tangential) configurations get special handling. Metaxa's own known limit (an edge whose function changes sign twice is missed) is the analogous failure mode on the lattice side. Comparing the two failure modes may be worth a sentence.

### Gaps
- I could not read the full text of Schöberl 1997. The direct PDF host rejected the TLS certificate, so section numbers and exact quotes from the paper are not available. Edge and special-point claims come from search snippets plus current source code, and the source may differ from the 1997 paper.
- Not verified: whether Netgen's CSG language allows user-defined implicit function primitives. I recall none in the standard `.geo` format other than predefined quadrics/tori/revolutions/extrusions, but this is [M]. The NGSolve CSG tutorial page returned HTTP 500.
- No separate Netgen CSG paper on special points and edge following (e.g. Schöberl's dissertation/Diplomarbeit) was located.

## Q6. Other meshers taking implicit domains / multiple level sets (mmg level-set discretisation; isosurface stuffing; Gmsh)

### Takeaway
mmg's level-set mode (Dapogny–Dobrzynski–Frey 2014) discretises **one** level set into an existing tetrahedral mesh and then remeshes. It is a mesh+level-set dual representation, not a Boolean tree of several functions with sharp intersections. Gmsh's OpenCASCADE kernel is B-rep CSG (exact surfaces from a CAD kernel), not implicit.

### Cited Findings
- C. Dapogny, C. Dobrzynski, P. Frey, "Three-dimensional adaptive domain remeshing, implicit domain meshing, and applications to free and moving boundary problems", *J. Comput. Phys.* 262:358–378, 2014, DOI 10.1016/j.jcp.2014.01.005, HAL hal-00804636. Approach: pair a tetrahedral mesh with a level-set function and switch between the two representations. Applications: mesh generation, shape optimisation, CFD. **[V]** — [HAL](https://hal.sorbonne-universite.fr/hal-00804636/document), [dblp](https://dblp1.uni-trier.de/rec/journals/jcphy/DapognyDF14.html)
- Related BCC-lattice prior art (for another researcher to verify): F. Labelle, J. R. Shewchuk, "Isosurface stuffing: fast tetrahedral meshes with good dihedral angles", *ACM TOG* 26(3), Article 57, 2007 (SIGGRAPH 2007), DOI 10.1145/1276377.1276448. **[M]** This is directly relevant to Metaxa's BCC background plus snapping/cutting (proven dihedral bounds, single smooth isosurface, no sharp features).

### Inferences
- In mmg, sharp features of the implicit domain, if any, would come from mmg's own ridge detection on the discretised surface (angle-based), not from the function structure. Treat this as unverified.

### Gaps
- I did not verify whether mmg/ParMmg support several level sets simultaneously (a multi-material `-ls` mode exists in newer mmg versions as I recall [M]).
- I did not research "ImplicitMesher" or lattice cleaving (Bronson–Levine–Whitaker) in this scope.

---

## BibTeX (confirmed = [V]; others [M], verify the DOI before use)

```bibtex
@article{Schoberl1997Netgen,               % [V]
  author  = {Sch{\"o}berl, Joachim},
  title   = {{NETGEN}: An advancing front {2D/3D}-mesh generator based on abstract rules},
  journal = {Computing and Visualization in Science},
  volume  = {1},
  number  = {1},
  pages   = {41--52},
  year    = {1997},
  doi     = {10.1007/s007910050004}
}

@article{PerssonStrang2004,                % [V]
  author  = {Persson, Per-Olof and Strang, Gilbert},
  title   = {A Simple Mesh Generator in {MATLAB}},
  journal = {SIAM Review},
  volume  = {46},
  number  = {2},
  pages   = {329--345},
  year    = {2004},
  doi     = {10.1137/S0036144503429121}
}

@article{DapognyDobrzynskiFrey2014,       % [V]
  author  = {Dapogny, Charles and Dobrzynski, C{\'e}cile and Frey, Pascal},
  title   = {Three-dimensional adaptive domain remeshing, implicit domain meshing, and applications to free and moving boundary problems},
  journal = {Journal of Computational Physics},
  volume  = {262},
  pages   = {358--378},
  year    = {2014},
  doi     = {10.1016/j.jcp.2014.01.005}
}

@misc{CGALMesh3Manual,                    % [V] (version/year: use the CGAL release actually cited)
  author       = {Alliez, Pierre and Jamin, Cl{\'e}ment and Rineau, Laurent and Tayeb, St{\'e}phane and Tournois, Jane and Yvinec, Mariette},
  title        = {{3D} Mesh Generation},
  howpublished = {In: {CGAL} User and Reference Manual, {CGAL} Editorial Board},
  note         = {\url{https://doc.cgal.org/latest/Mesh_3/index.html}},
  year         = {2025}
}
% NOTE: the Mesh_3 package author list and the year above are [M]; check the "Package Overview" citation on doc.cgal.org.

@phdthesis{Persson2005Thesis,             % [M]
  author = {Persson, Per-Olof},
  title  = {Mesh Generation for Implicit Geometries},
  school = {Massachusetts Institute of Technology},
  year   = {2005}
}

@article{BoissonnatOudot2005,             % [M]
  author  = {Boissonnat, Jean-Daniel and Oudot, Steve},
  title   = {Provably good sampling and meshing of surfaces},
  journal = {Graphical Models},
  volume  = {67},
  number  = {5},
  pages   = {405--451},
  year    = {2005},
  doi     = {10.1016/j.gmod.2005.01.004}
}

@inproceedings{OudotRineauYvinec2005,     % [M]
  author    = {Oudot, Steve and Rineau, Laurent and Yvinec, Mariette},
  title     = {Meshing Volumes Bounded by Smooth Surfaces},
  booktitle = {Proceedings of the 14th International Meshing Roundtable},
  publisher = {Springer},
  pages     = {203--219},
  year      = {2005},
  doi       = {10.1007/3-540-29090-7_12}
}

@article{RineauYvinec2007Generic,         % [M]
  author  = {Rineau, Laurent and Yvinec, Mariette},
  title   = {A generic software design for {Delaunay} refinement meshing},
  journal = {Computational Geometry: Theory and Applications},
  volume  = {38},
  number  = {1--2},
  pages   = {100--110},
  year    = {2007},
  doi     = {10.1016/j.comgeo.2006.11.008}
}

@inproceedings{RineauYvinec2007PSS,       % [M]
  author    = {Rineau, Laurent and Yvinec, Mariette},
  title     = {Meshing {3D} Domains Bounded by Piecewise Smooth Surfaces},
  booktitle = {Proceedings of the 16th International Meshing Roundtable},
  publisher = {Springer},
  pages     = {443--460},
  year      = {2008},
  doi       = {10.1007/978-3-540-75103-8_25}
}

@article{ChengDeyRamos2010,               % [M] (conference version: SODA 2007, pp. 1096--1105)
  author  = {Cheng, Siu-Wing and Dey, Tamal K. and Ramos, Edgar A.},
  title   = {{Delaunay} Refinement for Piecewise Smooth Complexes},
  journal = {Discrete \& Computational Geometry},
  volume  = {43},
  number  = {1},
  pages   = {121--166},
  year    = {2010},
  doi     = {10.1007/s00454-008-9109-3}
}

@inproceedings{ChengDeyLevine2007,        % [M]
  author    = {Cheng, Siu-Wing and Dey, Tamal K. and Levine, Joshua A.},
  title     = {A Practical {Delaunay} Meshing Algorithm for a Large Class of Domains},
  booktitle = {Proceedings of the 16th International Meshing Roundtable},
  publisher = {Springer},
  pages     = {477--494},
  year      = {2008},
  doi       = {10.1007/978-3-540-75103-8_27}
}

@article{DeyLevine2009,                   % [M]
  author  = {Dey, Tamal K. and Levine, Joshua A.},
  title   = {{Delaunay} Meshing of Piecewise Smooth Complexes without Expensive Predicates},
  journal = {Algorithms},
  volume  = {2},
  number  = {4},
  pages   = {1327--1349},
  year    = {2009},
  doi     = {10.3390/a2041327}
}

@book{ChengDeyShewchuk2012,               % [M]
  author    = {Cheng, Siu-Wing and Dey, Tamal K. and Shewchuk, Jonathan Richard},
  title     = {{Delaunay} Mesh Generation},
  publisher = {CRC Press},
  address   = {Boca Raton, FL},
  year      = {2012},
  isbn      = {978-1-58488-730-0}
}

@article{Jamin2015CGALmesh,               % [M]
  author  = {Jamin, Cl{\'e}ment and Alliez, Pierre and Yvinec, Mariette and Boissonnat, Jean-Daniel},
  title   = {{CGALmesh}: A Generic Framework for {Delaunay} Mesh Generation},
  journal = {ACM Transactions on Mathematical Software},
  volume  = {41},
  number  = {4},
  pages   = {23:1--23:24},
  year    = {2015},
  doi     = {10.1145/2699463}
}

@article{Alliez2005VTM,                   % [M]
  author  = {Alliez, Pierre and Cohen-Steiner, David and Yvinec, Mariette and Desbrun, Mathieu},
  title   = {Variational Tetrahedral Meshing},
  journal = {ACM Transactions on Graphics},
  volume  = {24},
  number  = {3},
  pages   = {617--625},
  year    = {2005},
  doi     = {10.1145/1073204.1073238}
}

@article{ChenXu2004ODT,                   % [M] no DOI confirmed
  author  = {Chen, Long and Xu, Jinchao},
  title   = {Optimal {Delaunay} Triangulations},
  journal = {Journal of Computational Mathematics},
  volume  = {22},
  number  = {2},
  pages   = {299--308},
  year    = {2004}
}

@article{Tournois2009Interleaving,        % [M]
  author  = {Tournois, Jane and Wormser, Camille and Alliez, Pierre and Desbrun, Mathieu},
  title   = {Interleaving {Delaunay} Refinement and Optimization for Practical Isotropic Tetrahedron Mesh Generation},
  journal = {ACM Transactions on Graphics},
  volume  = {28},
  number  = {3},
  pages   = {75:1--75:9},
  year    = {2009},
  doi     = {10.1145/1531326.1531381}
}

@article{LabelleShewchuk2007,             % [M]
  author  = {Labelle, Fran{\c{c}}ois and Shewchuk, Jonathan Richard},
  title   = {Isosurface Stuffing: Fast Tetrahedral Meshes with Good Dihedral Angles},
  journal = {ACM Transactions on Graphics},
  volume  = {26},
  number  = {3},
  pages   = {57:1--57:10},
  year    = {2007},
  doi     = {10.1145/1276377.1276448}
}
```
