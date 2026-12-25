"""Build the pinned Tailcat browser runtime. Requires Go (automatic Go toolchain selection enabled)."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tarfile
import urllib.request

root = Path(__file__).resolve().parent.parent
cache = root / 'artifacts/tailcat-web'
build = cache / 'build'
build.mkdir(parents=True, exist_ok=True)
archive = build / 'tailcat-source.tar.gz'
source_sha = '29678d8c24203fc7caa1c90bab21eb0323a3f090d8c5101876d28e55e719d9f3'
if not archive.exists():
    urllib.request.urlretrieve('https://api.github.com/repos/tailscale/tailcat/tarball/v0.7.0', archive)
if hashlib.sha256(archive.read_bytes()).hexdigest() != source_sha:
    raise RuntimeError('Pinned source archive changed; review before updating its checksum')
with tarfile.open(archive) as tar:
    for member in tar.getmembers():
        destination = (build / member.name).resolve()
        if not destination.is_relative_to(build.resolve()) or member.issym() or member.islnk():
            raise RuntimeError('Unsafe source archive member')
    tar.extractall(build)
source = build / 'tailscale-tailcat-546a07d'
path = source / 'web/main_js.go'
text = path.read_text(encoding='utf-8')
before = '\t\t\t\tsrv.Close()\n\t\t\t\treturn nil'
after = '\t\t\t\tgo srv.Close()\n\t\t\t\treturn nil'
if text.count(before) != 1:
    raise RuntimeError('Listener close patch no longer matches')
text = text.replace(before, after)
before = '\t\t\tc.Close()\n\t\t\tif onClose != nil {\n\t\t\t\tonClose()\n\t\t\t}\n\t\t\treturn nil'
after = '\t\t\tgo func() {\n\t\t\t\tc.Close()\n\t\t\t\tif onClose != nil { onClose() }\n\t\t\t}()\n\t\t\treturn nil'
if text.count(before) != 1:
    raise RuntimeError('Connection close patch no longer matches')
path.write_text(text.replace(before, after), encoding='utf-8')
go = shutil.which('go') or str(build / 'go/bin/go.exe')
environment = dict(os.environ, GOOS='js', GOARCH='wasm', GOTOOLCHAIN='auto')
subprocess.run([go, 'build', '-trimpath', '-o', str(cache / 'main-patched.wasm'), './web'], cwd=source, env=environment, check=True)
goroot = subprocess.check_output([go, 'env', 'GOROOT'], cwd=source, env=environment, text=True).strip()
shutil.copyfile(Path(goroot) / 'lib/wasm/wasm_exec.js', cache / 'wasm_exec-patched.js')
manifest = {
    'source': 'https://github.com/tailscale/tailcat/tree/v0.7.0',
    'sourceArchiveSha256': source_sha,
    'go': subprocess.check_output([go, 'version'], cwd=source, env=environment, text=True).strip(),
    'patch': 'Asynchronous exported browser listener and connection close callbacks.',
    'assets': {name: hashlib.sha256((cache / name).read_bytes()).hexdigest() for name in ('main-patched.wasm', 'wasm_exec-patched.js')},
}
(cache / 'patched-manifest.json').write_text(json.dumps(manifest, indent=2), encoding='utf-8')
licenses = root / 'src/NeoCat.Web/licenses'
licenses.mkdir(parents=True, exist_ok=True)
shutil.copyfile(source / 'LICENSE', licenses / 'TAILCAT-LICENSE.txt')
shutil.copyfile(Path(goroot) / 'LICENSE', licenses / 'GO-LICENSE.txt')
# Include notices for modules actually linked into this WASM target.
modules = subprocess.check_output([go, 'list', '-deps', '-f', '{{if .Module}}{{.Module.Dir}}{{end}}', './web'], cwd=source, env=environment, text=True)
notices = []
for directory in sorted(set(modules.splitlines())):
    if not directory:
        continue
    module = Path(directory)
    files = sorted(p for p in module.iterdir() if p.is_file() and p.name.upper().startswith(('LICENSE', 'COPYING', 'NOTICE')))
    for notice in files:
        notices.append('\n=== ' + module.name + '/' + notice.name + ' ===\n' + notice.read_text(encoding='utf-8', errors='replace'))
(licenses / 'DEPENDENCY-NOTICES.txt').write_text('\n'.join(notices), encoding='utf-8')
print('Built patched Tailcat browser runtime and dependency notices')
