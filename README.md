![AIPULSE ECG logo](docs/images/logo.png)

# AIPULSE

**Your hardware, local models and agent usage in one compact desktop dashboard.**

AI Pulse is a dark Windows and Ubuntu application for people running local AI. Pin it beside your work, see every loaded model, and expand it for sensors, token usage, history and backups.

**0.3.8:** Command Center controls AI Pulse: `AiPulse.exe --mcp` answers the Command Center standard (cc/1) over stdio, with settings (the Google client secret only as set or not set; ports ask first), Back up now, the app log and the last backup in its status. See `src/AiPulse/AppControl.cs`.

**0.3.7 source preview:** Ollama capture verifies IPv4 and IPv6 routes, the collector runs hardware and AI adapters independently, and history loads in the background. Compact mode shows observed Ollama tokens, vLLM server tokens, active sessions, and agent starts since local midnight. The Cluster page reads Kubernetes and GPU metrics from Prometheus. [Set up token and agent monitoring](docs/telemetry/README.md) · [Connect a cluster](docs/K3S.md).

**0.3.3 source/local preview:** Backups now use compacted, compressed SQLite snapshots, independently configurable daily/weekly restore points and a 512 MiB default archive budget. Legacy snapshots remain restorable and can be losslessly converted before rotation. Large intermediate files stay out of the backup/sync folder. See [backup details](docs/DATA-AND-BACKUPS.md).

**0.3.2 source/local preview:** Updated compact workload fields, independent local/tool token totals, explicit empty-period and collection status, Today/all-retained views, and fleet/backup reliability improvements. See the [update notes and validation scope](docs/UPDATE-0.3.2.md). Optional assistant and metrics-pilot features remain experimental and off by default. Public downloads listed below remain 0.3.0.

**0.3.1 source update:** Compact mode now has a Liquid Glass inspired surface: desktop blur, a transparent smoke tint, curved reflective edges and pill-shaped controls in both orientations, with a dark fallback where native blur is unavailable. Expanded mode retains its solid dark theme. See [screenshots and validation](docs/GLASS-0.3.1.md). Existing published downloads below are still the 0.3.0 preview.

> **0.3.0 unsigned preview:** The central hub, Host Agent services and dashboard passed Windows and Ubuntu CI. Windows Application Control initially blocked that version on the development PC; later local preview builds were allowed and installed. A production multi-machine fleet installation remains unverified. Standalone monitoring was exercised on an AMD Ryzen AI Max+ 395 / Radeon 8060S with real Ollama requests. Consult the [validation report](docs/VALIDATION.md) and newer update notes for the testing boundaries. Sensor availability varies by hardware and driver. This is monitoring software, not a thermal safety controller.

![AI Pulse compact view with multiple loaded models](docs/images/compact.png)

![AI Pulse expanded dashboard](docs/images/overview-v022.jpg)

These are screenshots of the running app. See the [illustrated guide](docs/USER-GUIDE.md) for both widget orientations, model dropdown, collapsible sidebar and search.

Screenshots with `fixture-model-*` names use synthetic Ollama responses to demonstrate many-model layouts; they do not represent inference benchmarks.

## Download and install

Open **[Releases](https://github.com/nikhilgs817/AI_PULSE/releases)** and choose your platform:

- **Windows 11 x64:** `AI-Pulse-Setup-0.3.0-x64.exe`. Open the installer, install, then launch AI Pulse. A portable ZIP is also available.
- **Ubuntu Desktop x64:** `ai-pulse_0.3.0_amd64.deb`. Open using your desktop's package installer. If it has no local-package handler, see the [Ubuntu instructions](docs/INSTALLATION.md#ubuntu).
- **Linux portable:** `AI-Pulse-0.3.0-x86_64.AppImage`. It may require “Allow executing file as program” and a compatible desktop environment.

The app bundles its .NET runtime, interface and SQLite database engine. **You do not install Python, Docker, .NET or a database server to use it.** Ubuntu still relies on standard OS libraries, resolved by the package manager. The database is created automatically on first launch.

Windows packages are unsigned. Devices with Application Control can reject the application even after its installer succeeds; the portable ZIP is subject to the same policy. Use a build approved by the device administrator if blocked. Do not disable security protections to install this preview. Ubuntu packages do not require Windows code signing.

If this repository is private, release downloads require repository access. You can also share a downloaded installer directly; it contains no personal usage data.

Read the [step-by-step installation guide](docs/INSTALLATION.md), including sensor permissions and upgrade/uninstall behavior.

## Code signing policy

The SignPath Foundation application has been submitted; acceptance and signed downloads are **not yet available**. Existing 0.3.0 files remain unsigned. See the [code signing policy](CODE_SIGNING_POLICY.md), [SignPath setup](docs/SIGNPATH.md) and [privacy policy](PRIVACY.md). This integration does not itself remove a Windows Application Control block.

## What you can do

- **Keep only critical readings visible.** The standalone 560 × 142 horizontal and 260 × 256 vertical widgets have a loaded-model dropdown; fleet mode adds a 28-pixel host-selector row. Open it to see every model, host, state, memory and last observed decode rate; large lists scroll within a bounded panel.
- **See activity at a glance.** Overview combines utilization, capacity, temperatures, model/session activity, daily token splits, app resources and monitoring health, with shared trend ranges.
- **Watch Wi-Fi traffic.** Select an adapter and see actual download/upload Mbps, link speed and dated traffic graphs.
- **Watch the machine.** GPU load and memory, CPU load, physical RAM, network transfer, disk capacity, process usage and exposed temperature/power/fan/clock sensors.
- **Compare capacity with live use.** Hardware shows CPU/GPU utilization, RAM/GPU memory used versus capacity, storage used/available and live network traffic. Sensors provides detailed temperatures, power, clocks, fans and access status.
- **Measure Ollama requests.** The optional local gateway observes input/output/cache tokens, decode tokens per second, request duration, streaming completion and errors.
- **Watch agent resources and sessions.** See local Codex, Claude and Ollama app CPU, summed working-set memory and child-process details. Import Codex/Claude Code token metadata without saving prompts or replies. App resources are shared across sessions.
- **Inspect the Token page.** Separate on-prem Ollama and tool usage, with exact counts by source/model, input/output/cache/reasoning splits, selectable history and CSV export. Incomplete observations and coverage gaps are explicit.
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
- **Saved Claude Code reading.** AI Pulse also reads the usage Claude Code last saved in `~/.claude.json` (for example after `/usage`). It needs no network call and no setup, and it is ignored when it belongs to another account.
- **One-step Windows setup.** In PowerShell, run `irm https://raw.githubusercontent.com/nikhilgs817/AI_PULSE/fix/claude-usage-429/scripts/setup-claude-usage.ps1 | iex`. It installs or updates AI Pulse, connects it to Claude Code and starts it. Run it from a normal PowerShell, not as Administrator. From a command line, `AiPulse --connect-claude-code` and `AiPulse --disconnect-claude-code` do the connection step alone.
- **Claude usage fallback.** If either window lacks a status-line reading from the last 15 minutes, AI Pulse can ask Anthropic's undocumented usage endpoint with your Claude Code sign-in. It queries at most once every 15 minutes and honors the provider's retry delay. The affected meter shows a dash until a current reading arrives. AI Pulse renews an expired Claude Code sign-in only when terminal Claude Code has not reported for 6 hours. If renewal is refused, run `/login` in Claude Code.

See the [user guide](docs/USER-GUIDE.md) and [metric definitions](docs/METRICS.md).

## Documentation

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

