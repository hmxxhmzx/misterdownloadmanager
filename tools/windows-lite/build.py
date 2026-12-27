"""Build the Windows client and pack only explicitly listed distribution files."""
import json
import os
from pathlib import Path
import subprocess
import sys
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[2]
TARGET = ROOT / "target"
EXT = ROOT / "extension"


def chrome_files():
    manifest = json.loads((EXT / "manifest.json").read_text(encoding="utf-8"))
    names = ["manifest.json", "background.js", *manifest["icons"].values()]
    for lang in ("en", "zh_CN"):
        names.append(f"_locales/{lang}/messages.json")
    for name in names:
        if (EXT / name).resolve().is_relative_to(EXT) and (EXT / name).is_file():
            yield EXT / name, "chrome/" + name
        else:
            raise ValueError(name)


def build():
    files = list(chrome_files())
    if sys.argv[1:] == ["--chrome-only"]:
        output = TARGET / "chrome-lite.zip"
    elif sys.argv[1:] or os.name != "nt":
        raise SystemExit("Use Windows for a full build, or specify --chrome-only.")
    else:
        subprocess.run(["cargo", "build", "--release", "--locked", "--features", "lite",
                        "--target-dir", str(TARGET), "-p", "mdm-app", "-p", "mdm-nmhost"],
                       cwd=ROOT, check=True)
        for exe in ("misterdownloadmanager.exe", "misterdownloadmanager-nmhost.exe"):
            files.append((TARGET / "release" / exe, exe))
        files.append((Path(__file__).with_name("setup.cmd"), "setup.cmd"))
        for folder in ("crates/app/assets", "crates/geo/data"):
            for path in sorted((ROOT / folder).rglob("LICENSE*")):
                if path.is_file():
                    files.append((path, path.relative_to(ROOT).as_posix()))
        output = TARGET / "mdm-lite-windows.zip"
    for doc in ("README.md", "LICENSE", "ATTRIBUTION.md"):
        files.append((ROOT / doc, doc))
    TARGET.mkdir(exist_ok=True)
    temp = output.with_suffix(".tmp")
    with ZipFile(temp, "w", ZIP_DEFLATED) as archive:
        for path, name in files:
            archive.write(path, name)
    temp.replace(output)
    print(output)


if __name__ == "__main__":
    build()
