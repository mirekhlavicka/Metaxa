# Prior art: lattice-based and cut/stuffing-based tetrahedral meshing of implicit domains

Scope: originality check for Metaxa (BCC lattice; Boolean and/or tree of inequality leaves f_i < 0 / > 0; three-valued classification with leaf-relevance masks and pruning; per-leaf cutting of only the "relevant" tets, regula falsi edge roots, snapping at 0.35 edge length, tet/pyramid/prism templates with smallest-id diagonals, bisection of passive neighbours; per-vertex surface-id flags (1 = face, 2 = curve, 3+ = corner); later smoothing/flips/collapses with min-norm Newton projection onto 1-3 zero sets).

Verification legend: **[verified]** = bibliographic data confirmed by a web source found in this session; **[memory]** = standard reference I am confident in but did not re-verify in this session (check DOI/pages before submission).

## Q1. Classic isosurface extraction: marching cubes / marching tetrahedra

### Takeaway
Marching cubes and marching tetrahedra produce triangle surfaces of a single scalar field (no volume mesh, no sharp features, no Boolean structure); Metaxa's edge-root + per-cell template idea descends from them, but they are background, not competitors.

### Cited Findings
- Doi, A. and Koide, A., "An efficient method of triangulating equi-valued surfaces by using tetrahedral cells", IEICE Transactions on Information and Systems, vol. E74-D, no. 1, pp. 214-224, Jan. 1991 **[verified]**; generally credited as the origin of marching tetrahedra; the IEICE page gives no DOI field, the URL key is 10.1587/e74-d_1_214 — [IEICE](https://global.ieice.org/en_transactions/information/10.1587/e74-d_1_214/_p)
- Koide and Doi had an earlier 1987 IBM Japan technical report on the tetrahedral approach (cited in a US patent) — [US 5537520](https://image-ppubs.uspto.gov/dirsearch-public/print/downloadPdf/5537520)
- Lorensen, W. E. and Cline, H. E., "Marching cubes: A high resolution 3D surface construction algorithm", Computer Graphics (Proc. SIGGRAPH '87), 21(4):163-169, 1987, DOI 10.1145/37402.37422 **[memory]**
- Bloomenthal, J., "Polygonization of implicit surfaces", Computer Aided Geometric Design 5(4):341-355, 1988, DOI 10.1016/0167-8396(88)90013-1 **[memory]** (tetrahedral decomposition of cubes for implicit surfaces).

```bibtex
@article{DoiKoide1991,
  author  = {Doi, Akio and Koide, Akio},
  title   = {An Efficient Method of Triangulating Equi-Valued Surfaces by Using Tetrahedral Cells},
  journal = {IEICE Transactions on Information and Systems},
  volume  = {E74-D},
  number  = {1},
  pages   = {214--224},
  year    = {1991}
}
@inproceedings{LorensenCline1987,   % [memory] -- verify
  author    = {Lorensen, William E. and Cline, Harvey E.},
  title     = {Marching Cubes: A High Resolution {3D} Surface Construction Algorithm},
  booktitle = {Computer Graphics (Proceedings of SIGGRAPH 87)},
  volume    = {21}, number = {4}, pages = {163--169}, year = {1987},
  doi       = {10.1145/37402.37422}
}
@article{Bloomenthal1988,           % [memory] -- verify
  author  = {Bloomenthal, Jules},
  title   = {Polygonization of Implicit Surfaces},
  journal = {Computer Aided Geometric Design},
  volume  = {5}, number = {4}, pages = {341--355}, year = {1988},
  doi     = {10.1016/0167-8396(88)90013-1}
}
```

### Inferences
- Metaxa's per-edge root finding and lookup of cut patterns per tetrahedron is in the marching-tetrahedra tradition; the difference is that Metaxa keeps the volume pieces (tet/pyramid/prism split into tets) and is conforming across cells via the smallest-id diagonal rule.

### Gaps
- Did not re-verify Lorensen-Cline and Bloomenthal bibliographic data online in this session.

## Q2. Isosurface stuffing (Labelle & Shewchuk 2007) and its relation to Metaxa's BCC lattice and snapping

### Takeaway
Isosurface stuffing is the closest single-surface ancestor: BCC lattice, cut points on lattice edges, "warping" (snapping) of a lattice vertex onto a violating cut point if it is within alpha*edge length, then stencils; it proves dihedral bounds 10.7°-164.8°, but handles one smooth isosurface only and explicitly does not treat sharp features.

### Cited Findings
- Bibliographic: Labelle, F. and Shewchuk, J. R., "Isosurface stuffing: fast tetrahedral meshes with good dihedral angles", ACM Transactions on Graphics 26(3) (Proc. SIGGRAPH 2007), Article 57, 2007 — [dblp](https://dblp.uni-trier.de/rec/journals/tog/LabelleS07.html), [SIGGRAPH history](https://history.siggraph.org/?p=115366). DOI 10.1145/1276377.1276448 **[memory — verify]**.
- Dihedral angles bounded between 10.7° and 164.8°, or with a change in parameters between 8.9° and 158.8°; "numerically robust and easy to implement because it generates tetrahedra from a small set of precomputed stencils" — [Labelle PhD thesis, UC Berkeley EECS-2007-104](https://www2.eecs.berkeley.edu/Pubs/TechRpts/2007/EECS-2007-104.pdf)
- Bounds are obtained by computer-assisted proofs (recursive bisection of the configuration space with interval arithmetic) — [SIGGRAPH history / thesis summary](https://history.siggraph.org/?p=115366), [thesis](https://www2.eecs.berkeley.edu/Pubs/TechRpts/2007/EECS-2007-104.pdf)
- Warping rule (thesis, Ch. 3): compute a cut point where each lattice edge crosses the zero surface; for each lattice point q check the cut points on the 14 lattice edges adjoining q; "If one of these cut points c is too close to q, we say that c violates q. If any cut point violates q, warp the grid by moving q to a cut point that violates q … The effect is to snap q onto the zero-surface. Change q's value to zero." — [thesis](https://www2.eecs.berkeley.edu/Pubs/TechRpts/2007/EECS-2007-104.pdf)
- "Too close" uses two fractions of edge length, alpha_long (for the long BCC edges) and alpha_short (short edges). Table in the thesis: alpha_long = 0.24999, alpha_short = 0.41189 optimises the minimum dihedral angle (safe) and gives the 10.7843° / 164.7373° bounds; other rows: 0.24999/0.40173 (max dihedral), 0.24999/0.42978 ("with ordered warping"), 0.21509/0.35900 and 0.22383/0.39700 (double-sided variants) — [thesis](https://www2.eecs.berkeley.edu/Pubs/TechRpts/2007/EECS-2007-104.pdf)
- On sharp features, the thesis says: "It is theoretically possible to represent sharp features with an implicit representation, but if the mesher is unaware of this, corners and edges of the domain could be rounded off … If there are important sharp features then it is better to represent them explicitly." — [thesis](https://www2.eecs.berkeley.edu/Pubs/TechRpts/2007/EECS-2007-104.pdf)
- Later work characterises stuffing as fast with good-quality tets but applicable only to smooth geometry — [search summary of Doran et al. / UBC thesis record](https://open.library.ubc.ca/collections/24/items/1.0052176)

```bibtex
@article{LabelleShewchuk2007,
  author  = {Labelle, Fran{\c{c}}ois and Shewchuk, Jonathan Richard},
  title   = {Isosurface Stuffing: Fast Tetrahedral Meshes with Good Dihedral Angles},
  journal = {ACM Transactions on Graphics},
  volume  = {26}, number = {3}, pages = {57:1--57:10}, year = {2007},
  note    = {Proceedings of SIGGRAPH 2007},
  doi     = {10.1145/1276377.1276448}   % DOI from memory -- verify
}
@phdthesis{Labelle2007thesis,
  author = {Labelle, Fran{\c{c}}ois},
  title  = {Tetrahedral Mesh Generation with Good Dihedral Angles Using Point Lattices},
  school = {EECS Department, University of California, Berkeley},
  year   = {2007},
  number = {UCB/EECS-2007-104}
}
```

### Inferences
- Metaxa's BCC lattice + "snap a lattice vertex onto the surface when the root is within a fraction of the edge length" is essentially stuffing's warping step. Differences: Metaxa uses one fraction (0.35) for all edges instead of the proven alpha_long/alpha_short pair; it adds conditions (flag subset, volume > 0.1x, no earlier leaf changes sign) because several leaves are processed in sequence; it cuts with generic tet/pyramid/prism templates instead of stuffing's proven stencils; and quality is reached empirically (smoothing/flips) rather than by proof. The paper should present the snapping as adapted from stuffing and not claim it as new.
- Metaxa's test floors (no dihedral < 10°, > 165°) almost coincide with stuffing's proven bounds (10.7°/164.8°); worth noting in the paper that Metaxa's numbers are measured, not guaranteed.
- Labelle's own remark that sharp features should be "represented explicitly" is exactly what Metaxa does: each leaf is an explicit surface and intersections become explicit curves/corners. Good motivation quote.

### Gaps
- DOI and page numbers of the TOG paper not confirmed online in this session (dblp record exists; DOI from memory).
- Did not confirm the alpha values for the graded (octree) variant (8.9°/158.8°).

## Q3. Isosurface stuffing improved (Doran, Chang, Bridson 2013) and Quartet

### Takeaway
Replaces BCC by the acute A15 lattice and adds a post-stuffing feature-matching stage that warps mesh vertices onto sharp corners/creases supplied (or detected) as explicit points/edges from a triangle mesh; it does not use multiple implicit functions or a Boolean tree.

### Cited Findings
- Doran, C., Chang, A., Bridson, R., "Isosurface stuffing improved: acute lattices and feature matching", ACM SIGGRAPH 2013 Talks (a talk/abstract, not a full paper) — [SIGGRAPH history](https://history.siggraph.org/?p=139827), [researchr](https://researchr.org/publication/DoranCB13). DOI 10.1145/2504459.2504507, Article 38 **[memory — verify]**.
- Replaces BCC by the acute A15 lattice; A15 gives better quality for uniform meshes, BCC still better for adaptive meshes; sharp corners and creases handled by snapping nearby mesh vertices onto feature lines and points — [UBC thesis record (Doran, search summary)](https://open.library.ubc.ca/collections/24/items/1.0052176) (page itself blocked automated access; content from search snippet).
- Quartet (open source): input is a watertight OBJ triangle mesh, converted to a signed distance grid (`make_signed_distance`); "isosurface stuffing algorithm in combination with the A15 acute tetrahedral tile"; optional feature file `-f` that "contains lists of points and edges indicating sharp corners and ridges in the input", or auto-detection by angle threshold `-a`; the mesh "can be warped to match sharp features"; `match_features.h/cpp` "restore desired sharp features onto a tetrahedral mesh"; `-o` quality optimisation that uses the sdf and features — [Quartet GitHub](https://github.com/crawforddoran/quartet)

```bibtex
@inproceedings{DoranChangBridson2013,
  author    = {Doran, Crawford and Chang, Athena and Bridson, Robert},
  title     = {Isosurface Stuffing Improved: Acute Lattices and Feature Matching},
  booktitle = {ACM SIGGRAPH 2013 Talks},
  articleno = {38}, year = {2013},
  doi       = {10.1145/2504459.2504507}   % article no. and DOI from memory -- verify
}
```

### Inferences
- Sharp features in Doran/Quartet come from an explicit polyline/point input (or angle-based detection on the input triangle mesh) and are matched after stuffing; in Metaxa they arise automatically as intersections of leaf zero-sets and are resolved during cutting, with vertices labelled by the leaves they lie on. Quartet's later optimisation sees one sdf, not individual leaf functions.

### Gaps
- No full text read; snapping details of feature matching are from secondary descriptions only. No quality bounds for the feature-matched mesh found.

## Q4. Molino, Bridson, Teran, Fedkiw (IMR 2003): crystalline BCC + red-green

### Takeaway
BCC lattice, red-green refinement driven by a signed distance function, then boundary vertices compressed onto the level set by physics-based/optimisation steps; explicitly does not consider sharp features; single level set.

### Cited Findings
- Molino, N., Bridson, R., Teran, J., Fedkiw, R., "A crystalline, red green strategy for meshing highly deformable objects with tetrahedra", Proc. 12th International Meshing Roundtable (Santa Fe, NM, Sept. 2003), pp. 103-114 — [dblp IMR 2003](https://dblp.uni-trier.de/db/conf/imr/imr2003.html), [PDF](https://www.math.ucdavis.edu/~jteran/papers/MBTF03.pdf)
- Uses a BCC lattice "because it is highly structured and produces similar … tetrahedra under regular refinement"; signed distance function guides red-green subdivision; "we do not consider boundary feature preservation" since deformable bodies tend to lack sharp edges/corners — [search summary of the PDF](https://www.math.ucdavis.edu/~jteran/papers/MBTF03.pdf), [sciweavers](https://www.sciweavers.org/node/147736)
- Related SIGGRAPH 2003 paper: Bridson/Teran/Molino/Fedkiw, "Tetrahedral Mesh Generation for Deformable Bodies" — [Stanford page](https://graphics.stanford.edu/papers/meshing-sig03/) (not further verified).

```bibtex
@inproceedings{Molino2003,
  author    = {Molino, Neil and Bridson, Robert and Teran, Joseph and Fedkiw, Ronald},
  title     = {A Crystalline, Red Green Strategy for Meshing Highly Deformable Objects with Tetrahedra},
  booktitle = {Proceedings of the 12th International Meshing Roundtable},
  pages     = {103--114},
  year      = {2003},
  address   = {Santa Fe, NM}
}
```

### Inferences
- Shares the BCC lattice with Metaxa but conforms by moving vertices (compression) rather than cutting; no multi-surface or sharp-feature handling.

### Gaps
- Details of the compression step not re-read.

## Q5. Lattice cleaving (Bronson, Levine, Whitaker 2012/2014) and Cleaver

### Takeaway
Multimaterial analogue of stuffing: BCC lattice, one indicator function per material (material at a point = the max), interfaces cut on edges/faces/tets, violating vertices warped; proven dihedral bounds and fidelity. It produces sharp junction curves/points between materials, but materials are a partition by max of indicators, not a Boolean tree of inequalities.

### Cited Findings
- Journal version: Bronson, J., Levine, J. A., Whitaker, R., "Lattice cleaving: a multimaterial tetrahedral meshing algorithm with guarantees", IEEE Transactions on Visualization and Computer Graphics 20(2):223-237, Feb. 2014 — [U. Arizona experts](https://experts.arizona.edu/en/publications/lattice-cleaving-a-multimaterial-tetrahedral-meshing-algorithm-wi/), [Utah collections](https://collections.lib.utah.edu/ark:/87278/s68w6p83). DOI 10.1109/TVCG.2013.115 **[memory — verify]**.
- Conference version: "Lattice cleaving: conforming tetrahedral meshes of multimaterial domains with bounded quality", Proc. 21st International Meshing Roundtable (Springer, 2013), pp. 191-209, DOI 10.1007/978-3-642-33573-0_12 (DOI from an aggregator) — [OUCI](https://ouci.dntb.gov.ua/works/4Yg2V289)
- Handles an arbitrary number of materials; output tets have upper and lower bounds on dihedral angles and guaranteed geometric fidelity; regular background lattice of user-chosen resolution is "subdivided or cleaved to conform to material boundaries" — [search summary of abstract](https://experts.arizona.edu/en/publications/lattice-cleaving-a-multimaterial-tetrahedral-meshing-algorithm-wi/)
- Implemented in the Cleaver library/application (SCI Institute, Utah) — [Cleaver](https://sci.utah.edu/software/cleaver.html)

```bibtex
@article{Bronson2014,
  author  = {Bronson, Jonathan and Levine, Joshua A. and Whitaker, Ross},
  title   = {Lattice Cleaving: A Multimaterial Tetrahedral Meshing Algorithm with Guarantees},
  journal = {IEEE Transactions on Visualization and Computer Graphics},
  volume  = {20}, number = {2}, pages = {223--237}, year = {2014},
  doi     = {10.1109/TVCG.2013.115}   % DOI from memory -- verify
}
@inproceedings{Bronson2012,
  author    = {Bronson, Jonathan and Levine, Joshua A. and Whitaker, Ross},
  title     = {Lattice Cleaving: Conforming Tetrahedral Meshes of Multimaterial Domains with Bounded Quality},
  booktitle = {Proceedings of the 21st International Meshing Roundtable},
  publisher = {Springer},
  pages     = {191--209}, year = {2013},
  doi       = {10.1007/978-3-642-33573-0_12}
}
```

### Inferences
- Closest to Metaxa in producing junction curves and points from several functions on a BCC lattice. Differences: cleaving uses max-of-indicators (a partition into materials), cuts all interfaces at once in a cell, and its guarantees hold where features are resolved by the lattice; Metaxa uses a Boolean and/or tree of inequalities, cuts leaf by leaf only where the leaf is relevant (three-valued classification), and keeps per-vertex leaf labels for later exact projection. A CSG domain could be expressed as materials only by building indicator functions per region, which is not how cleaving is posed.
- Whether Cleaver projects vertices back to exact interfaces during later optimisation: not established (Cleaver works on sampled indicator fields, so exact analytic projection is unlikely — inference, not verified).

### Gaps
- Could not open the full text (Utah PDF 404, PMC blocked). Numeric dihedral bounds of lattice cleaving and the exact handling of triple/quadruple junctions are not confirmed in these notes — must be checked before citing numbers.

## Q6. Bagley, Sastry, Whitaker (IMR 2016): marching tetrahedra for piecewise-smooth implicit surfaces — CLOSEST PRIOR ART

### Takeaway
Very close to Metaxa's core idea: BCC background lattice, one surface per pass, re-tetrahedralise affected cells for the next surface, stuffing-style warping, preserving the sharp intersection curves; scales roughly linearly with the number of surfaces. Metaxa must cite and distinguish from it.

### Cited Findings
- Bagley, B., Sastry, S. P., Whitaker, R. T., "A Marching-tetrahedra Algorithm for Feature-preserving Meshing of Piecewise-smooth Implicit Surfaces", Procedia Engineering 163:162-174, 2016 (25th International Meshing Roundtable), DOI 10.1016/j.proeng.2016.11.042, open access — [ScienceDirect](https://www.sciencedirect.com/science/article/pii/S1877705816333471), [Semantic Scholar API](https://api.semanticscholar.org/graph/v1/paper/DOI:10.1016/j.proeng.2016.11.042?fields=title,authors,abstract,venue,year,openAccessPdf)
- Abstract (paraphrase from Semantic Scholar): tessellation methods such as marching cubes often fail to reproduce smooth surface-surface intersection curves where surfaces meet at sharp angles; the proposed marching-tetrahedra approach discretises one surface per pass and re-tetrahedralises the affected cells for the next surface; preserves sharp features and scales almost linearly with the number of surfaces; like isosurface stuffing it warps the initial tessellated domain to produce high-quality surface meshes — [Semantic Scholar](https://api.semanticscholar.org/graph/v1/paper/DOI:10.1016/j.proeng.2016.11.042?fields=title,authors,abstract,venue,year,openAccessPdf)
- Starts from a BCC background lattice (Delaunay-tetrahedralised) with a warping step following stuffing (search summary); the authors also state sharp features can be preserved "at the cost of mesh quality" and list CSG among applications (search summary) — [ResearchGate record](https://www.researchgate.net/publication/310779360_A_Marching-tetrahedra_Algorithm_for_Feature-preserving_Meshing_of_Piecewise-smooth_Implicit_Surfaces)
- A later geology method ("Multi-labeled Regularized Marching Tetrahedra Method for Implicit Geological Modeling", Mathematical Geosciences 2023) builds on it for multiple interfaces — [Springer](https://link.springer.com/article/10.1007/s11004-023-10075-9) (not further verified)

```bibtex
@article{Bagley2016,
  author  = {Bagley, Brigham and Sastry, Shankar P. and Whitaker, Ross T.},
  title   = {A Marching-tetrahedra Algorithm for Feature-preserving Meshing of Piecewise-smooth Implicit Surfaces},
  journal = {Procedia Engineering},
  volume  = {163}, pages = {162--174}, year = {2016},
  note    = {25th International Meshing Roundtable},
  doi     = {10.1016/j.proeng.2016.11.042}
}
```

### Inferences
- "One surface per pass + re-tetrahedralise + stuffing warping + BCC" is the same skeleton as Metaxa's per-leaf loop. Metaxa's distinguishing points (to be checked against the full text): (a) the domain is a Boolean and/or tree of inequalities with three-valued classification and leaf-relevance masks, so a leaf is cut only where it matters (no cutting inside the overlap of a union) and irrelevant regions are pruned before cutting; (b) conforming batch templates with smallest-id diagonals plus bisection of passive neighbours; (c) snapping constraints across leaves (flag subset, no sign change of earlier leaves); (d) per-vertex leaf labels driving later smoothing/flips/edge-collapse with exact min-norm Newton projection onto 1-3 zero sets; (e) single-threaded WebAssembly speed focus.
- The user should read the full open-access paper before claiming novelty of per-surface sequential cutting; it is likely not novel by itself.

### Gaps
- Full text not read (ScienceDirect/ResearchGate block automated fetches). Unknown from these notes: how Bagley et al. define the domain (pure arrangement vs. CSG/Boolean selection), whether they produce a volume mesh of a selected region, how vertices are labelled, whether they optimise afterwards with projection, and what dihedral angles they report. Open access via DOI — read manually.

## Q7. Delaunay refinement and other meshers for multi-function implicit domains (CGAL, DistMesh)

### Takeaway
CGAL Mesh_3 accepts several implicit functions (sign-vector labelling) and protects 1D features with protecting balls, but feature polylines for implicit domains must be supplied by the user; DistMesh handles Boolean combinations via min/max of distance functions and projects to the boundary, but rounds intersections unless corners are given as fixed points.

### Cited Findings
- CGAL Mesh_3: `Labeled_mesh_domain_3` with `Implicit_multi_domain_to_labeling_function_wrapper` turns a vector of implicit functions into a labelling function; subdomains either derived automatically or given as sign strings such as "+-" per function — [CGAL Mesh_3 manual](https://doc.cgal.org/latest/Mesh_3/index.html)
- 1D features are protected by protecting balls (weighted Delaunay); `Mesh_domain_with_polyline_features_3` lets users add 0- and 1-dimensional features; for implicit domains the examples add polylines manually (`add_features()`), automatic detection exists for polyhedral and image domains — [CGAL Mesh_3 manual](https://doc.cgal.org/latest/Mesh_3/index.html)
- Surface patches are approximated by restricted Delaunay facets; criteria facet_angle (termination guaranteed up to 30° for smooth surfaces), facet_distance, cell radius-edge ratio (bound 2) — [CGAL Mesh_3 manual](https://doc.cgal.org/latest/Mesh_3/index.html)
- Persson, P.-O. and Strang, G., "A simple mesh generator in MATLAB", SIAM Review 46(2):329-345, 2004; geometry as a signed distance function negative inside; `dunion`, `ddiff` (and `dintersect`) combine regions — [DistMesh](https://persson.berkeley.edu/distmesh), [paper PDF](https://persson.berkeley.edu/pub/persson04mesh.pdf), [Burkardt listing](https://people.sc.fsu.edu/~jburkardt/m_src/distmesh/distmesh.html)
- Reference CGALmesh: Jamin, C., Alliez, P., Yvinec, M., Boissonnat, J.-D., "CGALmesh: a generic framework for Delaunay mesh generation", ACM Transactions on Mathematical Software 41(4), Article 23, 2015, DOI 10.1145/2699463 **[memory — verify]**. Protecting balls: Cheng, S.-W., Dey, T. K., Levine, J. A., "A practical Delaunay meshing algorithm for a large class of domains", Proc. 16th IMR, 2007, pp. 477-494 **[memory — verify]** (the CGAL page cites keys cgal:cdl-pdma-07 and cgal:cdr-drpsc-07).

```bibtex
@article{PerssonStrang2004,
  author  = {Persson, Per-Olof and Strang, Gilbert},
  title   = {A Simple Mesh Generator in {MATLAB}},
  journal = {SIAM Review},
  volume  = {46}, number = {2}, pages = {329--345}, year = {2004},
  doi     = {10.1137/S0036144503429121}   % DOI from memory -- verify
}
@article{Jamin2015CGALmesh,             % [memory] -- verify
  author  = {Jamin, Cl{\'e}ment and Alliez, Pierre and Yvinec, Mariette and Boissonnat, Jean-Daniel},
  title   = {{CGALmesh}: A Generic Framework for Delaunay Mesh Generation},
  journal = {ACM Transactions on Mathematical Software},
  volume  = {41}, number = {4}, articleno = {23}, year = {2015},
  doi     = {10.1145/2699463}
}
@inproceedings{ChengDeyLevine2007,      % [memory] -- verify
  author    = {Cheng, Siu-Wing and Dey, Tamal K. and Levine, Joshua A.},
  title     = {A Practical {D}elaunay Meshing Algorithm for a Large Class of Domains},
  booktitle = {Proceedings of the 16th International Meshing Roundtable},
  pages     = {477--494}, year = {2007}
}
```

### Inferences
- CGAL is the strongest "general" competitor for multi-function implicit domains: it labels subdomains by sign vectors (similar in spirit to Metaxa's leaf flags) but needs user-provided feature polylines to keep intersection curves sharp; Metaxa obtains curves and corners automatically from the leaf intersections and keeps vertices on them by Newton projection.
- DistMesh's min/max combination of distance functions is a Boolean tree too, but it is collapsed into one function, so intersection edges are not explicit (same issue Metaxa notes for `abs`/`min`/`max` inside one leaf).

### Gaps
- CGAL reference list not read (only keys); Jamin et al. and Cheng-Dey-Levine data from memory.

## Q8. Triangle-soup meshers with Booleans: TetWild / fTetWild

### Takeaway
TetWild and fTetWild take triangle soups (not implicit functions), envelope-based approximate surface conformity, and support approximate Booleans of input meshes; they do not use implicit leaf functions or project onto exact analytic surfaces.

### Cited Findings
- Hu, Y., Zhou, Q., Gao, X., Jacobson, A., Zorin, D., Panozzo, D., "Tetrahedral meshing in the wild", ACM TOG 37(4), Article 60, 2018, DOI 10.1145/3197517.3201353 — [search summary](https://arxiv.org/abs/1908.03581v2)
- Hu, Y., Schneider, T., Wang, B., Zorin, D., Panozzo, D., "Fast tetrahedral meshing in the wild", ACM TOG 39(4), Article 117, 2020, DOI 10.1145/3386569.3392385, arXiv 1908.03581; keeps TetWild's robustness to imperfect input and ability to compute approximate Booleans; output not guaranteed valid after floating-point conversion — [arXiv](https://arxiv.org/abs/1908.03581), [SIGGRAPH history](https://history.siggraph.org/?p=104360)

```bibtex
@article{Hu2018TetWild,
  author  = {Hu, Yixin and Zhou, Qingnan and Gao, Xifeng and Jacobson, Alec and Zorin, Denis and Panozzo, Daniele},
  title   = {Tetrahedral Meshing in the Wild},
  journal = {ACM Transactions on Graphics},
  volume  = {37}, number = {4}, articleno = {60}, year = {2018},
  doi     = {10.1145/3197517.3201353}
}
@article{Hu2020fTetWild,
  author  = {Hu, Yixin and Schneider, Teseo and Wang, Bolun and Zorin, Denis and Panozzo, Daniele},
  title   = {Fast Tetrahedral Meshing in the Wild},
  journal = {ACM Transactions on Graphics},
  volume  = {39}, number = {4}, articleno = {117}, year = {2020},
  doi     = {10.1145/3386569.3392385}
}
```

### Inferences
- To use (f)TetWild for an implicit CSG domain, each leaf must first be triangulated (e.g. marching cubes) and the Boolean applied to meshes; sharp curves then depend on the input triangulations, and the analytic functions are lost after input.

### Gaps
- Did not read the CSG section in detail.

## Q9. Recent (2015-2026) multi-implicit / CSG discretisation and other items

### Takeaway
Tao Ju's group computes exact combinatorial arrangements, CSG and material interfaces of many implicit functions on tetrahedral grids, with grids adapted to intersection curves; these are surface/arrangement extraction (piecewise-linear interpolation), not quality volume meshing with exact projection. No work found that keeps the Boolean tree and individual leaf functions through mesh optimisation.

### Cited Findings
- Du, X., Zhou, Q., Carr, N., Ju, T., "Robust computation of implicit surface networks for piecewise linear functions", ACM TOG 41(4), Article 41, 2022, DOI 10.1145/3528223.3530176; exact partition of a tetrahedron by level sets of barycentric-interpolated linear functions; correct combinatorial structure for any number of functions; code computes implicit arrangements on a given tet grid — [Adobe Research](https://research.adobe.com/publication/robust-computation-of-implicit-surface-networks-for-piecewise-linear-functions), [GitHub](https://github.com/duxingyi-charles/Robust-Implicit-Surface-Networks)
- Ju, Y., Du, X., Zhou, Q., Carr, N., Ju, T., "Adaptive grid generation for discretizing implicit complexes", ACM TOG 43(4), Article 82, 2024, DOI 10.1145/3658215; simplicial (tri/tet) grids adapted to implicit surfaces and their lower-dimensional intersections; covers arrangements, CSG shapes, material interfaces and curve networks — [Adobe Research](https://research.adobe.com/publication/adaptive-grid-generation-for-discretizing-implicit-complexes), [ACM](https://dl.acm.org/doi/10.1145/3658215), [arXiv 2409.06710](https://arxiv.org/html/2409.06710v1)
- Labelle's thesis notes sharp features are lost when only one implicit function is used — see Q2.

```bibtex
@article{Du2022ImplicitNetworks,
  author  = {Du, Xingyi and Zhou, Qingnan and Carr, Nathan and Ju, Tao},
  title   = {Robust Computation of Implicit Surface Networks for Piecewise Linear Functions},
  journal = {ACM Transactions on Graphics},
  volume  = {41}, number = {4}, articleno = {41}, year = {2022},
  doi     = {10.1145/3528223.3530176}
}
@article{Ju2024AdaptiveGrid,
  author  = {Ju, Yiwen and Du, Xingyi and Zhou, Qingnan and Carr, Nathan and Ju, Tao},
  title   = {Adaptive Grid Generation for Discretizing Implicit Complexes},
  journal = {ACM Transactions on Graphics},
  volume  = {43}, number = {4}, articleno = {82}, year = {2024},
  doi     = {10.1145/3658215}
}
```

### Inferences
- Ju et al. 2024 is the most relevant recent work: it treats CSG of implicit functions and adapts a tetrahedral grid to intersection curves — related to Metaxa's planned curvature/nonlinearity-driven refinement. But its output is a PL discretisation of the implicit complex on the grid, not an FEM-quality volume mesh with vertices projected onto exact surfaces/curves; Metaxa's contribution sits in combining Boolean-tree relevance with stuffing-like cutting and leaf-aware optimisation.
- Other names suggested in the brief (Marching-Primitives, Reach for the Arcs, Deep Marching Tetrahedra) are surface reconstruction / learning methods producing surfaces, not FEM tet meshes of implicit CSG; I did not research them further and recommend not citing them unless the related-work section covers surface extraction.

### Gaps
- Not checked: dual contouring (Ju et al. 2002), extended marching cubes (Kobbelt et al. 2001), FRep / R-functions (Pasko et al. 1995; Shapiro), Raman & Wenger extended MC lookup (EuroVis 2008), octree methods with angle guarantees (Liang & Zhang), Netgen CSG. These are plausible related-work items but were not verified in this session.
- Did not find any method that retains the Boolean tree and individual leaf functions during later smoothing/flips (search for this was not exhaustive); this appears to be a candidate novelty of Metaxa, pending reading Bagley et al. 2016 and Ju et al. 2024 in full.
