"""Build the fixed-port native-game UDP adapter against the pinned Tailcat source."""
from pathlib import Path
import argparse
import os
import shutil
import subprocess

parser = argparse.ArgumentParser()
parser.add_argument('--test', action='store_true')
args = parser.parse_args()
root = Path(__file__).resolve().parents[1]
upstream = root / 'artifacts/tailcat-web/build/tailscale-tailcat-546a07d'
if not (upstream / 'go.mod').is_file():
    raise RuntimeError('Prepare the pinned Tailcat v0.7.0 source first')
target = upstream / 'cmd/neocat-game'
target.mkdir(parents=True, exist_ok=True)
for path in (root / 'src/NeoCat.GameTransport').glob('*.go'):
    shutil.copyfile(path, target / path.name)
go = shutil.which('go') or str(upstream.parent / 'go/bin/go.exe')
environment = dict(os.environ, GOTOOLCHAIN='auto')
subprocess.run([go, 'fmt', './cmd/neocat-game'], cwd=upstream, env=environment, check=True)
if args.test:
    subprocess.run([go, 'test', '-count=1', '-timeout=60s', './cmd/neocat-game'], cwd=upstream, env=environment, check=True)
out = root / 'artifacts/hosting-stage/Mods/NeoCat/NeoCat.GameTransport.exe'
out.parent.mkdir(parents=True, exist_ok=True)
subprocess.run([go, 'build', '-trimpath', '-o', str(out), './cmd/neocat-game'], cwd=upstream, env=environment, check=True)
print('Built native game UDP transport:', out)
licenses = out.parent / 'Licenses'
licenses.mkdir(parents=True, exist_ok=True)
shutil.copyfile(upstream / 'LICENSE', licenses / 'TAILCAT-LICENSE.txt')
goroot = subprocess.check_output([go, 'env', 'GOROOT'], cwd=upstream, env=environment, text=True).strip()
shutil.copyfile(Path(goroot) / 'LICENSE', licenses / 'GO-LICENSE.txt')
modules = subprocess.check_output([go, 'list', '-deps', '-f', '{{if .Module}}{{.Module.Dir}}{{end}}', './cmd/neocat-game'], cwd=upstream, env=environment, text=True)
notices = []
for directory in sorted(set(modules.splitlines())):
    if not directory: continue
    module = Path(directory)
    for path in sorted(module.iterdir()):
        if path.is_file() and path.name.upper().startswith(('LICENSE', 'COPYING', 'NOTICE')):
            notices.append('\n=== ' + module.name + '/' + path.name + ' ===\n' + path.read_text(encoding='utf-8', errors='replace'))
(licenses / 'DEPENDENCY-NOTICES.txt').write_text('\n'.join(notices), encoding='utf-8')
