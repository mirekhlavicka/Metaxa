#!/bin/sh
# Local check build (MiKTeX). Output in build/, which git ignores. Overleaf builds the real PDF.
cd "$(dirname "$0")" && mkdir -p build &&
pdflatex -interaction=nonstopmode -output-directory=build main.tex >/dev/null
cp references.bib build/ && (cd build && bibtex -terse main)
pdflatex -interaction=nonstopmode -output-directory=build main.tex >/dev/null
pdflatex -interaction=nonstopmode -output-directory=build main.tex | grep "Output written"
grep -nE "^!|undefined|Overfull|Underfull|Error" build/main.log
true
