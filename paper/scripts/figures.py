"""Tables and figures of the paper from paper/data (written by scripts/Experiments).

Run from paper/:  scripts/.venv/Scripts/python.exe scripts/figures.py [names...]
Writes figures/*.pdf and tables/*.tex. Names: tables, meshes, quality, scaling, modes, refine, reveal, refineconv, bunny, newtables, adapt, adaptconv,
adapttable, new, femconv, femtable, femadapt, fem, angles, gallery, gallerytable, screw (default: all).
"""
import sys
from pathlib import Path

import numpy as np
import pandas as pd
import matplotlib
import matplotlib.ticker

matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.colors import LightSource  # noqa: F401  (kept for experiments with shading)
from mpl_toolkits.mplot3d.art3d import Poly3DCollection

ROOT = Path(__file__).resolve().parent.parent
DATA, FIG, TAB = ROOT / "data", ROOT / "figures", ROOT / "tables"
FIG.mkdir(exist_ok=True)
TAB.mkdir(exist_ok=True)

TEXTWIDTH = 16.0 / 2.54          # article, 25 mm margins on A4: 160 mm
plt.rcParams.update({
    "text.usetex": False,
    "mathtext.fontset": "cm",
    "font.family": "serif",
    "font.serif": ["CMU Serif", "Computer Modern Roman", "DejaVu Serif"],
    "font.size": 8,
    "axes.titlesize": 8,
    "axes.labelsize": 8,
    "legend.fontsize": 7,
    "xtick.labelsize": 7,
    "ytick.labelsize": 7,
    "pdf.fonttype": 42,
    "savefig.dpi": 300,
})

BOX = {0: "x", 1: "x", 2: "y", 3: "y", 4: "z", 5: "z"}
BOX_FIRST = 58


# ------------------------------------------------------------------------------------------------ mesh files

def read_mesh(name):
    """Mesh file written by Experiments (WriteMesh): vertices, tetrahedra with quality, faces with surface."""
    lines = (DATA / "meshes" / f"{name}.txt").read_text().splitlines()
    i = 0
    out = {}
    while i < len(lines):
        line = lines[i]
        if line.startswith("#") or not line.strip():
            i += 1
            continue
        key, count = line.split()[0], int(line.split()[1])
        block = lines[i + 1:i + 1 + count]
        if key == "labels":
            out["labels"] = {int(l.split(" ", 1)[0]): l.split(" ", 1)[1] for l in block}
        else:
            out[key] = np.array([l.split() for l in block], dtype=float) if count else np.zeros((0, 4))
        i += 1 + count
    v = out["vertices"]
    t = out["tetrahedra"]
    f = out["faces"]
    return {
        "xyz": v[:, :3],
        "flags": v[:, 3].astype(np.uint64),
        "tets": t[:, :4].astype(int),
        "q": t[:, 4],
        "dmin": t[:, 5],
        "dmax": t[:, 6],
        "faces": f[:, :3].astype(int),
        "surface": f[:, 3].astype(int),
        "labels": out.get("labels", {}),
    }


def clipped_faces(m, axis=1, keep_above=0.0):
    """Boundary of the tetrahedra whose centroid has coordinate `axis` >= keep_above.
    Returns (triangles (n,3) vertex ids, surface id per triangle or -2 for faces on the clip)."""
    tets, xyz = m["tets"], m["xyz"]
    centroid = xyz[tets].mean(axis=1)
    sel = tets[centroid[:, axis] >= keep_above]
    faces = np.concatenate([sel[:, [1, 2, 3]], sel[:, [0, 2, 3]], sel[:, [0, 1, 3]], sel[:, [0, 1, 2]]])
    key = np.sort(faces, axis=1)
    _, inv, counts = np.unique(key, axis=0, return_inverse=True, return_counts=True)
    single = counts[inv.ravel()] == 1
    faces, key = faces[single], key[single]
    # surface of the original boundary faces
    bkey = np.sort(m["faces"], axis=1)
    lookup = {tuple(k): s for k, s in zip(bkey, m["surface"])}
    surf = np.array([lookup.get(tuple(k), -2) for k in key])
    return faces, surf


SURFACE_COLOURS = ["#4C72B0", "#DD8452", "#55A868", "#C44E52", "#8172B3", "#937860", "#DA8BC3",
                   "#8C8C8C", "#CCB974", "#64B5CD"]


def surface_colour(s, order):
    if s == -2:
        return np.array([0.86, 0.86, 0.86])          # clip plane
    if s < 0:
        return np.array([0.6, 0.6, 0.6])
    return np.array(matplotlib.colors.to_rgb(SURFACE_COLOURS[order.get(s, 0) % len(SURFACE_COLOURS)]))


def draw_mesh(ax, m, faces, surf, elev=22, azim=-58, quality=None, edge_alpha=0.55, lw=0.12, zoom=1.45):
    """Faces shaded by a headlight; colour by surface (or by `quality` per face if given)."""
    xyz = m["xyz"]
    tri = xyz[faces]
    n = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
    n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-300
    e, a = np.radians(elev), np.radians(azim)
    view = np.array([np.cos(e) * np.cos(a), np.cos(e) * np.sin(a), np.sin(e)])
    light = view + np.array([0.3, 0.0, 0.5])
    light /= np.linalg.norm(light)
    shade = 0.45 + 0.55 * np.abs(n @ light)
    order = {s: i for i, s in enumerate(sorted(set(int(s) for s in surf if s >= 0)))}
    if quality is None:
        base = np.array([surface_colour(int(s), order) for s in surf])
    else:
        base = plt.get_cmap("viridis")(quality)[:, :3]
    colours = np.clip(base * shade[:, None], 0, 1)
    pc = Poly3DCollection(tri, facecolors=colours, edgecolors=(0.1, 0.1, 0.1, edge_alpha), linewidths=lw)
    pc.set_rasterized(True)
    ax.add_collection3d(pc)
    lo, hi = xyz.min(axis=0), xyz.max(axis=0)
    c, r = (lo + hi) / 2, (hi - lo).max() / 2
    ax.set_xlim(c[0] - r, c[0] + r)
    ax.set_ylim(c[1] - r, c[1] + r)
    ax.set_zlim(c[2] - r, c[2] + r)
    ax.set_box_aspect((1, 1, 1), zoom=zoom)
    ax.view_init(elev=elev, azim=azim)
    ax.set_axis_off()
    ax.set_proj_type("ortho")


# ------------------------------------------------------------------------------------------------ figures

GALLERY = [  # name, title, clip axis (None: whole boundary), elev, azim, zoom
    ("union-cut-by-a-plane", "union of two balls cut by a plane", 1, 24, -40, 1.45),
    ("cube-with-three-bores-not", "cube and not three bores", 1, 22, -55, 1.0),
    ("pipe-tee", "pipe tee (union of two cylinders)", 1, 22, -50, 1.3),
    ("bracket-with-a-hole", "bracket with a hole", 1, 22, -55, 1.05),
    ("sphere-with-a-curved-cut-and-a-rod", "ball cut by a curved surface, with a rod", None, 20, -70, 1.2),
    ("gyroid", r"gyroid sheet $|g|<0.4$", None, 25, -55, 0.95),
]


def fig_meshes():
    """Gallery: each domain clipped at y = 0, boundary coloured by surface, cut faces grey."""
    fig = plt.figure(figsize=(TEXTWIDTH, TEXTWIDTH * 1.02))
    for k, (name, title, clip, elev, azim, zoom) in enumerate(GALLERY):
        m = read_mesh(f"{name}-quality")
        if clip is None:
            faces, surf = m["faces"], m["surface"]
        else:
            faces, surf = clipped_faces(m, axis=clip, keep_above=0.0)
        ax = fig.add_subplot(3, 2, k + 1, projection="3d")
        draw_mesh(ax, m, faces, surf, elev=elev, azim=azim, lw=0.08, zoom=zoom)
        ax.set_title(f"({chr(97 + k)}) {title}", pad=-4)
    fig.subplots_adjust(left=0, right=1, bottom=0, top=0.97, wspace=0, hspace=0.04)
    fig.savefig(FIG / "meshes.pdf")
    plt.close(fig)


