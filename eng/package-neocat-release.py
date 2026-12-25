"""Package the native library separately from the optional multiplayer demo."""
from pathlib import Path
import hashlib
import zipfile
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parent.parent
stage = root / 'artifacts/neocat-native-test'
version = ET.parse(root / 'samples/NeoCat/NeoCat.csproj').findtext('.//Version')
if not version: raise RuntimeError('NeoCat source version is missing')
output = root / ('artifacts/NeoCat-' + version + '.zip')
files = {}
for folder in ('Mods/NeoCat', 'NativeLoader'):
    for path in (stage / folder).rglob('*'):
        if path.is_file():
            files[path.relative_to(stage).as_posix()] = path.read_bytes()
if 'Mods/NeoCat/NeoCat.dll' not in files or 'NativeLoader/winmm.dll' not in files:
    raise RuntimeError('Build the native package first')
files['READ ME.txt'] = ('''NEOCAT {version} - SHARED MULTIPLAYER LIBRARY

Requires Blueprint Loader and Native Loader on every PC.
With the game closed, copy Mods/NeoCat into Dungeons/Content/Paks/~mods/.
If Native Loader is not installed, copy NativeLoader/winmm.dll next to
the game executable in Dungeons/Binaries/Win64 (Steam) or WinGDK (Launcher).
The included loader is built from the upstream commit recorded beside it.

NeoCat starts automatically with the game. No launcher or game watcher.
Install your multiplayer client mod separately. This archive has no demo
effects or key bindings. The Star Party archive is a separate test package.

ntfy exchanges connection details only, stopping when connected and
resuming for reconnection. All application data waits for native Tailcat.
Tailcat attempts direct UDP and can use DERP when direct access is unavailable.
No gameplay fallback to the old public relay. Bootstrap descriptors are public.

Developers: require NeoCat>={version} and call Net.Start(this).
Blueprint API: /Game/Mods/NeoCat/API.API_C (version 1).
Documentation: docs/tailcat-multiplayer.md in the NeoRune repository.
Measured co-op RTT: 19-103 ms; 50 ms is not a guaranteed internet maximum.
Level-travel/rejoin co-op validation is not claimed as complete.
'''.format(version=version)).encode('utf-8')
files['SHA256SUMS.txt'] = ''.join(hashlib.sha256(data).hexdigest() + '  ' + name + '\n' for name, data in sorted(files.items())).encode()
with zipfile.ZipFile(output, 'w', zipfile.ZIP_DEFLATED) as archive:
    for name, data in sorted(files.items()): archive.writestr(name, data)
with zipfile.ZipFile(output) as archive:
    assert archive.testzip() is None
    assert not any('TailcatDemo' in name or '/Web/' in name for name in archive.namelist())
print('Verified library-only package: ' + str(output))
