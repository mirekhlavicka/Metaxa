#!/bin/sh
# Builds the paper and packs it for arXiv: arxiv.tar.gz (comments stripped, main.bbl included, test-compiled).
cd "$(dirname "$0")" && ./build.sh && python scripts/arxiv.py