NONQUADRIC = [  # name, title, clip axis (None: whole boundary), elev, azim, zoom
    ("half-heart-on-three-legs", "half heart (degree 6) on three legs,\nminus a superball", None, 18, -60, 1.25),
    ("heart-with-a-spike", "heart (degree 6) cut flat,\nwith a paraboloid spike", None, 18, -35, 1.25),
    ("superballs", r"superballs $|x|^5+|y|^5+|z|^5<r^5$", None, 30, -55, 1.2),
    ("schwarz-p-in-a-ball", "Schwarz P-like surface in a ball,\ncut by a plane", None, 25, -55, 1.15),
    ("helical-pipe", "pipe winding along a helix\n(trigonometric in $z$)", 1, 18, -60, 1.25),
    ("torus-with-sixteen-grooves", "torus with sixteen meridian grooves\n(17 quartic leaves)", None, 40, -60, 1.25),
]


def fig_gallery():
    """Non-quadric leaves: examples of the web application, quality mode, boundary coloured by surface."""
    fig = plt.figure(figsize=(TEXTWIDTH, TEXTWIDTH * 1.08))
    for k, (name, title, clip, elev, azim, zoom) in enumerate(NONQUADRIC):
        refined = (DATA / "meshes" / f"{name}-quality-refined.txt").exists()
        m = read_mesh(f"{name}-quality-refined" if refined else f"{name}-quality")
        if clip is None:
            faces, surf = m["faces"], m["surface"]
        else:
            faces, surf = clipped_faces(m, axis=clip, keep_above=0.0)
        ax = fig.add_subplot(3, 2, k + 1, projection="3d")
        draw_mesh(ax, m, faces, surf, elev=elev, azim=azim, lw=0.06, zoom=zoom)
        ax.set_title(f"({chr(97 + k)}) {title}", pad=-6)
    fig.subplots_adjust(left=0, right=1, bottom=0, top=0.96, wspace=0, hspace=0.08)
    fig.savefig(FIG / "gallery.pdf")
    plt.close(fig)


def table_gallery():
    """Non-quadric examples (gallery.csv): both modes, volume against the exact value or a finer lattice."""
    c = pd.read_csv(DATA / "gallery.csv")
    rows = []
    for name, g in c.groupby("case", sort=False):
        f, q = g[g["mode"] == "fast"].iloc[0], g[g["mode"] == "quality"].iloc[0]
        vol = "--" if pd.isna(f["volume_error"]) else f"{100 * f['volume_error']:.2f}"
        if not pd.isna(f["volume_error"]) and pd.isna(f["ref_factor"]):
            vol += "$^*$"
        rows.append(
            f"{name} & {int(f['leaves'])} & {int(q['genus'])} & {int(f['tets']):,} & "
            f"{fmt(f['min_q'])} & {f['min_dih']:.0f}--{f['max_dih']:.0f} & {f['min_tri_angle']:.0f} & "
            f"{fmt(q['min_q'])} & {q['min_dih']:.0f}--{q['max_dih']:.0f} & {q['min_tri_angle']:.0f} & {int(q['tri_below30'])} & "
            f"{vol} & {f['ms']:.0f} & {q['ms']:.0f} \\\\".replace(",", "\\,"))
    tex = r"""\begin{tabular}{@{}lrrr rrr rrrr rrr@{}}
\toprule
 & & & & \multicolumn{3}{c}{fast mode} & \multicolumn{4}{c}{quality mode} & & \multicolumn{2}{c}{time [ms]}\\
\cmidrule(lr){5-7}\cmidrule(lr){8-11}\cmidrule(lr){13-14}
domain & $m$ & genus & tets & $\eta_{\min}$ & dihedral & $\theta_\triangle$ & $\eta_{\min}$ & dihedral & $\theta_\triangle$ & ${<}30^\circ$ & vol.\,\% & fast & qual.\\
\midrule
""" + "\n".join(rows) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "gallery.tex").write_text(tex, encoding="utf-8")


def fig_modes():
    """Fast and quality mode: the boundary of one domain coloured by triangle quality."""
    fig = plt.figure(figsize=(TEXTWIDTH, TEXTWIDTH * 0.42))
    for k, mode in enumerate(["fast", "quality"]):
        m = read_mesh(f"union-cut-by-a-plane-{mode}")
        faces, surf = m["faces"], m["surface"]
        xyz = m["xyz"][faces]
        l2 = ((xyz[:, 1] - xyz[:, 0]) ** 2).sum(1) + ((xyz[:, 2] - xyz[:, 1]) ** 2).sum(1) + ((xyz[:, 0] - xyz[:, 2]) ** 2).sum(1)
        area = 0.5 * np.linalg.norm(np.cross(xyz[:, 1] - xyz[:, 0], xyz[:, 2] - xyz[:, 0]), axis=1)
        tq = 4 * np.sqrt(3) * area / l2
        ax = fig.add_subplot(1, 3, k + 1, projection="3d")
        draw_mesh(ax, m, faces, surf, elev=28, azim=-62, quality=np.clip((tq - 0.5) / 0.5, 0, 1))
        ax.set_title(f"({chr(97 + k)}) {mode} mode", pad=-4)
    ax = fig.add_subplot(1, 3, 3)
    for mode, col in [("fast", "#DD8452"), ("quality", "#4C72B0")]:
        m = read_mesh(f"union-cut-by-a-plane-{mode}")
        xyz = m["xyz"][m["faces"]]
        ang = []
        for i in range(3):
            u = xyz[:, (i + 1) % 3] - xyz[:, i]
            w = xyz[:, (i + 2) % 3] - xyz[:, i]
            ang.append(np.degrees(np.arccos(np.clip((u * w).sum(1) / np.linalg.norm(u, axis=1) / np.linalg.norm(w, axis=1), -1, 1))))
        amin = np.min(ang, axis=0)
        ax.hist(amin, bins=np.arange(15, 61, 2.5), histtype="step", lw=1.2, color=col, label=mode)
    ax.set_xlabel("smallest boundary angle [°]")
    ax.set_ylabel("triangles")
    ax.legend(frameon=False)
    ax.set_title("(c) smallest triangle angles")
    fig.subplots_adjust(left=0.0, right=0.97, bottom=0.2, top=0.9, wspace=0.3)
    fig.colorbar(plt.cm.ScalarMappable(cmap="viridis", norm=matplotlib.colors.Normalize(0.5, 1.0)),
                 ax=fig.axes[:2], orientation="horizontal", fraction=0.04, pad=0.02, aspect=40,
                 label=r"boundary triangle quality $\eta_\triangle$")
    fig.savefig(FIG / "modes.pdf")
    plt.close(fig)


def fig_quality():
    """Distributions of mean ratio and dihedral angles over the gallery meshes (both modes)."""
    fig, axs = plt.subplots(1, 2, figsize=(TEXTWIDTH, TEXTWIDTH * 0.3))
    for mode, col in [("fast", "#DD8452"), ("quality", "#4C72B0")]:
        q, dmin, dmax = [], [], []
        for name, *_ in GALLERY:
            m = read_mesh(f"{name}-{mode}")
            q.append(m["q"]); dmin.append(m["dmin"]); dmax.append(m["dmax"])
        q, dmin, dmax = np.concatenate(q), np.concatenate(dmin), np.concatenate(dmax)
        axs[0].hist(q, bins=np.linspace(0.3, 1, 57), histtype="step", lw=1.1, color=col, label=mode, log=True)
        axs[1].hist(dmin, bins=np.arange(0, 181, 2.5), histtype="step", lw=1.1, color=col, log=True, label=f"{mode}, smallest")
        axs[1].hist(dmax, bins=np.arange(0, 181, 2.5), histtype="step", lw=1.1, color=col, ls="--", log=True, label=f"{mode}, largest")
    axs[0].set_xlabel(r"mean ratio $\eta$")
    axs[0].set_ylabel("tetrahedra")
    axs[0].legend(frameon=False, loc="upper left")
    axs[1].set_xlabel("dihedral angle of a tetrahedron [°]")
    axs[1].legend(frameon=False, ncol=2, loc="upper center")
    axs[1].set_ylim(top=axs[1].get_ylim()[1] * 8)
    for ax in axs:
        ax.spines[["top", "right"]].set_visible(False)
    fig.tight_layout()
    fig.savefig(FIG / "quality.pdf")
    plt.close(fig)


