# Prior art: constructive implicit geometry (CSG / FRep / R-functions) and sharp features from Boolean combinations of implicit functions

Scope: originality check for Metaxa (Boolean tree of inequality leaves, three-valued per-tet classification with a relevant-leaf mask on a BCC lattice, leaves kept separate so intersections of zero sets become sharp mesh edges/corners, boundary vertices tagged with leaf ids and projected by min-norm Newton onto 1-3 zero sets).

Verification method: all DOIs, titles, authors, volumes and pages below marked "[Crossref]" were checked against the Crossref REST API (api.crossref.org/works/<DOI>) during this session. Content summaries marked "(background)" come from general knowledge of the paper and were NOT re-read in this session; the report writer should treat them as plausible but unverified paraphrase.

## Q1. FRep / R-functions / min-max CSG: how a single merged function loses sharp features

### Takeaway
The classic constructive implicit frameworks (Ricci 1973 min/max; Rvachev R-functions; Pasko et al. FRep/HyperFun; Shapiro's semi-analytic geometry) all compose primitives into ONE defining function F, whose zero set is the solid boundary; edges/corners then exist only as C0/C1 creases of F (min/max) or are smoothed (R-functions with blending), and a polygonizer that sees only F has no information about which primitive is active. Metaxa differs fundamentally by never merging: each leaf is a separate function with its own surface id, and the Boolean tree is evaluated logically (signs), not arithmetically.

### Cited Findings
- Ricci, A. "A constructive geometry for computer graphics." The Computer Journal 16(2):157-160, 1973. DOI 10.1093/comjnl/16.2.157 — [Crossref](https://api.crossref.org/works/10.1093/comjnl/16.2.157). (background) Introduces union/intersection of implicitly defined solids via min/max of defining functions (and smooth approximations of them).
- Rvachev, V. L. "Theory of R-functions and some applications" (Teoriya R-funktsii i nekotorye ee prilozheniya), Naukova Dumka, Kiev, 1982, 552 pp. (in Russian) — [Wikipedia: Rvachev function](https://en.wikipedia.org/wiki/Rvachev_function), [Wikipedia: Volodymyr Rvachov](https://en.wikipedia.org/wiki/Volodymyr_Rvachov). English title variants exist ("...and Its Applications"); Shapiro's English primer: "Theory of R-functions and applications: A primer", Cornell CPA88-3, 1988 (tech report; per Wikipedia, not independently verified).
- Pasko, A., Adzhiev, V., Sourin, A., Savchenko, V. "Function representation in geometric modeling: concepts, implementation and applications." The Visual Computer 11(8):429-446, 1995. DOI 10.1007/BF02464333 — [Crossref](https://api.crossref.org/works/10.1007/BF02464333). (background) FRep: an object is {F(x) >= 0} with F built by R-function set operations, blending, offsets, etc.; the result is a single real-valued function.
- HyperFun: Cartwright, R., Adzhiev, V., Pasko, A. A., Goto, Y., Kunii, T. L. "Web-Based Shape Modeling with HyperFun." IEEE Computer Graphics and Applications 25(2):60-69, 2005. DOI 10.1109/MCG.2005.49 — [Crossref](https://api.crossref.org/works/10.1109/MCG.2005.49). (The original "HyperFun project" paper, Implicit Surfaces '99 workshop, was not found in Crossref; cite the 2005 CG&A paper or mark the 1999 one as uncertain.)
- Shapiro, V. "Semi-analytic geometry with R-functions." Acta Numerica 16:239-303, 2007. DOI 10.1017/S096249290631001X — [Crossref](https://api.crossref.org/works/10.1017/S096249290631001X). (background) Survey of R-functions: constructing a single real function whose sign reproduces an arbitrary Boolean (semi-analytic) set, with differential properties and normalization near the boundary; used for meshfree field modelling.
- Shapiro, V., Tsukanov, I. "Implicit functions with guaranteed differential properties." Proc. 5th ACM Symposium on Solid Modeling and Applications (SMA '99), pp. 258-269, 1999. DOI 10.1145/304012.304038 — [Crossref](https://api.crossref.org/works/10.1145/304012.304038).
- Shapiro, V., Tsukanov, I. "Meshfree simulation of deforming domains." Computer-Aided Design 31(7):459-471, 1999. DOI 10.1016/S0010-4485(99)00043-3 — [Crossref](https://api.crossref.org/works/10.1016/S0010-4485(99)00043-3). NOTE: the DOI suffix is ...00043-3 (a guess of ...00043-6 does not resolve).
- Höllig, K., Reif, U., Wipper, J. "Weighted extended B-spline approximation of Dirichlet problems." SIAM J. Numer. Anal. 39(2):442-462, 2001. DOI 10.1137/S0036142900373208 — [Crossref](https://api.crossref.org/works/10.1137/S0036142900373208). Book: Höllig, K. "Finite Element Methods with B-Splines." SIAM, Frontiers in Applied Mathematics, 2003, DOI prefix 10.1137/1.9780898717532 — [Crossref chapter record](https://api.crossref.org/works/10.1137/1.9780898717532.ch4). (background) WEB-splines use a weight function (typically an R-function distance-like function of the implicit domain) so no boundary-fitted mesh is needed.
- Wyvill, B., Guy, A., Galin, E. "Extending the CSG Tree. Warping, Blending and Boolean Operations in an Implicit Surface Modeling System." Computer Graphics Forum 18(2):149-158, 1999. DOI 10.1111/1467-8659.00365 — [Crossref](https://api.crossref.org/works/10.1111/1467-8659.00365). (background) BlobTree: the tree is evaluated to a single field value at query points; polygonization is of that field.
- Ohtake, Belyaev, Pasko explicitly note that sharp features "appear naturally if the implicit surface is constructed using set operations (union, intersection, difference)" and that uniform-grid polygonization misses them — [ResearchGate abstract](https://www.researchgate.net/publication/47861033_Dynamic_Mesh_Optimization_for_Polygonized_Implicit_Surfaces_with_Sharp_Features); Pasko & Pasko similarly note that "polygonization ... based on the uniform space subdivision can result in missing features ... such as sharp edges and vertices" — [search summary of Trimming implicit surfaces](https://www.researchgate.net/publication/220067103_Trimming_implicit_surfaces).

### Inferences
- All of these frameworks are "merge first, then mesh": sharp features of the Boolean result are visible to a mesher only as gradient discontinuities of F, so a polygonizer must rediscover them (Q2). Metaxa's design (separate leaves + logical tree + per-vertex leaf ids) avoids rediscovery; this is the main conceptual difference to argue in the paper.
- R-functions additionally destroy the distance-like behaviour and may round corners when smooth R-function variants are used; Metaxa's leaves keep their own (possibly non-distance) values, which only matter through sign and Newton projection.
- Metaxa's splitting of min/max/abs that form a whole side of an inequality into separate leaves is exactly the inverse of Ricci's min/max CSG: it recovers the constructive tree from a merged formula. I found no prior work that does this parser-level "un-merging" explicitly; state cautiously.

### Gaps
- Exact original HyperFun 1999 reference (Adzhiev et al., Implicit Surfaces '99) not confirmed.
- Shapiro's 1988 R-function primer: only from Wikipedia.

## Q2. Sharp-feature polygonization of implicit / CSG surfaces

### Takeaway
Feature-sensitive extraction methods (Extended MC, Dual Contouring, Ohtake-Belyaev mesh optimization, Varadhan et al., Cermak-Skala edge spinning) recover sharp features from a SINGLE field using Hermite data (gradients) and quadric/QEF minimisation or normal-driven mesh evolution; the feature location is inferred, not known from the CSG structure. Approaches that use the separate primitives (Bloomenthal-Ferguson non-manifold polygonization; CGAL multi-domain labeling; Du et al. implicit surface networks; Bagley et al. marching tets for piecewise-smooth implicits) are the closest prior art to Metaxa.

### Cited Findings
Single-field feature extraction:
- Kobbelt, L. P., Botsch, M., Schwanecke, U., Seidel, H.-P. "Feature sensitive surface extraction from volume data." Proc. SIGGRAPH 2001, pp. 57-66. DOI 10.1145/383259.383265 — [Crossref](https://api.crossref.org/works/10.1145/383259.383265). (background) Extended Marching Cubes: directed distances + normals per cell; if normals diverge, an extra vertex is placed by least-squares intersection of tangent planes, then edge flips.
- Ju, T., Losasso, F., Schaefer, S., Warren, J. "Dual contouring of Hermite data." ACM TOG 21(3):339-346, 2002 (SIGGRAPH 2002). DOI 10.1145/566654.566586 — [Crossref](https://api.crossref.org/works/10.1145/566654.566586) (Crossref also has the proceedings record 10.1145/566570.566586). (background) One vertex per cell at the QEF minimiser of Hermite planes; octree simplification.
- Schaefer, S., Ju, T., Warren, J. "Manifold Dual Contouring." IEEE TVCG 13(3):610-619, 2007. DOI 10.1109/TVCG.2007.1012 — [Crossref](https://api.crossref.org/works/10.1109/TVCG.2007.1012). Used by Keeter's libfive/Fidget per [Keeter blog](https://www.mattkeeter.com/blog/2026-07-03-meshing/).
- Ohtake, Y., Belyaev, A. "Dual/Primal mesh optimization for polygonized implicit surfaces." Proc. 7th ACM Symp. Solid Modeling and Applications (SMA 2002), pp. 171-178. DOI 10.1145/566282.566308 — [Crossref](https://api.crossref.org/works/10.1145/566282.566308). Claimed to outperform mesh-evolution approaches in speed and accuracy — [search summary](https://people.engr.tamu.edu/schaefer/teaching/689_Fall2006/ohtake02dualprimal.pdf).
- Ohtake, Y., Belyaev, A., Pasko, A. "Dynamic mesh optimization for polygonized implicit surfaces with sharp features." The Visual Computer 19(2-3):115-126, 2003. DOI 10.1007/s00371-002-0181-z — [Crossref](https://api.crossref.org/works/10.1007/s00371-002-0181-z); [dblp](https://dblp.org/rec/journals/vc/OhtakeBP03). Mesh evolution towards the implicit surface with simultaneous control of vertex positions and normals; two error metrics (vertex and normal deviation) — [HW research portal](https://researchportal.hw.ac.uk/en/publications/dynamic-mesh-optimization-for-polygonized-implicit-surfaces-with-/).
- Ohtake, Y., Belyaev, A., Pasko, A. "Dynamic meshes for accurate polygonization of implicit surfaces with sharp features." Proc. Int. Conf. Shape Modeling and Applications (SMI 2001), pp. 74-81. DOI 10.1109/SMA.2001.923377 — [Crossref](https://api.crossref.org/works/10.1109/SMA.2001.923377) (Crossref has no year; SMI 2001 per the DOI and HW portal).
- Varadhan, G., Krishnan, S., Kim, Y. J., Manocha, D. "Feature-sensitive subdivision and isosurface reconstruction." IEEE Visualization 2003, pp. 99-106. DOI 10.1109/VISUAL.2003.1250360 — [Crossref](https://api.crossref.org/works/10.1109/VISUAL.2003.1250360). Adaptive grid so each voxel has at most one sharp feature; exact edge-intersection test for thin features — [paper PDF (search summary)](http://gamma-web.iacs.umd.edu/RECONS/recons.pdf). (background) Their input is typically CSG/Boolean of polyhedra/primitives; they use the primitives to compute exact edge intersections.
- Cermak, M., Skala, V. "Polygonization of implicit surfaces with sharp features by edge-spinning." The Visual Computer 21(4):252-264, 2005. DOI 10.1007/s00371-005-0286-2 — [Crossref](https://api.crossref.org/works/10.1007/s00371-005-0286-2).

Polygonizers that use separate primitives / multiple functions:
- Bloomenthal, J. "Polygonization of implicit surfaces." CAGD 5(4):341-355, 1988. DOI 10.1016/0167-8396(88)90013-1 — [Crossref](https://api.crossref.org/works/10.1016/0167-8396(88)90013-1). (background) Octree/cube-based polygonizer of a single function. Also: Bloomenthal, J. "An implicit surface polygonizer." In Graphics Gems IV (P. Heckbert, ed.), Academic Press, 1994, pp. 324-349 (book chapter, no DOI; pages from background knowledge — verify).
- Bloomenthal, J., Ferguson, K. "Polygonization of non-manifold implicit surfaces." Proc. SIGGRAPH '95, pp. 309-316. DOI 10.1145/218380.218462 — [Crossref](https://api.crossref.org/works/10.1145/218380.218462). States that accurate polygonization of surface intersections requires vertices fully internal to the polygonizing cell — [ACM PDF (search summary)](https://dl.acm.org/doi/pdf/10.1145/218380.218462). (background) Several functions classify space into regions; the method computes surfaces between regions, i.e., closest classic precursor to keeping leaves separate.
- Pasko, G., Pasko, A. "Trimming implicit surfaces." The Visual Computer 20(7):437-447, 2004. DOI 10.1007/s00371-004-0250-6 — [dblp](https://dblp.dagstuhl.de/rec/journals/vc/PaskoP04.html), [Springer](https://link.springer.com/article/10.1007/s00371-004-0250-6). Adaptive polygonization of trimmed surfaces taking into account intersection curves of primitive surfaces (per search snippet; full text not read).
- Bagley, B., Sastry, S. P., Whitaker, R. T. "A Marching-tetrahedra Algorithm for Feature-preserving Meshing of Piecewise-smooth Implicit Surfaces." Procedia Engineering 163:162-174, 2016 (25th International Meshing Roundtable). DOI 10.1016/j.proeng.2016.11.042 — [Crossref](https://api.crossref.org/works/10.1016/j.proeng.2016.11.042). Goal: "mesh our implicit functions quickly and preserve sharp features where two surfaces or more intersect"; CSG as an application; extended to tetrahedral meshes via advancing front — [ResearchGate (search snippet)](https://www.researchgate.net/publication/310779360_A_Marching-tetrahedra_Algorithm_for_Feature-preserving_Meshing_of_Piecewise-smooth_Implicit_Surfaces). Full text not accessible (ScienceDirect 403). **Highly relevant; the authors should read it.**
- Du, X., Zhou, Q., Carr, N., Ju, T. "Robust computation of implicit surface networks for piecewise linear functions." ACM TOG 41(4), Article 41, 16 pp., 2022 (SIGGRAPH 2022). DOI 10.1145/3528223.3530176 — [Crossref](https://api.crossref.org/works/10.1145/3528223.3530176). Exact partition of a tetrahedron by level sets of barycentrically interpolated linear functions; implicit arrangements and material interfaces; "guaranteed to produce a correct combinatorial structure for any number of functions"; demonstrated on CAD-like implicit functions — [project page](https://duxingyi-charles.github.io/publication/robust-computation-of-implicit-surface-networks-for-piecewise-linear-functions). Geometry is the PL interpolant (no projection to exact surfaces mentioned on the page).
- Ju, Y., Du, X., Zhou, Q., Carr, N., Ju, T. "Adaptive grid generation for discretizing implicit complexes." ACM TOG 43(4), 17 pp., 2024 (SIGGRAPH 2024). DOI 10.1145/3658215 — [Crossref](https://api.crossref.org/works/10.1145/3658215). (background) Adaptive tet grid refinement for arrangements / CSG of multiple implicit functions with sharp features.
- CGAL Mesh_3: `Implicit_multi_domain_to_labeling_function_wrapper` labels components of a multi-domain by sign vectors [s1..sn] of n implicit functions and is passed to `Labeled_mesh_domain_3` — [CGAL 4.8 doc](https://doc.cgal.org/4.8/Mesh_3/classCGAL_1_1Implicit__multi__domain__to__labeling__function__wrapper.html), [CGAL 5.6 doc](https://doc.cgal.org/5.6/Mesh_3/classCGAL_1_1Implicit__multi__domain__to__labeling__function__wrapper.html). Framework paper: Jamin, C., Alliez, P., Yvinec, M., Boissonnat, J.-D. "CGALmesh: a generic framework for Delaunay mesh generation." ACM TOMS 41(4), 24 pp., 2015. DOI 10.1145/2699463 — [Crossref](https://api.crossref.org/works/10.1145/2699463). Piecewise-smooth domains with features: Rineau, L., Yvinec, M. "Meshing 3D domains bounded by piecewise smooth surfaces." Proc. 16th International Meshing Roundtable, pp. 443-460, 2007. DOI 10.1007/978-3-540-75103-8_25 — [Crossref](https://api.crossref.org/works/10.1007/978-3-540-75103-8_25). Whether the sign-vector wrapper automatically detects intersection curves as 1D features was NOT confirmed; (background) in Mesh_3 features normally have to be supplied as polylines.
- Recent informal: Keeter's blog post "Please Steal my Meshing Algorithm Idea" (2026) proposes DC-style QEF feature points tagged inside/outside plus surface points, then a tetrahedralization keeping triangles between opposite-sign tets; treats the model as a black-box (C0) distance-like function — [mattkeeter.com](https://www.mattkeeter.com/blog/2026-07-03-meshing/). Not peer reviewed.
- Liu, Z., Xia, L. "Feature-preserving mesh generation and simulation for implicitly represented lattice structures." Advances in Engineering Software 212:104065, 2026. DOI 10.1016/j.advengsoft.2025.104065 — [Crossref](https://api.crossref.org/works/10.1016/j.advengsoft.2025.104065). Content not read; check relevance.

### Inferences
- The QEF/Hermite family places feature vertices by least squares on tangent planes of one field: approximate, sensitive to gradient sampling, and not producing vertex-level surface ids. Metaxa's per-vertex leaf ids + exact Newton projection onto f_i = f_j = 0 (and f_i=f_j=f_k=0) give exact (to 1e-9) curve and corner vertices and an explicit labelling useful for FEM boundary conditions.
- Closest prior art to "keep the primitives separate": Bloomenthal-Ferguson 1995 (surface-only, multiple functions), Du et al. 2022 / Ju et al. 2024 (arrangements on tet grids; PL interpolation, no exact projection, emphasis on combinatorial robustness, not FEM tet quality), CGAL labeled multi-domain (Delaunay refinement; features user-provided as far as found), Bagley et al. 2016 (marching tets + features + tets). The paper should position Metaxa against these four explicitly.
- None of the found works combines (a) a logical Boolean tree with three-valued tet classification and relevance masks, (b) cutting only where a leaf matters, and (c) a quality-optimised tetrahedral volume mesh with exact curve/corner placement. This combination appears novel, subject to reading Bagley et al. 2016 and Ju et al. 2024 in full.

### Gaps
- Full texts of Bagley et al. 2016, Pasko & Pasko 2004 and Ju et al. 2024 were not read; their exact vertex-placement rules (projection vs. interpolation) are unconfirmed.
- No peer-reviewed FRep-specific sharp-edge polygonizer that uses the individual FRep primitives was found beyond Ohtake-Belyaev-Pasko (which uses the merged function) and Pasko & Pasko trimming.
- Graphics Gems IV chapter page numbers not verified online.

## Q3. Interval arithmetic, CSG tree pruning and active zones vs. Metaxa's three-valued classification

### Takeaway
Region-wise CSG tree simplification is well established: Tilove's set membership classification (1980), Rossignac-Voelcker active zones (1989), Duff's interval arithmetic with CSG pruning (1992), and Keeter's GPU tape pruning (2020) all determine, per region, which primitives can affect the result. Metaxa's relevant-leaf mask is a discrete, sample-based (vertex-sign) analogue of these ideas, applied per BCC tetrahedron to decide where to cut; it is not conservative like interval arithmetic (it relies on vertex signs), so it should be presented as an adaptation, not an invention.

### Cited Findings
- Tilove, R. B. "Set Membership Classification: A Unified Approach to Geometric Intersection Problems." IEEE Trans. Computers C-29(10):874-883, 1980. DOI 10.1109/TC.1980.1675470 — [Crossref](https://api.crossref.org/works/10.1109/TC.1980.1675470).
- Rossignac, J. R., Voelcker, H. B. "Active zones in CSG for accelerating boundary evaluation, redundancy elimination, interference detection, and shading algorithms." ACM TOG 8(1):51-87, January 1989. DOI 10.1145/49155.51123 — [Crossref](https://api.crossref.org/works/10.1145/49155.51123) (Crossref "issued" year 1988; the issue is Jan. 1989; an IBM page misattributes co-author as Requicha — [IBM](https://researcher.draco.res.ibm.com/publications/active-zones-in-csg-for-accelerating-boundary-evaluation-redundancy-elimination-interference-detection-and-shading-algorithms)). The active zone Z of a primitive A in tree S is the region where changes to A affect the solid S — [search summary of abstract](https://researcher.draco.res.ibm.com/publications/active-zones-in-csg-for-accelerating-boundary-evaluation-redundancy-elimination-interference-detection-and-shading-algorithms). NOTE: DOI is ...51123, not ...51125.
- Cameron, S., Rossignac, J. "Relationship between S-bounds and active zones in constructive solid geometry." In Theory and Practice of Geometric Modeling, Springer, 1989, pp. 369-382. DOI 10.1007/978-3-642-61542-9_23 — [Crossref](https://api.crossref.org/works/10.1007/978-3-642-61542-9_23).
- Duff, T. "Interval arithmetic and recursive subdivision for implicit functions and constructive solid geometry." ACM SIGGRAPH Computer Graphics 26(2):131-138, 1992. DOI 10.1145/142920.134027 — [Crossref](https://api.crossref.org/works/10.1145/142920.134027) (Crossref title omits "and").
- Snyder, J. M. "Interval analysis for computer graphics." ACM SIGGRAPH Computer Graphics 26(2):121-130, 1992. DOI 10.1145/142920.134024 — [Crossref](https://api.crossref.org/works/10.1145/142920.134024).
- Keeter, M. J. "Massively parallel rendering of complex closed-form implicit surfaces." ACM TOG 39(4), Article 141, 10 pp., 2020. DOI 10.1145/3386569.3392429 — [Crossref](https://api.crossref.org/works/10.1145/3386569.3392429), [author page](https://mattkeeter.com/research/mpr). From the PDF: "This work builds most directly on Duff [1992]"; during interval evaluation each min/max records CHOICE_LHS / CHOICE_RHS / CHOICE_BOTH, and "the tape pruning algorithm is checking which CSG primitives are active within a particular spatial region, and creating a reduced tape that only contains those primitives" — [keeter_mpr20.pdf](https://www.mattkeeter.com/research/mpr/keeter_mpr20.pdf).

### Inferences
- Metaxa's rule "a leaf below an 'or' with an inside child or an 'and' with an outside child does not matter" is the Boolean-logic counterpart of Keeter's min/max choice recording (min = union, max = intersection under F<0 inside) and of Rossignac-Voelcker's active zones. The differences: (1) Metaxa works on logical tree nodes, not arithmetic min/max; (2) inputs are vertex signs on a lattice tet (three-valued), not interval bounds, so it is not a guaranteed enclosure (a leaf sign change inside a tet with equal vertex signs is missed — consistent with the stated known limit "an edge whose function changes sign twice along it is not detected"); (3) the purpose is mesh generation (prune outside tets, cut only core tets, avoid meshing the interior parts of union surfaces), not rendering/ray casting.
- Three-valued (inside/outside/unknown) evaluation of CSG trees over cells is standard in interval-based CSG (Duff 1992 classifies boxes as in/out/ambiguous) — Metaxa should cite Duff and Rossignac-Voelcker as precedent and claim novelty only in the use for selective cutting within a tet mesher.

### Gaps
- Duff 1992 and Tilove 1980 full texts not re-read; the in/out/ambiguous box classification attributed to Duff is background knowledge.

## Q4. Projection onto intersection curves / corners of implicit surfaces (min-norm Newton)

### Takeaway
Newton-type iteration with the Moore-Penrose pseudoinverse for underdetermined systems goes back to Ben-Israel (1966); projection onto implicit curves/surfaces and their intersections is standard in CAGD (Hartmann's foot-point methods, Bajaj et al. surface-intersection tracing); Persson-Strang DistMesh projects boundary nodes onto a single level set. Metaxa's min-norm Newton onto 1-3 zero sets is thus a known numerical tool; its novelty is only in its systematic use, driven by per-vertex leaf ids, inside a tet mesher.

### Cited Findings
- Ben-Israel, A. "A Newton-Raphson method for the solution of systems of equations." J. Math. Anal. Appl. 15(2):243-252, 1966. DOI 10.1016/0022-247X(66)90115-6 — [Crossref](https://api.crossref.org/works/10.1016/0022-247X(66)90115-6). (background) Newton with generalized (Moore-Penrose) inverse for non-square systems.
- Hartmann, E. "On the curvature of curves and surfaces defined by normalforms." CAGD 16(5):355-376, 1999. DOI 10.1016/S0167-8396(99)00003-5 — [Crossref](https://api.crossref.org/works/10.1016/S0167-8396(99)00003-5). (background) Normalforms of implicit curves/surfaces including intersection curves of two implicit surfaces; foot-point computation. (The "Numerical implicitization..." title in the brief was not verified; not found in this session.)
- Bajaj, C. L., Hoffmann, C. M., Lynch, R. E., Hopcroft, J. E. H. "Tracing surface intersections." CAGD 5(4):285-307, 1988. DOI 10.1016/0167-8396(88)90010-6 — [Crossref](https://api.crossref.org/works/10.1016/0167-8396(88)90010-6).
- Persson, P.-O., Strang, G. "A Simple Mesh Generator in MATLAB." SIAM Review 46(2):329-345, 2004. DOI 10.1137/S0036144503429121 — [Crossref](https://api.crossref.org/works/10.1137/S0036144503429121). (background) Boundary nodes are projected back with p ← p − d(p)∇d(p) on a single signed distance function; sharp corners need fixed points supplied by the user.
- Molino et al. (Stanford, SIGGRAPH 2003, "Tetrahedral mesh generation for deformable bodies"/"A crystalline, red green strategy...") move boundary nodes onto an implicit surface for simulation meshes — [PDF](https://graphics.stanford.edu/papers/meshing-sig03/meshing.pdf); bibliographic data not verified in Crossref (lookup failed).

### Inferences
- Among the meshers found, projection onto the intersection curve of two implicit surfaces with a pseudoinverse Newton step is not documented as a mesher component except implicitly in feature-preserving meshers (Bagley et al. 2016; possibly CGAL feature handling); verify in Bagley et al. before claiming novelty.

### Gaps
- Hartmann "Numerical implicitization" title not found; do not cite without verification.
- Molino et al. exact bibliographic data not verified.

## Q5. Tetrahedral (volume) meshers on lattices relevant to Metaxa (BCC, snapping, multi-material)

### Takeaway
Metaxa's BCC background + snapping + cutting templates are closely related to isosurface stuffing and lattice cleaving, which do not preserve sharp CSG features (stuffing) or handle multi-material interfaces from separate indicator functions (cleaving). Feature matching for stuffing exists only as a talk.

### Cited Findings
- Labelle, F., Shewchuk, J. R. "Isosurface stuffing: fast tetrahedral meshes with good dihedral angles." ACM TOG 26(3):57, 2007. DOI 10.1145/1276377.1276448 — [Crossref](https://api.crossref.org/works/10.1145/1276377.1276448).
- Doran, C., Chang, A., Bridson, R. "Isosurface stuffing improved: acute lattices and feature matching." SIGGRAPH 2013 Talks. A15 acute lattice instead of BCC; feature matching stage after stuffing followed by smoothing; does not guarantee every feature is captured; code "Quartet" — [SIGGRAPH history](https://history.siggraph.org/?p=139827), [UBC thesis](https://open.library.ubc.ca/collections/24/items/1.0052176). DOI not retrieved.
- Bronson, J., Levine, J. A., Whitaker, R. "Lattice Cleaving: A Multimaterial Tetrahedral Meshing Algorithm with Guarantees." IEEE TVCG 20(2):223-237, 2014. DOI 10.1109/TVCG.2013.115 — [Crossref](https://api.crossref.org/works/10.1109/TVCG.2013.115).

### Inferences
- Isosurface stuffing uses one field and rounds sharp features; Metaxa's per-leaf cutting yields them exactly. Lattice cleaving handles multiple materials (indicator functions) on a BCC lattice with snapping/warping — conceptually close to cutting by several leaves; cite and contrast (Metaxa: Boolean tree of leaves defining one domain, exact projection, curve/corner vertices).

### Gaps
- This topic is likely covered by another researcher; only verified bibliographic data is given here.

## BibTeX (all Crossref-verified unless noted)

```bibtex
@article{Ricci1973,
  author={Ricci, A.}, title={A constructive geometry for computer graphics},
  journal={The Computer Journal}, volume={16}, number={2}, pages={157--160}, year={1973},
  doi={10.1093/comjnl/16.2.157}}
@book{Rvachev1982,
  author={Rvachev, V. L.}, title={Theory of {R}-functions and Some Applications},
  publisher={Naukova Dumka}, address={Kiev}, year={1982}, note={In Russian}}
@article{Pasko1995FRep,
  author={Pasko, A. and Adzhiev, V. and Sourin, A. and Savchenko, V.},
  title={Function representation in geometric modeling: concepts, implementation and applications},
  journal={The Visual Computer}, volume={11}, number={8}, pages={429--446}, year={1995},
  doi={10.1007/BF02464333}}
@article{Cartwright2005HyperFun,
  author={Cartwright, R. and Adzhiev, V. and Pasko, A. A. and Goto, Y. and Kunii, T. L.},
  title={Web-Based Shape Modeling with {HyperFun}}, journal={IEEE Computer Graphics and Applications},
  volume={25}, number={2}, pages={60--69}, year={2005}, doi={10.1109/MCG.2005.49}}
@article{Shapiro2007,
  author={Shapiro, Vadim}, title={Semi-analytic geometry with {R}-functions},
  journal={Acta Numerica}, volume={16}, pages={239--303}, year={2007},
  doi={10.1017/S096249290631001X}}
@inproceedings{ShapiroTsukanov1999SMA,
  author={Shapiro, Vadim and Tsukanov, Igor},
  title={Implicit functions with guaranteed differential properties},
  booktitle={Proc. 5th ACM Symposium on Solid Modeling and Applications}, pages={258--269}, year={1999},
  doi={10.1145/304012.304038}}
@article{ShapiroTsukanov1999CAD,
  author={Shapiro, V. and Tsukanov, I}, title={Meshfree simulation of deforming domains},
  journal={Computer-Aided Design}, volume={31}, number={7}, pages={459--471}, year={1999},
  doi={10.1016/S0010-4485(99)00043-3}}
@article{Hollig2001WEB,
  author={H{\"o}llig, Klaus and Reif, Ulrich and Wipper, Joachim},
  title={Weighted Extended {B}-Spline Approximation of {D}irichlet Problems},
  journal={SIAM Journal on Numerical Analysis}, volume={39}, number={2}, pages={442--462}, year={2001},
  doi={10.1137/S0036142900373208}}
@book{Hollig2003Book,
  author={H{\"o}llig, Klaus}, title={Finite Element Methods with {B}-Splines},
  publisher={SIAM}, address={Philadelphia}, series={Frontiers in Applied Mathematics}, year={2003},
  doi={10.1137/1.9780898717532}}
@article{Wyvill1999BlobTree,
  author={Wyvill, Brian and Guy, Andrew and Galin, Eric},
  title={Extending the {CSG} Tree. Warping, Blending and Boolean Operations in an Implicit Surface Modeling System},
  journal={Computer Graphics Forum}, volume={18}, number={2}, pages={149--158}, year={1999},
  doi={10.1111/1467-8659.00365}}
@inproceedings{Kobbelt2001EMC,
  author={Kobbelt, Leif P. and Botsch, Mario and Schwanecke, Ulrich and Seidel, Hans-Peter},
  title={Feature sensitive surface extraction from volume data},
  booktitle={Proc. SIGGRAPH 2001}, pages={57--66}, year={2001}, doi={10.1145/383259.383265}}
@article{Ju2002DC,
  author={Ju, Tao and Losasso, Frank and Schaefer, Scott and Warren, Joe},
  title={Dual contouring of {H}ermite data}, journal={ACM Transactions on Graphics},
  volume={21}, number={3}, pages={339--346}, year={2002}, doi={10.1145/566654.566586}}
@article{Schaefer2007MDC,
  author={Schaefer, Scott and Ju, Tao and Warren, Joe}, title={Manifold Dual Contouring},
  journal={IEEE Transactions on Visualization and Computer Graphics}, volume={13}, number={3},
  pages={610--619}, year={2007}, doi={10.1109/TVCG.2007.1012}}
@inproceedings{OhtakeBelyaev2002,
  author={Ohtake, Yutaka and Belyaev, Alexander G.},
  title={Dual/Primal mesh optimization for polygonized implicit surfaces},
  booktitle={Proc. 7th ACM Symposium on Solid Modeling and Applications}, pages={171--178}, year={2002},
  doi={10.1145/566282.566308}}
@article{Ohtake2003,
  author={Ohtake, Yutaka and Belyaev, Alexander and Pasko, Alexander},
  title={Dynamic mesh optimization for polygonized implicit surfaces with sharp features},
  journal={The Visual Computer}, volume={19}, number={2-3}, pages={115--126}, year={2003},
  doi={10.1007/s00371-002-0181-z}}
@inproceedings{Ohtake2001SMI,
  author={Ohtake, Y. and Belyaev, A. and Pasko, A.},
  title={Dynamic meshes for accurate polygonization of implicit surfaces with sharp features},
  booktitle={Proc. International Conference on Shape Modeling and Applications (SMI 2001)},
  pages={74--81}, year={2001}, doi={10.1109/SMA.2001.923377}}
@inproceedings{Varadhan2003,
  author={Varadhan, G. and Krishnan, S. and Kim, Y. J. and Manocha, D.},
  title={Feature-sensitive subdivision and isosurface reconstruction},
  booktitle={Proc. IEEE Visualization 2003}, pages={99--106}, year={2003},
  doi={10.1109/VISUAL.2003.1250360}}
@article{CermakSkala2005,
  author={{\v{C}}erm{\'a}k, Martin and Skala, V{\'a}clav},
  title={Polygonization of implicit surfaces with sharp features by edge-spinning},
  journal={The Visual Computer}, volume={21}, number={4}, pages={252--264}, year={2005},
  doi={10.1007/s00371-005-0286-2}}
@article{Bloomenthal1988,
  author={Bloomenthal, Jules}, title={Polygonization of implicit surfaces},
  journal={Computer Aided Geometric Design}, volume={5}, number={4}, pages={341--355}, year={1988},
  doi={10.1016/0167-8396(88)90013-1}}
@incollection{Bloomenthal1994GG,
  author={Bloomenthal, Jules}, title={An implicit surface polygonizer},
  booktitle={Graphics Gems IV}, editor={Heckbert, Paul S.}, publisher={Academic Press},
  pages={324--349}, year={1994}, note={Pages not verified online}}
@inproceedings{BloomenthalFerguson1995,
  author={Bloomenthal, Jules and Ferguson, Keith},
  title={Polygonization of non-manifold implicit surfaces},
  booktitle={Proc. SIGGRAPH '95}, pages={309--316}, year={1995}, doi={10.1145/218380.218462}}
@article{PaskoPasko2004Trim,
  author={Pasko, Galina and Pasko, Alexander A.}, title={Trimming implicit surfaces},
  journal={The Visual Computer}, volume={20}, number={7}, pages={437--447}, year={2004},
  doi={10.1007/s00371-004-0250-6}}
@article{Bagley2016,
  author={Bagley, Brigham and Sastry, Shankar P. and Whitaker, Ross T.},
  title={A Marching-tetrahedra Algorithm for Feature-preserving Meshing of Piecewise-smooth Implicit Surfaces},
  journal={Procedia Engineering}, volume={163}, pages={162--174}, year={2016},
  note={25th International Meshing Roundtable}, doi={10.1016/j.proeng.2016.11.042}}
@article{Du2022Networks,
  author={Du, Xingyi and Zhou, Qingnan and Carr, Nathan and Ju, Tao},
  title={Robust computation of implicit surface networks for piecewise linear functions},
  journal={ACM Transactions on Graphics}, volume={41}, number={4}, articleno={41}, numpages={16},
  year={2022}, doi={10.1145/3528223.3530176}}
@article{Ju2024Adaptive,
  author={Ju, Yiwen and Du, Xingyi and Zhou, Qingnan and Carr, Nathan and Ju, Tao},
  title={Adaptive grid generation for discretizing implicit complexes},
  journal={ACM Transactions on Graphics}, volume={43}, number={4}, numpages={17}, year={2024},
  doi={10.1145/3658215}}
@article{Jamin2015CGALmesh,
  author={Jamin, Cl{\'e}ment and Alliez, Pierre and Yvinec, Mariette and Boissonnat, Jean-Daniel},
  title={{CGALmesh}: A Generic Framework for {D}elaunay Mesh Generation},
  journal={ACM Transactions on Mathematical Software}, volume={41}, number={4}, pages={1--24}, year={2015},
  doi={10.1145/2699463}}
@inproceedings{RineauYvinec2007,
  author={Rineau, Laurent and Yvinec, Mariette},
  title={Meshing 3{D} Domains Bounded by Piecewise Smooth Surfaces},
  booktitle={Proc. 16th International Meshing Roundtable}, pages={443--460}, year={2007},
  publisher={Springer}, doi={10.1007/978-3-540-75103-8_25}}
@article{Tilove1980,
  author={Tilove, Robert B.},
  title={Set Membership Classification: A Unified Approach to Geometric Intersection Problems},
  journal={IEEE Transactions on Computers}, volume={C-29}, number={10}, pages={874--883}, year={1980},
  doi={10.1109/TC.1980.1675470}}
@article{RossignacVoelcker1989,
  author={Rossignac, Jaroslaw R. and Voelcker, Herbert B.},
  title={Active zones in {CSG} for accelerating boundary evaluation, redundancy elimination, interference detection, and shading algorithms},
  journal={ACM Transactions on Graphics}, volume={8}, number={1}, pages={51--87}, year={1989},
  doi={10.1145/49155.51123}}
@incollection{CameronRossignac1989,
  author={Cameron, Stephen and Rossignac, Jarek},
  title={Relationship Between {S}-bounds and Active Zones in Constructive Solid Geometry},
  booktitle={Theory and Practice of Geometric Modeling}, publisher={Springer}, pages={369--382},
  year={1989}, doi={10.1007/978-3-642-61542-9_23}}
@article{Duff1992,
  author={Duff, Tom},
  title={Interval arithmetic and recursive subdivision for implicit functions and constructive solid geometry},
  journal={ACM SIGGRAPH Computer Graphics}, volume={26}, number={2}, pages={131--138}, year={1992},
  doi={10.1145/142920.134027}}
@article{Snyder1992,
  author={Snyder, John M.}, title={Interval analysis for computer graphics},
  journal={ACM SIGGRAPH Computer Graphics}, volume={26}, number={2}, pages={121--130}, year={1992},
  doi={10.1145/142920.134024}}
@article{Keeter2020MPR,
  author={Keeter, Matthew J.},
  title={Massively parallel rendering of complex closed-form implicit surfaces},
  journal={ACM Transactions on Graphics}, volume={39}, number={4}, articleno={141}, numpages={10},
  year={2020}, doi={10.1145/3386569.3392429}}
@article{BenIsrael1966,
  author={Ben-Israel, Adi},
  title={A {N}ewton-{R}aphson method for the solution of systems of equations},
  journal={Journal of Mathematical Analysis and Applications}, volume={15}, number={2},
  pages={243--252}, year={1966}, doi={10.1016/0022-247X(66)90115-6}}
@article{Hartmann1999,
  author={Hartmann, Erich},
  title={On the curvature of curves and surfaces defined by normalforms},
  journal={Computer Aided Geometric Design}, volume={16}, number={5}, pages={355--376}, year={1999},
  doi={10.1016/S0167-8396(99)00003-5}}
@article{Bajaj1988,
  author={Bajaj, C. L. and Hoffmann, C. M. and Lynch, R. E. and Hopcroft, J. E. H.},
  title={Tracing surface intersections}, journal={Computer Aided Geometric Design},
  volume={5}, number={4}, pages={285--307}, year={1988}, doi={10.1016/0167-8396(88)90010-6}}
@article{PerssonStrang2004,
  author={Persson, Per-Olof and Strang, Gilbert}, title={A Simple Mesh Generator in {MATLAB}},
  journal={SIAM Review}, volume={46}, number={2}, pages={329--345}, year={2004},
  doi={10.1137/S0036144503429121}}
@article{LabelleShewchuk2007,
  author={Labelle, Fran{\c{c}}ois and Shewchuk, Jonathan Richard},
  title={Isosurface stuffing: fast tetrahedral meshes with good dihedral angles},
  journal={ACM Transactions on Graphics}, volume={26}, number={3}, pages={57}, year={2007},
  doi={10.1145/1276377.1276448}}
@inproceedings{Doran2013,
  author={Doran, Crawford and Chang, Athena and Bridson, Robert},
  title={Isosurface stuffing improved: acute lattices and feature matching},
  booktitle={ACM SIGGRAPH 2013 Talks}, year={2013}, note={DOI not verified}}
@article{Bronson2014Cleaving,
  author={Bronson, Jonathan and Levine, Joshua A. and Whitaker, Ross},
  title={Lattice Cleaving: A Multimaterial Tetrahedral Meshing Algorithm with Guarantees},
  journal={IEEE Transactions on Visualization and Computer Graphics}, volume={20}, number={2},
  pages={223--237}, year={2014}, doi={10.1109/TVCG.2013.115}}
@article{LiuXia2026,
  author={Liu, Zhen and Xia, Liang},
  title={Feature-preserving mesh generation and simulation for implicitly represented lattice structures},
  journal={Advances in Engineering Software}, volume={212}, pages={104065}, year={2026},
  doi={10.1016/j.advengsoft.2025.104065}, note={Content not read}}
```
