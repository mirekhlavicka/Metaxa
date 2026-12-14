#!/bin/sh
# Builds the paper with MiKTeX: build files in build/ (git-ignored), the result copied to main.pdf.
cd "$(dirname "$0")" && mkdir -p build &&
pdflatex -interaction=nonstopmode -output-directory=build main.tex >/dev/null
cp references.bib build/ && (cd build && bibtex -terse main)
pdflatex -interaction=nonstopmode -output-directory=build main.tex >/dev/null
pdflatex -interaction=nonstopmode -output-directory=build main.tex | grep "Output written"
cp build/main.pdf main.pdf
grep -nE "^!|undefined|Overfull|Underfull|Error" build/main.log
true
