"""Load NeoCat.dll the same way Native Loader does, outside the game. Check startup and host-exit cleanup."""
import argparse
import ctypes
import json
import pathlib
import subprocess
import sys
import time
import urllib.error
import urllib.request

parser = argparse.ArgumentParser()
parser.add_argument("--dll", required=True)
parser.add_argument("--host", action="store_true")
args = parser.parse_args()
if args.host:
    library = ctypes.WinDLL(str(pathlib.Path(args.dll).resolve()))
    library.NeoCatState.restype = ctypes.c_ulong
    library.NeoCatError.restype = ctypes.c_ulong
    deadline = time.monotonic() + 10
    while library.NeoCatState() not in (2, 3) and time.monotonic() < deadline:
        time.sleep(0.05)
    print(json.dumps({"state": library.NeoCatState(), "error": library.NeoCatError()}), flush=True)
    sys.stdin.readline()
    sys.exit(0)

http = urllib.request.build_opener(urllib.request.ProxyHandler({}))
def running():
    try:
        with http.open("http://127.0.0.1:28741/v1/status/NeoCat", timeout=1) as response:
            return response.read().decode() == "NeoCat/1"
    except (OSError, urllib.error.HTTPError):
        return False

if running():
    raise RuntimeError("A NeoCat service is already running; test did not touch it")
for forced in (False, True):
    process = subprocess.Popen([sys.executable, __file__, "--host", "--dll", args.dll],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
        creationflags=subprocess.CREATE_NO_WINDOW)
    try:
        status = json.loads(process.stdout.readline())
        assert status["state"] == 3, f"Native startup failed: {status}"
        deadline = time.monotonic() + 20
        while not running() and time.monotonic() < deadline:
            time.sleep(0.1)
        assert running(), "Native DLL did not start the local transport"
        request = urllib.request.Request('http://127.0.0.1:28741/v1/game-join/NeoCat', data=b'invalid', method='POST')
        try:
            http.open(request, timeout=15)
            raise AssertionError('Invalid game invitation accepted')
        except urllib.error.HTTPError as error:
            assert error.code == 400, f'Unexpected game transport response: {error.code}'
        with http.open('http://127.0.0.1:28743/status', timeout=2) as response:
            assert response.read().decode().startswith('closed|'), 'Native game adapter did not start'
        if forced:
            process.kill()
        else:
            process.stdin.write("stop\n"); process.stdin.flush()
        process.wait(timeout=10)
        deadline = time.monotonic() + 5
        while running() and time.monotonic() < deadline:
            time.sleep(0.1)
        assert not running(), "Transport outlived its native host"
        try:
            http.open('http://127.0.0.1:28743/status', timeout=1)
            raise AssertionError('Native game adapter outlived its host')
        except OSError:
            pass
        print("PASS NeoCat DLL startup and " + ("forced" if forced else "normal") + " host-exit cleanup")
    finally:
        if process.poll() is None:
            process.kill(); process.wait(timeout=10)