def fig_scaling():
    s = pd.read_csv(DATA / "scaling.csv")
    fig, axs = plt.subplots(1, 2, figsize=(TEXTWIDTH, TEXTWIDTH * 0.32))
    colours = {"sphere": "#4C72B0", "torus": "#55A868", "union cut by a plane": "#C44E52", "gyroid": "#8172B3"}
    for case, g in s.groupby("case", sort=False):
        for mode, ls, mk in [("fast", "-", "o"), ("quality", "--", "s")]:
            h = g[g["mode"] == mode]
            axs[0].loglog(h["tets"], h["ms"] / 1000, ls=ls, marker=mk, ms=3, lw=1, color=colours[case],
                          label=case if mode == "fast" else None)
            if h["volume_error"].notna().any() and mode == "fast":
                axs[1].loglog(2 / h["n"], h["volume_error"], marker=mk, ms=3, lw=1, color=colours[case], label=case)
    x = np.array([2e3, 1.5e6])
    axs[0].loglog(x, x * 1.2e-6, color="0.5", lw=0.8, ls=":")
    axs[0].text(4e5, 4e5 * 1.2e-6 * 0.45, "linear", color="0.4", fontsize=7)
    axs[0].set_xlabel("tetrahedra")
    axs[0].set_ylabel("time [s]")
    axs[0].legend(frameon=False, fontsize=6.5)
    hh = np.array([2 / 64, 2 / 8])
    axs[1].loglog(hh, 0.3 * hh ** 2, color="0.5", lw=0.8, ls=":")
    axs[1].text(0.06, 0.3 * 0.06 ** 2 * 0.35, r"$\propto h^2$", color="0.4", fontsize=7)
    axs[1].xaxis.set_minor_formatter(matplotlib.ticker.NullFormatter())
    axs[1].set_xticks([2 / 64, 2 / 32, 2 / 16, 2 / 8], [r"$2/64$", r"$2/32$", r"$2/16$", r"$2/8$"])
    axs[1].set_xlabel(r"cell size $h=2/n$")
    axs[1].set_ylabel("relative volume error")
    axs[1].legend(frameon=False, fontsize=6.5)
    for ax in axs:
        ax.spines[["top", "right"]].set_visible(False)
    fig.tight_layout()
    fig.savefig(FIG / "scaling.pdf")
    plt.close(fig)


# ------------------------------------------------------------------------------------------------ tables

def fmt(x, d=2):
    return "--" if pd.isna(x) else f"{x:.{d}f}"


def table_cases():
    c = pd.read_csv(DATA / "cases.csv")
    rows = []
    for name, g in c.groupby("case", sort=False):
        f, q = g[g["mode"] == "fast"].iloc[0], g[g["mode"] == "quality"].iloc[0]
        vol = "--" if pd.isna(f["volume_error"]) else f"{100 * f['volume_error']:.2f}"
        rows.append(
            f"{name} & {int(f['n'])} & {int(f['leaves'])} & {int(f['tets']):,} & "
            f"{fmt(f['min_q'])} & {fmt(f['mean_q'])} & {f['min_dih']:.0f}--{f['max_dih']:.0f} & {f['min_tri_angle']:.0f} & "
            f"{fmt(q['min_q'])} & {q['min_dih']:.0f}--{q['max_dih']:.0f} & {q['min_tri_angle']:.0f} & {int(q['tri_below30'])} & "
            f"{vol} & {f['ms']:.0f} & {q['ms']:.0f} \\\\".replace(",", "\\,"))
    body = "\n".join(rows)
    tex = r"""\begin{tabular}{@{}lrrr rrrr rrrr rrr@{}}
\toprule
 & & & & \multicolumn{4}{c}{fast mode} & \multicolumn{4}{c}{quality mode} & & \multicolumn{2}{c}{time [ms]}\\
\cmidrule(lr){5-8}\cmidrule(lr){9-12}\cmidrule(lr){14-15}
domain & $n$ & $m$ & tets & $\eta_{\min}$ & $\bar\eta$ & dihedral & $\theta_\triangle$ & $\eta_{\min}$ & dihedral & $\theta_\triangle$ & ${<}30^\circ$ & vol.\,\% & fast & qual.\\
\midrule
""" + body + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "cases.tex").write_text(tex, encoding="utf-8")


def table_ablation():
    a = pd.read_csv(DATA / "ablation.csv")
    rows = []
    names = {"placement": "placement only", "smoothing": "+ smoothing", "full": "+ flips and collapses"}
    for mode in ["fast", "quality"]:
        for variant in ["placement", "smoothing", "full"]:
            g = a[(a["mode"] == mode) & (a["variant"] == variant)]
            rows.append(f"{mode if variant == 'placement' else ''} & {names[variant]} & {g['min_q'].min():.2f} & "
                        f"{g['min_q'].median():.2f} & {g['mean_q'].mean():.3f} & {g['min_dih'].min():.1f} & "
                        f"{g['max_dih'].max():.1f} & {int(g['dih_below10'].sum())} & {int(g['dih_above165'].sum())} & "
                        f"{g['min_tri_angle'].median():.1f} & {int(g['tri_below30'].sum())} & "
                        f"{int(g['vertices'].sum()):,} & {g['ms'].sum() / 1000:.1f} \\\\".replace(",", "\\,"))
        if mode == "fast":
            rows.append(r"\midrule")
    tex = r"""\begin{tabular}{@{}llrrrrrrrrrrr@{}}
\toprule
mode & stages & \multicolumn{2}{c}{$\eta_{\min}$} & $\bar\eta$ & \multicolumn{2}{c}{dihedral [°]} & ${<}10^\circ$ & ${>}165^\circ$ & $\theta_\triangle$ & ${<}30^\circ$ & vertices & time [s]\\
\cmidrule(lr){3-4}\cmidrule(lr){6-7}
 & & worst & median & mean & min & max & tets & tets & median & triangles & total & total\\
\midrule
""" + "\n".join(rows) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "ablation.tex").write_text(tex, encoding="utf-8")


def table_alpha():
    """Snapping threshold: fast mode over 8 values (alpha.csv), quality mode for alpha >= 0.25 (alpha2.csv);
    17 test domains, sums and worst values over all of them."""
    a = pd.read_csv(DATA / "alpha.csv")
    std = pd.read_csv(DATA / "cases.csv")[["case", "n"]].drop_duplicates()
    a2 = pd.read_csv(DATA / "alpha2.csv").merge(std, on=["case", "n"])
    rows = []
    for alpha, g in a.groupby("alpha"):
        p, f = g[g["variant"] == "placement"], g[g["variant"] == "full"]
        q = a2[(a2["mode"] == "quality") & np.isclose(a2["alpha"], alpha)]
        qcols = (f"{q['min_q'].min():.2f} & {int(q['tri_below30'].sum())} & {q['min_tri_angle'].min():.1f}"
                 if len(q) else "-- & -- & --")
        rows.append(f"{alpha:.2f} & {p['min_q'].median():.2f} & {int(p['dih_below10'].sum())} & "
                    f"{f['min_q'].min():.2f} & {f['min_dih'].min():.1f} & {int(f['tri_below30'].sum())} & "
                    f"{int(f['vertices'].sum()):,} & {f['ms'].sum() / 1000:.2f} & {qcols} \\\\".replace(",", "\\,"))
    tex = r"""\begin{tabular}{@{}r rr rrrrr rrr@{}}
\toprule
 & \multicolumn{2}{c}{placement only} & \multicolumn{5}{c}{fast mode} & \multicolumn{3}{c}{quality mode}\\
\cmidrule(lr){2-3}\cmidrule(lr){4-8}\cmidrule(lr){9-11}
$\alpha$ & med.\ $\eta_{\min}$ & ${<}10^\circ$ & $\eta_{\min}$ & dihedral & tri.\ ${<}30^\circ$ & vertices & time [s] & $\eta_{\min}$ & tri.\ ${<}30^\circ$ & $\theta_\triangle$\\
\midrule
""" + "\n".join(rows) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "alpha.tex").write_text(tex, encoding="utf-8")


