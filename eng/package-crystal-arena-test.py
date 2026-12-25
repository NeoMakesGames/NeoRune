"""Bundle the built Crystal Arena preview with its matching native NeoCat dependency."""
from pathlib import Path
import hashlib
import json
import shutil
import zipfile

root = Path(__file__).resolve().parent.parent
stage = root / "artifacts/crystal-arena-test"
neocat = stage / "Mods/NeoCat"
neocat.mkdir(parents=True, exist_ok=True)
for mod in ("CrystalArena", "NeoCat"):
    source = root / f"samples/{mod}/bin/NeoRune/Pak"
    target = stage / f"Mods/{mod}"
    target.mkdir(parents=True, exist_ok=True)
    for extension in ("pak", "utoc", "ucas", "neorune.json"):
        path = source / f"{mod}_P.{extension}"
        if not path.is_file():
            raise RuntimeError(f"Missing build output: {path}")
        shutil.copy2(path, target)
shutil.copy2(root / "artifacts/crystal-companion/NeoRune.Multiplayer.exe", neocat)
for name in ("tailcat.exe", "TAILCAT-LICENSE.txt", "NEORUNE-LICENSE.txt"):
    shutil.copy2(root / "artifacts/multiplayer-test/Multiplayer" / name, neocat)
shutil.copy2(root / "THIRD-PARTY-NOTICES.md", neocat)
if not (neocat / "NeoCat.dll").is_file():
    raise RuntimeError("Compile the native bootstrap into the staging folder first")
loader = stage / "NativeLoader"
loader.mkdir(exist_ok=True)
shutil.copy2(root / "artifacts/native-loader/ewanhowell5195-MCD2-NativeLoader-99e883b/winmm.dll", loader)
shutil.copy2(root / "artifacts/native-loader/source-commit.txt", loader)
(loader / "SOURCE.txt").write_text(
    "Native Loader by ewanhowell5195: https://github.com/ewanhowell5195/MCD2-NativeLoader\n"
    "Unmodified upstream build; pinned commit recorded in source-commit.txt.\n", encoding="utf-8")
(stage / "READ ME.txt").write_text("""CRYSTAL ARENA - NEORUNE 2.0 TEST PREVIEW / NEOCAT 0.4.0

Both players use this SAME archive. This is a new experimental combat test.

INSTALL (GAME CLOSED)
1. Keep Blueprint Loader installed. Move older key-binding test mods such as
   TailcatDemo / Star Party, HatParty and NR11Net outside ~mods for this test.
2. Copy BOTH folders from Mods into Dungeons/Content/Paks/~mods/.
   Replace the old NeoCat folder with this matching NeoCat build.
3. Both PCs need Native Loader. If already installed, keep it. Otherwise put
   NativeLoader/winmm.dll beside Dungeons-Win64-Shipping.exe (Win64 on Steam,
   WinGDK on Minecraft Launcher). No manual helper launch is needed.

FIRST TEST (SOLO, THEN WITH YOUR FRIEND)
Start from a safe camp/hub area. The native hero stays there on the server.
Join the same normal co-op session; let NeoCat connect on BOTH PCs.
F6: request the arena. WASD: move. Left mouse: attack. Space: dodge.
F7 or Escape: exit and restore the normal hero view/controls.
F10: logs outside the encounter. Please save logs after a failure/crash.

Check that both PCs see the arena, three golems and both custom avatars.
Attack the same golem together: health, deaths and CLEARED should agree.
Take damage, check the five-second respawn, and exit back to normal play.
Then enter again; check that no old arena geometry or camera remains.
After that try a reconnect/late join and leaving the host's co-op session.

Native inventory loot is OFF in this build (enemy rewards are empty).
F8 BEFORE entering logs existing item tags for a later opt-in reward test.
Inventory acceptance/save persistence have not yet been verified in game.
Custom inventory item registration is planned for 2.1.

NeoCat exchanges connection details through ntfy while connecting, then uses
native Tailcat direct UDP or DERP. Gameplay never falls back to the old relay.
This package has passed build checks; its new gameplay still needs your test.
""", encoding="utf-8")
(stage / "BUILD.json").write_text(json.dumps({
    "sdk": "2.0.0-test.20261113.2", "neocat": "0.4.0", "native": True,
    "inventoryRewardsEnabled": False, "inGameAcceptance": "pending"
}, indent=2), encoding="utf-8")
files = sorted(p for p in stage.rglob("*") if p.is_file() and p.name != "SHA256SUMS.txt")
(stage / "SHA256SUMS.txt").write_text("".join(
    hashlib.sha256(p.read_bytes()).hexdigest() + "  " + p.relative_to(stage).as_posix() + "\n"
    for p in files), encoding="utf-8")
output = root / "artifacts/CrystalArena-test.zip"
with zipfile.ZipFile(output, "w", zipfile.ZIP_DEFLATED) as archive:
    for path in sorted(stage.rglob("*")):
        if path.is_file():
            archive.write(path, path.relative_to(stage).as_posix())
with zipfile.ZipFile(output) as archive:
    if archive.testzip() is not None:
        raise RuntimeError("Archive integrity check failed")

print(f"Verified test package: {output} ({output.stat().st_size:,} bytes)")
