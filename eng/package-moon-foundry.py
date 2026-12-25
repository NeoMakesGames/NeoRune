"""Package only original Moon Foundry content and its compiled test mod."""
from pathlib import Path
import hashlib
import json
import zipfile
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
sample = root / 'samples/MoonFoundry'
files = {'READ ME.md': (sample / 'README.md').read_bytes(), 'LICENSE.txt': (root / 'LICENSE').read_bytes()}
for suffix in ('.pak', '.utoc', '.ucas', '.neorune.json'):
    path = sample / 'bin/NeoRune/Pak' / ('MoonFoundry_P' + suffix)
    files['Mods/MoonFoundry/' + path.name] = path.read_bytes()
files['BUILD.json'] = json.dumps({
    'mod': 'MoonFoundry', 'version': ET.parse(sample / 'MoonFoundry.csproj').findtext('.//Version'), 'sdk': '2.0.0-test.20261114.1',
    'currentNativeHelpersLinked': True, 'scope': 'solo normal Offline hero, existing native navigation, game-registered spawn marker enemy',
    'combatPlaytestVerified': False, 'priorBuildSoloCombatVerified': True,
    'coOpVerified': False, 'nativeMissionRegistration': False, 'nativeIdentityIsolatedVerified': True,
    'selectedHeroIdentityVerified': False, 'inventoryPersistenceVerified': False,
}, indent=2).encode()
files['SHA256SUMS.txt'] = ''.join(hashlib.sha256(data).hexdigest() + '  ' + name + '\n' for name, data in sorted(files.items())).encode()
output = root / 'artifacts/MoonFoundry-test.zip'
with zipfile.ZipFile(output, 'w', zipfile.ZIP_DEFLATED) as archive:
    for name, data in sorted(files.items()): archive.writestr(name, data)
with zipfile.ZipFile(output) as archive:
    assert archive.testzip() is None
    for name in archive.namelist():
        assert name.startswith('Mods/MoonFoundry/') or name in ('READ ME.md', 'LICENSE.txt', 'BUILD.json', 'SHA256SUMS.txt')
print('Verified solo native encounter test:', output)
