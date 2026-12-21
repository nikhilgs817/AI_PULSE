# Monitoring guide

## 4.0.0 • Investigate a workload

1. Select a host in the title bar. Open **Filters** on Overview, History, Models, Agents or Token. Pick a model and a named agent or usage source, then select a rolling interval. A recorded lab replaces that interval with its start and end. **Agents → Lab session** records intervals on the dashboard. You can apply one interval to several hosts by selecting it on each host.
2. Check **Overview** for the selected range. Range totals replace the usual daily totals while linked. Token CSV exports follow the same model, agent and time boundaries. The agent selector uses observed trace names and usage sources. A gateway call needs a matching trace identity to be assigned to a named agent. Unattributed server counters disappear when an agent is selected. Spawn counts have a source but no model, so a model selection hides them.
3. Hover over a graph to compare timestamps across visible charts. Drag across at least 60 seconds to zoom. With **Link ranges**, the selection follows you to the other workload pages. Double-click a graph to return to the lab or rolling window. **Reset interval** exits a fixed selection. **Clear filters** restores page controls. Independent chart overrides resume when unlinked. Filters are session choices. A host change clears them.
4. Compare the selected activity with host-wide utilization. CPU, GPU, memory and network plots measure the whole host. Live inventory, agent processes, monitoring health and account limits remain current. An overlapping GPU spike alone cannot identify which request caused it. The Prometheus Cluster page has its own time range and drag zoom.

![Linked workload window with event markers](images/v4/operations-linked.png)

### Check the monitoring system

**All hosts** shows connection, queue and collector status. Choose a host and open **Alerts** for each worker's last completion, next retry on failure, integration coverage and the latest 30 events. An on-schedule worker can have a disabled source or an idle exporter. A quiet request log or session import does not by itself trigger an outage. A stopped heartbeat or observed capture gap still does. Check **Token → Collection & recorded history** for what actually arrived. A dash means no usable observation.

A watchdog checks sampling, discovery, collector deadlines and token coverage every ten seconds after startup. A worker more than a minute past its deadline is flagged as stalled. Failed polls retry with increasing delays capped at two minutes. Cooperative cancellation bounds slow requests. A blocked native call cannot be forcibly interrupted by this retry loop. No second poll runs on top of the first. A sampling interruption over ten seconds is recorded when hardware sampling resumes. Direct vLLM endpoints retry after one minute when unavailable. Command Center freshness refers to the local desktop account. Cluster checks require a configured Prometheus URL.

### Read and add events

Gold markers include observed model loads, unloads and evictions, changes of a loaded model's digest, agent starts and runs, lab boundaries, coverage incidents and alert transitions. The first successful inventory establishes a baseline. Losing the connection does not count as unloading a model. Operations follow the host history retention setting. The chart loads up to 500 recent journal entries plus lab boundaries. Narrow the linked range to investigate a busy period.

Use **Alerts → Mark event** to add a local deployment, crash, maintenance marker or note at the current time. Avoid secrets in labels. Instrumented services can export OTLP log events named `aipulse.crash`, `aipulse.agent.crashed`, `aipulse.deployment` or `aipulse.model.deployed` with an event timestamp, service name and optional model or agent attributes. The receiver keeps a short label. Cluster graphs use changes in deployment generation, container restart counters and reported CrashLoopBackOff states. A restart alone does not prove a crash. Events before collection began cannot be reconstructed.

### Configure a rule

![Collector health and rule controls](images/v4/alerts.png)

Choose **Alerts → Add rule** on the host you want to watch. For example, choose `gpu.load`, **Above**, 95 and 60 seconds. Use **Missing** with `host.heartbeat` for an unavailable machine. Enable recovery notification if you want a second message when the breach clears. You can edit or remove a rule on its host.

Rules run on the desktop while it is open or in the tray, including for other paired hosts. Built-in agent checks continue independently. Thresholds use the sensor's native units. Unknown readings interrupt a pending numeric threshold and never resolve an active one. An alert fires once per transition. A long pause in evaluation restarts the pending timer. Rule configuration survives restarts.

| Route | What happens |
|---|---|
| Dashboard | Records the transition in the local host timeline. |
| In-app notification | Also shows a temporary message in the dashboard. |
| JSONL file | Appends to `exports/alerts-YYYY-MM.jsonl` under the dashboard data directory. Rotate exported files separately. |
| HTTPS webhook | Sends JSON containing time, title, detail and rule ID to the URL in the dashboard process environment variable `AIPULSE_ALERT_WEBHOOK`. Restart after setting it. Use a trusted receiver. This includes the host label, sensor and observed value. Redirects are disabled. |

The rule shows delivery failures. Webhook delivery is a single attempt per transition. Recovery is recorded even if the notification is disabled. Rules never terminate jobs or change system settings.

## Earlier releases

The following notes describe behavior when each feature first appeared. See 4.0 above for current filters, zoom and event retention.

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
