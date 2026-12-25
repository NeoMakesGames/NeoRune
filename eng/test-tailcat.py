"""Real two-companion smoke test. Uses the pinned Tailcat binary, never prints credentials.
Run after building NeoRune.Multiplayer: python eng/test-tailcat.py --tailcat <tailcat.exe>
"""
import concurrent.futures
import argparse
import json
import pathlib
import subprocess
import time
import urllib.error
import urllib.request
import tempfile
import os

root = pathlib.Path(__file__).resolve().parent.parent
parser = argparse.ArgumentParser()
parser.add_argument("--tailcat", required=True)
parser.add_argument("--companion", help="Test a published executable instead of the Debug DLL")
args = parser.parse_args()
dll = root / "src/NeoRune.Multiplayer/bin/Debug/net10.0/NeoRune.Multiplayer.dll"
processes = []
diagnostics = tempfile.TemporaryDirectory(prefix="neorune-tailcat-")
logs = []
http = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def request(port, path, body=None, origin=None):
    headers = {"Content-Type": "text/plain"}
    if origin:
        headers["Origin"] = origin
    req = urllib.request.Request(f"http://127.0.0.1:{port}{path}",
        data=body.encode("utf-8") if body is not None else None, headers=headers)
    try:
        with http.open(req, timeout=50) as response:
            return response.status, response.read().decode("utf-8")
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode("utf-8")


def topic(mod, name):
    value = 7
    for char in name:
        value = (value * 131 + ord(char)) % 2147483629
    return f"nr1-{mod}-{value}"


