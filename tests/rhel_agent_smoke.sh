#!/usr/bin/env bash
# Installs the RPM on a clean Red Hat compatible system with systemd, makes a hub there and adds the same computer with one command.
# Usage: tests/rhel_agent_smoke.sh <image> <rpm>
set -euo pipefail
image="$1"; rpm="$(realpath "$2")"; box="ai-pulse-rhel-$$"
docker run -d --name "$box" --hostname server1 --privileged --cgroupns=host -v /sys/fs/cgroup:/sys/fs/cgroup:rw -v "$rpm:/tmp/ai-pulse.rpm:ro" "$image" /sbin/init >/dev/null
trap 'docker exec "$box" journalctl -u aipulse-agent -u aipulse-hub --no-pager -n 30 || true; docker rm -f "$box" >/dev/null' ERR
in_box() { docker exec "$box" bash -euo pipefail -c "$1"; }
for _ in $(seq 30); do in_box 'systemctl is-system-running 2>/dev/null | grep -qE "running|degraded"' && break; sleep 1; done
in_box 'cat /etc/redhat-release; dnf install -y -q /tmp/ai-pulse.rpm; rpm -q ai-pulse'
in_box 'ai-pulse --init-hub --hostname server1 --data-dir /root/hub; ai-pulse --install-fleet hub --source-config /root/hub --data-dir /root/log; systemctl is-active aipulse-hub'
in_box 'ai-pulse --create-agent-config --hub-connection /root/hub/dashboard-connection.json --data-dir /root/pair'
# A name nobody knows gives advice and installs nothing.
in_box 'sed "s#https://server1#https://no-such-hub.invalid#" /root/pair/agent.json > /root/pair/wrong.json; if ai-pulse --join-hub /root/pair/wrong.json --data-dir /root/log 2>/tmp/said; then exit 1; fi; grep -q -- --hub-address /tmp/said; test ! -e /var/lib/aipulse-agent/agent.json'
in_box 'ai-pulse --join-hub /root/pair/wrong.json --hub-address 127.0.0.1 --data-dir /root/log; systemctl is-active aipulse-agent; systemctl is-enabled aipulse-agent'
in_box 'ai-pulse --check-fleet --hub-connection /root/hub/dashboard-connection.json --data-dir /root/log; grep -q Live /root/log/fleet-check.json'
# The same installation again is an update: it keeps the pairing.
in_box 'ai-pulse --install-fleet agent --source-config /var/lib/aipulse-agent --data-dir /root/log; sleep 3; systemctl is-active aipulse-agent; ai-pulse --check-fleet --hub-connection /root/hub/dashboard-connection.json --data-dir /root/log'
in_box 'ai-pulse --remove-fleet agent --data-dir /root/log; ai-pulse --remove-fleet hub --data-dir /root/log; dnf remove -y -q ai-pulse; test ! -e /usr/bin/ai-pulse'
docker rm -f "$box" >/dev/null
echo "PASS: $image"
