# Monitoring guide

## 7.0.0 • Dashboards for each job

![The AI workstation dashboard](images/v7/dashboard-workstation.png)

### Create a dashboard

![Nine dashboard templates](images/v7/dashboard-templates.png)

1. Open **Dashboards** and pick a template, or **Start empty**.
2. Use the list at the top to switch between dashboards. **+ New** adds another. **More** has rename, duplicate, export, import and delete. Delete can be undone until you make another change to your dashboards.
3. Each dashboard remembers its own chart range. Click a point on a graph to investigate it.

| Template | Shows |
|---|---|
| AI workstation | Load, memory, heat, models, agents, incidents and disks |
| Ollama inference | Loaded models, GPU memory, tokens and the latest requests |
| vLLM inference | Queue, KV cache, time to first token and server tokens |
| Kubernetes and K3s | Ready nodes and pods, crash loops, restarts and incidents |
| GPU performance | GPU load, memory, heat and power |
| Agent orchestration | Active agents, starts, sessions, tokens and resource use |
| Tokens and cost | Tokens by model, and the cost Claude Code reports |
| Subscription usage | Claude, ChatGPT and Gemini limits beside what used them |
| Infrastructure health | Computers, disks, network, collectors and incidents |

A dash means that this host does not report the reading. The vLLM widgets need a vLLM server and the cluster widgets need a Prometheus address in **Settings**.

### Change a layout

![Editing a dashboard](images/v7/dashboard-edit.png)

Choose **Edit layout**. Drag a header to move a widget and its corner to resize it, or use the arrows. **Widget shelf** lists everything you can add. **Any reading…** adds one sensor as a value or graph; it then appears on the shelf of your other dashboards too. **Undo** steps back.

### Share a dashboard

**More → Export this dashboard** or **Export all** writes a JSON file. It holds names, widgets, sizes and chart ranges. It has no readings, computer names or credentials, but a sensor ID can name a device. **More → Import** adds the file's dashboards beside yours and never replaces one. Widgets this version doesn't know are left out and counted.

```json
{
  "format": "aipulse-dashboards",
  "version": 1,
  "dashboards": [
    { "name": "GPU lab", "seconds": 3600, "widgets": [
      { "widget": "utilization", "width": 4, "height": 0 },
      { "widget": "chart:gpu.power", "width": 2, "height": 0 }
    ] }
  ]
}
```

`metric:` shows a current value and `chart:` a graph, followed by a sensor ID from **Sensors**. Width is 1 to 4 columns. Height is 0 for automatic, or up to 8 steps. A file can be up to 1 MB with 50 dashboards of 64 widgets.

### Phone view

![Phone view with simulated computers](images/v7/mobile.png)

1. The phone must reach the Hub address over your network or VPN.
2. In **Settings → Central dashboard & Host Agents**, choose **Create 8-hour phone link**.
3. Send the link to your own phone and open it. Anyone with the link can read your monitoring until it expires. The key sits after `#`, which browsers don't send to a server, and the page removes it from the address at once.
4. Reloading keeps you signed in until you close the tab, choose **Sign out**, or eight hours pass. **Revoke mobile access** or a Hub restart ends it immediately.

It shows open incidents and, for each computer, load, memory, temperatures, loaded models, tokens today and a one-hour graph. It is read-only.

## 6.0.0 • Alerts that reach you

![An open incident with its evidence, rules, channels and maintenance windows](images/v6/alerts-incident.png)

The line under the incident count says where your rules run. With a 6.0 Hub they run in its service, so they work while AI Pulse is closed. With an older Hub, or without one, they run while AI Pulse is open or in the tray.

### Build a rule

![Rule builder with two groups](images/v6/rule-builder.png)

1. Open **Alerts → Add rule**. Pick a template, or start with one condition.
2. **+ AND condition** adds to a group: all of its conditions must hold. **+ OR group** adds an alternative: any one group is enough. The sentence below the groups reads the rule back to you.
3. Each condition has its own duration. **is missing** means no reading arrived.
4. Choose the severity and a host, or **Every host**. Each host gets its own incident.
5. **Try on the last 24 hours** replays recorded minutes of the selected host. It uses minute averages, so shorter bursts can be missed. Host contact, crash counts and error counts can't be replayed.
6. Choose how to be notified and save.

| Setting | Meaning |
|---|---|
| Must be clear for | How long the problem must be gone before the incident ends. Stops short dips from ending and reopening it. |
| Cooldown | The shortest time between two alerts of the same rule and host. If the problem is still there afterwards, you are told then. |
| Notify when it recovers | Sent only if you were told about the problem. |

Unknown readings neither start nor end an incident. If evaluation pauses for more than 20 seconds, for example during sleep, durations start again. The Hub waits a minute after its start before it calls a host missing.

### Add a channel

Open **Alerts → Add channel**, save it, then use **Send test**.

