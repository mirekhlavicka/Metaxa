"""Exact (computer-assisted) proof that Metaxa's cut patterns never produce an inverted or degenerate piece.

The cut splits a positively oriented tetrahedron by one surface (TetMesher.Cut.cs, SplitTet with PyramidSplit and Prism;
quadrilaterals take the diagonal through their smallest vertex id). Every piece vertex is a parent vertex or a cut point
(1 - t) e_i + t e_j on a parent edge, so a piece's signed volume share is det of its barycentric rows: a multilinear
polynomial in the cut parameters t. A multilinear polynomial is a convex combination (positive weights inside the cube) of
its values at the corners of {0, 1}^n, so it is positive on the open cube (0, 1)^n iff it is >= 0 at every corner and > 0
at one. The script checks, in exact rational arithmetic, for all 50 sign patterns of the 4 parent vertices (+, -, 0 with
both signs present), all orders of the parent ids and of the cut point ids (cut points are always newer, so larger):
  - each piece, oriented by its sign at t = 1/2 (what AddPiece does), is >= 0 at every corner and > 0 at one;
  - the oriented shares add up to 1 at every corner, hence everywhere (the pieces fill the parent exactly).
With the touch rule every cut point has t in [d, 1 - d], d about 1e-8, so every piece has a positive volume.
Result (2026-12-19): 50 patterns, 6048 configurations, 29376 pieces, no failure. Run: python scripts/cut_validity_check.py
"""
from fractions import Fraction as F
from itertools import permutations, product

def det4(m):
    # Laplace expansion, exact
    def det3(a):
        return (a[0][0]*(a[1][1]*a[2][2]-a[1][2]*a[2][1]) - a[0][1]*(a[1][0]*a[2][2]-a[1][2]*a[2][0])
                + a[0][2]*(a[1][0]*a[2][1]-a[1][1]*a[2][0]))
    s = 0
    for c in range(4):
        minor = [[m[r][k] for k in range(4) if k != c] for r in range(1, 4)]
        s += (-1)**c * m[0][c] * det3(minor)
    return s

def pyramid(out, apex, q0, q1, q2, q3):
    if min(q0, q2) < min(q1, q3): out += [(apex, q0, q1, q2), (apex, q0, q2, q3)]
    else: out += [(apex, q1, q2, q3), (apex, q1, q3, q0)]

def prism(out, a0, a1, a2, b0, b1, b2):
    a = [a0, a1, a2]; b = [b0, b1, b2]
    best = min(range(3), key=lambda i: a[i]); bestB = min(range(3), key=lambda i: b[i])
    if b[bestB] < a[best]: a, b = b, a; best = bestB
    s0, s1, s2 = a[best], a[(best+1) % 3], a[(best+2) % 3]
    t0, t1, t2 = b[best], b[(best+1) % 3], b[(best+2) % 3]
    out.append((s0, t0, t1, t2))
    if min(s1, t2) < min(s2, t1): out += [(s0, s1, s2, t2), (s0, s1, t2, t1)]
    else: out += [(s0, s1, s2, t1), (s0, s2, t2, t1)]

def pieces(signs, pid, mid):
    """signs: sign of each parent vertex (+1, -1, 0); pid: ids of parent vertices; mid(i, j): id of the cut point on edge i-j."""
    v = list(range(4))
    plus = [i for i in v if signs[i] > 0]; minus = [i for i in v if signs[i] < 0]; zero = [i for i in v if signs[i] == 0]
    P = lambda i: pid[i]
    out = []
    if len(plus) == 1 and len(minus) == 1:
        a, b = plus[0], minus[0]; m = mid(a, b)
        out += [(P(a), m, P(zero[0]), P(zero[1])), (m, P(b), P(zero[0]), P(zero[1]))]
    elif len(plus) == 2 and len(minus) == 2:
        a1, a2 = plus; b1, b2 = minus
        m11, m12, m21, m22 = mid(a1, b1), mid(a1, b2), mid(a2, b1), mid(a2, b2)
        prism(out, P(a1), m11, m12, P(a2), m21, m22)
        prism(out, P(b1), m11, m21, P(b2), m12, m22)
    else:
        if len(plus) == 1: r, others = plus[0], minus
        else: r, others = minus[0], plus
        if len(others) == 2:
            p, q = others; z = zero[0]
            m1, m2 = mid(r, p), mid(r, q)
            out.append((P(r), m1, m2, P(z)))
            pyramid(out, P(z), m1, P(p), P(q), m2)
        else:
            p1, p2, p3 = others
            m1, m2, m3 = mid(r, p1), mid(r, p2), mid(r, p3)
            out.append((P(r), m1, m2, m3))
            prism(out, P(p1), P(p2), P(p3), m1, m2, m3)
    return out

patterns = set()
for s in product([1, -1, 0], repeat=4):
    if 1 in s and -1 in s: patterns.add(s)
checked = pieces_checked = 0; failures = []
for s in sorted(patterns):
    cut = [(i, j) for i in range(4) for j in range(i+1, 4) if s[i] * s[j] == -1]
    for pp in permutations(range(4)):                 # order of the parent vertex ids
        for mp in permutations(range(len(cut))):      # order of the cut point ids (all newer)
            pid = list(pp)
            mids = {cut[k]: 10 + mp[k] for k in range(len(cut))}
            def mid(i, j): return mids[(min(i, j), max(i, j))]
            pcs = pieces(s, pid, mid)
            index = {pid[i]: i for i in range(4)}
            edge_of = {m: e for e, m in mids.items()}
            def row(u, tau):
                r = [F(0)] * 4
                if u in index: r[index[u]] = F(1); return r
                i, j = edge_of[u]; t = tau[cut.index((i, j))]
                r[i] = 1 - t; r[j] = t; return r
            half = [F(1, 2)] * len(cut)
            orient = [1 if det4([row(u, half) for u in pc]) > 0 else -1 for pc in pcs]
            if any(det4([row(u, half) for u in pc]) == 0 for pc in pcs): failures.append((s, pp, mp, "zero at 1/2"))
            for corner in product([F(0), F(1)], repeat=len(cut)):
                vals = [o * det4([row(u, list(corner)) for u in pc]) for o, pc in zip(orient, pcs)]
                if min(vals) < 0: failures.append((s, pp, mp, corner, "negative"))
                if sum(vals) != 1: failures.append((s, pp, mp, corner, "sum", sum(vals)))
            # strictly positive inside: some corner value > 0 for every piece
            for o, pc in zip(orient, pcs):
                if all(o * det4([row(u, list(c)) for u in pc]) <= 0 for c in product([F(0), F(1)], repeat=len(cut))):
                    failures.append((s, pp, mp, "never positive"))
            checked += 1; pieces_checked += len(pcs)
print(f"sign patterns {len(patterns)}, configurations (patterns x id orders) {checked}, pieces {pieces_checked}, failures {len(failures)}")
for f in failures[:5]: print(f)
