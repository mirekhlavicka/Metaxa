"""Makes a closed Stanford bunny STL from the Stanford 3D Scanning Repository's reconstruction.

Source: https://graphics.stanford.edu/data/3Dscanrep/ (bunny.tar.gz -> bunny/reconstruction/bun_zipper.ply), the mesh of
Turk and Levoy, "Zippered polygon meshes from range images", SIGGRAPH 1994. The repository allows research use with
acknowledgement of the Stanford Computer Graphics Laboratory.

The reconstruction has holes in its base. Each hole (a boundary loop) is closed by ear clipping of the loop projected
onto its best-fit plane (a fan from the centre folded over in a non-convex hole and made the sign jump below the base),
oriented against the loop's triangles, so the mesh becomes closed and consistently oriented. The axes are
turned from y-up to z-up (x' = -x, y' = z, z' = y, a rotation), the pose of the earlier bunny.stl. Units stay metres.

Run:  scripts/.venv/Scripts/python.exe scripts/stanford_bunny.py bun_zipper.ply out.stl
"""
import struct
import sys
from collections import defaultdict

import numpy as np


def read_ply(path):
    lines = open(path, encoding="latin-1").read().splitlines()
    nv = int(next(l for l in lines if l.startswith("element vertex")).split()[2])
    nf = int(next(l for l in lines if l.startswith("element face")).split()[2])
    s = lines.index("end_header") + 1
    v = np.array([list(map(float, l.split()[:3])) for l in lines[s:s + nv]])
    f = np.array([list(map(int, l.split()[1:4])) for l in lines[s + nv:s + nv + nf]])
    return v, f


def boundary_loops(f):
    """Directed boundary edges (a -> b as in their triangle) chained into loops."""
    count = defaultdict(int)
    for t in f:
        for k in range(3):
            a, b = int(t[k]), int(t[(k + 1) % 3])
            count[(min(a, b), max(a, b))] += 1
    bad = [e for e, c in count.items() if c > 2]
    if bad:
        sys.exit(f"{len(bad)} non-manifold edges")
    nxt = {}
    for t in f:
        for k in range(3):
            a, b = int(t[k]), int(t[(k + 1) % 3])
            if count[(min(a, b), max(a, b))] == 1:
                if a in nxt:
                    sys.exit(f"boundary vertex {a} with two outgoing edges")
                nxt[a] = b
    loops, seen = [], set()
    for start in nxt:
        if start in seen:
            continue
        loop, a = [], start
        while a not in seen:
            seen.add(a)
            loop.append(a)
            a = nxt[a]
        loops.append(loop)
    return loops


def ear_clip(points2d, ids):
    """Triangulates a simple polygon (counter-clockwise in 2D) by ear clipping; returns triangles of ids."""
    idx = list(range(len(ids)))
    tris = []

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    while len(idx) > 3:
        best = None
        for k in range(len(idx)):
            i0, i1, i2 = idx[k - 1], idx[k], idx[(k + 1) % len(idx)]
            a, b, c = points2d[i0], points2d[i1], points2d[i2]
            if cross(a, b, c) <= 1e-18:
                continue                                   # reflex or flat corner
            if any(cross(a, b, points2d[j]) > 0 and cross(b, c, points2d[j]) > 0 and cross(c, a, points2d[j]) > 0
                   for j in idx if j not in (i0, i1, i2)):
                continue                                   # another vertex inside: not an ear
            # prefer the best-shaped ear (largest smallest angle proxy: area / longest edge^2)
            e = max(np.sum((a - b) ** 2), np.sum((b - c) ** 2), np.sum((c - a) ** 2))
            score = cross(a, b, c) / e
            if best is None or score > best[0]:
                best = (score, k)
        if best is None:
            sys.exit("ear clipping failed (polygon not simple in its plane)")
        k = best[1]
        tris.append((ids[idx[k - 1]], ids[idx[k]], ids[idx[(k + 1) % len(idx)]]))
        idx.pop(k)
    tris.append(tuple(ids[i] for i in idx))
    return tris


def main():
    src, dst = sys.argv[1], sys.argv[2]
    v, f = read_ply(src)
    loops = boundary_loops(f)
    print(f"{len(v)} vertices, {len(f)} triangles, {len(loops)} holes of {sorted(len(l) for l in loops)} edges")
    v = list(map(tuple, v))
    tris = [tuple(map(int, t)) for t in f]
    v = np.array(v)
    for loop in loops:
        rev = loop[::-1]                               # the loop's triangles have a -> b: the fill runs b -> a
        p = v[rev]
        c = p.mean(axis=0)
        n = np.zeros(3)                                # Newell normal of the reversed loop = normal of the fill
        for k in range(len(p)):
            q, r = p[k], p[(k + 1) % len(p)]
            n += np.array([(q[1] - r[1]) * (q[2] + r[2]), (q[2] - r[2]) * (q[0] + r[0]), (q[0] - r[0]) * (q[1] + r[1])])
        n /= np.linalg.norm(n)
        u = np.cross(n, [1.0, 0, 0] if abs(n[0]) < 0.9 else [0, 1.0, 0])
        u /= np.linalg.norm(u)
        w = np.cross(n, u)                             # (u, w, n) right-handed: the reversed loop is counter-clockwise
        p2 = np.stack([(p - c) @ u, (p - c) @ w], axis=1)
        tris += ear_clip(p2, rev)
    v = np.stack([-v[:, 0], v[:, 2], v[:, 1]], axis=1)  # y-up -> z-up (a rotation: orientation kept)
    if boundary_loops(np.array(tris)):
        sys.exit("still open")
    with open(dst, "wb") as out:
        out.write(b"Stanford bunny (Stanford 3D Scanning Repository), holes closed".ljust(80, b" "))
        out.write(struct.pack("<I", len(tris)))
        for a, b, c in tris:
            p, q, r = v[a], v[b], v[c]
            n = np.cross(q - p, r - p)
            n = n / (np.linalg.norm(n) or 1)
            out.write(struct.pack("<12fH", *n, *p, *q, *r, 0))
    vol = sum(np.dot(v[a], np.cross(v[b], v[c])) for a, b, c in tris) / 6
    print(f"written {dst}: {len(tris)} triangles, volume {vol:.6g} (positive = outward)")


if __name__ == "__main__":
    main()