def table_expressions():
    e = pd.read_csv(DATA / "expressions.csv")
    names = {0: "sphere", 1: "torus", 2: "gyroid", 3: "cone"}
    rows = []
    for i, r in e.iterrows():
        rows.append(f"{names.get(i, '')} & \\texttt{{{r['formula']}}} & {r['compiled_ns']:.0f} & {r['ncalc_ns']:.0f} & {r['ratio']:.0f} \\\\")
    tex = r"""\begin{tabular}{@{}llrrr@{}}
\toprule
 & formula & compiled [ns] & NCalc [ns] & ratio\\
\midrule
""" + "\n".join(rows) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "expressions.tex").write_text(tex, encoding="utf-8")


def tables():
    table_expressions()
    table_cases()
    table_ablation()
    table_alpha()



# ------------------------------------------------------------------------------------------------ vector details

def view_basis(elev, azim):
    e, a = np.radians(elev), np.radians(azim)
    d = np.array([np.cos(e) * np.cos(a), np.cos(e) * np.sin(a), np.sin(e)])   # towards the viewer
    right = np.array([-np.sin(a), np.cos(a), 0.0])
    up = np.cross(d, right)
    return d, right, up


def draw_vector(ax, m, centre, radius, elev, azim, lw=0.25, curve_lw=1.1, colours=None, face_colours=None):
    """Boundary faces near `centre` (within `radius`), front faces only, painter's order, as 2D vector
    polygons. Curve edges (two faces of different surfaces) are drawn bold. `face_colours`: an RGB colour per boundary
    face (instead of the colour of its surface)."""
    xyz, faces, surf = m["xyz"], m["faces"], m["surface"]
    d, right, up = view_basis(elev, azim)
    tri = xyz[faces]
    n = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
    n /= np.linalg.norm(n, axis=1, keepdims=True) + 1e-300
    cen = tri.mean(axis=1)
    off = cen - centre
    near = np.hypot(off @ right, off @ up) < radius * 1.6     # in the picture plane
    front = n @ d > 0
    sel = np.where(near & front)[0]
    sel = sel[np.argsort(cen[sel] @ d)]                       # far first
    p2 = np.stack([xyz @ right, xyz @ up], axis=1)
    light = d + 0.35 * up + 0.25 * right
    light /= np.linalg.norm(light)
    order = {s: i for i, s in enumerate(sorted(set(int(x) for x in surf if x >= 0)))}
    items = []                                                # (depth, polygon, face colour, edge colour, width)
    for f in sel:
        if face_colours is not None:
            base = np.asarray(face_colours[f], dtype=float)
        else:
            base = surface_colour(int(surf[f]), order) if colours is None else colours[order.get(int(surf[f]), 0)]
            base = np.array(matplotlib.colors.to_rgb(base))
        shade = 0.55 + 0.45 * max(0.0, n[f] @ light)
        items.append((cen[f] @ d, p2[faces[f]], (*np.clip(0.25 + 0.75 * base * shade, 0, 1), 1.0),
                      (0.15, 0.15, 0.15, 1.0), lw))
    # curve edges (two boundary faces of different surfaces), drawn in depth order with the faces
    shown = set(sel.tolist())
    edges = {}
    for f in range(len(faces)):
        for k in range(3):
            a, b = sorted((faces[f][k], faces[f][(k + 1) % 3]))
            edges.setdefault((a, b), []).append(f)
    # a curve edge is drawn on top unless its midpoint is behind a shown face (2D point in triangle, depth)
    T = p2[faces[sel]]                                         # (k, 3, 2)
    Tz = (xyz[faces[sel]] @ d)                                 # (k, 3)
    segs = []
    for (a, b), fs in edges.items():
        if not (len(fs) == 2 and surf[fs[0]] != surf[fs[1]] and (fs[0] in shown or fs[1] in shown)):
            continue
        q = 0.5 * (p2[a] + p2[b])
        qz = 0.5 * (xyz[a] + xyz[b]) @ d
        v0, v1, v2 = T[:, 1] - T[:, 0], T[:, 2] - T[:, 0], q - T[:, 0]
        den = v0[:, 0] * v1[:, 1] - v0[:, 1] * v1[:, 0]
        den = np.where(np.abs(den) < 1e-300, 1e-300, den)
        u = (v2[:, 0] * v1[:, 1] - v2[:, 1] * v1[:, 0]) / den
        w = (v0[:, 0] * v2[:, 1] - v0[:, 1] * v2[:, 0]) / den
        inside = (u > 1e-6) & (w > 1e-6) & (u + w < 1 - 1e-6)
        z = Tz[:, 0] + u * (Tz[:, 1] - Tz[:, 0]) + w * (Tz[:, 2] - Tz[:, 0])
        if not np.any(inside & (z > qz + 1e-3 * radius)):
            segs.append(p2[[a, b]])
    items.sort(key=lambda t: t[0])
    from matplotlib.collections import PolyCollection
    ax.add_collection(PolyCollection([t[1] for t in items], facecolors=[t[2] for t in items],
                                     edgecolors=[t[3] for t in items], linewidths=[t[4] for t in items],
                                     closed=True, joinstyle="round"))
    from matplotlib.collections import LineCollection
    ax.add_collection(LineCollection(segs, colors="black", linewidths=curve_lw, capstyle="round"))
    c2 = np.array([centre @ right, centre @ up])
    ax.set_xlim(c2[0] - radius, c2[0] + radius)
    ax.set_ylim(c2[1] - radius, c2[1] + radius)
    ax.set_aspect("equal")
    ax.set_axis_off()


def boundary_stats(m):
    return f"{len(m['xyz']):,} vertices".replace(",", "\\,")


def fig_refine_detail():
    """Ring cut by a sphere and half thin ring: built mesh and refined mesh, zoomed, full vector."""
    jobs = [("ring-cut-by-a-sphere", "ring cut by a sphere", np.array([0.45, -0.40, 0.0]), 0.30, 28, 35),
            ("half-thin-ring", "half thin ring", np.array([-0.03, -0.6, 0.0]), 0.19, 28, -25)]
    fig, axes = plt.subplots(2, 2, figsize=(TEXTWIDTH, 0.80 * TEXTWIDTH))
    for row, (name, title, centre, radius, elev, azim) in enumerate(jobs):
        for col, stage in enumerate(["build", "refined"]):
            m = read_mesh(f"{name}-{stage}")
            ax = axes[row, col]
            draw_vector(ax, m, centre, radius, elev, azim)
            n = f"{len(m['xyz']):,}".replace(",", "\u2009")
            ax.set_title(f"{title}: {'as built' if stage == 'build' else 'refined'}, {n} vertices")
    fig.tight_layout(pad=0.3)
    fig.savefig(FIG / "refine_detail.pdf")
    plt.close(fig)


def fig_reveal():
    """Ball with a small ball on its surface: without and with reveal (zoom on the small ball)."""
    centre = np.array([0.62, 0.55, 0.58]) * 0.93
    fig, axes = plt.subplots(1, 2, figsize=(TEXTWIDTH, 0.45 * TEXTWIDTH))
    for ax, v in zip(axes, ["off", "reveal"]):
        m = read_mesh(f"ball-with-a-small-ball-{v}")
        draw_vector(ax, m, centre, 0.11, 18, 62)
        ax.set_title("without reveal: the small ball is lost" if v == "off" else "with reveal: the small ball is meshed")
    fig.tight_layout(pad=0.3)
    fig.savefig(FIG / "reveal.pdf")
    plt.close(fig)


def fig_refine_conv():
    """Uniform lattice refinement against curvature refinement: chord deviation and volume error vs vertices."""
    c = pd.read_csv(DATA / "refineconv.csv")
    fig, axes = plt.subplots(1, 2, figsize=(TEXTWIDTH, 0.36 * TEXTWIDTH))
    styles = {("half thin ring", "uniform"): ("C0", "o", "--"), ("half thin ring", "refined"): ("C0", "o", "-"),
              ("torus", "uniform"): ("C3", "s", "--"), ("torus", "refined"): ("C3", "s", "-")}
    for (case, method), g in c.groupby(["case", "method"], sort=False):
        col, mk, ls = styles[(case, method)]
        g = g.sort_values("vertices")
        g = g.drop_duplicates("vertices")
        dev = np.maximum(g["max_surface_dev"], g["max_curve_dev"])
        lab = f"{case}, {'uniform lattice' if method == 'uniform' else 'curvature refinement'}"
        axes[0].loglog(g["vertices"], dev, ls=ls, marker=mk, color=col, ms=3, lw=1, label=lab,
                       mfc="white" if method == "uniform" else col)
        axes[1].loglog(g["vertices"], g["volume_error"].abs(), ls=ls, marker=mk, color=col, ms=3, lw=1, label=lab,
                       mfc="white" if method == "uniform" else col)
    axes[0].set_ylabel(r"largest chord deviation $\delta/L$")
    axes[1].set_ylabel("relative volume error")
    for ax in axes:
        ax.set_xlabel("vertices")
        ax.grid(True, which="major", lw=0.3, alpha=0.5)
    axes[1].legend(loc="lower left", frameon=False)
    fig.tight_layout(pad=0.3)
    fig.savefig(FIG / "refine_conv.pdf")
    plt.close(fig)


