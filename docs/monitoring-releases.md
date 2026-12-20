# Monitoring guide

## 1.0.0 • Health and navigation

Open Overview and look for Monitoring health. Add it from Edit layout if hidden. Check sample age, hub status, queued records and collector issues. Inspect coverage opens Token. An idle event source can be waiting for a request even when the connection works. Missing or stale data cannot establish zero usage.

Select a host in the title bar. Choose Link ranges on Overview or History to share the rolling duration with both pages and Token. Independent graph presets resume when unlinked. Choosing a Token preset or opening a Today token tile exits linked mode. The link lasts for the current session. Live hardware tiles remain instantaneous and Today tiles always use local midnight. Click a headline tile outside edit mode to open Hardware, Sensors, Agents, Models or Token.

## 2.0.0 • Graphs

Hover over history plots to compare the same instant across visible graphs. Drag horizontally over at least one minute to inspect a fixed interval. Double-click to resume the original range. Zoom applies to one graph. Gold markers show recent alert records and, for standalone monitoring, the starts and ends of local labs. Hover for details. The alert store keeps the latest state for each key, so these markers do not reconstruct every past transition.

## 3.0.0 • Subscriptions, traces and mobile

[View the screenshot gallery](SCREENSHOTS.md)

Click the compact meters or choose **Token → Compact meters…** to select ChatGPT, Claude, Gemini or a combination. Gemini displays five-hour and weekly percentages left from Gemini Apps. Antigravity CLI has a separate weekly reading. The Token page keeps all providers visible.

The compact window and the top of Token show ChatGPT and Claude five-hour and weekly percentages remaining for the signed-in desktop account. Hover for source and reset details. Use Refresh usage on Token to retry. Turn on local usage metadata in desktop Settings to enable reads. An expired reading or one older than 15 minutes displays a dash. Provider limits stay on the desktop and are separate from the selected host's observed tokens. Claude Code status-line setup and Codex metadata still apply.

Upgrade the hub, agents and desktop to use all fleet features. The Agents timeline groups OTLP spans for the selected host by full trace ID. Route instrumented services through the same receiver and propagate the trace context. Send OTLP/HTTP to the configured loopback endpoint, normally http://127.0.0.1:4319/v1/traces. Keep the receiver local and use a collector for forwarding. The view uses the latest 1,000 spans in the selected period and displays up to ten traces with 40 rows each. Missing parents may be outside that window. Older records without span IDs cannot be linked retroactively. Generic service spans do not count as model calls.

### Phone access

![Read-only mobile dashboard with simulated hosts](images/v3/mobile.png)

1. Use a hub HTTPS hostname reachable from the phone over your LAN or VPN. The phone must trust the certificate for that hostname. A desktop certificate pin does not provide browser trust. A localhost address points to the phone itself.
2. In Settings, open Central dashboard & Host Agents and choose Create 8-hour viewer key. This replaces the previous key.
3. Open the displayed /mobile address and enter the separate key. Never use your dashboard administrator credential. The phone displays all non-revoked host names, live status, CPU, GPU, RAM, model counts and active requests. It refreshes every five seconds while visible.
4. Choose Revoke mobile access when done. Restarting the hub also invalidates the key. Reloading the page requires re-entry. No additional listener or firewall rule is created.

The mobile screen excludes subscription limits, token history, prompts and host controls. It is disabled until you issue a viewer key.
