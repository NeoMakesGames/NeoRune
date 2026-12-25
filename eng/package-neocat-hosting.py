"""Whitelist the hosting test payload; never traverse research/profile directories."""
from pathlib import Path
import hashlib
import json
import zipfile
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
stage = root / 'artifacts/hosting-stage/Mods/NeoCat'
files = {}
required = ('NeoCat.dll', 'NeoRune.Multiplayer.exe', 'NeoCat.GameTransport.exe', 'tailcat.exe',
            'NEORUNE-LICENSE.txt', 'TAILCAT-LICENSE.txt', 'THIRD-PARTY-NOTICES.md')
for name in required:
    files['Mods/NeoCat/' + name] = (stage / name).read_bytes()
for mod in ('NeoCat', 'NeoCatHostingTest'):
    pak = root / 'samples' / mod / 'bin/NeoRune/Pak'
    for suffix in ('.pak', '.utoc', '.ucas', '.neorune.json'):
        path = pak / (mod + '_P' + suffix)
        files['Mods/' + mod + '/' + path.name] = path.read_bytes()
for name in ('TAILCAT-LICENSE.txt', 'GO-LICENSE.txt', 'DEPENDENCY-NOTICES.txt'):
    files['Mods/NeoCat/Licenses/' + name] = (stage / 'Licenses' / name).read_bytes()
loader = root / 'artifacts/native-loader'
files['NativeLoader/winmm.dll'] = (loader / 'ewanhowell5195-MCD2-NativeLoader-99e883b/winmm.dll').read_bytes()
files['NativeLoader/source-commit.txt'] = (loader / 'source-commit.txt').read_bytes()
files['NativeLoader/SOURCE.txt'] = b'Unmodified Native Loader by ewanhowell5195: https://github.com/ewanhowell5195/MCD2-NativeLoader\nInstall winmm.dll beside Dungeons-Win64-Shipping.exe. Keep an existing compatible Native Loader.\n'
files['READ ME.md'] = (root / 'samples/NeoCatHostingTest/README.md').read_bytes()
files['BUILD.json'] = json.dumps({
    'type': 'experimental-offline-hosting-test', 'NeoCat': ET.parse(root / 'samples/NeoCat/NeoCat.csproj').findtext('.//Version'), 'NeoCatHostingTest': ET.parse(root / 'samples/NeoCatHostingTest/NeoCatHostingTest.csproj').findtext('.//Version'),
    'gameBuild': 'any (runtime lookup)', 'tailcat': 'v0.7.0',
    'nativeHostVerified': 'isolated engine-only world; same hero and world',
    'selectedCharacterHostVerified': True, 'friendAttachmentVerified': False,
    'gameplayRelayFallback': False,
    'joinHandoffCandidate': 'direct engine client connection after normal hero initialization; actual travel and multiplayer roster required',
    'endToEndJoinVerified': False,
}, indent=2).encode()
files['SHA256SUMS.txt'] = ''.join(hashlib.sha256(data).hexdigest() + '  ' + name + '\n' for name, data in sorted(files.items())).encode()
output = root / 'artifacts/NeoCat-OfflineHosting-test.zip'
with zipfile.ZipFile(output, 'w', zipfile.ZIP_DEFLATED) as archive:
    for name, data in sorted(files.items()): archive.writestr(name, data)
with zipfile.ZipFile(output) as archive:
    assert archive.testzip() is None
    assert all(not name.endswith('.sav') and 'isolated-user' not in name for name in archive.namelist())
print('Verified hosting test archive:', output)
