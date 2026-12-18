"""Process test on temporary data and fixture sockets only."""
import argparse
import concurrent.futures
import contextlib
import http.server
import json
import pathlib
import secrets
import socket
import sqlite3
import subprocess
import tempfile
import threading
import time
import urllib.request


HTTP = urllib.request.build_opener(urllib.request.ProxyHandler({}))
PROMPT = b"SECRET_RELAY_PROMPT"


def request(base, path, key=None, data=None, timeout=5):
    headers = {"X-AIPULSE-Read-Key": key} if key else {}
    if data:
        headers["Content-Type"] = "application/json"
    with HTTP.open(urllib.request.Request(base + path, data=data, headers=headers), timeout=timeout) as response:
        return json.load(response)


def eventually(read, ready, reason, timeout=20):
    until = time.monotonic() + timeout
    while time.monotonic() < until:
        try:
            value = read()
            if ready(value):
                return value
        except (OSError, ValueError, sqlite3.OperationalError):
            pass
        time.sleep(0.1)
    raise AssertionError(reason)


class Backend(http.server.BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def reply(self, status, data):
        body = json.dumps(data).encode() + b"\n"
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        with contextlib.suppress(BrokenPipeError, ConnectionResetError):
            self.wfile.write(body)

    def do_GET(self):
        if self.path == "/api/version":
            self.reply(200, {"version": "0.0-fixture"})
        elif self.path in ("/api/ps", "/api/tags") and self.server.ready:
            self.reply(200, {"models": [{"name": self.server.model, "size": 0}]})
        elif self.path in ("/api/ps", "/api/tags"):
            self.reply(503, {"error": "backend starting"})
        else:
            self.reply(404, {})

    def do_POST(self):
        self.rfile.read(int(self.headers.get("Content-Length", 0)))
        self.server.requests += 1
        self.server.request_started.set()
        if not self.server.resume_request.wait(timeout=50):
            self.reply(503, {"error": "test did not release the request"})
            return
        self.reply(200, {"model": self.server.model, "done": True, "prompt_eval_count": 12, "eval_count": 7})


class FixtureServer(http.server.ThreadingHTTPServer):
    request_queue_size = 32


def fixture(model, ready=True):
    server = FixtureServer(("127.0.0.1", 0), Backend)
    server.ready = ready
    server.model = model
    server.requests = 0
    server.request_started = threading.Event()
    server.resume_request = threading.Event()
    server.resume_request.set()
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


def stop_fixture(server):
    server.shutdown()
    server.server_close()


def free_ipv4_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def ipv6_available():
    if not socket.has_ipv6:
        return False
    try:
        with socket.socket(socket.AF_INET6) as s:
            s.bind(("::1", 0))
        return True
    except OSError:
        return False


def db_row(path, query):
    with contextlib.closing(sqlite3.connect(path, timeout=5)) as db:
        return db.execute(query).fetchone()


def test(executable, root):
    backend = fixture("managed-fixture", ready=False)
    dual = ipv6_available()
    conflicting = fixture("direct-fixture") if dual else None
    listen_port = conflicting.server_port if conflicting else free_ipv4_port()
    config = dict(ListenPort=listen_port, BackendPort=backend.server_port,
                  LaunchBackend=False, ReadKey=secrets.token_hex(32))
    (root / "usage-relay.json").write_text(json.dumps(config), encoding="utf-8")
    v4 = f"http://127.0.0.1:{listen_port}"
    v6 = f"http://[::1]:{listen_port}"
    (root / "settings.json").write_text(json.dumps({
        "ReadAgentUsage": False, "TelemetryPort": 0, "EnableGateway": False,
        "LastBackup": "2099-01-01T00:00:00Z", "OllamaUrl": v4
    }), encoding="utf-8")
    command = [executable, "--usage-relay", "--data-dir", str(root)]
    log = root / "relay-process.log"
    usage = root / "data/pulse.db"
    ledger = root / "relay/usage.db"

    def start_relay():
        with log.open("ab") as output:
            return subprocess.Popen(command, stdout=output, stderr=subprocess.STDOUT)

    def runtime(base):
        return request(base, "/aipulse/runtime", config["ReadKey"])

    def wait_route(base, ready):
        return eventually(lambda: runtime(base), lambda value: value.get("ready") == ready,
                          f"Relay at {base} did not report readiness {ready}. Check {log}")

    def collect(data_root):
        collector = [executable, "--collect", "--seconds", "3", "--data-dir", str(data_root)]
        subprocess.run(collector, timeout=45, check=True, capture_output=True)

    def capture(base, timeout=5):
        body = b'{"model":"managed-fixture","prompt":"' + PROMPT + b'"}'
        response = request(base, "/api/generate", data=body, timeout=timeout)
        assert response["eval_count"] == 7 and response["model"] == "managed-fixture"

    def check_usage(path, expected):
        query = "select count(*),sum(input),sum(output) from usage where source='Ollama'"
        assert db_row(path, query) == (expected, 12 * expected, 7 * expected)

    relay = start_relay()
    try:
        first_route = v6 if dual else v4
        wait_route(first_route, False)
        backend.ready = True
        first = wait_route(first_route, True)
        capture(first_route)
        if conflicting:
            assert request(v4, "/api/ps")["models"][0]["name"] == "direct-fixture", "Occupied route was disturbed"
            collect(root)
            details = db_row(usage, "select state,detail from usage_sources where source='Persistent Ollama capture'")
            assert details[0] == "Partial coverage" and v4 in details[1] and "capture bypassed" in details[1], details
            check_usage(usage, 1)
            stop_fixture(conflicting)
            conflicting = None
            second = wait_route(v4, True)
            assert all(first[field] == second[field] for field in ("relay", "store", "backend")), (first, second)
            capture(v4)

        backend.ready = False
        wait_route(v4, False)
        if dual:
            wait_route(v6, False)
        backend.ready = True
        last = wait_route(v4, True)
        assert last["relay"] == first["relay"]
        backend.request_started.clear()
        backend.resume_request.clear()
        with concurrent.futures.ThreadPoolExecutor(max_workers=1) as pending:
            inference = pending.submit(capture, v4, 55)
            try:
                assert backend.request_started.wait(5), "Inference did not reach the backend"
                collect(root)
                assert not inference.done(), "Stopping the collector interrupted in-flight inference"
            finally:
                backend.resume_request.set()
            inference.result(timeout=5)
        expected = 3 if dual else 2
        eventually(lambda: db_row(ledger, "select count(*) from usage"), lambda row: row[0] == expected,
                   "Relay did not persist all requests before restart")
        assert backend.requests == expected, "Each captured request should reach the backend once"

        relay.kill()
        relay.wait(timeout=10)
        relay = start_relay()
        restarted = wait_route(v4, True)
        assert restarted["relay"] != first["relay"] and restarted["store"] == first["store"]
        if dual:
            assert wait_route(v6, True) == restarted
        for _ in range(2):
            collect(root)
        check_usage(usage, expected)
        coverage_query = "select state,detail from usage_sources where source='Persistent Ollama capture'"
        coverage = db_row(usage, coverage_query)
        if coverage[0] != "Connected":
            collect(root)
            coverage = db_row(usage, coverage_query)
        assert coverage[0] == "Connected", coverage
        assert db_row(ledger, "select count(*) from sync_events where kind='usage'") == (0,)

        fresh = root / "fresh-dashboard"
        fresh.mkdir()
        for name in ("usage-relay.json", "settings.json"):
            (fresh / name).write_bytes((root / name).read_bytes())
        collect(fresh)
        check_usage(fresh / "data/pulse.db", expected)
        for path in (usage, ledger):
            assert PROMPT not in path.read_bytes()
        print("PASS: API readiness, loopback recovery, capture across collector shutdown, replay, and prompt privacy")
        if not dual:
            print("SKIP: split route regression requires an IPv6 loopback listener")
    finally:
        if relay.poll() is None:
            relay.terminate()
            try:
                relay.wait(timeout=10)
            except subprocess.TimeoutExpired:
                relay.kill()
                relay.wait(timeout=10)
        if conflicting:
            stop_fixture(conflicting)
        stop_fixture(backend)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("executable")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="aipulse-relay-smoke-") as temp:
        test(str(pathlib.Path(args.executable).resolve()), pathlib.Path(temp))


if __name__ == "__main__":
    main()