try:
    for local, wire in [(28841, 28842), (28843, 28844)]:
        log = open(pathlib.Path(diagnostics.name) / f"{local}.log", "w+")
        logs.append(log)
        command = [str(pathlib.Path(args.companion).resolve())] if args.companion else ["dotnet", str(dll)]
        processes.append(subprocess.Popen(command + ["--local-port", str(local),
            "--wire-port", str(wire), "--tailcat", str(pathlib.Path(args.tailcat).resolve())],
            stdout=subprocess.DEVNULL, stderr=log, env={**os.environ, "NEORUNE_TAILCAT_DEBUG": "1"},
            creationflags=subprocess.CREATE_NO_WINDOW if hasattr(subprocess, "CREATE_NO_WINDOW") else 0))
    for port in (28841, 28843):
        deadline = time.monotonic() + 15
        while True:
            try:
                request(port, "/")
                break
            except OSError:
                if time.monotonic() > deadline:
                    raise RuntimeError("Companion did not start") from None
                time.sleep(0.1)
    status, offer = request(28841, "/v1/room/Demo", "Alice\nBob")
    assert status == 200, f"Host creation failed: HTTP {status}"
    status, _ = request(28843, "/v1/room/Demo", "Bob\nAlice")
    assert status == 200, f"Client creation failed: HTTP {status}"
    # The games normally exchange this offer through ntfy; the test forwards it in memory.
    assert request(28841, "/v1/connect/Demo", offer) == (200, "waiting")
    deadline = time.monotonic() + 12
    answer = request(28843, "/v1/connect/Demo", offer)
    while answer != (200, "ready") and time.monotonic() < deadline:
        time.sleep(1)
        answer = request(28843, "/v1/connect/Demo", offer)
    if answer != (200, "ready"):
        ping = subprocess.run([args.tailcat, "--key=new", "ping", offer.split('|')[0]], capture_output=True, text=True, timeout=25)
        # Scrub the only sensitive values before reporting diagnostic text.
        for line in (ping.stdout + ping.stderr).splitlines():
            print(line.replace(offer.split('|')[0], "[address]"))
        for log in logs:
            log.flush(); log.seek(0)
            for line in log.read().splitlines():
                if any(word in line.lower() for word in ("dial", "proxy", "error", "failed", "refused", "forwarding")):
                    print(line)
        raise AssertionError(f"Client connection returned HTTP {answer[0]}")
    assert request(28841, "/v1/connect/Demo", offer) == (200, "ready")
    alice, bob = topic("Demo", "Alice"), topic("Demo", "Bob")
    for sender, receiver, sender_topic in [(28841, 28843, alice), (28843, 28841, bob)]:
        payload = 'X\tepoch-1\tM\twave\t\nX\tepoch-2\tM\ttext\tHello こんにちは 😀\\n\n.'
        started = time.monotonic()
        assert request(sender, f"/v1/relay/Demo/{sender_topic}", payload)[0] == 200
        status, body = request(receiver, f"/v1/relay/Demo/{sender_topic}/json?since=120s")
        assert status == 200
        messages = [json.loads(line) for line in body.splitlines()]
        assert messages[-1]["message"] == payload
        assert "こんにちは 😀" in body  # SDK gets literal Unicode, including non-BMP characters.
        assert request(receiver, f'/v1/relay/Demo/{sender_topic}/json?since={messages[-1]["id"]}') == (200, "")
        print(f"PASS real Tailcat send/read/cursor ({(time.monotonic()-started)*1000:.0f} ms, same machine)")
    # Both receivers are waiting before publishing: measure application ping/echo rather than polling cadence.
    def cursor(port, name):
        body = request(port, f'/v1/relay/Demo/{name}/json?since=0')[1]
        return json.loads(body.splitlines()[-1])['id'] if body else '0'
    incoming_cursor = cursor(28843, alice)
    reply_cursor = cursor(28841, bob)
    samples = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=2) as workers:
        for number in range(10):
            payload = 'native-rtt-' + str(number)
            def echo(since=incoming_cursor):
                status, body = request(28843, f'/v1/relay/Demo/{alice}/json?since={since}&wait=1')
                assert status == 200
                record = json.loads(body.splitlines()[-1])
                assert record['message'] == payload
                assert request(28843, f'/v1/relay/Demo/{bob}', payload)[0] == 200
                return record['id']
            echo_waiter = workers.submit(echo)
            reply_waiter = workers.submit(request, 28841, f'/v1/relay/Demo/{bob}/json?since={reply_cursor}&wait=1')
            started = time.perf_counter()
            assert request(28841, f'/v1/relay/Demo/{alice}', payload)[0] == 200
            status, body = reply_waiter.result(timeout=25)
            samples.append((time.perf_counter()-started)*1000)
            record = json.loads(body.splitlines()[-1]); assert status == 200 and record['message'] == payload
            reply_cursor = record['id']; incoming_cursor = echo_waiter.result(timeout=25)
    print(f'PASS native waiting-receiver ping/echo: min {min(samples):.1f}, mean {sum(samples)/len(samples):.1f}, max {max(samples):.1f} ms (same machine, not in-game F5)')
    direct = subprocess.run([args.tailcat, '--key=new', 'ping', '--until-direct', '--timeout=15s', offer.split('|')[0]], capture_output=True, text=True, timeout=25, creationflags=subprocess.CREATE_NO_WINDOW)
    pongs = [line for line in (direct.stdout + direct.stderr).splitlines() if line.startswith('pong in ')]
    assert direct.returncode == 0 and pongs and 'via DERP(' not in pongs[-1], 'Native direct UDP path did not establish in local smoke test'
    print('PASS direct native path established (same machine; remote NAT conditions may differ)')
    assert request(28841, "/v1/room/Demo", "Alice\nBob", "https://example.com")[0] == 403
    assert request(28842, "/v1/room/Demo", "Alice\nBob")[0] == 404
    assert request(28843, "/v1/relay/Demo/" + topic("OtherMod", "Bob"), "bad")[0] == 403
    # Departure rotates the capability. The old offer must no longer join the room.
    status, replacement = request(28841, "/v1/room/Demo", "Alice")
    assert status == 200 and replacement != offer
    assert request(28843, "/v1/connect/Demo", offer)[0] == 503
    print("PASS browser isolation, control-port isolation, mod isolation, departed-player capability rotation")
finally:
    # Ask the .NET hosts to shut down first so they dispose only their own Tailcat children.
    for process in processes:
        if process.poll() is None:
            if hasattr(subprocess, "CREATE_NO_WINDOW"):
                subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            else:
                process.terminate()
            process.wait(timeout=10)
    for log in logs:
        log.close()
    diagnostics.cleanup()
