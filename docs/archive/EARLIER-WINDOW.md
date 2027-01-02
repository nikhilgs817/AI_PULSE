# The earlier window

For `AiPulse --classic`, the window of the versions before 8.0. The current interface has [its own guide](../USER-GUIDE.md).

## Central dashboard and Host Agents

Choose **All hosts** for fleet health or select one host to see its sensors, models, agents and history. The status badge uses green for Live, amber for Stale or waiting, and red for Offline or revoked. The subscription meters always refer to the desktop account. See [fleet setup](../CENTRAL-MONITORING.md) and the [complete screenshot gallery](SCREENSHOTS.md).

![Fleet host selector](../images/v3/fleet-light.png)

## Compact mode

Switch between vertical and horizontal with **↕ / ↔**. Click the pin for always-on-top and the sun or moon to change the compact theme independently. Drag a non-interactive area to move the widget. Use **Ctrl+D** or the expand arrow to open the dashboard.

![Compact mode with provider limits](../images/v3/compact-subscription-quotas.png)

**Click the meter row** or open **Token → Compact meters…**. Check any combination of ChatGPT, Claude and Gemini, then choose **Apply**. At least one provider stays selected. AI Pulse remembers your choice across restarts. This changes visibility in compact mode only.

| Provider | What the meters show | Reading source |
| --- | --- | --- |
| ChatGPT | Five-hour and weekly percentage left | Codex account usage or fresh local session metadata |
| Claude | Five-hour and weekly percentage left | Claude Code status line, or the Claude usage page through Command Center |
| Gemini | Five-hour and weekly percentages left | Gemini Apps Usage limits |

### Automatic Gemini Apps limits

