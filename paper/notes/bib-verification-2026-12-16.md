# Verification of the UNVERIFIED entries in paper/references.bib

Checked 2026-12-16. 35 entries marked `% UNVERIFIED` plus 3 new entries = 38.
references.bib was not edited.

Sources: Crossref REST API (`https://api.crossref.org/works/<doi>` and `query.bibliographic`),
doi.org resolution, DataCite (Eurographics DOIs), OpenAlex, publisher / author / library pages, primary PDFs.
dblp and the ACM Digital Library refuse automated access from here (bot check, HTTP 403), so
ACM article numbers were taken from primary PDFs or author / institutional pages where possible.

Style kept: `author = {Last, First}`, `pages = {NN:1--NN:k}` for ACM article numbers, doi without URL prefix.

## Summary

| Verdict | Count | Keys |
|---|---|---|
| Confirmed as is | 26 | Rvachev1982, Schoberl1995, Cheng2007, Cheng2010, Dey2009, Cheng2012, Boissonnat2005, Oudot2005, Lorensen1987, Bronson2012, Dowell1971, Persson2005, Alliez2005, Tournois2009, Joe1995, Freitag1997a, Klingner2007, Liu1994, Knupp2001, Babuska1976, Kleene1952, Rivara1984, Baerentzen2005, Ericson2005, Griewank2008, Hart1996 |
| Confirmed, DOI found and recommended to add | 3 | Chen2004, Klincsek1980, Rivara1997 |
| Corrected | 3 | CGALMesh3, Klingner2008, Cutler2004 |
| Confirmed in part (one field only from secondary sources) | 3 | Doran2013 (article number), Dompierre1999 (pages / venue), Freitag1997b (series volume and pages) |
| New entries, confirmed | 3 | Jacobson2013, Barill2018, VanOosterom1983 |

(26 + 3 + 3 + 3 = 35 old entries, + 3 new = 38.)

After applying the changes, the `% UNVERIFIED` lines can be removed for every entry except
possibly Doran2013, Dompierre1999 and Freitag1997b (see their notes).

---

## Entry by entry

### Rvachev1982: confirmed as is
- Source: Open Library edition record (from Library of Congress MARC), https://openlibrary.org/works/OL4215708W :
  Rvachev, Vladimir Logvinovich, *Teoriia R-funktsii i nekotorye ee prilozheniia*, Kiev: Naukova dumka, 1982, 550 p., Russian, OCLC 11702719.
- Author, publisher, place, year correct. The English title is a translation (fine with `note = {In Russian}`).
- Optional improvement (gives the original title):
```bibtex
@book{Rvachev1982,
  author    = {Rvachev, V. L.},
  title     = {Theory of {R}-functions and Some Applications},
  publisher = {Naukova Dumka},
  address   = {Kiev},
  year      = {1982},
  note      = {In Russian: \emph{Teoriya {R}-funktsii i nekotorye ee prilozheniya}}
}
```

### Schoberl1995: confirmed as is
- Source: the primary PDF's title page, https://numa.jku.at/media/filer_public/05/2f/052f12de-1409-4a3f-a798-80c3aaacca7b/tr95-3.pdf :
  "An Automatic Mesh Generator using Geometric Rules for Two and Three Space Dimensions", Joachim Schöberl,
  Department of Mathematics, Johannes Kepler University Linz, "Technical Report No 95-3, August 1995",
  Institut für Mathematik, Arbeitsgruppe Numerische Mathematik und Optimierung.
- Number 95-3 and year correct. (Month is August 1995 if wanted: `month = aug`.)

### CGALMesh3: corrected (release and year)
- Source: CGAL "How to cite" page and its BibTeX, https://doc.cgal.org/latest/Manual/how_to_cite_cgal.html ,
  https://doc.cgal.org/latest/Manual/how_to_cite_cgal.bib (key `cgal:rty-m3-26b`).
- The author list (Alliez, Jamin, Rineau, Tayeb, Tournois, Yvinec) and the title "{3D} Mesh Generation" are correct.
  The current release is 6.2.1 (year 2026), not 2025. If a newer CGAL release is out at submission, update edition/year/url.
```bibtex
@misc{CGALMesh3,
  author       = {Alliez, Pierre and Jamin, Cl{\'e}ment and Rineau, Laurent and Tayeb, St{\'e}phane and Tournois, Jane and Yvinec, Mariette},
  title        = {{3D} Mesh Generation},
  howpublished = {In: {CGAL} User and Reference Manual, 6.2.1 edition, {CGAL} Editorial Board},
  note         = {\url{https://doc.cgal.org/6.2.1/Manual/packages.html#PkgMesh3}},
  year         = {2026}
}
```
  (Note: the `#` in the URL is fine inside `\url{...}` in a .bbl file; if the build complains, use
  `https://doc.cgal.org/6.2.1/Mesh_3/index.html` instead.)

