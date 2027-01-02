![AIPULSE ECG logo](docs/images/logo.png)

# AIPULSE

**Your hardware, local models and agent usage in one compact desktop dashboard.**

AI Pulse is a Windows and Ubuntu application for people running local AI. Pin it beside your work, see every loaded model, and expand it for sensors, token usage, history and backups.

## The interface

![Overview, an investigation, then counting tokens by hand from the Automation Hub](docs/new-look/see-why.gif)

AI Pulse opens as a page of its own on your computer, in dark and light. The **Automation Hub** lists everything it does by itself, with a button to run each job now. To look around with invented data, start `AiPulse --demo`. [Guide to every page](docs/NEW-LOOK.md).

## Monitoring releases

**7.0.0** adds named dashboards. Start from one of nine templates, add any reading, and share the layout as a JSON file. The phone view now shows incidents, temperatures, models and one-hour graphs. [How to use dashboards](docs/monitoring-releases.md#700--dashboards-for-each-job).

![The AI workstation dashboard](docs/images/v7/dashboard-workstation.png)

**6.0.0** adds alerts that keep working while AI Pulse is closed. Build rules with AND and OR, get them by email, Discord, Telegram or webhook, and see what was happening when each incident began. [How to set up alerts](docs/monitoring-releases.md#600--alerts-that-reach-you).

![An open incident with its evidence, rules, channels and maintenance windows](docs/images/v6/alerts-incident.png)

**5.0.0** adds the **Investigate** page. Click a spike on any graph to see which model was loaded, which agent was working, how many tokens it used, and the crashes, log lines and traces around it. Logs and traces are searchable across every paired host, and Command Center can ask the same questions. Upgrade dashboards, then the Hub, then Host Agents. [How to investigate a spike](docs/monitoring-releases.md#500--investigate-a-spike).

![A GPU spike explained on the Investigate page](docs/images/v5/investigate-spike.png)

**4.0.0** adds shared workload filters, linked zoom, operational events, collector diagnostics and configurable host alerts. Upgrade fleet dashboards and Hubs before sending events from 4.0 Agents. See [Monitoring guide](docs/monitoring-releases.md) for setup, scope and limitations.

**2.0.0** adds linked crosshairs, drag zoom and event markers to desktop history graphs.

**1.0.0** adds collection health details, linked time ranges and direct navigation from Overview metrics.

**Gemini, Claude and ChatGPT** share one compact row. Click the meters to choose which providers to show. The Token tab keeps all three visible. Gemini shows five-hour and weekly limits from Gemini Apps. Antigravity CLI usage appears separately on Token. On Windows, [Command Center](docs/USER-GUIDE.md#command-center-integration-on-windows) can supply all three providers and read Claude web limits when Claude Code has no fresh reading.

![Compact mode with five subscription windows](docs/images/v3/compact-subscription-quotas.png)

![Selected host with the light dashboard theme](docs/images/v3/fleet-light.png)

[Illustrated user guide](docs/USER-GUIDE.md) · [All screenshots](docs/SCREENSHOTS.md) · [Central monitoring](docs/CENTRAL-MONITORING.md) · [Prometheus and Kubernetes](docs/K3S.md) · [Token sources](docs/telemetry/README.md)

The screenshots combine desktop readings and synthetic examples. Model requests, account limits and cluster values in the examples are test data. Availability depends on the host, drivers and enabled sources.

## Download and install

Choose a matching build from [GitHub Releases](https://github.com/nikhilgs817/AI_PULSE/releases). This guide describes the source version. Check the release tag before downloading because older builds have fewer features.

- **Windows x64** — Run the setup EXE or extract a portable ZIP.
- **Ubuntu Desktop x64** — Install the DEB with your package manager.
- **Red Hat (RHEL 9, 10)** — Install the RPM. [Steps, also for a server without a desktop](docs/INSTALLATION.md#red-hat-enterprise-linux).
- **Linux portable** — Allow execution on the AppImage before opening it.

The app bundles its .NET runtime, interface and SQLite database engine. **You do not install Python, Docker, .NET or a database server to use it.** Ubuntu still relies on standard OS libraries, resolved by the package manager. The database is created automatically on first launch.

Windows packages are unsigned. Devices with Application Control can reject the application even after its installer succeeds; the portable ZIP is subject to the same policy. Use a build approved by the device administrator if blocked. Do not disable security protections to install this app. Ubuntu packages do not require Windows code signing.

If this repository is private, release downloads require repository access. You can also share a downloaded installer directly; it contains no personal usage data.

Read the [step-by-step installation guide](docs/INSTALLATION.md), including sensor permissions and upgrade/uninstall behavior.

## Code signing policy

The SignPath Foundation application has been submitted; acceptance and signed downloads are **not yet available**. Existing 0.3.0 files remain unsigned. See the [code signing policy](CODE_SIGNING_POLICY.md), [SignPath setup](docs/SIGNPATH.md) and [privacy policy](PRIVACY.md). This integration does not itself remove a Windows Application Control block.

## What you can do

- **Keep only critical readings visible.** The standalone 560 × 142 horizontal and 260 × 256 vertical widgets have a loaded-model dropdown; fleet mode adds a 28-pixel host-selector row. Open it to see every model, host, state, memory and last observed decode rate; large lists scroll within a bounded panel.
- **See activity at a glance.** Overview combines utilization, capacity, temperatures, model/session activity, daily token splits, app resources and monitoring health, with shared trend ranges.
- **Build a dashboard for each job.** Nine templates, reusable widgets and JSON import and export.
- **Hear about problems.** Rules run in the Hub service and notify you by email, Discord, Telegram, webhook or in the app, with maintenance windows and cooldowns.
- **Watch Wi-Fi traffic.** Select an adapter and see actual download/upload Mbps, link speed and dated traffic graphs.
- **Watch the machine.** GPU load and memory, CPU load, physical RAM, network transfer, disk capacity, process usage and exposed temperature/power/fan/clock sensors.
- **Compare capacity with live use.** Hardware shows CPU/GPU utilization, RAM/GPU memory used versus capacity, storage used/available and live network traffic. Sensors provides detailed temperatures, power, clocks, fans and access status.
- **Measure Ollama requests.** The optional local gateway observes input/output/cache tokens, decode tokens per second, request duration, streaming completion and errors.
- **Watch agent resources and sessions.** See local Codex, Claude and Ollama app CPU, summed working-set memory and child-process details. Import Codex/Claude Code token metadata without saving prompts or replies. App resources are shared across sessions.
- **Inspect the Token page.** Separate on-prem Ollama and tool usage, with exact counts by source/model, input/output/cache/reasoning splits, selectable history and CSV export. Incomplete observations and coverage gaps are explicit.
- **Investigate a spike.** Click a point on a graph, or pick a detected spike, to see the overlapping models, agents and tokens, memory by model, crashes, logs and traces for that moment. Search logs across hosts and save the result as a report.
- **Review history.** Seven days of detailed readings and configurable 7–365-day summaries, usage records and CSV exports. The shipping default remains 90 days.
- **Protect the data.** Verified, compressed SQLite snapshots with 3 daily + 4 weekly restore points within a 512 MiB default archive budget, configurable separately from monitoring-history retention. The newest backup is retained even if it alone exceeds the budget. Restore supports both compressed and legacy snapshots and preserves the previous database.
- **Run labs and compare them.** Record a lab before and after a change, get a report with tokens, cache hits, latency, errors, VRAM swaps, GPU heat and cost, plus findings that say what to try next, then compare it with the previous run. Scripts can start and stop labs through a local API.
- **Bench and test your models.** Sweep an Ollama model from 1 to 8 concurrent requests to find where throughput stops scaling, and run your own JSONL eval suite with before/after results.
- **Get an AI read of your results.** With the optional local model on, lab reports, comparisons, evals and sweeps end with a short plain-language analysis, and Ask Pulse answers questions about your own readings.
- **Track Claude and ChatGPT limits and cost.** Claude limits come from Claude Code's own status line (one-click Connect), cost from its telemetry, and daily token and cost budgets raise alerts.
- **Find what fills your disk and your Drive.** Folder-size trees for local drives and Google Drive, with AI caches labelled, and delete to the Recycle Bin or Drive trash after you confirm.
- **Connect remote Ollama servers.** Add named endpoints, including an Ollama service you later host on k3s. Full Kubernetes node/pod monitoring is a [planned extension](docs/K3S.md).

## Central monitoring

The new fleet implementation adds a hub service, boot-time Windows/Ubuntu Host Agents, durable offline uploads, authenticated HTTPS pairing and a host dropdown in both dashboard modes. Private LAN, VPN and Internet profiles are selectable. See [central setup and limits](docs/CENTRAL-MONITORING.md), [fleet architecture](docs/FLEET-ARCHITECTURE.md) and [monitoring research](docs/MONITORING-RESEARCH.md). Use the same package on the main computer and monitored computers; choose the hub and Host Agent roles in Settings.

## First five minutes

1. Install and open AI Pulse. Hardware monitoring starts automatically.
2. Leave Ollama running at its default `http://127.0.0.1:11434`; loaded models appear automatically.
3. Click **Expand ↗**, then **Settings** to check connection coverage.
4. For exact Ollama request tokens, point a compatible client to **`http://127.0.0.1:11435`**. AI Pulse forwards to your existing Ollama server. Direct traffic to port 11434 is not counted.
5. If CPU temperatures are unavailable on Windows, follow [deep sensor setup](docs/INSTALLATION.md#deep-sensors-on-windows). Ordinary monitoring continues without elevation.
6. Use **↕ / ↔** to choose a compact orientation, **▾ Loaded models** to show models, and the pin control to keep it on top. Drag any non-interactive surface to move it. Sign-in startup is optional in Settings.

The app does not install model weights or change Ollama's existing server configuration.

## Understand the numbers

- **Loaded** means the runtime reports a resident model. **Generating** means the gateway currently observes a request. A direct request can be generating even while AI Pulse only knows the model is loaded.
- **GPU local / shared / system RAM** overlap on unified-memory hardware. Do not add them together.
- **GPU VR SoC** is a specifically named sensor, not a GPU-core temperature. When the latter is unavailable, the compact view can show the exposed SoC sensor under its exact label.
- **Last request tok/s** is completed-request decode speed, not an instantaneous throughput measurement.
- **Cached input** is already included in input totals; reasoning tokens are already included in output totals. Claude cache-write input is normalized into total input.
- **Unknown is not zero.** Missing sensors and unavailable request counts show a dash or an explicit availability message.
- **Subscription usage.** The Token page and local compact window show the 5-hour and weekly percentages for ChatGPT plan usage reported by Codex and for Claude Code. The center shows the percentage left. The arc shows usage and turns amber above 50% and red above 75%. Readings older than 15 minutes, missing readings, and reset windows show a dash. Local usage metadata must be enabled in Settings.
- **Claude Code setup (primary source).** Open **Coverage health** and press **Connect** on the Claude status line row. AI Pulse adds a `statusLine` command to `~/.claude/settings.json` (a backup is kept). If you already have your own status line, Connect routes it through AI Pulse: your command still runs with the same input and prints exactly what it printed before, and AI Pulse keeps only the 5-hour and weekly percentages and reset times. Readings arrive after each Claude Code reply, with no network call and no sign-in reuse. [Claude Code status line](https://code.claude.com/docs/en/statusline)
- **Claude usage fallback.** If either window lacks a status-line reading from the last 15 minutes, AI Pulse can ask Anthropic's undocumented usage endpoint with your Claude Code sign-in. It queries at most once every 15 minutes and honors the provider's retry delay. The affected meter shows a dash until a current reading arrives. AI Pulse renews an expired Claude Code sign-in only when terminal Claude Code has not reported for 6 hours. If renewal is refused, run `/login` in Claude Code.

See the [user guide](docs/USER-GUIDE.md) and [metric definitions](docs/METRICS.md).

## Documentation

- [Changelog: why, what changed and what is not done](CHANGELOG.md)
- [Everything the app does](docs/FEATURES.md)
- [Configuration: Claude, budgets, lab API, evals, Google Drive](docs/CONFIGURATION.md)
- [Known limitations](docs/LIMITATIONS.md)
- [Installation, upgrades and removal](docs/INSTALLATION.md)
- [User guide with screenshots](docs/USER-GUIDE.md)
- [Metrics and coverage](docs/METRICS.md)
- [Backups, restore and data locations](docs/DATA-AND-BACKUPS.md)
- [Ollama integration and test procedure](docs/OLLAMA-TESTING.md)
- [Validation results and known limitations](docs/VALIDATION.md)
- [k3s expansion plan](docs/K3S.md)
- [Architecture and development](docs/DEVELOPMENT.md)
- [Central dashboard / Host Agent architecture](docs/FLEET-ARCHITECTURE.md)
- [Monitoring research and Overview design](docs/MONITORING-RESEARCH.md)
- [Third-party notices](THIRD-PARTY-NOTICES.md)
- [Privacy policy](PRIVACY.md)
- [Code signing policy and current status](CODE_SIGNING_POLICY.md)
- [ECG logo and brand assets](docs/BRANDING.md)

## Build from source

Developers need the .NET 10 SDK. End users do not.

```powershell
./scripts/build.ps1 -Runtime win-x64
```

```bash
dotnet publish src/AiPulse/AiPulse.csproj -c Release -r linux-x64 --self-contained true -o build/linux-x64
python3 scripts/package_linux.py
```

Run the built-in data/privacy/backup tests:

```powershell
./build/win-x64/AiPulse.exe --self-test --data-dir ./build/self-test
```

Do not commit `data/`, `backups/`, credentials, personal settings or local session logs. See [development instructions](docs/DEVELOPMENT.md) for packaging and release checks.

## License and contributions

AI Pulse source is MIT licensed. Bundled dependencies retain their own licenses, including LibreHardwareMonitor's MPL 2.0 license. Please include OS, app version and hardware model in bug reports; avoid posting prompts, credentials or personal session files. The app's offline diagnostic mode exports hardware readings only.

## Release revision history

This table follows source revisions, including previews. [GitHub Releases](https://github.com/nikhilgs817/AI_PULSE/releases) lists the published downloads. The [changelog](CHANGELOG.md) has the reasons and dates.

| Version | What changed |
|---|---|
| [8.2.0](CHANGELOG.md) | An RPM for Red Hat servers, and one command that adds a server to your hub. |
| [8.1.0](CHANGELOG.md) | The same page on your own web address, behind Cloudflare Access with a list of people. Starts quietly at sign-in. |
| [8.0.1](CHANGELOG.md) | "Look for a new version" works again, and says when there is no release and when GitHub can't be reached. |
| [8.0.0](docs/NEW-LOOK.md) | A new interface in the same look, an Automation Hub where every background job can be seen and started, also from Command Center, and deep sensors that ask for permission only once. |
| [7.1.0](docs/DATA-AND-BACKUPS.md#hub-backups) | Restore a computer's Hub history without losing what came after, keep a second copy on another drive, and change Hub backups from Settings. |
| [7.0.2](docs/DATA-AND-BACKUPS.md#central-service-data) | The Hub keeps several days and weeks of backups instead of only the newest, with an adjustable limit. |
| [7.0.1](CHANGELOG.md) | Overview and Command Center show when the Hub last backed up its history, and whether that failed. |
| [7.0.0](docs/monitoring-releases.md#700--dashboards-for-each-job) | Named dashboards with nine templates, reusable widgets, any reading as a value or graph, and JSON import and export. Phone view with incidents, temperatures, models, tokens and one-hour graphs. |
| [6.0.0](docs/monitoring-releases.md#600--alerts-that-reach-you) | Alert engine in the Hub service. Visual rule builder with AND, OR, durations and severity. Email, Discord, Telegram and webhook channels with retries. Incidents with evidence, recovery, cooldowns and maintenance windows. Likely cause through AI Bridge. Read-only `incidents` tool for Command Center. |
| [5.0.0](docs/monitoring-releases.md#500--investigate-a-spike) | Investigate page with spike detection, workload attribution, synchronized graphs and a saved report. Per-model and per-app memory and CPU history. Searchable logs with Ollama failures, Windows crash records and opt-in OTLP log lines. Traces and log search across hosts through the Hub. The Hub and Agent answer right after a restart: large histories are checked in the background, and the Hub is reached over IPv4 first. Read-only `investigate`, `search_logs`, `trace` and `hosts` tools for Command Center and AI agents. |
| [4.0.0](docs/monitoring-releases.md#400--investigate-a-workload) | Workload and lab filters, linked zoom, collector watchdog with separate idle, disabled and stale states, incident history, lifecycle markers and duration-based alerts with recovery routing. Bounds session heartbeats to observation time on shared filesystems. Includes the intervening Command Center subscription integration and selectable Gemini, Claude and ChatGPT meters. |
| 3.0.0 | Distributed OTLP trace views, read-only mobile monitoring and subscription meters in fleet mode. |
| 2.0.0 | Shared graph cursors, drag zoom and alert and lab markers. |
| 1.0.0 | Monitoring health, linked page ranges and navigation from Overview tiles. |
| 0.3.8 | Command Center MCP controls and fixes for fleet token import and Hub history. |
| 0.3.7 | Telemetry recovery, configurable History charts and AMD temperature fallback. |
| 0.3.6 | On-prem capture and replication of reported agent starts. |
| [0.3.5](docs/UPDATE-0.3.5.md) | Active sessions appear while historical usage files are being imported. |
| [0.3.4](docs/UPDATE-0.3.4.md) | Persistent Ollama capture and additional token telemetry sources. |
| [0.3.3](docs/UPDATE-0.3.3.md) | Compressed backups with independent storage and retention limits. |
| [0.3.2](docs/UPDATE-0.3.2.md) | Token time windows and compact workload information. |
| [0.3.1](docs/GLASS-0.3.1.md) | Glass styling for the compact window. |
| [0.3.0](docs/RELEASE-NOTES-0.3.0.md) | Central Hub, boot-time Host Agents and fleet monitoring. |
| [0.2.2](docs/RELEASE-NOTES-0.2.2.md) | Expanded Overview, capacity, activity and network monitoring. |
| [0.2.1](docs/RELEASE-NOTES-0.2.1.md) | Denser compact dashboard with active agents and daily tokens. |
| [0.2.0](docs/RELEASE-NOTES-0.2.0.md) | Horizontal and vertical compact layouts and expanded navigation. |
| [0.1.0](docs/RELEASE-NOTES-0.1.0.md) | Initial desktop preview with hardware, loaded models and usage monitoring. |
