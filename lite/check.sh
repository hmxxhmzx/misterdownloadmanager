#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
out=${1:-$(mktemp -d)}
mkdir -p "$out"
compile() {
    mcs -optimize+ -r:System.Windows.Forms -r:System.Drawing -r:System.Web.Extensions -r:System.Net.Http "$@"
}
compile -target:winexe -out:"$out/MDMLite.exe" App.cs Bridge.cs Transfer.cs
cp MDMLite.exe.config "$out/"
compile -out:"$out/Smoke.exe" Transfer.cs tests/Smoke.cs
python3 tests/check.py mono "$out/Smoke.exe"
node tests/worker.cjs