### Cheng2007: confirmed as is
- Source: https://api.crossref.org/works/10.1007/978-3-540-75103-8_27 : Cheng, Dey, Levine, "A Practical Delaunay Meshing
  Algorithm for a Large Class of Domains", Proceedings of the 16th IMR, Springer, pp. 477–494.

### Cheng2010: confirmed as is
- Source: https://api.crossref.org/works/10.1007/s00454-008-9109-3 : Discrete & Computational Geometry 43(1), 121–166,
  print January 2010 (online 23 Sep 2008). Authors Cheng, Dey, Ramos. Year 2010 = volume year, correct.

### Dey2009: confirmed as is
- Source: https://api.crossref.org/works/10.3390/a2041327 : Algorithms 2(4), 1327–1349, 2009, Dey and Levine.

### Cheng2012: confirmed as is
- Sources: Shewchuk's publication page, https://people.eecs.berkeley.edu/~jrs/jrspapers.html :
  "Siu-Wing Cheng, Tamal Krishna Dey, and Jonathan Richard Shewchuk, Delaunay Mesh Generation, xii+375 pages.
  CRC Press, Boca Raton, Florida, December 2012", with the Amazon link to ISBN-10 1584887303 (= ISBN-13 978-1-58488-730-0);
  Routledge page (https://www.routledge.com/Delaunay-Mesh-Generation/Cheng-Dey-Shewchuk/p/book/9781584887300) says "Copyright 2013",
  Chapman & Hall/CRC Computer and Information Science Series.
- Year 2012 (published December 2012, copyright 2013) and ISBN are right. Crossref DOI of the eBook: 10.1201/b12987
  (https://api.crossref.org/works/10.1201/b12987). Optional: add `doi = {10.1201/b12987}`.

### Boissonnat2005: confirmed as is
- Source: https://api.crossref.org/works/10.1016/j.gmod.2005.01.004 : Graphical Models 67(5), 405–451, September 2005.

### Oudot2005: confirmed as is
- Source: https://api.crossref.org/works/10.1007/3-540-29090-7_12 : Oudot, Rineau, Yvinec, "Meshing Volumes Bounded by
  Smooth Surfaces", Proceedings of the 14th IMR, Springer, pp. 203–219.

### Lorensen1987: confirmed as is
- Source: https://api.crossref.org/works/10.1145/37402.37422 : ACM SIGGRAPH Computer Graphics 21(4), 163–169, August 1987.

### Bronson2012: confirmed as is
- Source: https://api.crossref.org/works/10.1007/978-3-642-33573-0_12 (Crossref, i.e. Springer's own deposit):
  DOI, title, Proceedings of the 21st IMR, Springer, pp. 191–209, published 2013 all correct.
- Crossref gives the authors as "Bronson, Jonathan R.", "Levine, Joshua A.", "Whitaker, Ross T."; adding the middle
  initials is optional.

### Doran2013: confirmed except the article number (secondary sources only)
- Source: https://api.crossref.org/works/10.1145/2504459.2504507 : Doran, Chang, Bridson, "Isosurface stuffing improved"
  with subtitle "acute lattices and feature matching", ACM SIGGRAPH 2013 Talks, ACM, 21 July 2013, 1 page. DOI, authors, title, venue confirmed.
- Article number 38: Crossref gives none; Semantic Scholar (https://api.semanticscholar.org/graph/v1/paper/DOI:10.1145/2504459.2504507)
  gives "38:1", researchr/dblp listing (via search) "pages 38". The ACM DL page could not be fetched (HTTP 403).
  Very likely right, but not seen on an ACM page. Entry can stay as is.

### Dompierre1999: confirmed in part (secondary sources)
- Authors, title, IMR 1999 and pages 195–204 agree in: the dblp record conf/imr/DompierreLVC99 (seen only through a
  search-engine result; dblp itself blocked automated access), US patent 7,099,805 (citation: "8th International Meshing
  Roundtable, South Lake Tahoe, Calif. (October 1999), pages 195-204"), and the CERFACS Antares documentation (also a CERCA report R99-78, August 1999).
- The Sandia IMR site (imr.sandia.gov) returned HTTP 403, so the proceedings PDF was not seen.
  No change needed; optional `address = {South Lake Tahoe, CA}` (as in Molino2003).

### Dowell1971: confirmed as is
- Source: https://api.crossref.org/works/10.1007/BF01934364 : M. Dowell, P. Jarratt, BIT 11(2), 168–174, June 1971.
  (Crossref names the journal "BIT"; the current name "BIT Numerical Mathematics" is commonly used, either is fine.)

### Persson2005: confirmed as is
- Source: MIT DSpace record, https://dspace.mit.edu/handle/1721.1/27866?show=full : "Mesh generation for implicit
  geometries", Persson, Per-Olof; "Thesis (Ph. D.)--Massachusetts Institute of Technology, Dept. of Mathematics, 2005."
  (Persson's own page dates the thesis 8 Dec 2004; the degree is 2005.) Optional: `note = {\url{http://hdl.handle.net/1721.1/27866}}`.

### Alliez2005: confirmed as is
- Source: https://api.crossref.org/works/10.1145/1073204.1073238 : ACM TOG 24(3), 617–625, July 2005; authors Alliez,
  Cohen-Steiner, Yvinec, Desbrun.

### Chen2004: confirmed; DOI found (add it)
- Source: https://api.crossref.org/works/10.4208/jcm.v22.n2.p299 : Long Chen, Jinchao Xu, "Optimal Delaunay Triangulations",
  Journal of Computational Mathematics 22(2), 299–308, 2004 (Global Science Press). The DOI resolves (doi.org → global-sci.com).
```bibtex
@article{Chen2004,
  author  = {Chen, Long and Xu, Jinchao},
  title   = {Optimal {D}elaunay Triangulations},
  journal = {Journal of Computational Mathematics},
  volume  = {22},
  number  = {2},
  pages   = {299--308},
  year    = {2004},
  doi     = {10.4208/jcm.v22.n2.p299}
}
```

### Tournois2009: confirmed as is
- Sources: https://api.crossref.org/works/10.1145/1531326.1531381 (ACM TOG 28(3), 9 pages, July 2009, authors Tournois,
  Wormser, Alliez, Desbrun) and the Caltech repository record https://authors.library.caltech.edu/15823
  ("ACM Transactions on Graphics, 28 (3), Article 75, August 2009"). So `75:1--75:9` is right.

### Joe1995: confirmed as is
- Source: https://api.crossref.org/works/10.1137/0916075 : SIAM J. Sci. Comput. 16(6), 1292–1307, November 1995.

### Freitag1997a: confirmed as is
- Source: Crossref for the SICI DOI 10.1002/(SICI)1097-0207(19971115)40:21<3979::AID-NME251>3.0.CO;2-9 :
  Freitag, Ollivier-Gooch, IJNME 40(21), 3979–4002, 15 Nov 1997. The DOI is correct.

### Freitag1997b: confirmed in part
- Source for author / title / year: OSTI record 505716, https://www.osti.gov/biblio/505716 (via https://www.osti.gov/api/v1/records):
  L. A. Freitag, "On combining Laplacian and optimization-based mesh smoothing techniques", July 1997, report
  ANL/MCS-P645-0297, presented at the joint ASME/ASCE/SES summer meeting, Evanston, IL, 29 Jun–3 Jul 1997.
- "Trends in Unstructured Mesh Generation", ASME AMD vol. 220, pp. 37–43, 1997 is given identically by several citing
  papers (e.g. arXiv:1411.3869, arXiv:1212.6036), but the ASME volume itself was not seen. Keep as is.

### Klingner2007: confirmed as is
- Source: https://api.crossref.org/works/10.1007/978-3-540-75103-8_1 : Klingner, Shewchuk, "Aggressive Tetrahedral Mesh
  Improvement", Proceedings of the 16th IMR, Springer, pp. 3–23. The DOI is correct.

### Klingner2008: corrected (title)
- Source: Berkeley EECS technical report page and its BibTeX, https://www2.eecs.berkeley.edu/Pubs/TechRpts/2008/EECS-2008-145.html :
  the title is "Improving Tetrahedral Meshes" (not "Tetrahedral Mesh Improvement"); PhD thesis, November 2008, UCB/EECS-2008-145.
```bibtex
@phdthesis{Klingner2008,
  author = {Klingner, Bryan Matthew},
  title  = {Improving Tetrahedral Meshes},
  school = {EECS Department, University of California, Berkeley},
  note   = {Technical Report UCB/EECS-2008-145},
  year   = {2008}
}
```

### Cutler2004: corrected (DOI and page range belonged to two different printings)
- Sources: Crossref, https://api.crossref.org/works/10.1145/1057432.1057445 : Cutler, Dorsey, McMillan, "Simplification and
  improvement of tetrahedral models for simulation", Proceedings of the 2004 Eurographics/ACM SIGGRAPH Symposium on
  Geometry Processing (SGP04, Nice), pp. 93–102, publisher ACM.
  DataCite, https://api.datacite.org/dois/10.2312/SGP/SGP04/095-104 : the Eurographics DOI 10.2312/SGP/SGP04/095-104 exists
  (The Eurographics Association, 2004; ISBN 3-905673-13-4), its suffix and PDF name encode pages 95–104.
- So pages 93–102 go with the ACM DOI, and the EG DOI goes with 95–104. Corrected entry uses the ACM version
  (Crossref-verified pages). The editors Scopigno and Zorin were not confirmed in either record and are dropped.
```bibtex
@inproceedings{Cutler2004,
  author    = {Cutler, Barbara and Dorsey, Julie and McMillan, Leonard},
  title     = {Simplification and Improvement of Tetrahedral Models for Simulation},
  booktitle = {Proceedings of the 2004 Eurographics/ACM SIGGRAPH Symposium on Geometry Processing},
  publisher = {ACM},
  pages     = {93--102},
  year      = {2004},
  doi       = {10.1145/1057432.1057445}
}
```
  (Alternative, Eurographics version: keep the old booktitle/publisher, `doi = {10.2312/SGP/SGP04/095-104}` and
  either drop `pages` or use `pages = {95--104}`; the 95–104 range is inferred from the DOI suffix only, because diglib.eg.org returned HTTP 502.)

### Liu1994: confirmed as is
- Source: https://api.crossref.org/works/10.1007/BF01955874 : A. Liu, B. Joe, "Relationship between tetrahedron shape
  measures", BIT 34(2), 268–287, June 1994.

### Knupp2001: confirmed as is
- Source: https://api.crossref.org/works/10.1137/S1064827500371499 : SIAM J. Sci. Comput. 23(1), 193–218, 2001.

### Babuska1976: confirmed as is
- Source: https://api.crossref.org/works/10.1137/0713021 : I. Babuška, A. K. Aziz, SIAM J. Numer. Anal. 13(2), 214–226, April 1976.

### Kleene1952: confirmed as is
- Sources: two contemporary reviews registered in Crossref: H. Rasiowa, Journal of Symbolic Logic 19(3), 1954,
  doi:10.2307/2268620 ("Stephen Cole Kleene. Introduction to metamathematics. North-Holland Publishing Co., Amsterdam,
  and P. Noordhoff, Groningen, 1952; D. van Nostrand Company, New York and Toronto 1952; X + 550 pp."), and R. L. Goodstein,
  Mathematical Gazette 38(323), 1954, doi:10.2307/3609805. The "Section 64" mentioned in the comment was not checked
  (it is not in the entry).

### Klincsek1980: confirmed; DOI found (add it)
- Sources: Crossref, https://api.crossref.org/works/10.1016/S0167-5060(08)70044-X : G. T. Klincsek, "Minimal Triangulations of
  Polygonal Domains", Annals of Discrete Mathematics ("Combinatorics 79"), pp. 121–123, 1980, Elsevier (ISBN 9780444861115).
  Crossref gives no volume; volume 9 comes from the Open Library record of ISBN 0444861114
  (https://openlibrary.org/isbn/0444861114.json: "Combinatorics 79", eds. M. Deza and I. G. Rosenberg, North-Holland 1980,
  series Annals of Discrete Mathematics 8–9, the two parts) and agrees with citing papers ("9:121–123").
```bibtex
@article{Klincsek1980,
  author  = {Klincsek, G. T.},
  title   = {Minimal triangulations of polygonal domains},
  journal = {Annals of Discrete Mathematics},
  volume  = {9},
  pages   = {121--123},
  year    = {1980},
  doi     = {10.1016/S0167-5060(08)70044-X}
}
```

### Rivara1984: confirmed as is
- Source: https://api.crossref.org/works/10.1137/0721042 : SIAM J. Numer. Anal. 21(3), 604–613, June 1984.

### Rivara1997: confirmed; DOI found (add it, but see the warning)
- Source: Crossref, https://api.crossref.org/works/10.1002/(sici)1097-0207(19970930)40:18%3C3313::aid-nme214%3E3.0.co;2-%23 :
  María-Cecilia Rivara, IJNME 40(18), 3313–3324, 30 September 1997. The DOI resolves (doi.org → Wiley).
- Warning: this DOI ends in `#`. With unsrtnat + hyperref a bare `#` in the doi field may break the LaTeX run
  ("Illegal parameter number"). Test the build; if it fails, leave the doi out (the entry is complete without it).
```bibtex
@article{Rivara1997,
  author  = {Rivara, Mar{\'\i}a-Cecilia},
  title   = {New longest-edge algorithms for the refinement and/or improvement of unstructured triangulations},
  journal = {International Journal for Numerical Methods in Engineering},
  volume  = {40},
  number  = {18},
  pages   = {3313--3324},
  year    = {1997},
  doi     = {10.1002/(SICI)1097-0207(19970930)40:18<3313::AID-NME214>3.0.CO;2-#}
}
```

### Baerentzen2005: confirmed as is
- Source: https://api.crossref.org/works/10.1109/TVCG.2005.49 : J. A. Bærentzen, H. Aanæs, IEEE TVCG 11(3), 243–253, May 2005.

### Ericson2005: confirmed as is
- Sources: Crossref chapter records of the book (e.g. https://api.crossref.org/works/10.1016/B978-1-55860-732-3.50007-3:
  "Real-Time Collision Detection", Christer Ericson, Elsevier, 2005, ISBN 9781558607323); Open Library ISBN 1558607323:
  publisher Morgan Kaufmann (The Morgan Kaufmann Series in Interactive 3-D Technology), released 22 Dec 2004.
  Year 2005 (the copyright year) is the usual citation. The address "San Francisco" was not checked against the book.

### Griewank2008: confirmed as is
- Source: https://api.crossref.org/works/10.1137/1.9780898717761 : Griewank, Walther, "Evaluating Derivatives: Principles
  and Techniques of Algorithmic Differentiation", Second Edition, SIAM, 2008; Open Library ISBN 9780898716597: Philadelphia.

### Hart1996: confirmed as is
- Source: https://api.crossref.org/works/10.1007/s003710050084 : The Visual Computer 12(10), 527–545, December 1996.

---

## New entries

### Jacobson2013: confirmed
- Sources: Crossref, https://api.crossref.org/works/10.1145/2461912.2461916 (ACM TOG 32(4), 12 pages, July 2013; authors
  Alec Jacobson, Ladislav Kavan, Olga Sorkine-Hornung); the authors' group BibTeX (ETH IGL),
  https://igl.ethz.ch/publications/igl-bibtex.php#Jacobson:WN:2013 : `pages = {33:1--33:12}`. The author PDF has no article footer.
```bibtex
@article{Jacobson2013,
  author  = {Jacobson, Alec and Kavan, Ladislav and Sorkine-Hornung, Olga},
  title   = {Robust Inside-Outside Segmentation Using Generalized Winding Numbers},
  journal = {ACM Transactions on Graphics},
  volume  = {32},
  number  = {4},
  pages   = {33:1--33:12},
  year    = {2013},
  doi     = {10.1145/2461912.2461916}
}
```

### Barill2018: confirmed
- Sources: Crossref, https://api.crossref.org/works/10.1145/3197517.3201337 (authors Gavin Barill, Neil G. Dickson,
  Ryan Schmidt, David I. W. Levin, Alec Jacobson; ACM TOG 37(4), 12 pages); the primary PDF
  (https://www.dgp.toronto.edu/projects/fast-winding-numbers/fast-winding-numbers-for-soups-and-clouds-siggraph-2018-barill-et-al.pdf),
  first page: "ACM Trans. Graph. 37, 4, Article 43 (August 2018), 12 pages. https://doi.org/10.1145/3197517.3201337".
```bibtex
@article{Barill2018,
  author  = {Barill, Gavin and Dickson, Neil G. and Schmidt, Ryan and Levin, David I. W. and Jacobson, Alec},
  title   = {Fast Winding Numbers for Soups and Clouds},
  journal = {ACM Transactions on Graphics},
  volume  = {37},
  number  = {4},
  pages   = {43:1--43:12},
  year    = {2018},
  doi     = {10.1145/3197517.3201337}
}
```

### VanOosterom1983: confirmed
- Source: Crossref, https://api.crossref.org/works/10.1109/TBME.1983.325207 : A. Van Oosterom, J. Strackee,
  "The Solid Angle of a Plane Triangle", IEEE Transactions on Biomedical Engineering BME-30(2), 125–126, February 1983.
  The DOI resolves (IEEE Xplore document 4121581). (Full first names Adriaan and Jan appear in another Crossref record
  by the same two authors, Springer 1979; the IEEE record has initials only, used here.)
```bibtex
@article{VanOosterom1983,
  author  = {Van Oosterom, A. and Strackee, J.},
  title   = {The Solid Angle of a Plane Triangle},
  journal = {IEEE Transactions on Biomedical Engineering},
  volume  = {BME-30},
  number  = {2},
  pages   = {125--126},
  year    = {1983},
  doi     = {10.1109/TBME.1983.325207}
}
```