def table_refine():
    r = pd.read_csv(DATA / "refine.csv")
    rows = []
    for name, g in r.groupby("case", sort=False):
        b = g[(g["mode"] == "fast") & (g["stage"] == "build")].iloc[0]
        f = g[(g["mode"] == "fast") & (g["stage"] == "refined")].iloc[0]
        q = g[(g["mode"] == "quality") & (g["stage"] == "refined")].iloc[0]
        vol = lambda x: "--" if pd.isna(x) else f"{100 * x:.2f}"
        cdev = lambda x: "--" if x == 0 else f"{x:.3f}"
        rows.append(f"{name} & {int(b['vertices']):,} & {int(f['vertices']):,} & "
                    f"{b['max_surface_dev']:.3f} & {f['max_surface_dev']:.3f} & {cdev(b['max_curve_dev'])} & {cdev(f['max_curve_dev'])} & "
                    f"{vol(b['volume_error'])} & {vol(f['volume_error'])} & "
                    f"{fmt(f['min_q'])} & {f['min_tri_angle']:.0f} & {fmt(q['min_q'])} & {q['min_tri_angle']:.0f} & "
                    f"{f['ms']:.0f} \\\\".replace(",", "\\,"))
    tex = r"""\begin{tabular}{@{}l rr rr rr rr rr rr r@{}}
\toprule
 & \multicolumn{2}{c}{vertices} & \multicolumn{2}{c}{surface $\delta/L$} & \multicolumn{2}{c}{curve $\delta/L$} & \multicolumn{2}{c}{vol.\ error\,\%} & \multicolumn{2}{c}{fast} & \multicolumn{2}{c}{quality} & time\\
\cmidrule(lr){2-3}\cmidrule(lr){4-5}\cmidrule(lr){6-7}\cmidrule(lr){8-9}\cmidrule(lr){10-11}\cmidrule(lr){12-13}
domain & built & refined & built & refined & built & refined & built & refined & $\eta_{\min}$ & $\theta_\triangle$ & $\eta_{\min}$ & $\theta_\triangle$ & [ms]\\
\midrule
""" + "\n".join(rows) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "refine.tex").write_text(tex, encoding="utf-8")


def table_reveal():
    r = pd.read_csv(DATA / "reveal.csv")
    rows = []
    names = {"off": "off", "reveal": "reveal", "curvature": "+ curvature"}
    for name, g in r.groupby("case", sort=False):
        for i, (_, x) in enumerate(g.iterrows()):
            vol = "--" if pd.isna(x["volume_error"]) else ("empty" if x["vertices"] == 0 else f"{100 * x['volume_error']:.2f}")
            q = "--" if x["vertices"] == 0 else fmt(x["min_q"])
            rows.append(f"{name if i == 0 else ''} & {names[x['variant']]} & {int(x['vertices']):,} & {vol} & {q} & "
                        f"{int(x['candidates']):,} & {int(x['splits']):,} & {int(x['evaluations']):,} & "
                        f"{x['reveal_ms']:.0f} & {x['ms']:.0f} \\\\".replace(",", "\\,"))
        rows.append(r"\addlinespace")
    rows = rows[:-1]
    tex = r"""\begin{tabular}{@{}ll rrr rrr rr@{}}
\toprule
domain & reveal & vertices & vol.\,err.\,\% & $\eta_{\min}$ & checked & splits & evaluations & \multicolumn{2}{c}{time [ms]}\\
 & & & & & & & & reveal & total\\
\midrule
""" + "\n".join(rows) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "reveal.tex").write_text(tex, encoding="utf-8")


def table_sdf():
    s = pd.read_csv(DATA / "sdf.csv")
    s = s[s["variant"] == "fast"]
    rows = []
    for (case, n), g in s.groupby(["case", "n"], sort=False):
        x = g.iloc[0]
        tri = "--" if x["triangles"] == 0 else f"{int(x['triangles']):,}"
        vol = "--" if pd.isna(x["volume_error"]) else f"{100 * x['volume_error']:.2f}"
        q = "--" if x["queries"] == 0 else f"{int(x['queries']):,}"
        far = "--" if x["far_skipped"] == 0 else f"{int(x['far_skipped']):,}"
        short = {"bunny cut by a sphere and a plane": "bunny, minus ball, above plane"}.get(case, case)
        rows.append(f"{short} & {tri} & {int(n)} & {int(x['vertices']):,} & {vol} & {fmt(x['min_q'])} & "
                    f"{x['min_tri_angle']:.0f} & {far} & {q} & {x['ms']:.0f} \\\\".replace(",", "\\,"))
    tex = r"""\begin{tabular}{@{}l r r rrrr rrr@{}}
\toprule
domain & triangles & $n$ & vertices & vol.\ error\,\% & $\eta_{\min}$ & $\theta_\triangle$ & far skipped & queries & time [ms]\\
\midrule
""" + "\n".join(rows) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "sdf.tex").write_text(tex, encoding="utf-8")


def fig_bunny():
    """Signed distance to a triangle mesh (bunny) cut by a sphere and a plane, quality mode, 32 cells."""
    m = read_mesh("bunny-cut-quality")
    fig, axes = plt.subplots(1, 2, figsize=(TEXTWIDTH, 0.47 * TEXTWIDTH))
    xyz = m["xyz"]
    c = 0.5 * (xyz.min(axis=0) + xyz.max(axis=0))
    draw_vector(axes[0], m, c, 1.08, 20, -60, lw=0.08, curve_lw=0.8,
                colours=["#4C72B0", "#DD8452", "#55A868"])
    axes[0].set_title(r"$\mathrm{sdf}(\mathrm{bunny})<0$, minus a ball, above a plane")
    draw_vector(axes[1], m, np.array([-0.05, -0.45, -0.05]), 0.58, 20, -60, lw=0.2, curve_lw=1.1,
                colours=["#4C72B0", "#DD8452", "#55A868"])
    axes[1].set_title("detail: the curve where the mesh leaf meets the sphere")
    fig.tight_layout(pad=0.3)
    fig.savefig(FIG / "bunny.pdf")
    plt.close(fig)


# ------------------------------------------------------------------------------------------------ adaptation to g

ADAPT_CASE = "half-ball-peak-at-its-sharp-edge"
HALF_BALL_R = np.sqrt(0.8)


def read_values(name):
    return np.loadtxt(DATA / "meshes" / f"{name}.g.txt")


def half_ball_face_distance(m):
    """Distance of each boundary face's centroid from its exact surface (sphere r^2 = 0.8 or the plane x = 0)."""
    c = m["xyz"][m["faces"]].mean(axis=1)
    sphere = np.array(["x*x" in m["labels"].get(int(s), "") for s in m["surface"]])
    return np.where(sphere, np.abs(np.linalg.norm(c, axis=1) - HALF_BALL_R), np.abs(c[:, 0]))


def level_colours(values, faces, low, high, levels=16):
    """16 levels of viridis, as in the web application: face value = mean of its vertex values."""
    t = np.clip((values[faces].mean(axis=1) - low) / (high - low), 0, 1 - 1e-9)
    q = (np.floor(t * levels) + 0.5) / levels
    return plt.get_cmap("viridis")(q)[:, :3]


