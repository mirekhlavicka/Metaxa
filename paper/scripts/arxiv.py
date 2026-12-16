"""Packs the paper for arXiv: paper/arxiv.tar.gz with main.tex, main.bbl, the sections, tables and the figures that
are used, all comments stripped (arXiv publishes the source). Then compiles the package in a clean folder with
pdfLaTeX alone (arXiv does not run BibTeX: it uses main.bbl) and reports errors and undefined references.

Run from paper/ after ./build.sh (which makes build/main.bbl):   python scripts/arxiv.py
"""
import re
import shutil
import subprocess
import sys
import tarfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "build" / "arxiv"
TEST = ROOT / "build" / "arxiv-test"
ARCHIVE = ROOT / "arxiv.tar.gz"


def strip_comments(text):
    """Drops comment lines and the text of trailing comments; keeps a trailing '%' after code (it can matter, e.g.
    '{%' at the end of a macro line). Does not touch \\verb or verbatim (none contains '%' in this paper)."""
    out = []
    for line in text.splitlines():
        m = re.search(r"(?<!\\)%", line)
        if m is None:
            out.append(line)
        elif line[:m.start()].strip() == "":
            continue                                   # a whole-line comment: drop the line
        else:
            out.append(line[:m.start() + 1])           # keep the code and the '%'
    return "\n".join(out) + "\n"


def used_files(tex_files):
    """figures and tables named by \\input{...} or \\includegraphics{...} in the given files (recursively)."""
    found, todo = set(), list(tex_files)
    while todo:
        text = todo.pop().read_text(encoding="utf-8")
        for name in re.findall(r"\\input\{([^}]+)\}", text) + re.findall(r"\\includegraphics(?:\[[^]]*\])?\{([^}]+)\}", text):
            p = ROOT / name
            if p.suffix == "":
                p = p.with_suffix(".tex")
            if p.exists() and p not in found:
                found.add(p)
                if p.suffix == ".tex":
                    todo.append(p)
            elif not p.exists():
                sys.exit(f"missing file: {name}")
    return found


def main():
    bbl = ROOT / "build" / "main.bbl"
    if not bbl.exists():
        sys.exit("build/main.bbl is missing: run ./build.sh first")
    shutil.rmtree(OUT, ignore_errors=True)
    OUT.mkdir(parents=True)
    files = used_files([ROOT / "main.tex"]) | {ROOT / "main.tex"}
    for p in sorted(files):
        dst = OUT / p.relative_to(ROOT)
        dst.parent.mkdir(parents=True, exist_ok=True)
        if p.suffix == ".tex":
            dst.write_text(strip_comments(p.read_text(encoding="utf-8")), encoding="utf-8")
        else:
            shutil.copy2(p, dst)
    shutil.copy2(bbl, OUT / "main.bbl")
    # pdfoutput=1 must stay within the first lines of main.tex
    assert (OUT / "main.tex").read_text(encoding="utf-8").startswith("\\pdfoutput=1")
    left = [str(p.relative_to(OUT)) for p in OUT.rglob("*.tex") if re.search(r"\\todo\{", p.read_text(encoding="utf-8").replace("\\newcommand{\\todo}", ""))]
    if left:
        print("WARNING: \\todo left in", ", ".join(left))

    # test: compile the package as arXiv would (pdflatex only, with the .bbl)
    shutil.rmtree(TEST, ignore_errors=True)
    shutil.copytree(OUT, TEST)
    for _ in range(3):
        subprocess.run(["pdflatex", "-interaction=nonstopmode", "main.tex"], cwd=TEST, capture_output=True)
    log = (TEST / "main.log").read_text(encoding="latin-1")
    problems = [l for l in log.splitlines() if l.startswith("!") or "undefined" in l.lower() or "Overfull" in l]
    pages = re.search(r"Output written on .*\((\d+) pages", log.replace("\n", ""))
    print(f"test build: {pages.group(1) if pages else '?'} pages, {len(problems)} problems")
    for l in problems:
        print("  ", l)

    with tarfile.open(ARCHIVE, "w:gz") as tar:
        for p in sorted(OUT.rglob("*")):
            if p.is_file():
                tar.add(p, arcname=str(p.relative_to(OUT)).replace("\\", "/"))
    size = ARCHIVE.stat().st_size / 1e6
    print(f"{ARCHIVE.name}: {len(list(OUT.rglob('*.*')))} files, {size:.1f} MB")


if __name__ == "__main__":
    main()
