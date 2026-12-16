#!/bin/sh
# Runs 2to3 over the old application and writes the result to the directory given (default: .2to3).
# 2to3 left the standard library with Python 3.13, so this uses the image of Python 3.12, its last home.
set -e
cd "$(dirname "$0")/.."
out="${1:-.2to3}"
rm -rf "$out" && mkdir -p "$out"
docker run --rm -u "$(id -u):$(id -g)" -v "$PWD/before:/before:ro" -v "$PWD/$out:/out" python:3.12-slim \
  2to3 --write --nobackups --write-unchanged-files --output-dir=/out /before > "$out.log" 2>&1
grep -c '^-[^-]' "$out.log" | sed 's/^/lines changed by 2to3: /'