def fig_adapt():
    """Half ball with a peak of g at its sharp edge: built and adapted meshes coloured by the levels of g (top), and the
    distance of the boundary faces from the exact surface near the peak, projection against midpoint placement (bottom)."""
    built, proj, mid = (read_mesh(f"{ADAPT_CASE}-adapt-{v}") for v in ("built", "projected", "midpoint"))
    gb, gp = read_values(f"{ADAPT_CASE}-adapt-built"), read_values(f"{ADAPT_CASE}-adapt-projected")
    low, high = min(gb.min(), gp.min()), max(gb.max(), gp.max())
    elev, azim = 20, -62
    fig = plt.figure(figsize=(TEXTWIDTH, 0.98 * TEXTWIDTH))
    gs = fig.add_gridspec(2, 3, width_ratios=[1, 1, 0.06], height_ratios=[1, 1], wspace=0.04, hspace=0.12)
    whole = np.array([-0.45, 0.0, 0.0])
    peak = np.array([0.0, -0.89, 0.0])
    count = lambda m: f"{len(m['xyz']):,}".replace(",", "\u2009")
    for col, (m, g, title) in enumerate([(built, gb, "as built"), (proj, gp, "adapted to $g$")]):
        ax = fig.add_subplot(gs[0, col])
        draw_vector(ax, m, whole, 1.0, elev, azim, lw=0.08, curve_lw=0.7,
                    face_colours=level_colours(g, m["faces"], low, high))
        ax.set_title(f"({'ab'[col]}) {title}, {count(m)} vertices")
    vmax = 3e-3
    norm = matplotlib.colors.LogNorm(vmin=1e-5, vmax=vmax)
    cmap = plt.get_cmap("inferno_r")
    for col, (m, title) in enumerate([(proj, "new vertices projected"), (mid, "new vertices at edge midpoints")]):
        d = half_ball_face_distance(m)
        cols = cmap(norm(np.clip(d, 1e-5, vmax)))[:, :3]
        ax = fig.add_subplot(gs[1, col])
        draw_vector(ax, m, peak, 0.28, 8, -72, lw=0.15, curve_lw=1.0, face_colours=cols)
        ax.set_title(f"({'cd'[col]}) {title}")
    cax = fig.add_subplot(gs[1, 2])
    sm = matplotlib.cm.ScalarMappable(norm=norm, cmap=matplotlib.colors.ListedColormap(0.25 + 0.75 * cmap(np.linspace(0, 1, 256))[:, :3]))
    cb = fig.colorbar(sm, cax=cax)
    cb.set_label("distance from the exact surface")
    cax2 = fig.add_subplot(gs[0, 2])
    lv = matplotlib.colors.ListedColormap(plt.get_cmap("viridis")((np.arange(16) + 0.5) / 16)[:, :3])
    cb2 = fig.colorbar(matplotlib.cm.ScalarMappable(norm=matplotlib.colors.Normalize(low, high), cmap=lv), cax=cax2)
    cb2.set_label(r"$g=\exp(-40\,(x^2+(y+1)^2+z^2))$")
    fig.savefig(FIG / "adapt.pdf", bbox_inches="tight", pad_inches=0.02)
    plt.close(fig)


def fig_adapt_conv():
    """Half ball: distance of the boundary from the exact surface where g is large, and the interpolation error,
    against the number of vertices, for decreasing tolerances."""
    c = pd.read_csv(DATA / "adaptconv.csv")
    fig, axes = plt.subplots(1, 2, figsize=(TEXTWIDTH, 0.36 * TEXTWIDTH))
    for variant, col, mk, lab in [("projected", "C0", "o", "projected onto the exact surfaces"),
                                  ("midpoint", "C3", "s", "left at the edge midpoints")]:
        g = c[c["variant"] == variant].sort_values("vertices")
        axes[0].loglog(g["vertices"], g["mean_region_distance"], marker=mk, color=col, ms=3, lw=1, label=lab)
        axes[1].loglog(g["vertices"], g["max_error"], marker=mk, color=col, ms=3, lw=1, label=lab)
    axes[0].set_ylabel("boundary distance from the\nexact surface (mean, $g\\geq0.1$)")
    axes[1].set_ylabel("largest error / range of $g$")
    for ax in axes:
        ax.set_xlabel("vertices")
        ax.set_xticks([2000, 5000, 10000, 20000])
        ax.xaxis.set_major_formatter(matplotlib.ticker.FuncFormatter(lambda v, _: f"{v:,.0f}".replace(",", "\u2009")))
        ax.xaxis.set_minor_formatter(matplotlib.ticker.NullFormatter())
        ax.grid(True, which="major", lw=0.3, alpha=0.5)
    axes[0].legend(loc="center right", frameon=False)
    fig.tight_layout(pad=0.3)
    fig.savefig(FIG / "adapt_conv.pdf")
    plt.close(fig)


def table_adapt():
    a = pd.read_csv(DATA / "adapt.csv")
    short = {"half ball, peak at its sharp edge": "half ball, peak",
             "ellipsoid, boundary layer": "ellipsoid, layer",
             "cylinder with a wavy top, layer under the top": "wavy cylinder",
             "pipe tee, layer along the joint": "pipe tee",
             "sphere with a bore, layer along the rims": "sphere with a bore",
             "ellipsoid with a slanted bore, layer at the bore": "slanted bore",
             "sphere cut by a curved surface, layer along the edge": "curved cut",
             "two balls, front through the neck": "two balls, front"}
    rows = []
    for name, g in a.groupby("case", sort=False):
        b, p, m = (g[g["variant"] == v].iloc[0] for v in ("built", "projected", "midpoint"))
        vol = lambda x: "--" if pd.isna(x) else f"{100 * x:.2f}".replace("-", "$-$")
        e3 = lambda x: f"{1000 * x:.2f}"
        rows.append(short[name] + f" & {b['tolerance']:g} & {int(b['vertices']):,} & {int(p['vertices']):,} & "
                    f"{int(p['new_surface_vertices']):,}/{int(p['new_curve_vertices'])} & "
                    f"{b['max_error']:.3f} & {p['max_error']:.3f} & {fmt(p['min_q'])} & "
                    f"{e3(p['mean_new_face_distance'])} & {e3(m['mean_new_face_distance'])} & "
                    f"{vol(b['volume_error'])} & {vol(p['volume_error'])} & {vol(m['volume_error'])} & "
                    f"{p['ms']:.0f} \\\\".replace(",", "\\,"))
    tex = r"""\begin{tabular}{@{}l r rr r rr r rr rrr r@{}}
\toprule
 & & \multicolumn{2}{c}{vertices} & new & \multicolumn{2}{c}{error / range} & & \multicolumn{2}{c}{dist.\ $[10^{-3}]$} & \multicolumn{3}{c}{vol.\ error\,\%} & time\\
\cmidrule(lr){3-4}\cmidrule(lr){6-7}\cmidrule(lr){9-10}\cmidrule(lr){11-13}
domain and $g$ & $\tau_g$ & built & adapted & surf./curve & built & adapted & $\eta_{\min}$ & proj. & midp. & built & proj. & midp. & [ms]\\
\midrule
""" + "\n".join(rows) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "adapt.tex").write_text(tex, encoding="utf-8")


def new_tables():
    table_refine()
    table_reveal()
    table_sdf()


def new_material():
    table_refine()
    table_reveal()
    table_sdf()
    fig_refine_conv()
    fig_refine_detail()
    fig_reveal()
    fig_bunny()
    table_adapt()
    fig_adapt()
    fig_adapt_conv()


# ------------------------------------------------------------------------------------------------ FEM

FEM_CASES = {"sphere, zero Dirichlet": "sphere, $u=0$",
             "sphere cut by a plane, Neumann": "cut sphere, Neumann",
             "sphere, Robin": "sphere, Robin",
             "cylinder, mixed": "cylinder, mixed",
             "sphere with a bore, zero Dirichlet": "bored sphere, $u=0$"}
FEM_ELEMENTS = [("P1", "P1", "C7", "o", "-"), ("P2Straight", "straight P2", "C3", "s", "--"),
                ("P2Curved", "curved P2", "C0", "^", "-")]


