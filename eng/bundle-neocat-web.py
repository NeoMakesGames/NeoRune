"""Bundle the fingerprinted rebuilt runtime locally, without file:// fetch/CORS or a live demo dependency."""
import base64
import hashlib
import json
import pathlib
import shutil
import sys

root = pathlib.Path(__file__).resolve().parent.parent
cache = root / 'artifacts/tailcat-web'
output = pathlib.Path(sys.argv[1])
cache.mkdir(parents=True, exist_ok=True)
output.mkdir(parents=True, exist_ok=True)
manifest = json.loads((cache / 'patched-manifest.json').read_text(encoding='utf-8'))
for name, digest in manifest['assets'].items():
    if hashlib.sha256((cache / name).read_bytes()).hexdigest() != digest:
        raise RuntimeError('Rebuilt runtime checksum mismatch: ' + name)
wasm = (cache / 'main-patched.wasm').read_bytes()
encoded = base64.b64encode(wasm).decode('ascii')
chunks = [encoded[i:i+65536] for i in range(0, len(encoded), 65536)]
with (output / 'wasm-bytes.js').open('w', encoding='utf-8') as file:
    file.write('/* Fingerprinted official Tailcat WebAssembly; see runtime-manifest.json. */\n')
    file.write('window.NeoCatWasmBytes=function(){var parts=' + json.dumps(chunks) + ';var out=new Uint8Array(' + str(len(wasm)) + '),at=0;')
    file.write('for(var p=0;p<parts.length;p++){var s=atob(parts[p]);for(var i=0;i<s.length;i++)out[at++]=s.charCodeAt(i);}return out;};\n')
shutil.copyfile(cache / 'wasm_exec-patched.js', output / 'wasm_exec.js')
for name in ('index.html', 'transport.js'):
    shutil.copyfile(root / 'src/NeoCat.Web' / name, output / name)
(output / 'runtime-manifest.json').write_text(json.dumps(manifest, indent=2), encoding='utf-8')
print('Bundled verified local Tailcat runtime (' + str(len(wasm)) + ' WebAssembly bytes)')
