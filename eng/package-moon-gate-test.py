"""Package the built native-player test with the previously verified native NeoCat dependency."""
from pathlib import Path
import hashlib
import json
import shutil
import zipfile
import argparse
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parent.parent
parser = argparse.ArgumentParser()
parser.add_argument("--sample", choices=("MoonGate", "NativeCombatDemo"), default="MoonGate")
args = parser.parse_args()
sample = args.sample
combat = sample == "NativeCombatDemo"
title = "MoonForge" if combat else "MoonGate"
stage = root / ("artifacts/moon-forge-test" if combat else "artifacts/moon-gate-test")
mods = stage / "Mods"
mods.mkdir(parents=True, exist_ok=True)
moon = mods / sample
moon.mkdir(exist_ok=True)
for extension in ("pak", "utoc", "ucas", "neorune.json"):
    source = root / (f"samples/{sample}/bin/NeoRune/Pak/{sample}_P." + extension)
    if not source.is_file():
        raise RuntimeError(f"Missing build output: {source}")
    shutil.copy2(source, moon)
for name in ("Mods/NeoCat", "NativeLoader"):
    source = root / "artifacts/crystal-arena-test" / name
    if not source.is_dir():
        raise RuntimeError("Build the matching native NeoCat dependency first")
    shutil.copytree(source, stage / name, dirs_exist_ok=True)
(stage / "READ ME.txt").write_text((root / f"samples/{sample}/README.md").read_text(encoding="utf-8"), encoding="utf-8")
project = ET.parse(root / f"samples/{sample}/{sample}.csproj").getroot()
sdk = project.attrib["Sdk"].split("/", 1)[1]
(stage / "BUILD.json").write_text(json.dumps({
    "sdk": sdk, "neocat": "0.4.0", "nativePlayer": True,
    "modVersion": project.findtext(".//Version"),
    "nativeCombatExistingActors": combat,
    "nativeMissionRegistration": False, "inGameAcceptance": "pending"
}, indent=2), encoding="utf-8")
files = sorted(p for p in stage.rglob("*") if p.is_file() and p.name != "SHA256SUMS.txt")
(stage / "SHA256SUMS.txt").write_text("".join(hashlib.sha256(p.read_bytes()).hexdigest() + "  " +
    p.relative_to(stage).as_posix() + "\n" for p in files), encoding="utf-8")
output = root / ("artifacts/" + title + "-test.zip")
with zipfile.ZipFile(output, "w", zipfile.ZIP_DEFLATED) as archive:
    for p in sorted(stage.rglob("*")):
        if p.is_file(): archive.write(p, p.relative_to(stage).as_posix())
with zipfile.ZipFile(output) as archive:
    if archive.testzip() is not None: raise RuntimeError("Archive integrity failure")
    if any("CrystalArena" in p or "TailcatDemo" in p for p in archive.namelist()):
        raise RuntimeError("Archive contains an unrelated test mod")
print(f"Verified test archive: {output} ({output.stat().st_size:,} bytes)")
