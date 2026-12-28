# arXiv submission (prepared 2026-12-16)

## Package

`./arxiv.sh` (in `paper/`): builds the paper, then `scripts/arxiv.py` writes `paper/arxiv.tar.gz` (git-ignored):
`main.tex`, `main.bbl` (arXiv does not run BibTeX), `sections/`, `tables/` and only the figures that are used,
with all LaTeX comments stripped (arXiv publishes the source: the `% Code:` notes and TODO comments must not go
out). It compiles the package again in `build/arxiv-test/` with pdfLaTeX alone and lists errors, undefined
references and overfull boxes; on 2026-12-16: 46 pages, 0 problems, text identical to `main.pdf`, 2.1 MB.
`main.tex` starts with `\pdfoutput=1` (arXiv's hint to use pdfLaTeX). Upload `arxiv.tar.gz` as is.

## Metadata (the form)

- **Title:** Tetrahedral meshing of domains defined by Boolean combinations of inequalities, with exact sharp features
- **Authors:** Irena Hlavičková (Brno University of Technology), Miroslav Hlavička
- **Abstract** (plain text for the form; $...$ math is allowed; 1576 characters, limit 1920; updated 2026-12-28, same text as `sections/abstract.tex`):

  We present a volume-first tetrahedral mesher for three-dimensional domains given as Boolean (and/or/not) combinations of inequalities $f(x,y,z)<0$, where $f$ is an arbitrary, sufficiently smooth closed-form function or the signed distance to a triangle mesh. The mesher keeps the expression tree; every inequality (leaf) is a surface of its own. A body-centred cubic lattice is classified against the tree with three-valued logic and cut leaf by leaf only where a leaf can change the answer. Every vertex records its surfaces, so curves and corners where two or three surfaces meet appear without feature detection, and a minimum-norm Newton method places their vertices exactly on the intersections of the leaf surfaces. Mesh improvement moves boundary, curve and corner vertices and re-projects them, so no feature is rounded off. A finished mesh can be refined by curvature or adapted to a given function, such as finite element data, with every new boundary vertex projected onto the exact surface or curve. On the meshes as built, P1 and isoparametric P2 elements for the Poisson and heat equations converge at the optimal rates; for Poisson, P2 elements with boundary nodes projected onto the exact geometry are 17–180 times as accurate as straight ones, and after adaptation 50–90 times as accurate as on meshes whose new vertices stay on the coarse polyhedron. On 26 domains, nine with non-quadric leaves, all dihedral angles lie between $18^\circ$ and $147^\circ$ and vertices lie on their surfaces to rounding error. The method runs in a web browser via WebAssembly.

- **Comments:** 63 pages, 22 figures, 15 tables. Live demonstration: https://mirekhlavicka.github.io/Metaxa/
- **Primary category:** cs.CG (Computational Geometry). Cross-lists: math.NA (Numerical Analysis), cs.GR (Graphics).
- **MSC class:** 65N50 (mesh generation, refinement, and adaptive methods for PDE BVPs); 65N30 (finite element
  methods for PDE BVPs); 65M60 (finite element methods for initial-boundary value problems); 65D18 (numerical aspects of
  computational geometry); 68U05 (computational geometry).
- **ACM class:** I.3.5 (Computational Geometry and Object Modeling).
- **Licence:** the author's choice; CC BY 4.0 is the usual choice if a journal (IJNME, Wiley) may follow — check
  the journal's preprint policy first.

## Before submitting

- [x] Bibliography checked 2026-12-16 (`notes/bib-verification-2026-12-16.md`): corrections applied (CGALMesh3 release
      6.2.1/2026, Klingner2008 title, Cutler2004 ACM DOI and pages, DOIs for Chen2004 and Klincsek1980). Rivara1997's
      DOI contains `#` and was left out. Doran2013: article number dropped (not in Crossref). Kept with
      `% UNVERIFIED` (one field from secondary sources only, accepted by the user): Dompierre1999 pages (check on
      dblp.org in a browser if wanted), Freitag1997b ASME volume and pages.
- [x] Licence: MIT, `LICENSE` at the repository root (2026-12-16; the sample STL meshes are excluded), named in
      `sections/implementation.tex`.
- [ ] Before the repository is cited publicly: keep only sample meshes free of third-party rights in
      `wwwroot/meshes` (the user will do it; the paper names none of them except the bunny).
- [x] Bunny: replaced 2026-12-16 by the Stanford bunny (Stanford 3D Scanning Repository, holes closed by
      `scripts/stanford_bunny.py`), cited (Turk1994, StanfordRepo) and acknowledged; `sdf` and `figmeshes` rerun.
- [x] Authorship: Irena Hlavičková and Miroslav Hlavička (added 2026-12-16); affiliation and e-mail only for the
      first author (the user's decision).
- [ ] Read the whole PDF once more; run `./arxiv.sh` after the last change.