1. Turn on local usage metadata in **Settings** and select **Token → Set up browser limits…** (standalone mode shows **Set up Gemini extension…**). This registers a local receiver and opens the extension folder. Use the standard local data location.
2. In a Chrome profile signed in to the correct Google account, go to `chrome://extensions` (Windows Edge also supports `edge://extensions`). Enable **Developer mode**, choose **Load unpacked**, then select the **GeminiExtension** folder that opened. Use one profile only.
3. Leave a normal browser window running. You can close the Gemini app and web page. The extension checks the English [Usage limits page](https://gemini.google.com/usage?hl=en) on installation, at browser startup and every five minutes. A temporary inactive tab may appear. Click the extension icon for an immediate check. The desktop reads the result within 15 seconds while displaying the meters.

A **?** badge means missing limits. Check Google sign-in, plan availability and the English page format. **!** indicates a connection or settings problem. Retry setup after moving the app. Disable the extension to stop checks. The extension needs no access to browser cookies. This is a page reader and can break if Google changes its layout.

The [current window](https://support.google.com/gemini/answer/16275805?gl=US&hl=en) lasts five hours. A reading of 5% used appears as 95% left. Missing or expired values show a dash. Readings age out after 15 minutes from the reported update. A separate weekly **Antigravity CLI** value appears on Token when available from `agy usage --json`. Neither meter represents API billing.

Enable local usage metadata in Settings for account reads. Hover over a meter to see its timestamp and reset. A dash means unavailable, expired or older than 15 minutes. A measured **0%** means no remaining quota. Daily token totals are independent of subscription percentages.

![Horizontal layout](../images/v3/compact-horizontal.png)

Select the model row to reveal resident models. The list scrolls. A loaded model can be idle. Active agents, observed starts, active requests and model count are separate measurements.

![Loaded models](../images/v3/compact-models.png)

Use **Collapse menu** for icon-only navigation. On Windows the close button hides the app in the tray. **Ctrl+Q** exits the desktop. Installed hub and agent services continue independently.

![Collapsed navigation](../images/v3/sidebar-collapsed.png)

## Overview

Choose **Edit layout** to move or resize tiles. Use the shelf to add hidden tiles, **Undo** to reverse a change and **Done editing** to leave the editor. Click a metric outside edit mode to open its detail page. Check **Monitoring health** for sample age, queued records and collector failures.

**Filters** selects a model, agent or source, lab and interval across Overview, History, Models, Agents and Token. **Link ranges** also shares drag zoom. Daily tiles switch to range totals while linked. [Follow the 4.0 walkthrough](../monitoring-releases.md) for annotations, collector recovery, alert conditions and notification routing.


![Overview](../images/v3/overview-expanded.png)

The Overview is the command centre for the local host: CPU/GPU utilization and exposed temperatures, RAM used/total/available, GPU memory capacity, loaded models and recent active sessions. It shows the collector timestamp and active alerts, independent on-prem/tool token totals since local midnight, app CPU/working sets, model activity, storage pressure and backup/coverage status. Section buttons open the detailed tabs.

Use **Chart range** to select the window for the page. Each chart can follow that window with **Page** or save its own **15 min**, **1 hour**, **6 hours**, **24 hours**, or **7 days** range. Longer ranges are available from the page selector. Charts show dates, times, units, and a time zone. Hover for the sample mean and observation time. Gaps indicate missing observations.

![Live Windows Wi-Fi traffic and temperature graphs](../images/wifi-speed-windows-v022.jpg)

The installed Windows app above shows measured adapter traffic and a separately reported 1,201 Mbps link rate. Missing GPU-core temperature remains unavailable.

![Wi-Fi graph with synthetic test values](../images/v3/wifi-speed-fixture.png)

This Wi-Fi screenshot uses explicitly synthetic interface values to verify the two rate series and Mbps conversion. It is not an internet speed benchmark.

The **Wi-Fi speed & traffic** panel selects an adapter or automatically follows an active Wi-Fi adapter. Download/upload are actual interface traffic in **Mbps**; the OS-reported link speed is the connection rate to the router, not a measured internet speed-test result. Counter resets/reconnects establish a fresh baseline. Windows filter-driver aliases are excluded from rates and totals. A missing/disconnected adapter shows unavailable; wired interfaces remain in Hardware. The chart uses minute sample means, so short bursts can exceed its plotted average. No SSID, BSSID, password or automatic internet speed-test traffic is collected.

GPU shared allocation overlaps system RAM. Active-session counts are recent lifecycle/activity evidence; local app resources are shared across sessions. Token sources can overlap when a tool uses the gateway. Monitoring health explains which providers and records are visible.

![Ubuntu Overview from the desktop UI checks](../images/overview-ubuntu.png)

This Ubuntu screenshot is from the packaged-app CI desktop checks; it does not establish physical Wi-Fi or GPU sensor coverage on every Ubuntu machine.

## Dashboards

![The AI workstation dashboard in the light theme](../images/v7/dashboard-workstation-light.png)

Keep a separate dashboard for each job. Pick a template such as **Ollama inference** or **Tokens and cost**, then choose **Edit layout** to add, move, resize or remove widgets. **More** renames, duplicates, exports, imports and deletes. Your Overview layout is not affected. [Step by step](../monitoring-releases.md#700--dashboards-for-each-job).

## Hardware

![Hardware capacity and live usage](../images/hardware-live.png)

This capture is from the installed Windows app. The page scrolls to the network measurements below.

Hardware pairs **capacity with current consumption**: total-host CPU utilization and logical processor count, GPU utilization, RAM used/total/available, local GPU memory allocated/capacity and shared GPU memory allocated/limit. GPU memory limits are OS/driver-reported; unavailable capacities show a dash. Shared and unified GPU memory overlap system RAM and must not be added to physical RAM usage.

Storage shows capacity, used space, available space and percent used for each fixed volume. Available space respects the current user's quota, so used plus available need not equal total capacity. Connected adapters appear by default; search includes disconnected adapters. Network adapters show connection status, link capacity in Mbps and current download/upload in MiB/s. Link capacity is the negotiated adapter speed, not a measured internet speed. Disconnected or warming-up counters show a dash.

Search filters hardware names, categories and specifications. Expand **Device specifications** for the full inventory. Logical processors are not physical-core counts; capacity means the OS-visible amount. Detailed temperatures, fans, power and clocks remain in Sensors.

## Sensors

![Live sensor search](../images/v3/sensors-search.png)

Sensors owns live measurements and sensor access. Its search filters device, sensor, unit, source and process names/PIDs. Hardware, Sensors and Agents each preserve their own search text and keyboard focus during live refreshes. No-match results are explicit.

Browse each exposed sensor with device, value, unit and source. This includes per-core load, clocks, temperatures, powers, fans and storage readings when supported. Top processes show CPU as a percentage of total host capacity and working-set memory. Working sets can overlap shared pages and should not be summed as exact physical usage.

A sensor library can provide more readings after deep access is enabled. GPU and CPU temperatures are not interchangeable. The app rejects invalid temperatures and out-of-range GPU-load values rather than displaying them as healthy. The sensor-access card identifies a missing PawnIO driver, disconnected helper or connected-but-unsupported CPU sensor. **Connect deep sensors** opens the Windows administrator prompt the first time only. GPU VR SoC remains distinct from GPU core temperature.

## Models

![Models and requests](../images/v3/models.png)

The loaded list comes from each Ollama endpoint's runtime state. The installed inventory lists model tags, quantization and on-disk model sizes. Aliases can refer to shared blobs; adding all listed sizes does not produce physical disk consumption.

Recent observed requests display input/output counts, decode rate, elapsed duration and outcome. The gateway and persistent relay record requests that pass through them. A client that bypasses capture can load a model without producing token records.

## Agents

![Agent resource consumption (synthetic process fixture)](../images/v3/agents-resources-fixture.png)

**Live app resource consumption** shows Codex, Claude and Ollama CPU usage, working-set memory and readable process count. Expand an app for each process name, PID, CPU and memory. Totals include descendants, including helper and runner processes, without the Sensors top-25 limit. Search also matches app/process names and PIDs.

CPU is a percentage of the entire host, sampled about every six seconds. New processes show **Warming up** until there are two samples; samples older than 15 seconds show unavailable. Memory sums working sets, which can share pages. These are **local app totals shared across sessions**, not per-conversation allocations or remote/cloud server usage. Per-session CPU/RAM and per-process GPU allocation are not exposed. Process identity is discovered from standard executable names and readable parent relationships; custom wrappers without a named app ancestor and protected processes may be missing. No command-line arguments or prompt text are collected. App CPU/memory/count metrics follow the normal history retention; per-PID details remain live only.

The screenshot above uses an explicitly synthetic process fixture to demonstrate totals and expandable details; it is not measured model performance.

Search by source, model, session ID or recorded status. Search covers all sessions in the configured retention window before displaying the newest 100 matches.

Supported local Codex and Claude Code session records supply model identity, token categories and last activity. This importer follows source formats and may need updates when those tools change. It reads metadata; it does not persist conversation contents. Claude Desktop Chat/Cowork coverage is not implied by Claude Code support.

“Working” is based on an observed Codex lifecycle event. “Recent activity” is weaker evidence. After inactivity, unresolved sessions show **Quiet / unknown**. A running process is not proof that an agent is generating.

## Token

![Provider quota meters and token sources](../images/v3/token-subscription-quotas.png)


![Separate on-prem and tool token usage in the test dashboard](../images/v3/token-split.png)

This screenshot uses explicitly synthetic token records for layout verification; it is not an inference benchmark or bill.

Choose **Today** (since local midnight), the **Last 24 hours**, or a longer range limited by your retention setting. **All retained** includes the full configured history. The exact start and end date, time and UTC offset appear above the totals. Keep these measurements separate to avoid counting the same work twice.

- **On-prem models:** Ollama token usage observed through the AIPULSE gateway, grouped by model. Traffic on port 11434 is counted when the persistent relay owns that route. Calls that bypass capture and discovery-only endpoints are excluded.
- **vLLM server tokens** come from measured changes in server counters. They can overlap observed requests.
- **Tools & other usage:** Codex and Claude Code metadata from supported local session files, grouped by source and model. A source identifies the tool, not the model's hosting location. Claude Desktop Chat/Cowork usage may not be available.

Each section shows exact input/output totals and a model table containing input, output, cache reads, cache writes, reasoning and total tokens. The input summary also shows uncached input. Cache reads and writes are **subsets of input**; reasoning is a **subset of output**. Total is input plus output. Zero means no recorded tokens in that field, which may reflect a provider that does not expose it. Incomplete/failed observations are counted and explicitly flagged; any reported partial counts remain included.

An empty window shows **— / No observations in this window**, rather than implying measured zero consumption. **Collection & recorded history** shows metadata-import and gateway status, each source's last-recorded timestamp, and its retained token count. If records exist outside the selected window, use **Show older recorded usage**. This does not mix older tokens into today's totals. A loaded model alone does not provide token usage; Ollama calls must pass through the gateway, and supported tools must write readable usage metadata.

![An empty recent window with a direct link to older synthetic usage](../images/v3/token-empty-window.png)

Usage records are events, not necessarily individual requests. A tool routed through the Ollama gateway may produce both tool and on-prem observations, so the page does not add the two sections into a combined consumption total. It does not infer cloud invoices, subscription allowances or dollar costs.

All aggregates cover the entire selected period, including more than 20,000 records. **Export selected period CSV** exports the same time range and all token categories to the local exports folder. Narrow windows let the detailed tables scroll horizontally. Remote k3s discovery alone does not supply token counts; an instrumented runtime or gateway is still required.

## Investigate

![Investigate page in the light theme](../images/v5/investigate-spike-light.png)

Use this page to answer "what happened at 2:35?". Click a point on an Overview or History graph, or choose a spike on the page. Pick an interval with the buttons at the top. **Wider** adds time on both sides, **Live** returns to the moving interval, and **Filters** limits the work shown to one model or agent.

The search box finds log lines. **Focus** beside an event moves the interval to it. See [how to read the result](../monitoring-releases.md#how-to-read-the-result), including what overlap can and cannot prove.

## History and alerts

![History graphs](../images/v3/history-year.png)


Choose from the ranges available within your configured retention period. **Settings → History retention** supports 7–365 days, with **90 days as the default**. Selecting 365 enables the one-year history view. Raw samples stay for seven days; minute aggregates, request records and sessions follow your selected period. Historical charts show means; stored min/max values preserve peaks. The first run cannot reconstruct hardware data from before installation.

History opens to the last 24 hours and includes GPU utilization. Use **Add graph** to find recorded metrics, or **Edit layout** to move, resize, remove, or restore graphs. AI Pulse saves the History layout separately from Overview.

**Export usage CSV** writes the full configured retention period of usage metadata into the exports folder, without the recent-request table's 20,000-row query cap. Text fields that spreadsheet programs could interpret as formulas are escaped. Headline totals query the full selected period.

Alerts cover sustained temperature thresholds, memory pressure, low data-drive space and failed backups. The default temperature warning is a user-configurable informational threshold, not a manufacturer safety limit. Open Alerts to review current conditions. Subscription warnings can also appear within the app. No alert shuts down workloads or changes fan speeds.

### Your own rules

![Alerts page in the light theme](../images/v6/alerts-incident-light.png)

The Alerts page has four parts: **incidents** with what was happening, **rules**, **notification channels** and **maintenance windows**. Use **Add rule** for a condition you care about, such as a hot GPU or a host that stops reporting. Use **Add channel** to get it by email, Discord, Telegram or webhook. [Step by step](../monitoring-releases.md#600--alerts-that-reach-you).

## Cluster, lab runs and distributed traces

Connect a [Prometheus endpoint](../K3S.md) for cluster monitoring. The [monitoring guide](../monitoring-releases.md) explains sending linked OTLP spans to a single receiver. In Agents, follow service, agent and model rows by trace ID. Standalone lab sweeps send real requests to your selected model. Run them only when capacity is available.

![Cluster example](../images/v3/cluster.png)

## Settings

![Settings](../images/v3/settings.png)

- **Local Ollama server:** upstream target, normally port 11434.
- **Remote endpoints:** one `Name | URL` per line, with unique names. This currently discovers remote Ollama models, not their host sensors or Kubernetes pod metrics.
- **Read local usage metadata:** enables/disables future local log ingestion; existing retained records remain until retention/removal.
- **Launch at sign-in:** registers a per-user startup entry. It does not create a privileged service.
- **History retention:** 7–365 days, default 90. Increasing cannot recover deleted hardware readings; available older agent records are re-imported with deduplication. Reducing removes older live data during the next hourly cleanup. Longer retention and its backups use more disk space.
- **Ask for deep-sensor permission at launch:** optional, off by default. It matters only until you allow the deep sensors once; after that they start without a question.
- **Temperature warning:** threshold sustained for 30 seconds.
- **Back up now / Restore:** create a verified snapshot or choose one to restore. Restore restarts the app after confirmation and retains the old database.
- **Backup restore points and storage budget:** default 3 daily + 4 weekly archives within 512 MiB where possible. Snapshots are compacted and compressed; the latest is always retained even if oversized. These limits do not shorten your monitoring history. **Optimize existing backups** verifies and losslessly converts legacy snapshots before rotation. Restore accepts `.db.gz` and legacy `.db` with their checksum sidecars.

Remote endpoints should be on a private network or protected transport. URLs with embedded credentials are rejected. This preview does not yet provide credential-managed remote connections.

## Troubleshooting

- **No models:** check Ollama is running and that a model is actually loaded, not just installed.
- **Tokens missing:** verify the client uses port 11435; restart AI Pulse if the gateway reports its port is occupied. Never assume a model's tokens are known from GPU usage.
- **CPU temperature missing:** follow the deep sensor instructions. Sensors still unavailable after that may be unsupported.
- **Stale readings:** the collector has stopped producing fresh samples. Restart the app and inspect the diagnostic/log files.
- **No new history while asleep:** collection cannot run when the computer is asleep/off. Gaps are expected; backups catch up after resume.
- **App already running:** open the shortcut again to bring its existing window forward, or use the tray Open action. One process per data directory prevents concurrent collectors from duplicating history.
- **Model traffic fails after closing AI Pulse:** clients configured to use its gateway need AI Pulse running. Change the client back to the direct Ollama endpoint for rollback.

### Command Center integration on Windows

Command Center can also ask AI Pulse what happened. See [the tools](../monitoring-releases.md#ask-from-command-center-or-an-ai-agent).

Run Command Center in the tray for automatic updates. Command Center reads the five-hour and weekly Codex account limits and checks Claude Code status-line metadata every two minutes. The ChatGPT meters represent Codex limits. They do not measure all ChatGPT web usage.

With Command Center registered as the browser receiver, the extension checks Claude only when Claude Code lacks a complete fresh reading. Sign in to the same account in Chrome or Edge and Claude Code. Users upgrading the Gemini extension must reload it once on the browser extensions page and allow Claude access. An idle Claude session can show 100% left without a reset time. Promotional credits are excluded.

The Token page identifies each source. AIPULSE reads chatgpt.json, claude.json and gemini.json in %LOCALAPPDATA%/InstallHub/subscriptions. It does not independently query these accounts when the shared readers are enabled. Refresh usage rereads the shared files. Click the browser extension for an immediate web check. A dash means missing, expired or older than 15 minutes. Other apps can read Providers from the Command Center subscription_usage MCP tool.

Disabling usage metadata in AIPULSE hides the readings locally. Disable the extension to stop browser checks. Existing standalone readers remain available on installations without Command Center.
