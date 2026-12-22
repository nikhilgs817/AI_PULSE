"""Talks to AiPulse --mcp the way Command Center does and checks the investigation tools.

Usage: python3 tests/mcp_smoke.py path/to/AiPulse
"""
import json, subprocess, sys, tempfile, time
from pathlib import Path


def main(exe: str) -> None:
    with tempfile.TemporaryDirectory(prefix="aipulse-mcp-") as folder:
        # A short collection run creates a real database.
        subprocess.run([exe, "--collect", "--seconds", "8", "--data-dir", folder], check=True, timeout=120)

        def call(*messages):
            lines = [{"jsonrpc": "2.0", "id": i + 1, **m} for i, m in enumerate(messages)]
            done = subprocess.run([exe, "--mcp", "--data-dir", folder], input="\n".join(map(json.dumps, lines)) + "\n",
                                  capture_output=True, text=True, timeout=60)
            assert done.returncode == 0, done.stderr
            return [json.loads(line)["result"] for line in done.stdout.splitlines()]

        def tool(name, **arguments):
            return {"method": "tools/call", "params": {"name": name, "arguments": arguments}}

        started, listed, info = call({"method": "initialize", "params": {"protocolVersion": "2025-06-18"}}, {"method": "tools/list"}, tool("cc_info"))
        assert started["serverInfo"]["name"] == "ai-pulse"
        tools = {t["name"]: t for t in listed["tools"]}
        own = {"hosts", "incidents", "investigate", "search_logs", "trace"}
        assert own <= tools.keys() and own == set(info["structuredContent"]["own_tools"])
        assert all(tools[n]["annotations"]["readOnlyHint"] for n in own)
        print("PASS: the investigation tools are listed as read-only")

        clock = time.strftime("%H:%M")
        hosts, recent, moment, logs, trace, status, incidents = call(tool("hosts"), tool("investigate", minutes=5), tool("investigate", at=clock, minutes=5),
            tool("search_logs", level="DEBUG"), tool("trace", trace_id="ab" * 16), tool("cc_status"), tool("incidents", open_only=True))
        assert incidents["structuredContent"]["open"] == 0 and incidents["structuredContent"]["incidents"] == []
        assert len(hosts["structuredContent"]["hosts"]) == 1
        found = recent["structuredContent"]
        assert any(m["metric"] == "CPU utilization" for m in found["metrics"]) and found["findings"], found
        assert not moment["isError"] and isinstance(logs["structuredContent"]["lines"], list) and trace["structuredContent"]["spans"] == []
        assert status["structuredContent"]["state"] in ("ok", "warn")
        print("PASS: hosts, incidents, investigate, search_logs, trace and status answer from recorded history")

        for bad in (tool("investigate", minutes=1), tool("investigate", at="soon"), tool("search_logs", level="LOUD"), tool("trace", trace_id="x")):
            assert call(bad)[0]["isError"], bad
        print("PASS: invalid arguments are explained instead of failing the connection")


if __name__ == "__main__":
    main(sys.argv[1])