def fig_fem_conv():
    """L2 and H1 errors against the cell size for P1, straight P2 and curved P2 (femconv.csv)."""
    c = pd.read_csv(DATA / "femconv.csv")
    cases = list(FEM_CASES)
    fig, axes = plt.subplots(2, len(cases), figsize=(TEXTWIDTH, 0.47 * TEXTWIDTH), sharex=True)
    for j, case in enumerate(cases):
        for row, col in enumerate(["l2", "h1"]):
            ax = axes[row, j]
            for el, lab, colr, mk, ls in FEM_ELEMENTS:
                g = c[(c["case"] == case) & (c["elements"] == el)].sort_values("n")
                ax.loglog(2.0 / g["n"], g[col], marker=mk, color=colr, ls=ls, ms=3, lw=1, label=lab)
            # reference slopes from the last curved point
            g = c[(c["case"] == case) & (c["elements"] == "P2Curved")].sort_values("n")
            h = 2.0 / g["n"].values
            e = g[col].values
            p = 3 if col == "l2" else 2
            ax.loglog(h, e[-1] * (h / h[-1]) ** p * 0.45, color="0.55", lw=0.6, ls=":")
            ax.text(h[1], e[-1] * (h[1] / h[-1]) ** p * 0.45 * 0.55, f"$h^{p}$", fontsize=6.5, color="0.4",
                    ha="left", va="top")
            ax.grid(True, which="major", lw=0.3, alpha=0.5)
            ax.set_xticks([0.5, 0.25, 0.125, 0.0625])
            ax.xaxis.set_major_formatter(matplotlib.ticker.FuncFormatter(lambda v, _: f"{v:g}"))
            ax.xaxis.set_minor_formatter(matplotlib.ticker.NullFormatter())
            ax.tick_params(axis="x", labelsize=6)
            if row == 0:
                ax.set_title(FEM_CASES[case], fontsize=7.5)
            else:
                ax.set_xlabel("cell size $h$")
        axes[0, j].set_ylim(1e-6, 3e-1)
        axes[1, j].set_ylim(2e-4, 3e0)
    axes[0, 0].set_ylabel(r"$\|u-u_h\|_{L^2}$")
    axes[1, 0].set_ylabel(r"$|u-u_h|_{H^1}$")
    for ax in axes[:, 1:].ravel():
        ax.set_yticklabels([])
    axes[0, 0].legend(loc="lower right", frameon=False, fontsize=6, handlelength=2.2)
    fig.tight_layout(pad=0.3, w_pad=0.4, h_pad=0.4)
    fig.savefig(FIG / "fem_conv.pdf")
    plt.close(fig)


def table_fem_conv():
    """Errors at 8/16/32 cells and the last rates (femconv.csv)."""
    c = pd.read_csv(DATA / "femconv.csv")
    e = lambda x: f"{x:.2e}".replace("e-0", "e-").replace("e-", r"\cdot10^{-") + "}"
    rows = []
    for case in FEM_CASES:
        first = True
        for el, lab, *_ in FEM_ELEMENTS:
            g = c[(c["case"] == case) & (c["elements"] == el)].sort_values("n")
            l2, h1 = g["l2"].values, g["h1"].values
            r2, r1 = np.log2(l2[-2] / l2[-1]), np.log2(h1[-2] / h1[-1])
            last = g.iloc[-1]
            name = FEM_CASES[case] if first else ""
            first = False
            rows.append(f"{name} & {lab} & " + " & ".join(f"${e(x)}$" for x in l2[1:]) +
                        f" & {r2:.2f} & ${e(h1[-1])}$ & {r1:.2f} & {int(last['unknowns']):,} & {int(last['iterations'])} \\\\".replace(",", "\\,"))
        rows.append(r"\addlinespace[2pt]")
    rows = rows[:-1]
    tex = r"""\begin{tabular}{@{}ll rrr r r r r r@{}}
\toprule
 & & \multicolumn{3}{c}{$\|u-u_h\|_{L^2}$} & & $|u-u_h|_{H^1}$ & & & \\
\cmidrule(lr){3-5}
problem & elements & $n=8$ & $n=16$ & $n=32$ & rate & $n=32$ & rate & unknowns & CG\\
\midrule
""" + "\n".join(rows) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "femconv.tex").write_text(tex, encoding="utf-8")


def fig_fem_adapt():
    """Adaptation to the data: L2 error against vertices, projected new boundary vertices vs edge midpoints (femadapt.csv)."""
    a = pd.read_csv(DATA / "femadapt.csv")
    cases = [k for k in FEM_CASES if k in set(a["case"])]
    fig, axes = plt.subplots(1, len(cases), figsize=(TEXTWIDTH, 0.40 * TEXTWIDTH), sharey=True)
    lines = [("projected", "p1_l2", "P1, projected", "C7", "o", "-"),
             ("midpoint", "p1_l2", "P1, midpoints", "C7", "o", "--"),
             ("projected", "p2_l2", "curved P2, projected", "C0", "^", "-"),
             ("midpoint", "p2s_l2", "straight P2, midpoints", "C3", "s", "--"),
             ("midpoint", "p2_l2", "curved P2, midpoints", "C1", "v", ":")]
    for ax, case in zip(axes, cases):
        g0 = a[(a["case"] == case) & (a["variant"] == "coarse")]
        for variant, col, lab, colr, mk, ls in lines:
            g = pd.concat([g0, a[(a["case"] == case) & (a["variant"] == variant)]]).sort_values("tolerance", ascending=False, na_position="first")
            ax.loglog(g["vertices"], g[col], marker=mk, color=colr, ls=ls, ms=3, lw=1,
                      mfc="white" if "midpoint" in variant else colr, label=lab)
        ax.set_title(FEM_CASES[case], fontsize=7.5)
        ax.set_xlabel("vertices")
        ax.set_xticks([500, 1000, 2000, 5000])
        ax.xaxis.set_major_formatter(matplotlib.ticker.FuncFormatter(lambda v, _: f"{v:,.0f}".replace(",", "\u2009")))
        ax.xaxis.set_minor_formatter(matplotlib.ticker.NullFormatter())
        ax.tick_params(axis="x", labelsize=6)
        ax.grid(True, which="major", lw=0.3, alpha=0.5)
    axes[0].set_ylabel(r"$\|u-u_h\|_{L^2}$")
    handles, labels = axes[0].get_legend_handles_labels()
    fig.legend(handles, labels, loc="lower center", ncol=3, frameon=False, fontsize=6.5, handlelength=2.4)
    fig.tight_layout(pad=0.3, w_pad=0.4, rect=(0, 0.13, 1, 1))
    fig.savefig(FIG / "fem_adapt.pdf")
    plt.close(fig)


def fig_fem_screw():
    """Screw on a pipe (Poisson example): levels of u (P1) on the boundary, as built and adapted to the boundary data,
    and a zoom on the rim at the band heater of the adapted mesh."""
    meshes = [read_mesh(f"screw-on-a-pipe-{v}") for v in ("built", "adapted")]
    us = [np.loadtxt(DATA / "meshes" / f"screw-on-a-pipe-{v}.u.txt") for v in ("built", "adapted")]
    low, high = min(u.min() for u in us), max(u.max() for u in us)
    elev, azim = 14, -60
    fig = plt.figure(figsize=(TEXTWIDTH, 0.42 * TEXTWIDTH))
    gs = fig.add_gridspec(1, 4, width_ratios=[1, 1, 1, 0.05], wspace=0.06)
    count = lambda m: f"{len(m['xyz']):,}".replace(",", "\u2009")
    a = np.radians(azim)
    rim = np.array([0.95 * np.cos(a), 0.95 * np.sin(a), 0.5])
    jobs = [(meshes[0], us[0], np.zeros(3), 1.45, 0.04, 0.35, f"(a) as built\n{count(meshes[0])} vertices"),
            (meshes[1], us[1], np.zeros(3), 1.45, 0.04, 0.35, f"(b) adapted to the data\n{count(meshes[1])} vertices"),
            (meshes[1], us[1], rim, 0.32, 0.12, 0.8, "(c) detail of (b):\nrim at the heater")]
    for col, (m, u, centre, radius, lw, clw, title) in enumerate(jobs):
        ax = fig.add_subplot(gs[0, col])
        draw_vector(ax, m, centre, radius, elev, azim, lw=lw, curve_lw=clw,
                    face_colours=level_colours(u, m["faces"], low, high))
        ax.set_title(title)
    cax = fig.add_subplot(gs[0, 3])
    lv = matplotlib.colors.ListedColormap(plt.get_cmap("viridis")((np.arange(16) + 0.5) / 16)[:, :3])
    cb = fig.colorbar(matplotlib.cm.ScalarMappable(norm=matplotlib.colors.Normalize(low, high), cmap=lv), cax=cax)
    cb.set_label("temperature $u$ (P1)")
    fig.savefig(FIG / "fem_screw.pdf", bbox_inches="tight", pad_inches=0.02)
    plt.close(fig)