| Channel | What you need |
|---|---|
| Email | Mail server, port (usually 587, STARTTLS), sender, recipients, and a user name and password if it asks for them. Gmail needs an app password. Port 465 is not supported. |
| Discord | Channel settings → Integrations → Webhooks → Copy webhook URL |
| Telegram | A bot token from @BotFather and your chat id. Send the bot one message first. |
| Webhook | An HTTPS address that accepts JSON. Redirects are refused. |

A failed message is tried up to five times over about 13 minutes. A refused address is not retried. Each channel sends at most 30 messages an hour; the rest wait. The incident shows the result for every channel. In-app messages appear only while AI Pulse is open. **JSONL file** writes to `exports` in the data folder of the program that runs the rules.

A webhook receives `state` (`Firing` or `Recovered`), `severity`, `rule`, `host`, `title`, `summary`, `evidence`, `started_at`, `ended_at` and `incident`. Times are Unix seconds.

### Plan maintenance

**Add window** holds notifications for one host or all of them, once or on chosen weekdays. A weekly window may run past midnight. **Mute host 1 h** on an incident is the quick version. Incidents are still recorded. One that is still open when the window ends is reported then.

### Find the cause

Each incident lists what was happening in the 30 minutes before it, using the same evidence as **Investigate**. **Explain with AI** sends that evidence to [AI Bridge](https://github.com/nikhilgs817/ai-bridge) and saves the answer with the incident. Connect it once in Command Center: open AI Pulse and choose **Connect to AI Bridge**. An explanation is a suggestion. Check it against the evidence.

## 5.0.0 • Investigate a spike

![A GPU spike explained on the Investigate page](images/v5/investigate-spike.png)

1. Click a point on any graph in Overview or History. **Investigate** opens on the half hour before and after it. You can also open the page directly and choose one of the detected spikes, press **Focus** on an event, or press **Investigate** under an active alert.
2. Read **What happened**. It names the workload that overlapped the spike, how much of the spike it covered, its tokens, a model that loaded just before, the largest model in GPU memory, failed requests and crashes.
3. Compare the graphs. They share one interval, one cursor and the same event markers. Drag on any of them to zoom all of them. Double-click, or press **Live**, to return to the moving interval.
4. Scroll down for the request timeline, memory by model, events, logs and traces. **Trace** beside a log line opens the request it belongs to.
5. Press **Save report** to write a Markdown file to `exports`.

### How to read the result

- **A spike** is a stretch well above the median of the interval: at least 20 points for utilization, 2 GiB for system memory, 1 GiB for local or shared GPU memory or 10 °C, and more when the readings are noisy. Load that stays high throughout is not a spike. Choose a longer interval to compare it with quieter time.
- **Busy** is the time at least one request was open, so parallel requests are not added together. *Most likely workload* means it covered at least half of the spike and at least twice as much as the next one. Everything else is a *possible workload*. AI Pulse reports overlap. It cannot measure one request's share of the GPU.
- **No recorded request overlapped** means exactly that. Clients that bypass Ollama capture and OTLP, games and other programs are not visible. Codex and Claude Code records usually have a finish time but no duration.
- **Memory by model** and app CPU and memory are recorded from 5.0 onward. Earlier intervals still show hardware, requests and events.
- Longer intervals use wider averages: one minute up to a day, five minutes up to a week and one hour beyond that. Short spikes can disappear in them. Attribution covers up to 31 days at a time.

### Search logs

![Log search and a linked trace](images/v5/investigate-logs-trace.png)

Type in the box at the top of Investigate. Every word must match the message, source, model, agent or trace ID. Choose a minimum level, and with a central dashboard switch **This host** to **All hosts**.

| Source | What is stored |
|---|---|
| AI Pulse, AI Pulse hub | Component and error type from their own logs |
| Ollama | Warnings, errors, panics and requests that returned HTTP 5xx. Message and error text only, never other fields |
| Windows | Crashes and hangs of AI programs (Ollama, llama.cpp, Python, Node, vLLM, LM Studio, Codex, Claude, Docker, WSL, AI Pulse), GPU driver resets, bugchecks and unexpected restarts. Names and codes only. The first run looks back seven days |
| Your services | OTLP log lines, only when the service exports the attribute `aipulse.logs=store` |

To store a service's logs, send OTLP/HTTP to `http://127.0.0.1:4319/v1/logs` and add the attribute:

```sh
OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4319
OTEL_RESOURCE_ATTRIBUTES=service.name=my-api,aipulse.logs=store
```

Without it, ordinary log lines are discarded as before. Prompt and tool events from Claude Code and `gen_ai` instrumentation are never stored. AI Pulse removes text that looks like a password, token or key, but it cannot recognize every secret. Do not opt in a service that logs private content.

Lines are kept for 14 days, up to 200,000 per host. The same text from the same source is stored once a minute, and one source can store 300 lines a minute. Change the retention or turn collection off under **Settings**. A Host Agent reads `CollectLogs` and `LogRetentionDays` from the `settings.json` in its own service folder.

### Follow a trace across hosts

Send spans from each service to the AI Pulse on its own computer and pass the trace context between them. Open the trace from Investigate. The Hub collects the spans that every paired host recorded, in parent order, with a color for each host. Hosts use their own clocks, so a child can appear to start slightly before its parent. *Parent not received* marks a span whose parent never arrived.

### Ask from Command Center or an AI agent

AI Pulse adds four read-only tools to its Command Center connection. They ask the Hub when there is one, so they work while the AI Pulse window is closed.

| Tool | Answers |
|---|---|
| `investigate` | What happened at a time (`at`: `14:35`) or in the last `minutes`, on one `host` |
| `search_logs` | Matching log lines across hosts |
| `trace` | One trace with every host's spans |
| `hosts` | Monitored computers and their state |
| `incidents` | Alert incidents, their evidence and likely cause, rules and active maintenance (6.0) |

Command Center offers the same questions to Claude and other MCP clients as `monitoring_investigate`, `monitoring_logs`, `monitoring_trace`, `monitoring_hosts` and `monitoring_incidents`. They only read, so Command Center does not ask for approval. This needs Command Center 1.20 or later. **Check** on AI Pulse's Control card shows hosts reporting and crashes in the last 24 hours.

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

> Replaced in 6.0 by [the rule builder](#build-a-rule). Existing rules are kept.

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

The following notes describe behavior when each feature first appeared. See 5.0 and 4.0 above for current filters, zoom and event retention.

## 1.0.0 • Health and navigation

Open Overview and look for Monitoring health. Add it from Edit layout if hidden. Check sample age, hub status, queued records and collector issues. Inspect coverage opens Token. An idle event source can be waiting for a request even when the connection works. Missing or stale data cannot establish zero usage.

Select a host in the title bar. Choose Link ranges on Overview or History to share the rolling duration with both pages and Token. Independent graph presets resume when unlinked. Choosing a Token preset or opening a Today token tile exits linked mode. The link lasts for the current session. Live hardware tiles remain instantaneous and Today tiles always use local midnight. Click a headline tile outside edit mode to open Hardware, Sensors, Agents, Models or Token.

## 2.0.0 • Graphs

Hover over history plots to compare the same instant across visible graphs. Drag horizontally over at least one minute to inspect a fixed interval. Double-click to resume the original range. Zoom applies to one graph. Gold markers show recent alert records and, for standalone monitoring, the starts and ends of local labs. Hover for details. The alert store keeps the latest state for each key, so these markers do not reconstruct every past transition.

## 3.0.0 • Subscriptions, traces and mobile

[View the screenshot gallery](archive/SCREENSHOTS.md)

Click the compact meters or choose **Token → Compact meters…** to select ChatGPT, Claude, Gemini or a combination. Gemini displays five-hour and weekly percentages left from Gemini Apps. Antigravity CLI has a separate weekly reading. The Token page keeps all providers visible.

The compact window and the top of Token show ChatGPT and Claude five-hour and weekly percentages remaining for the signed-in desktop account. Hover for source and reset details. Use Refresh usage on Token to retry. Turn on local usage metadata in desktop Settings to enable reads. An expired reading or one older than 15 minutes displays a dash. Provider limits stay on the desktop and are separate from the selected host's observed tokens. Claude Code status-line setup and Codex metadata still apply.

Upgrade the hub, agents and desktop to use all fleet features. The Agents timeline groups OTLP spans for the selected host by full trace ID. Route instrumented services through the same receiver and propagate the trace context. Send OTLP/HTTP to the configured loopback endpoint, normally http://127.0.0.1:4319/v1/traces. Keep the receiver local and use a collector for forwarding. The view uses the latest 1,000 spans in the selected period and displays up to ten traces with 40 rows each. Missing parents may be outside that window. Older records without span IDs cannot be linked retroactively. Generic service spans do not count as model calls.

### Phone access

![Read-only mobile dashboard with simulated hosts](images/v3/mobile.png)

> Replaced in 7.0 by [the phone view](#phone-view). The steps below are for a Hub older than 7.0.

1. Use a hub HTTPS hostname reachable from the phone over your LAN or VPN. The phone must trust the certificate for that hostname. A desktop certificate pin does not provide browser trust. A localhost address points to the phone itself.
2. In Settings, open Central dashboard & Host Agents and choose Create 8-hour viewer key. This replaces the previous key.
3. Open the displayed /mobile address and enter the separate key. Never use your dashboard administrator credential. The phone displays all non-revoked host names, live status, CPU, GPU, RAM, model counts and active requests. It refreshes every five seconds while visible.
4. Choose Revoke mobile access when done. Restarting the hub also invalidates the key. Reloading the page requires re-entry. No additional listener or firewall rule is created.

The mobile screen excludes subscription limits, token history, prompts and host controls. It is disabled until you issue a viewer key.
