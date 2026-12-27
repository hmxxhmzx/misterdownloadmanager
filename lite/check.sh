#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
out=${1:-$(mktemp -d)}
mkdir -p "$out"
compile() {
    mcs -optimize+ -r:System.Windows.Forms -r:System.Drawing -r:System.Web.Extensions -r:System.Net.Http "$@"
}
compile -target:winexe -out:"$out/MDMLite.exe" App.cs Bridge.cs ChromeJob.cs Transfer.cs
cp MDMLite.exe.config "$out/"
compile -out:"$out/Smoke.exe" Transfer.cs tests/Smoke.cs
python3 tests/check.py mono "$out/Smoke.exe"
node tests/worker.cjs
compile -out:"$out/Host.exe" Bridge.cs ChromeJob.cs Transfer.cs tests/Host.cs
timeout 30s python3 tests/receiver.py "$out/Host.exe"
if [[ -x /usr/bin/chromium ]] && python3 -c 'import playwright.sync_api' 2>/dev/null; then
    timeout 90s python3 tests/browser.py "$out/Host.exe"
else
    echo 'Chromium transport tests skipped (install Chromium and Python Playwright).'
fi
