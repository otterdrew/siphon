#!/usr/bin/env bash
# Downloads what the iPhone app is built from, and checks every file against a known SHA-256.
set -euo pipefail
cd "$(dirname "$0")"; mkdir -p build/downloads build/app_packages
get() { # url sha256
  local file="build/downloads/${1##*/}"
  [ -f "$file" ] || curl -fsSL --retry 3 -o "$file" "$1"
  echo "$2  $file" | shasum -a 256 -c - >/dev/null || { echo "Checksum mismatch: $file" >&2; exit 1; }
  echo "$file"
}
PY=$(get https://github.com/beeware/Python-Apple-support/releases/download/3.13-b20/Python-3.13-iOS-support.b20.tar.gz 817b564fc4cc89be39ae1b165c8e1840efcbbfa3dfdd4e66dc2937319ce229a5)
[ -d build/Python.xcframework ] || tar xzf "$PY" -C build Python.xcframework
while read -r url sum; do unzip -qo "$(get "$url" "$sum")" -d build/app_packages; done < engine/packages.txt
rm -rf build/app_packages/*.data
# Compiled ahead of time, because the app can't write into itself and would otherwise start slowly. Needs Python 3.13.
python3.13 -m compileall -q -j 0 --invalidation-mode unchecked-hash build/app_packages engine
