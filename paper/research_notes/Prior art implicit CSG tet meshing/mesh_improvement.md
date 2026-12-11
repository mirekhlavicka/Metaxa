# Prior art: tetrahedral mesh improvement (smoothing, flips, edge collapse, quality measures) with boundary vertices on curved / implicit surfaces and feature curves

Verification legend used below:
- **[V]** = bibliographic data confirmed in this session from a primary or indexing source (link given).
- **[M]** = from memory / standard citation, NOT re-checked this session; verify volume/pages/DOI before final use.
- Budget limit: about 15 tool calls, so several classic entries are [M].

## Q1. Topological improvement: flips, edge removal, multi-face removal, aggressive improvement

### Takeaway
Edge removal with a dynamic-programming choice of the ring triangulation, 2-3 / 3-2 flips, combined with smoothing and a "accept only if the worst quality of the replaced cavity rises" rule are all standard (Joe 1995; Freitag & Ollivier-Gooch 1997; Shewchuk 2002; Klingner & Shewchuk 2007). Metaxa must cite them; none of this is new by itself.

### Cited Findings
- Klingner & Shewchuk, "Aggressive Tetrahedral Mesh Improvement", Proc. 16th International Meshing Roundtable, Seattle, pp. 3-23, October 2007 [V] — [Shewchuk publications page](https://people.eecs.berkeley.edu/~jrs/jrspapers.html); [researchr](https://researchr.org/publication/KlingnerS07). Combines optimisation-based smoothing, edge removal, multi-face removal, vertex insertion; implemented in the Stellar program — [Stellar](https://people.eecs.berkeley.edu/~jrs/stellar). Springer DOI 10.1007/978-3-540-75103-8_1 is [M] (search did not return the DOI).
  - Comparison: Metaxa uses a subset of Stellar's operations (smoothing, edge removal 3..7, 2-3 flips, collapse) and no vertex insertion; Stellar works on a fixed (piecewise-linear) boundary, while Metaxa projects boundary vertices onto the exact implicit surfaces/curves.
- Klingner, PhD thesis, UC Berkeley, Technical Report UCB/EECS-2008-145 (2008); abstract: worst tetrahedra reach "a level of quality substantially better than those produced by any previous method" [V for report number; exact title uncertain: listed in search as "Improving Tetrahedral Meshes", commonly cited as "Tetrahedral Mesh Improvement"] — [EECS-2008-145](https://www2.eecs.berkeley.edu/Pubs/TechRpts/2008/EECS-2008-145.html).
- Shewchuk, "Two Discrete Optimization Algorithms for the Topological Improvement of Tetrahedral Meshes", unpublished manuscript, 2002, 11 pp. [V] — [Shewchuk publications page](https://people.eecs.berkeley.edu/~jrs/jrspapers.html). Source of the O(n^3) dynamic program for edge removal (best triangulation of the ring) and of multi-face removal (content of the DP: [M], from the paper as widely cited, not re-read).
  - Comparison: Metaxa's edge removal (ring sizes 3..7, DP over ring triangulations, maximising the min quality) is exactly this algorithm; cite it directly.
- Freitag & Ollivier-Gooch, "Tetrahedral Mesh Improvement Using Swapping and Smoothing", Int. J. Numer. Meth. Engng. 40(21):3979-4002, 1997 [V for vol/pages] — [OSTI preprint "A comparison of tetrahedral mesh improvement techniques"](https://www.osti.gov/biblio/414383). Finding: swapping is critical for overall quality; optimisation-based smoothing is very effective at removing extreme angles; best meshes from combining both (same source). DOI 10.1002/(SICI)1097-0207(19971115)40:21<3979::AID-NME251>3.0.CO;2-9 [M].
  - Comparison: Metaxa's interleaving of flips and smoothing of the touched vertices follows this schedule idea.
- Misztal, Bærentzen, Anton, Erleben, "Tetrahedral Mesh Improvement Using Multi-face Retriangulation", Proc. 18th IMR (Salt Lake City, 2009), Springer, pp. 539-556, DOI 10.1007/978-3-642-04319-2_31 [V] — [Springer](https://link.springer.com/doi/10.1007/978-3-642-04319-2_31); [full text](https://core.ac.uk/download/13730723.pdf). Combines multi-face and edge removal, works also on the boundary, and uses edge collapse to reduce mesh size while improving quality (same source).
  - Comparison: closest prior art for "boundary flips + collapse inside an improvement loop"; their boundary is a polyhedral surface, not an implicit one.
- Joe, "Construction of three-dimensional improved-quality triangulations using local transformations", SIAM J. Sci. Comput. 16(6):1292-1307, 1995, DOI 10.1137/0916075 [M]. Local flip combinations (2-3, 3-2, 4-4, 2-2 on boundary) driven by a quality measure.
- de l'Isle & George, "Optimization of tetrahedral meshes", in Babuška et al. (eds.), Modeling, Mesh Generation, and Adaptive Numerical Methods for PDEs, IMA Vol. Math. Appl. 75, Springer, 1995, pp. 97-127 [M]. Edge removal ("edge swap") and generalized flips; uncertain page range.

### Inferences
- Must-cite set for Metaxa's flip stage: Joe 1995, Freitag & Ollivier-Gooch 1997, Shewchuk 2002 (edge removal DP), Klingner & Shewchuk 2007 (and optionally Misztal et al. 2009 for boundary-aware retriangulation + collapse).
- Metaxa's "2-2 boundary flip of two coplanar-ish boundary triangles on the same surface with bending < 20°" is the classical boundary 2-2 / 4-4 flip (Joe 1995; Freitag & Ollivier-Gooch 1997 handle boundary faces with coplanarity tests) — [M]; the new aspect is only the surface-id condition from the CSG tree.

### Gaps
- Did not re-read Joe 1995 and de l'Isle & George 1995 to confirm their exact boundary-flip rules.
- Klingner & Shewchuk 2007 DOI not shown by the sources fetched.

## Q2. Quality measures and FEM relevance

### Takeaway
Mean ratio (Liu & Joe 1994; Knupp 2001), the triangle measure 4√3·A/Σl², and dihedral-angle bounds are standard; Shewchuk 2002 explains which measures matter for interpolation and conditioning. The maximum angle condition (Babuška & Aziz 1976; Křížek 1992) justifies Metaxa's reported "no dihedral > 165°" statistics.

### Cited Findings
- Shewchuk, "What Is a Good Linear Element? Interpolation, Conditioning, and Quality Measures", 11th International Meshing Roundtable (Ithaca, NY), pp. 115-126, Sandia National Laboratories, September 2002 [V]; long version "What Is a Good Linear Finite Element? Interpolation, Conditioning, Anisotropy, and Quality Measures", unpublished preprint, 2002, 66 pp. [V] — [Shewchuk publications page](https://people.eecs.berkeley.edu/~jrs/jrspapers.html).
- Křížek, "On the Maximum Angle Condition for Linear Tetrahedral Elements", SIAM J. Numer. Anal. 29(2):513-520, 1992, DOI 10.1137/0729031 [V] — [SIAM](https://epubs.siam.org/doi/10.1137/0729031). Extends Synge's maximum angle condition to tetrahedra; condition imposed on face angles and dihedral angles; sufficient but not necessary for optimal convergence — [arXiv 1811.12906 survey](https://www.arxiv.org/pdf/1811.12906).
- Babuška & Aziz, "On the angle condition in the finite element method", SIAM J. Numer. Anal. 13(2):214-226, 1976, DOI 10.1137/0713021 [M].
- Liu & Joe, "Relationship between tetrahedron shape measures", BIT 34(2):268-287, 1994, DOI 10.1007/BF01955874 [M]. Mean ratio and its equivalence to other measures.
- Knupp, "Algebraic mesh quality metrics", SIAM J. Sci. Comput. 23(1):193-218, 2001, DOI 10.1137/S1064827500371499 [M]. Mean ratio as an algebraic (Jacobian-based) shape metric.
- Triangle measure 4√3·A/(l1²+l2²+l3²): classical (Bank's PLTMG; Bhatia & Lawrence 1990) and surveyed in Field, "Qualitative measures for initial meshes", IJNME 47(4):887-906, 2000 [M — attribution uncertain; verify which source to cite]. It equals the 2D mean ratio.

### Inferences
- Metaxa's quality measures are standard and need only these citations; reporting min dihedral < 10° / max > 165° counts is consistent with Shewchuk 2002 and Křížek 1992.

### Gaps
- Original source of the 4√3A/Σl² triangle measure not verified this session.

## Q3. Smoothing (Laplacian, smart, optimisation-based)

### Takeaway
"Smart" Laplacian smoothing (accept a move only if quality does not decrease) and its combination with optimisation-based smoothing of the worst element are standard (Freitag 1997; Canann et al. 1998; Freitag, Jones & Plassmann 1995). Metaxa's Gauss-Seidel active-set smoothing with "accept only if worst mean ratio around the vertex improves" is a smart-smoothing variant.

### Cited Findings
- Freitag & Ollivier-Gooch 1997 (above): optimisation-based smoothing best at removing extreme angles [V via OSTI preprint summary] — [OSTI](https://www.osti.gov/biblio/414383).
- Freitag, "On combining Laplacian and optimization-based mesh smoothing techniques", in Trends in Unstructured Mesh Generation, ASME AMD-Vol. 220, 1997, pp. 37-43 [M].
- Freitag, Jones, Plassmann, "An efficient parallel algorithm for mesh smoothing", Proc. 4th IMR, 1995, pp. 47-58 [M].
- Canann, Tristano, Staten, "An approach to combined Laplacian and optimization-based smoothing for triangular, quadrilateral, and quad-dominant meshes", Proc. 7th IMR, 1998, pp. 479-494 [M].
- Brewer, Freitag Diachin, Knupp, Leurent, Melander, "The Mesquite Mesh Quality Improvement Toolkit", Proc. 12th IMR, 2003, pp. 239-250 [M].
- Gao, Yu, Holst, "Quality tetrahedral mesh smoothing via boundary-optimized Delaunay triangulation", Comput. Aided Geom. Des. 29(9):707-721, 2012 [V] — [dblp](https://dblp.uni-trier.de/rec/journals/cagd/GaoYH12.html); [PMC](https://pmc.ncbi.nlm.nih.gov/articles/PMC3489504). Notes that plain ODT moves only interior vertices and cannot fix bad boundary triangles; B-ODT also moves boundary vertices while preserving volume and sharp features (search summary of the paper) — [GYH11 PDF](https://ccom.ucsd.edu/~mholst/pubs/dist/GYH11.pdf). Boundary is a given triangle mesh, not an implicit surface.
  - Comparison: closest to Metaxa's QualityMesh mode (boundary triangle quality also optimised); Metaxa instead projects onto exact implicit surfaces and curves.

### Inferences
- The area-weighted centroid of boundary triangles followed by projection is a tangential-relaxation / constrained Laplacian step; the "maximise mean of boundary triangle quality when worst is acceptable" is an objective switch; neither seems novel on its own.

### Gaps
- Exact pages of Freitag 1997 and Canann 1998 not re-checked.

## Q4. Edge collapse and the link condition

### Takeaway
The link condition Lk(v)∩Lk(w)=Lk(vw) (with a dummy vertex for the boundary) is from Dey, Edelsbrunner, Guha & Nekhayev 1999; edge collapse inside tet-mesh improvement/simplification is in Cutler et al. 2004 and Misztal et al. 2009. Metaxa's surface-subset rule (surfaces(v) ⊆ surfaces(w)) is the usual "do not collapse a feature vertex onto a less-constrained vertex" rule, expressed with CSG surface ids.

### Cited Findings
- Dey, Edelsbrunner, Guha, Nekhayev, "Topology preserving edge contraction", Publ. Inst. Math. (Beograd) (N.S.) 66(80):23-45, 1999 [V] — [EMIS](https://emis.univie.ac.at/journals/PIMB/080/3.html); [ISTA record](https://research-explorer.ista.ac.at/record/3582). Conditions for contraction preserving topological type, using a generalised notion of boundary, for complexes up to dimension 3 (same sources). Note: Purdue page gives "60(80)"; journal and ISTA give 66(80) — use 66(80). No DOI found.
- Cutler, Dorsey, McMillan, "Simplification and Improvement of Tetrahedral Models for Simulation", Eurographics Symposium on Geometry Processing 2004 (eds. Scopigno, Zorin), pp. 93-102, DOI 10.2312/SGP/SGP04/095-104 [V] — [EG Digital Library](https://diglib.eg.org/items/4760727f-ba07-4142-9433-a47bc09d6bf7/full); [author page](https://people.csail.mit.edu/bmcutler/PROJECTS/SGP04/index.html). Removes poorly shaped elements while reducing size via edge collapses and other operations (abstract). Note: DOI suffix "095-104" vs. ACM paper pages 93-102 (ACM version p93) — both exist; use the EG DOI.
- Misztal et al. 2009 (Q1): edge collapse used to reduce mesh size while improving quality [V] — [Springer](https://link.springer.com/doi/10.1007/978-3-642-04319-2_31).
- Hoppe, "Progressive meshes", Proc. SIGGRAPH 96, pp. 99-108, 1996, DOI 10.1145/237170.237216 [M]. Edge collapse for surface meshes (background only).
- Hu, Zhou, Gao, Jacobson, Zorin, Panozzo, "Tetrahedral Meshing in the Wild", ACM TOG 37(4), Article 60, 2018, DOI 10.1145/3197517.3201353 [V] — [ACM/Adobe page](https://research.adobe.com/publication/tetrahedral-meshing-in-the-wild). Mesh optimisation with local operations constrained by an envelope around the input surface (envelope via point-to-mesh distance, AABB tree, per search snippet) — [NSF PAR full text](https://par.nsf.gov/servlets/purl/10078922). Operation list (split/collapse/swap/smoothing, AMIPS energy) is [M] from the paper as commonly described.

### Inferences
- Must cite Dey et al. 1999 for the link condition and Cutler et al. 2004 / Misztal et al. 2009 for collapse as an improvement operation. The "tilt of boundary triangles < 25°" safeguard is analogous to normal-deviation checks in surface simplification (generic; no specific citation verified).

### Gaps
- No source found that uses exactly "surface ids from a CSG tree" as the collapse admissibility rule; likely an obvious specialisation of feature-tag rules used in mmg/TetWild-type remeshers (not verified).

## Q5. Improvement with boundary vertices on curved / implicit surfaces and on feature curves; is Metaxa's combination new?

### Takeaway
Remeshers that keep boundary vertices on a smooth/implicit surface exist (mmg3d / Dapogny-Dobrzynski-Frey 2014 for level sets; CGAL Mesh_3 optimisers on an oracle surface; Wicke et al. 2010; Gao-Yu-Holst 2012 for feature-preserving boundary smoothing). I found no paper that combines (a) BCC/cut-cell generation, (b) quality improvement by smoothing + flips + collapse, and (c) exact Newton projection of vertices onto CSG-implicit surfaces, onto curves defined as intersections of two implicit functions, and fixed 3-surface corners. The combination appears new, but each ingredient is known; claim it carefully ("to our knowledge").

### Cited Findings
- Dapogny, Dobrzynski, Frey, "Three-dimensional adaptive domain remeshing, implicit domain meshing, and applications to free and moving boundary problems", J. Comput. Phys. 262:358-378, 2014, DOI 10.1016/j.jcp.2014.01.005 [V] — [dblp](https://dblp1.uni-trier.de/rec/journals/jcphy/DapognyDF14.html); [HAL](https://hal.sorbonne-universite.fr/hal-00804636/document). Meshes a level-set (implicit) domain in a tet mesh and remeshes it with local operations (mmg3d). Single level set, not a CSG tree of several implicits with sharp feature curves (from abstract; full text not read).
- CGAL Mesh_3: Lloyd and ODT are "global optimizers moving the mesh vertices to minimize a mesh energy"; the perturber makes "local changes in the vertices positions aiming to make slivers disappear"; the exuder re-weights vertices; 1D features are protected by protecting balls during refinement, and "this may no longer be true after some optimization processes" — [CGAL Mesh_3 manual](https://doc.cgal.org/latest/Mesh_3/index.html). The manual page did not state whether protected (feature) vertices are frozen in the optimisers (unresolved). Citations behind it: Tournois et al. 2009 (perturbation), Cheng et al. 2000 (sliver exudation), Alliez et al. 2005 / Chen 2004 (ODT), Du et al. (Lloyd/CVT), Cheng-Dey-Ramos 2007 and Cheng-Dey-Levine 2007 (protecting balls) — same page.
  - Tournois, Wormser, Alliez, Desbrun, "Interleaving Delaunay refinement and optimization for practical isotropic tetrahedron mesh generation", ACM TOG 28(3), Art. 75, 2009, DOI 10.1145/1531326.1531381 [M].
  - Cheng, Dey, Edelsbrunner, Facello, Teng, "Sliver exudation", J. ACM 47(5):883-904, 2000, DOI 10.1145/355483.355487 [M].
  - Alliez, Cohen-Steiner, Yvinec, Desbrun, "Variational tetrahedral meshing", ACM TOG 24(3):617-625, 2005, DOI 10.1145/1073204.1073238 [M].
- Wicke, Ritchie, Klingner, Burke, Shewchuk, O'Brien, "Dynamic Local Remeshing for Elastoplastic Simulation", ACM TOG 29(4):49:1-49:11, 2010 (SIGGRAPH 2010) [V] — [Shewchuk publications page](https://people.eecs.berkeley.edu/~jrs/jrspapers.html). DOI 10.1145/1778765.1778786 per [eScholarship](https://escholarship.org/uc/item/9m47w701); other catalogues list conflicting DOIs — verify at doi.org. Conservative local remeshing (replace as few tets as possible), local refinement/coarsening, applied to plastic flow and fracture (abstract).
- Gao, Yu, Holst 2012 (Q3): boundary-vertex smoothing preserving sharp features, on a triangulated boundary [V].
- Adaptive Mesh Booleans (arXiv 1605.01760): sharp creases handled by stepping a vertex and reprojecting it onto the detected crease curve (surface meshes, explicit, not implicit/Newton) — [arXiv](https://arxiv.org/pdf/1605.01760).
- Marching-tetrahedra feature-preserving meshing of piecewise-smooth implicit surfaces: places vertices on both surfaces by bisection and finds shared (curve) vertices by intersecting triangles; surface-only, no quality improvement loop — [ResearchGate full text](https://researchgate.net/publication/310779360_A_Marching-tetrahedra_Algorithm_for_Feature-preserving_Meshing_of_Piecewise-smooth_Implicit_Surfaces/fulltext/5836e6a908ae503ddbb54ffb/A-Marching-tetrahedra-Algorithm-for-Feature-preserving-Meshing-of-Piecewise-smooth-Implicit-Surfaces.pdf) (authors/venue not verified).
- Labelle & Shewchuk, "Isosurface Stuffing: Fast Tetrahedral Meshes with Good Dihedral Angles", ACM TOG 26(3):57.1-57.10, 2007 [V] — [Shewchuk publications page](https://people.eecs.berkeley.edu/~jrs/jrspapers.html). BCC lattice + vertex snapping for a single smooth implicit surface, no sharp features (content [M]); background for Metaxa's BCC start (probably covered by another researcher).
- No search result described a tetrahedral improvement method with vertices confined to a curve defined by two implicit functions via Newton projection — search summary [query results](https://ccom.ucsd.edu/~mholst/pubs/dist/GYH11.pdf) and others returned only partial matches.

### Inferences
- Standard (must cite): smart smoothing (Freitag 1997, Canann et al. 1998), mean ratio (Liu & Joe 1994, Knupp 2001), edge removal DP (Shewchuk 2002), flips + smoothing schedule (Joe 1995, Freitag & Ollivier-Gooch 1997, Klingner & Shewchuk 2007), boundary-aware retriangulation + collapse (Misztal et al. 2009), link condition (Dey et al. 1999), collapse for tet improvement (Cutler et al. 2004), envelope-constrained improvement (Hu et al. 2018), implicit-domain remeshing (Dapogny et al. 2014), angle conditions (Babuška & Aziz 1976, Křížek 1992, Shewchuk 2002).
- Plausibly new (state as "to our knowledge"): applying the full improvement loop with exact min-norm Newton projection onto each CSG leaf surface, onto 2-surface intersection curves, and with 3-surface corners fixed, where admissibility of moves/collapses is decided by the surface-id sets inherited from the CSG tree; and doing this in single-threaded WebAssembly with interactive timing. The min-norm Newton projection itself is a standard numerical technique (Gauss-Newton / underdetermined Newton) — cite a numerical analysis text if needed.

### Gaps
- Whether CGAL Mesh_3 optimisers freeze vertices on 1D features was not confirmed from the fetched manual page.
- mmg3d's handling of ridges (feature curves) when the geometry is implicit was not checked in full text.
- The marching-tetrahedra implicit feature paper's authors/venue were not retrieved.

---

## BibTeX (confirmed [V] entries; [M] entries flagged in a comment)

```bibtex
@inproceedings{KlingnerShewchuk2007,
  author    = {Klingner, Bryan Matthew and Shewchuk, Jonathan Richard},
  title     = {Aggressive Tetrahedral Mesh Improvement},
  booktitle = {Proceedings of the 16th International Meshing Roundtable},
  editor    = {Brewer, Michael L. and Marcum, David L.},
  publisher = {Springer},
  address   = {Seattle, Washington},
  pages     = {3--23},
  year      = {2007},
  doi       = {10.1007/978-3-540-75103-8_1} % [M] DOI not verified this session
}

@techreport{Klingner2008,
  author      = {Klingner, Bryan Matthew},
  title       = {Tetrahedral Mesh Improvement}, % [M] title as commonly cited; check
  institution = {EECS Department, University of California, Berkeley},
  type        = {PhD thesis / Technical Report},
  number      = {UCB/EECS-2008-145},
  year        = {2008}
}

@unpublished{Shewchuk2002TwoDiscrete,
  author = {Shewchuk, Jonathan Richard},
  title  = {Two Discrete Optimization Algorithms for the Topological Improvement of Tetrahedral Meshes},
  note   = {Unpublished manuscript},
  year   = {2002}
}

@inproceedings{Shewchuk2002GoodElement,
  author    = {Shewchuk, Jonathan Richard},
  title     = {What Is a Good Linear Element? {I}nterpolation, Conditioning, and Quality Measures},
  booktitle = {Proceedings of the 11th International Meshing Roundtable},
  publisher = {Sandia National Laboratories},
  address   = {Ithaca, New York},
  pages     = {115--126},
  year      = {2002}
}

@article{FreitagOllivierGooch1997,
  author  = {Freitag, Lori A. and Ollivier-Gooch, Carl},
  title   = {Tetrahedral Mesh Improvement Using Swapping and Smoothing},
  journal = {International Journal for Numerical Methods in Engineering},
  volume  = {40},
  number  = {21},
  pages   = {3979--4002},
  year    = {1997},
  doi     = {10.1002/(SICI)1097-0207(19971115)40:21<3979::AID-NME251>3.0.CO;2-9} % [M] DOI
}

@inproceedings{Misztal2009,
  author    = {Misztal, Marek Krzysztof and B{\ae}rentzen, Jakob Andreas and Anton, Fran{\c{c}}ois and Erleben, Kenny},
  title     = {Tetrahedral Mesh Improvement Using Multi-face Retriangulation},
  booktitle = {Proceedings of the 18th International Meshing Roundtable},
  publisher = {Springer},
  pages     = {539--556},
  year      = {2009},
  doi       = {10.1007/978-3-642-04319-2_31}
}

@article{Krizek1992,
  author  = {K{\v{r}}{\'\i}{\v{z}}ek, Michal},
  title   = {On the Maximum Angle Condition for Linear Tetrahedral Elements},
  journal = {SIAM Journal on Numerical Analysis},
  volume  = {29},
  number  = {2},
  pages   = {513--520},
  year    = {1992},
  doi     = {10.1137/0729031}
}

@article{DeyEtAl1999,
  author  = {Dey, Tamal K. and Edelsbrunner, Herbert and Guha, Sumanta and Nekhayev, Dmitry V.},
  title   = {Topology Preserving Edge Contraction},
  journal = {Publications de l'Institut Math{\'e}matique (Beograd) (N.S.)},
  volume  = {66(80)},
  pages   = {23--45},
  year    = {1999}
}

@inproceedings{CutlerDorseyMcMillan2004,
  author    = {Cutler, Barbara and Dorsey, Julie and McMillan, Leonard},
  title     = {Simplification and Improvement of Tetrahedral Models for Simulation},
  booktitle = {Eurographics Symposium on Geometry Processing},
  editor    = {Scopigno, Roberto and Zorin, Denis},
  publisher = {The Eurographics Association},
  pages     = {93--102},
  year      = {2004},
  doi       = {10.2312/SGP/SGP04/095-104}
}

@article{GaoYuHolst2012,
  author  = {Gao, Zhanheng and Yu, Zeyun and Holst, Michael},
  title   = {Quality Tetrahedral Mesh Smoothing via Boundary-Optimized {D}elaunay Triangulation},
  journal = {Computer Aided Geometric Design},
  volume  = {29},
  number  = {9},
  pages   = {707--721},
  year    = {2012}
}

@article{DapognyDobrzynskiFrey2014,
  author  = {Dapogny, Charles and Dobrzynski, C{\'e}cile and Frey, Pascal},
  title   = {Three-dimensional adaptive domain remeshing, implicit domain meshing, and applications to free and moving boundary problems},
  journal = {Journal of Computational Physics},
  volume  = {262},
  pages   = {358--378},
  year    = {2014},
  doi     = {10.1016/j.jcp.2014.01.005}
}

@article{Wicke2010,
  author  = {Wicke, Martin and Ritchie, Daniel and Klingner, Bryan M. and Burke, Sebastian and Shewchuk, Jonathan R. and O'Brien, James F.},
  title   = {Dynamic Local Remeshing for Elastoplastic Simulation},
  journal = {ACM Transactions on Graphics},
  volume  = {29},
  number  = {4},
  pages   = {49:1--49:11},
  year    = {2010},
  doi     = {10.1145/1778765.1778786} % conflicting DOIs in catalogues; verify
}

@article{Hu2018TetWild,
  author  = {Hu, Yixin and Zhou, Qingnan and Gao, Xifeng and Jacobson, Alec and Zorin, Denis and Panozzo, Daniele},
  title   = {Tetrahedral Meshing in the Wild},
  journal = {ACM Transactions on Graphics},
  volume  = {37},
  number  = {4},
  pages   = {60:1--60:14},
  year    = {2018},
  doi     = {10.1145/3197517.3201353}
}

@article{LabelleShewchuk2007,
  author  = {Labelle, Fran{\c{c}}ois and Shewchuk, Jonathan Richard},
  title   = {Isosurface Stuffing: Fast Tetrahedral Meshes with Good Dihedral Angles},
  journal = {ACM Transactions on Graphics},
  volume  = {26},
  number  = {3},
  pages   = {57:1--57:10},
  year    = {2007}
}

% ---------- [M] entries: from memory, verify before use ----------
@article{Joe1995,
  author  = {Joe, Barry},
  title   = {Construction of Three-Dimensional Improved-Quality Triangulations Using Local Transformations},
  journal = {SIAM Journal on Scientific Computing},
  volume  = {16}, number = {6}, pages = {1292--1307}, year = {1995},
  doi     = {10.1137/0916075}
}
@article{LiuJoe1994,
  author  = {Liu, Anwei and Joe, Barry},
  title   = {Relationship between Tetrahedron Shape Measures},
  journal = {BIT Numerical Mathematics},
  volume  = {34}, number = {2}, pages = {268--287}, year = {1994},
  doi     = {10.1007/BF01955874}
}
@article{Knupp2001,
  author  = {Knupp, Patrick M.},
  title   = {Algebraic Mesh Quality Metrics},
  journal = {SIAM Journal on Scientific Computing},
  volume  = {23}, number = {1}, pages = {193--218}, year = {2001},
  doi     = {10.1137/S1064827500371499}
}
@article{BabuskaAziz1976,
  author  = {Babu{\v{s}}ka, Ivo and Aziz, A. Kadir},
  title   = {On the Angle Condition in the Finite Element Method},
  journal = {SIAM Journal on Numerical Analysis},
  volume  = {13}, number = {2}, pages = {214--226}, year = {1976},
  doi     = {10.1137/0713021}
}
@inproceedings{Freitag1997,
  author    = {Freitag, Lori A.},
  title     = {On Combining {L}aplacian and Optimization-Based Mesh Smoothing Techniques},
  booktitle = {Trends in Unstructured Mesh Generation, AMD-Vol. 220},
  publisher = {ASME}, pages = {37--43}, year = {1997}
}
@inproceedings{CanannTristanoStaten1998,
  author    = {Canann, Scott A. and Tristano, Joseph R. and Staten, Matthew L.},
  title     = {An Approach to Combined {L}aplacian and Optimization-Based Smoothing for Triangular, Quadrilateral, and Quad-Dominant Meshes},
  booktitle = {Proceedings of the 7th International Meshing Roundtable},
  pages     = {479--494}, year = {1998}
}
@inproceedings{Hoppe1996,
  author    = {Hoppe, Hugues},
  title     = {Progressive Meshes},
  booktitle = {Proceedings of SIGGRAPH 96},
  pages     = {99--108}, year = {1996},
  doi       = {10.1145/237170.237216}
}
@article{Cheng2000Sliver,
  author  = {Cheng, Siu-Wing and Dey, Tamal K. and Edelsbrunner, Herbert and Facello, Michael A. and Teng, Shang-Hua},
  title   = {Sliver Exudation},
  journal = {Journal of the ACM},
  volume  = {47}, number = {5}, pages = {883--904}, year = {2000},
  doi     = {10.1145/355483.355487}
}
@article{Tournois2009,
  author  = {Tournois, Jane and Wormser, Camille and Alliez, Pierre and Desbrun, Mathieu},
  title   = {Interleaving {D}elaunay Refinement and Optimization for Practical Isotropic Tetrahedron Mesh Generation},
  journal = {ACM Transactions on Graphics},
  volume  = {28}, number = {3}, pages = {75:1--75:9}, year = {2009},
  doi     = {10.1145/1531326.1531381}
}
@article{Alliez2005VTM,
  author  = {Alliez, Pierre and Cohen-Steiner, David and Yvinec, Mariette and Desbrun, Mathieu},
  title   = {Variational Tetrahedral Meshing},
  journal = {ACM Transactions on Graphics},
  volume  = {24}, number = {3}, pages = {617--625}, year = {2005},
  doi     = {10.1145/1073204.1073238}
}
```
