"""Tables and figures of the paper from paper/data (written by scripts/Experiments).

Run from paper/:  scripts/.venv/Scripts/python.exe scripts/figures.py [names...]
Writes figures/*.pdf and tables/*.tex. Names: tables, meshes, quality, scaling, modes (default: all).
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
    ("cube-with-a-spherical-hole", r"cube $\max(|x|,|y|,|z|)<0.6$ minus a ball", 1, 22, -55, 1.0),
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


if __name__ == "__main__":
    jobs = {"tables": tables, "meshes": fig_meshes, "quality": fig_quality, "scaling": fig_scaling, "modes": fig_modes}
    for name in (sys.argv[1:] or jobs):
        print(name)
        jobs[name]()