def fig_heat():
    """Quartic with three bores (heat example of the web application, curved P2): levels of u on the boundary at four
    times, one logarithmic scale (the far lobes stay below 0.1) (heatfigure.csv: every frame's time and range)."""
    m = read_mesh("quartic-heat")
    times = pd.read_csv(DATA / "heatfigure.csv").set_index("frame")["t"]
    frames = [0, 3, 30, 150]
    low, high = -3, 0                                         # log10 u
    fig = plt.figure(figsize=(TEXTWIDTH, 0.29 * TEXTWIDTH))
    gs = fig.add_gridspec(1, 5, width_ratios=[1, 1, 1, 1, 0.05], wspace=0.04)
    for col, k in enumerate(frames):
        u = np.loadtxt(DATA / "meshes" / f"quartic-heat.u{k}.txt")
        ax = fig.add_subplot(gs[0, col])
        draw_vector(ax, m, np.zeros(3), 3.4, 22, -80, lw=0.03, curve_lw=0.45,
                    face_colours=level_colours(np.log10(np.maximum(u, 1e-9)), m["faces"], low, high))
        ax.set_title(f"({chr(97 + col)}) $t={times[k]:g}$")
    cax = fig.add_subplot(gs[0, 4])
    lv = matplotlib.colors.ListedColormap(plt.get_cmap("viridis")((np.arange(16) + 0.5) / 16)[:, :3])
    cb = fig.colorbar(matplotlib.cm.ScalarMappable(norm=matplotlib.colors.LogNorm(10.0 ** low, 10.0 ** high), cmap=lv), cax=cax, extend="min")
    cb.set_label("temperature $u$")
    fig.savefig(FIG / "heat.pdf", bbox_inches="tight", pad_inches=0.02)
    plt.close(fig)


def table_heat_conv():
    """Heat equation, errors at t = 1 at 8/16/32 cells and the last rates (heatconv.csv, 200 steps)."""
    c = pd.read_csv(DATA / "heatconv.csv")
    c = c[c["steps"] == 200]
    e = lambda x: f"{x:.2e}".replace("e-0", "e-").replace("e-", r"\cdot10^{-") + "}"
    rows = []
    for case in [k for k in FEM_CASES if k in set(c["case"])]:
        for i, (el, lab, *_) in enumerate(FEM_ELEMENTS):
            g = c[(c["case"] == case) & (c["elements"] == el)].sort_values("n")
            l2, h1 = g["l2"].values, g["h1"].values
            rows.append(f"{FEM_CASES[case] if i == 0 else ''} & {lab} & " + " & ".join(f"${e(x)}$" for x in l2[1:]) +
                        f" & {np.log2(l2[-2] / l2[-1]):.2f} & ${e(h1[-1])}$ & {np.log2(h1[-2] / h1[-1]):.2f}"
                        f" & {g['cg_per_step'].values[-1]:.1f} \\\\")
        rows.append(r"\addlinespace[2pt]")
    tex = r"""\begin{tabular}{@{}ll rrr r r r r@{}}
\toprule
 & & \multicolumn{3}{c}{$\|u-u_h\|_{L^2}$} & & $|u-u_h|_{H^1}$ & & \\
\cmidrule(lr){3-5}
problem & elements & $n=8$ & $n=16$ & $n=32$ & rate & $n=32$ & rate & CG/step\\
\midrule
""" + "\n".join(rows[:-1]) + "\n\\bottomrule\n\\end{tabular}\n"
    (TAB / "heatconv.tex").write_text(tex, encoding="utf-8")


def heat_material():
    table_heat_conv()
    fig_heat()


def fem_material():
    fig_fem_conv()
    table_fem_conv()
    fig_fem_adapt()
    fig_fem_screw()


# ------------------------------------------------------------------------------------------------ angles (input vs mesh)

def fig_angles():
    """Smallest dihedral angle of the mesh against the smallest interior angle between two surfaces of the input
    (angle_wedges.csv, angles.csv), and against the cell size for some examples (angle_sweep.csv)."""
    w = pd.read_csv(DATA / "angle_wedges.csv")
    a = pd.read_csv(DATA / "angles.csv")
    sw = pd.read_csv(DATA / "angle_sweep.csv")
    modes = [("fast", "C0", "o", "fast"), ("quality", "C3", "s", "quality")]
    fig, axes = plt.subplots(1, 2, figsize=(TEXTWIDTH, 0.36 * TEXTWIDTH), gridspec_kw={"width_ratios": [1.25, 1]})

    ax = axes[0]
    xs = np.linspace(0, 150, 2)
    ax.plot(xs, xs, color="0.45", lw=0.8, ls="--", label=r"bound $\theta$")
    for mode, col, mk, lab in modes:
        g = w[(w["mode"] == mode) & (w["divisions"] == 32) & (w["theta"] < 180)].sort_values("theta")
        ax.plot(g["theta"], g["dih_min"], color=col, marker=mk, ms=2.8, lw=0.9, label=f"wedges, {lab}")
        e = a[(a["mode"] == mode) & (a["theta_min"] < 180)]
        ax.scatter(e["theta_min"], e["dih_min"], s=9, facecolors="none", edgecolors=col, marker=mk, lw=0.6,
                   label=f"examples, {lab}")
    ax.set_xlim(0, 150)
    ax.set_ylim(0, 45)
    ax.set_xlabel(r"input: smallest angle $\theta$ between two surfaces (°)")
    ax.set_ylabel("mesh: smallest dihedral angle (°)")
    ax.grid(True, lw=0.3, alpha=0.5)
    ax.legend(loc="lower right", frameon=False, fontsize=6, ncol=1)

    ax = axes[1]
    for case, colr in zip(sw["case"].unique(), plt.cm.tab10.colors[1:]):
        for mode, _, mk, lab in modes:
            g = sw[(sw["case"] == case) & (sw["mode"] == mode)].sort_values("h")
            ax.plot(g["h"], g["dih_min"], color=colr, marker=mk, ms=2.5, lw=0.8, ls="-" if mode == "fast" else ":",
                    label=case.replace(" (refine)", "").replace(" (not)", "") if mode == "fast" else None)
    ax.set_xscale("log")
    ax.set_xlabel("cell size $h$")
    ax.set_ylabel("smallest dihedral angle (°)")
    ax.set_ylim(0, 45)
    ax.xaxis.set_major_formatter(matplotlib.ticker.FuncFormatter(lambda v, _: f"{v:g}"))
    ax.xaxis.set_minor_formatter(matplotlib.ticker.NullFormatter())
    ax.set_xticks([0.05, 0.1, 0.2])
    ax.grid(True, lw=0.3, alpha=0.5)
    ax.text(0.98, 0.97, "solid: fast, dotted: quality", transform=ax.transAxes, ha="right", va="top", fontsize=6, color="0.35")
    ax.legend(loc="lower left", frameon=False, fontsize=5.5, handlelength=1.6)
    fig.tight_layout(pad=0.3, w_pad=1.0)
    fig.savefig(FIG / "angles.pdf")
    plt.close(fig)


if __name__ == "__main__":
    jobs = {"tables": tables, "meshes": fig_meshes, "quality": fig_quality, "scaling": fig_scaling, "modes": fig_modes,
            "refine": fig_refine_detail, "reveal": fig_reveal, "refineconv": fig_refine_conv,
            "bunny": fig_bunny, "newtables": new_tables,
            "adapt": fig_adapt, "adaptconv": fig_adapt_conv, "adapttable": table_adapt, "new": new_material,
            "femconv": fig_fem_conv, "femtable": table_fem_conv, "femadapt": fig_fem_adapt, "fem": fem_material,
            "angles": fig_angles, "gallery": fig_gallery, "gallerytable": table_gallery, "screw": fig_fem_screw,
            "heatfig": fig_heat, "heattable": table_heat_conv, "heat": heat_material}
    for name in (sys.argv[1:] or jobs):
        print(name)
        jobs[name]()
