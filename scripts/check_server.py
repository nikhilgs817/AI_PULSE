"""Checks a server copy of AI Pulse from outside, the way a browser and a computer of yours would. Made-up names only.

    python scripts/check_server.py shut PAGE HUB       nobody gets in without signing in, a pairing file or a key
    python scripts/check_server.py pair PAGE FILE      makes a pairing file and downloads it, as the page does
    python scripts/check_server.py live PAGE           the paired computer sends its readings, and they are backed up
    python scripts/check_server.py same PAGE           the computer, its history and its backup are still there

PAGE and HUB are addresses such as http://127.0.0.1:11450 and https://127.0.0.1:11440. CHECK_HOST is the public address's host
name and CHECK_EMAIL a listed address. AIPULSE_SESSION_KEY is the server's own: with it this script makes the cookie that
signing in would give. Use a made-up one, never a real server's. Needs nothing but Python.
"""
import base64
import hashlib
import hmac
import json
import os
import ssl
import sys
import time
import urllib.error
import urllib.request

HOST, EMAIL, NAME = os.environ.get("CHECK_HOST", "pulse.example.com"), os.environ.get("CHECK_EMAIL", "sam@example.com"), "harbour-pc"
LOOSE = ssl.create_default_context()
LOOSE.check_hostname, LOOSE.verify_mode = False, ssl.CERT_NONE      # the hub's own certificate; the computers pin it
OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}), urllib.request.HTTPSHandler(context=LOOSE))


def cookie(email=EMAIL):
    body = base64.urlsafe_b64encode(json.dumps({"email": email, "until": int(time.time()) + 600, "kind": "session"}).encode()).decode()
    return f"aipulse_session={body}.{hmac.new(os.environ['AIPULSE_SESSION_KEY'].encode(), body.encode(), hashlib.sha256).hexdigest()}"


def ask(path, body=None, signed=EMAIL, host=HOST, origin=None, base=None):
    headers = {"Host": host, "X-AI-Pulse": "1", "Content-Type": "application/json"}
    if signed:
        headers["Cookie"] = cookie(signed)
    if origin:
        headers["Origin"] = origin
    req = urllib.request.Request((base or sys.argv[2]).rstrip("/") + path, json.dumps(body).encode() if body is not None else None, headers)
    try:
        with OPENER.open(req, timeout=30) as r:
            text = r.read().decode()
            return r.status, json.loads(text) if "json" in r.headers.get("content-type", "") else text
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode("utf-8", "replace")


def check(ok, text):
    print(("  ok    " if ok else "  FAIL  ") + text, flush=True)
    if not ok:
        raise SystemExit(1)


def until(test, text, seconds=60):
    end = time.time() + seconds
    while not (found := test()) and time.time() < end:
        time.sleep(1)
    check(found, text)
    return found


def computer():
    now = ask("/api/now")[1]
    return now if any(h["name"] == NAME for h in now["hosts"]) else None


def backup():
    return next(j for j in ask("/api/automation")[1]["jobs"] if j["id"] == "backup")


def shut():
    check(ask("/healthz", signed=None, host="10.0.0.9")[0] == 200 and ask("/readyz", signed=None, host="10.0.0.9")[0] == 200, "the health checks answer")
    check(ask("/api/now", signed=None)[0] == 401 and ask("/", signed=None)[0] == 401, "signed out, nothing is shown")
    check(ask("/api/now", signed="eve@example.com")[0] == 401, "a person who isn't on the list is refused")
    check(ask("/api/now", host="127.0.0.1")[0] == 403 and ask("/api/now", host="other.example.com")[0] == 403, "another host name is refused")
    check(ask("/api/do/hub", {}, origin="https://evil.example")[0] == 403, "another website can't send commands")
    check(ask("/api/do/stop", {})[0] == 403, "the page can't stop the server")
    hub = sys.argv[3]
    check(ask("/fleet/v1/hosts", signed=None, base=hub)[0] == 401 and ask("/fleet/v1/live", {}, signed=None, base=hub)[0] == 401, "the hub wants a key")
    check(ask("/fleet/v1/enroll", {"Code": "x", "InstallationId": "0" * 32, "Name": "x", "NetworkType": "Private LAN"}, signed=None, base=hub)[0] in (400, 401), "the hub wants a pairing file")
    check("AI Pulse" in ask("/")[1], "a listed person sees the page")


def pair():
    status, made = ask("/api/do/pair", {"name": NAME})
    check(status == 200, "the page makes a pairing file")
    status, text = ask("/file/" + made["file"])
    check(status == 200 and "PairingCode" in text, "and it can be downloaded")
    with open(sys.argv[3], "w", encoding="utf-8") as f:
        f.write(text)


def live():
    until(lambda: (n := computer()) and n["fresh"] and n["v"]["ram"], "the computer sends its readings")
    started = time.time()
    check(ask("/api/do/job-run", {"id": "backup"})[0] == 200, "a backup starts")
    until(lambda: (backup()["lastOk"] or 0) >= int(started), "the backup worked")


def back():
    """Ready again after a restart."""
    try:
        return ask("/readyz", signed=None)[0] == 200
    except OSError:
        return False


def same():
    until(back, "it is ready again")
    until(lambda: (n := computer()) and n["fresh"], "the computer is still there and came back by itself")
    until(lambda: ask("/api/series?id=ram.used&sec=3600")[1].get("points"), "so is its history")
    check(backup()["lastOk"] and backup()["recent"][0]["ok"], "so is the result of the backup")


if __name__ == "__main__":
    {"shut": shut, "pair": pair, "live": live, "same": same}[sys.argv[1]]()
    print("Passed")
