# Changelog

Every release says why it exists, what changed and what it does not do. The [table at the end](#release-revision-history) is the short version. Dates are when the version reached the source. [GitHub Releases](https://github.com/nikhilgs817/AI_PULSE/releases) lists the published downloads.

## 8.3.0 - 2027-01-02 - AI Pulse on a server

- **Why.** The hub had to live on one of your own computers, and that computer had to stay on. The page could only be opened from elsewhere through a tunnel to it.
- **One container for the page and the hub.** An image for amd64 and arm64, a Compose file and a Helm chart. Your computers connect out to it and keep their readings while it is away. [Set it up](docs/SERVER.md).
- **Closed by default.** Everybody signs in with Google or another OpenID Connect provider, or through a gateway such as Cloudflare Access, and must be on your list. With anything missing, nobody gets in and the page says which setting is missing.
- **Add a computer from the browser.** The server's page makes the pairing file and downloads it. Reports and exports are downloads there too.
- **Put a computer's history back** with one command and a restart. The history it replaces is kept.
- **Seen from Command Center on a server.** With `commandCenter.enabled` in the chart, or `CC_PRIVATE_PORT`, and a key, Command Center 2.4.0 on the same server shows this app and its jobs. Off unless you set it. [How](docs/SERVER.md#see-it-in-command-center).
- **Fixed: jobs on a new server.** Until the first computer was added, the Automation page failed and the daily backup didn't start.
- **New guides.** A shorter README, one user guide for the current interface, and separate pages for installing, connecting, operating and how it is built. Older notes moved to `docs/archive`.
- **Upgrade.** Install over 8.2. Nothing changes on your computers.
- **Not done.** Deleting files, keys and Google Drive are not offered on a server. One container runs at a time: a second copy must not write to the same history.

## 8.2.0 - 2027-01-02 - Red Hat servers

- **Why.** Linux had a package for Ubuntu only, and adding a computer to a hub needed its desktop.
- **An RPM for RHEL 9 and 10.** Desktop libraries are only recommended, so it also fits a server without a screen. [Install it](docs/INSTALL.md#red-hat-enterprise-linux).
- **One command adds a server to your hub.** `sudo ai-pulse --join-hub <pairing file>` checks that the hub answers, installs the Host Agent and waits until the hub accepts it. `--hub-address` helps when the server doesn't know the hub's name.
- **SELinux.** The service program gets the label a service needs.
- **Fixed: updating a Linux Host Agent.** Installing over a running one failed, because Linux doesn't replace a running program. It is now stopped first.
- **Fixed: a second try after a failed pairing.** The old, expired code was kept and the new pairing file ignored.
- **Upgrade.** Install over 8.1. Nothing changes on Windows.
- **Not done.** Tested on AlmaLinux 9 and 10 in containers, which have no SELinux and no graphics card.

## 8.1.0 - 2027-01-01 - The same page on your own web address

- **Why.** The page answered only on the computer it runs on, and only while its window had been opened once. To look from another computer or a phone you needed something else.
- **Your own address.** Put the page behind Cloudflare Access with the sign-in you choose. It is the same page from the same program, so the desktop and the web always show the same thing. AI Pulse checks Cloudflare's signed token and your own list of people on every request, and still listens on `127.0.0.1` only. With any of the four settings missing, the address stays closed. [Set it up](docs/CONNECT.md#your-own-web-address).
- **Some things stay on the computer.** Deleting files, restoring, approving a clean-up, keys, pairing, installing services and closing AI Pulse are refused from the web address.
- **Starts quietly at sign-in.** With **Start at login** on, Windows starts AI Pulse by the clock without opening a window. Turn the setting off and on once to change an older entry.
- **Models on computers with shared graphics memory.** A GPU built into the processor, such as Ryzen AI Max, reports only the part the BIOS reserves for it. AI Pulse took that for all of its memory, so nearly every model was marked "Too large for the GPU" and the page said there was no GPU memory free. It now counts the computer's memory as well and leaves the free figure out. Graphics cards with their own memory are judged as before.
- **One entry in the Start menu.** "AI Pulse, earlier window" is gone. `AiPulse --classic` still opens it.
- **Upgrade.** Install over 8.0. Nothing is open to the internet until you set it up.
- **Not done.** The four settings are in `web.json`, not on a page. The GPU memory tiles and graphs still show the reserved part and the shared part apart.

## 8.0.1 - 2026-12-28 - Look for a new version works

- **Why.** "Look for a new version" failed every time with "GitHub didn't answer". It asked GitHub for the latest release, which leaves out previews, and every release so far is a preview.
- **It reads the list of releases** and names the newest version number. Previews are left out unless `"previews": true` is set in `web.json`, in AI Pulse's data folder.
- **Two different answers.** "No release yet" when there is nothing to offer, and "GitHub can't be reached" when there is no answer.
- **Upgrade.** Install over 8.0.0. Nothing else changes.
- **Not done.** There is no switch for previews on any page.

## 8.0.0 - 2026-12-27 - One place to run everything

- **Why.** The window had 14 pages, and finding out why a GPU was hot meant visiting several of them. Work that ran in the background could not be seen or started. Windows asked for a permission each time the deep sensors were needed.
- **A new interface.** AI Pulse now opens it by itself. It has the same pages and graphs in the same dark navy look, plus a light one, an end-to-end filter for model, agent and lab, 5-hour and weekly limits with their reset times, and any time range you like. It runs on `127.0.0.1` only. [Guide](docs/USER-GUIDE.md).
- **Automation Hub.** Every job is in one list with its last result, last good run and next run: readings, alert rules, token counts, limits, backups, clean-ups, tests and your own Windows tasks. Each has a button to run it now. The counts of Claude Code, Codex and Antigravity can be started by hand, also when a hub and Host Agents do the counting.
- **Command Center** lists and starts the same jobs.
- **Deep sensors ask once.** Allow them one time. After that they start with AI Pulse without a question, and are opened again when they go missing. A Host Agent does this without asking at all.
- **Antigravity tokens** are counted from the conversations its tools save. Only counts, models and times are read.
- **Token counting on a Host Agent** can be turned on later from the Automation Hub. Before, an agent installed without it had to be installed again.
- **The limits extension closes every tab it opens.** Before, a tab stayed open if you looked at it, and one could be left behind when Chrome stopped the extension or a page never answered. Load the extension again in `chrome://extensions` to get this; it now also uses the storage permission, to remember which tabs are its own.
- **Opens at once with a long history.** The check of a large history now runs while the page is already open. Before, several gigabytes could hold the window back for more than a minute after a restart.
- **The small window shows everything.** At its own size it used the phone layout, so the limit rings were cut off, and a long warning ran into its buttons.
- **Compact changes the window you have.** It opened a second, mostly empty window beside the dashboard. Now AI Pulse's own window turns small, stays on top, fits what is in it, and goes back to its old size and place. In a browser tab, where a page can't do that, it still opens a small one.
- **Compact is a see-through window on Windows.** You choose how solid it is, and what is behind it stays sharp. It has rounded cards on a soft ground of colours, light or dark, like Command Center. The limits are one small table with the marks of the services, and the model count opens the list of loaded models. The dashboard shrinks into it and grows back out of it.
- **The Sensors page reads well at every width.** Long names ran into the number beside them. On a phone the list shows the name, the reading and its curve; press one for the rest.
- **Ollama counting recovers after a restart of its relay.** A connection made while the relay was restarting reached Ollama itself and was kept, so the counter reported “capture bypassed” and imported nothing until the Host Agent restarted.
- **Upgrade.** Update dashboards, then the Hub, then Host Agents. Run now on a computer behind a hub needs all three. The earlier window is still there: start `AiPulse --classic`, or **AI Pulse, earlier window** in the Start menu. The two never open the same history at once.
- **Not done.** Jobs with a schedule run while AI Pulse is open or in the tray. There is no Mac version, container image or Helm chart. Antigravity's file format is not documented by its maker and can change; then the count shows an error.

## 7.1.0 - 2026-12-22 - Hub backups you can use

- **Why.** The Hub made backups, but there was no supported way back. Host Agents delete what they have delivered, so putting an older Hub history back would have left a silent gap. The backups also sat on the same drive as the history, and changing them meant editing a protected file.
- **Restore.** `docs/restore-hub.ps1`, or `--restore-hub`, puts one computer's history back while the Hub is stopped. That computer's Host Agent then sends everything since the backup again. Nothing is counted twice, and the replaced history is kept.
- **A second copy.** Choose a folder on another drive or a network share. AI Pulse copies each new Hub backup there, checks it and rotates it by the same rules. It uses your own access to the folder, not the service's.
- **Settings.** Copies, limit and **Back up the Hub now** are under **Settings → Central dashboard & Host Agents**. No administrator is needed.
- **Command Center.** **Back up now** backs up the Hub when there is one. New: **Copy Hub backups to the second folder**, its folder setting and a **Second copy** reading.
- **Upgrade.** Update dashboards, then the Hub, then Host Agents. A restore needs a 7.1 Host Agent to fill the gap; until then the Hub says that history is missing.
- **Not done.** After a restore, the gap has minute averages but not the one-second samples. The second copy runs only while AI Pulse is open or in the tray. The Hub's certificate, pairing and alert rules are not in these backups.

## 7.0.2 - 2026-12-22 - Hub backups with history

- **Why.** The Hub was meant to keep 3 daily and 4 weekly backups, but within the desktop's 512 MiB limit. A 4 GB history compresses to about 480 MB, so each new backup removed the last one and only one copy was ever left.
- **A larger limit.** The Hub now has its own limit of 4 GiB per host.
- **Adjustable.** Set `BackupDailyCopies`, `BackupWeeklyCopies` and `BackupBudgetMiB` in the Hub's `hub.json`, up to 64 GiB.
- **Copies are counted.** **Last backup** in Command Center also says how many copies there are.
- **Upgrade.** Update the Hub. Update dashboards too to see the number of copies. Host Agents need no change.
- **Not done.** Copies build up from now on; removed ones cannot come back. They stay on the Hub computer's own drive. The limit has no control in Settings.

## 7.0.1 - 2026-12-22 - See the Hub's backups

- **Why.** With a central Hub, **Last backup** showed the desktop's own database, which stops being used when the Hub takes over. It kept an old date and said nothing about the history that matters. A failed Hub backup was only written to a log that administrators can read.
- **Hub backups are reported.** The Hub says when it last backed up each host's history and whether the last try failed. After a restart it reads this from the backup files.
- **Where you see it.** Overview, and the **Last backup** reading in Command Center. With several hosts, Command Center shows the one that is worst off.
- **History size.** Command Center no longer shows the size of the unused desktop database when a Hub is connected.
- **Upgrade.** Update dashboards, then the Hub. Until the Hub runs 7.0.1, Command Center says that backups are not reported. Host Agents from 5.0 work unchanged.
- **Not done.** Hub backups stay on the Hub computer's own drive. **Back up now** in Settings and Command Center still copies only the desktop's own database.

## 7.0.0 - 2026-12-22 - Dashboards for each job

- **Why.** There was one Overview for everything. Watching inference, agents, cost or a cluster meant rearranging it or moving between pages. The phone page showed five numbers and asked for a 64-character key.
- **Named dashboards.** Keep up to 50, each with its own widgets, sizes and chart range. Overview keeps its own layout.
- **Nine templates.** AI workstation, Ollama inference, vLLM inference, Kubernetes and K3s, GPU performance, Agent orchestration, Tokens and cost, Subscription usage, and Infrastructure health.
- **Reusable widgets.** Everything on Overview, plus GPU memory, open incidents, vLLM servers, cluster summary, subscription usage, monitored computers, tokens by model, Claude Code cost and agent sessions. **Any reading** adds a value or graph for any sensor.
- **Import and export.** One dashboard or all of them as JSON. A file holds layout only: no readings, computer names or credentials. Importing never replaces a dashboard you have.
- **Phone view.** Open incidents, temperatures, GPU memory, loaded models, tokens today and one-hour graphs, in light and dark. A link signs the phone in. Reloading keeps you signed in until the tab closes.
- **Upgrade.** Update dashboards, then the Hub. The new phone view needs a 7.0 Hub; everything else works with a 6.0 Hub. Host Agents from 5.0 work unchanged.
- **Command Center.** No change is needed. Its AI Pulse tools read the same data as before.
- **Not done.** Dashboards are stored on each desktop and do not sync. The phone view has a fixed layout and does not show your dashboards. Cluster and vLLM widgets need your own Prometheus or vLLM server.

[How to use dashboards](docs/monitoring-releases.md#700--dashboards-for-each-job)

## 6.0.0 - 2026-12-22 - Alerts that reach you

- **Why.** Custom alert rules ran only while the dashboard was open, watched one value each, and could reach you only through a pop-up, a file or one webhook set in an environment variable.
- **Rules run in the Hub service.** They keep working when AI Pulse is closed. Without a Hub, the desktop app runs them, including in the tray.
- **Visual rule builder.** Join conditions with AND and OR, each with its own duration. Choose a severity and one host or every host. Start from a template. **Try on the last 24 hours** counts how often the rule would have fired.
- **More to watch.** Host contact, crashes in 5 minutes and error log lines in 5 minutes, beside every sensor.
- **Channels.** Email, Discord, Telegram and webhook, with a test button, up to five attempts and a limit of 30 messages per channel and hour.
- **Fewer repeats.** One incident per rule and host, a clear time that ignores short dips, and a cooldown between notifications. Maintenance windows, once or weekly, hold notifications. A problem that outlasts the cooldown or window is still reported.
- **Incidents.** Each one records what was happening on the host. **Explain with AI** asks AI Bridge for the likely cause and next checks. It can run automatically for critical incidents and is off by default.
- **Secrets.** Bot tokens, webhook addresses and mail passwords are kept in Windows Credential Manager, or in a file only the service account can read on Linux. They are never shown again.
- **Command Center.** New read-only `incidents` tool, and an **Open incidents** reading after **Check**.
- **Upgrade.** Existing rules are kept and move to the Hub once it runs 6.0. Upgrade dashboards, then the Hub. Host Agents from 5.0 work unchanged.
- **Not done.** Nothing is stopped or changed for you. Email needs STARTTLS; port 465 is not supported. If the Hub computer is off, nobody is told. AI explanations need the dashboard open.

[How to set up alerts](docs/monitoring-releases.md#600--alerts-that-reach-you)

## 5.0.0 - 2026-12-22 - Investigate a spike

- **Why.** AI Pulse showed that the GPU was busy, but not what made it busy. You had to compare charts, sessions and log files by hand. The Hub and Host Agent could also stay silent for minutes after a restart.
- **Investigate page.** Click a point on any graph, or a detected spike. The page names the workload that overlapped it, its tokens, a model that loaded just before, crashes, log lines and traces. Four charts share one time axis. **Save report** writes a Markdown copy.
- **Workload history.** GPU memory and system memory per loaded model, and CPU and memory per agent app, are stored with each hardware sample.
- **Shared GPU memory.** Spikes and charts include it, so model loads show on integrated GPUs, which keep models in system RAM.
- **Logs.** Searchable log lines from AI Pulse, Ollama and opted-in OTLP sources, plus Windows crash, hang and driver-reset records. Credentials are masked before storage. Lines are kept for 14 days.
- **Across hosts.** The Hub answers investigations, log searches and traces for every paired host. If it is unreachable, the dashboard uses its own copy and says so.
- **Command Center.** New read-only tools: `investigate`, `search_logs`, `trace` and `hosts`. **Check** shows hosts reporting and crashes in 24 hours.
- **Fixed: monitoring silent after a restart.** The Hub and Agent read their whole database before doing anything, which took 3 minutes 45 seconds for one large history. Databases over 64 MB are now checked in the background. A damaged one is still refused.
- **Fixed: slow Hub calls.** Computer names that resolve to IPv6 first cost seconds per connection. Clients now try IPv4 first.
- **Fixed: one Ollama server counted twice.** When the relay and the direct address reach the same server, its models are counted once. Separate servers still appear separately.
- **Upgrade order.** Dashboards, then the Hub, then Host Agents. The database gains a `logs` table; nothing is removed.
- **Not done.** Overlap is timing, not proof of cause, and AI Pulse cannot measure one request's share of the GPU. Per-model history starts with this version.

[How to investigate a spike](docs/monitoring-releases.md#500--investigate-a-spike)

## 4.0.0 - 2026-12-21 - Investigate a workload

- **Why.** Charts, sessions and alerts each had their own filters and time range, and a quiet source looked the same as a broken one.
- **What changed.** Workload and lab filters, linked zoom, a collector watchdog with separate idle, disabled and stale states, incident history, lifecycle markers and duration-based alert rules with recovery routing. Session heartbeats on shared filesystems are bounded to the time they were observed. Selectable Gemini, Claude and ChatGPT meters, which can come from Command Center.
- **Not done.** Host charts still measure the whole host. Alert rules run only while the dashboard is open.

[Monitoring guide](docs/monitoring-releases.md#400--investigate-a-workload)

## 3.0.0 - 2026-12-19

- Distributed OTLP trace views, read-only mobile monitoring and subscription meters in fleet mode.

## 2.0.0 - 2026-12-15

- Shared graph cursors, drag zoom, and alert and lab markers.

## 1.0.0 - 2026-12-15

- Monitoring health, linked page ranges and navigation from Overview tiles.

## 0.3.8 - 2026-12-15

- Command Center controls over MCP, and fixes for fleet token import and Hub history.

## 0.3.7 - 2026-11-29

- Telemetry recovery, configurable History charts and AMD temperature fallback.

## 0.3.6 - 2026-11-13

- On-prem capture and replication of reported agent starts.

## Earlier versions

| Version | Date | Notes |
|---|---|---|
| 0.3.5 | 2026-11-09 | [Update notes](docs/archive/UPDATE-0.3.5.md) |
| 0.3.4 | 2026-11-08 | [Update notes](docs/archive/UPDATE-0.3.4.md) |
| 0.3.3 | 2026-11-06 | [Update notes](docs/archive/UPDATE-0.3.3.md) |
| 0.3.2 | 2026-11-06 | [Update notes](docs/archive/UPDATE-0.3.2.md) |
| 0.3.1 | | [Update notes](docs/archive/GLASS-0.3.1.md) |
| 0.3.0 | 2026-10-20 | [Release notes](docs/archive/RELEASE-NOTES-0.3.0.md) |
| 0.2.2 | 2026-10-20 | [Release notes](docs/archive/RELEASE-NOTES-0.2.2.md) |
| 0.2.1 | 2026-10-19 | [Release notes](docs/archive/RELEASE-NOTES-0.2.1.md) |
| 0.2.0 | 2026-10-19 | [Release notes](docs/archive/RELEASE-NOTES-0.2.0.md) |
| 0.1.0 | 2026-10-18 | [Release notes](docs/archive/RELEASE-NOTES-0.1.0.md) |

## Release revision history

This table follows source revisions, including previews. [GitHub Releases](https://github.com/nikhilgs817/AI_PULSE/releases) lists the published downloads. The changelog has the reasons and dates.

| Version | What changed |
|---|---|
| [8.3.0](#830---2027-01-02---ai-pulse-on-a-server) | AI Pulse on a server: container image, Compose file and Helm chart behind a sign-in. New guides. |
| 8.2.0 | An RPM for Red Hat servers, and one command that adds a server to your hub. |
| 8.1.0 | The same page on your own web address, behind Cloudflare Access with a list of people. Starts quietly at sign-in. |
| 8.0.1 | "Look for a new version" works again, and says when there is no release and when GitHub can't be reached. |
| [8.0.0](docs/USER-GUIDE.md) | A new interface in the same look, an Automation Hub where every background job can be seen and started, also from Command Center, and deep sensors that ask for permission only once. |
| [7.1.0](docs/DATA-AND-BACKUPS.md#hub-backups) | Restore a computer's Hub history without losing what came after, keep a second copy on another drive, and change Hub backups from Settings. |
| [7.0.2](docs/DATA-AND-BACKUPS.md#central-service-data) | The Hub keeps several days and weeks of backups instead of only the newest, with an adjustable limit. |
| 7.0.1 | Overview and Command Center show when the Hub last backed up its history, and whether that failed. |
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
| [0.3.5](docs/archive/UPDATE-0.3.5.md) | Active sessions appear while historical usage files are being imported. |
| [0.3.4](docs/archive/UPDATE-0.3.4.md) | Persistent Ollama capture and additional token telemetry sources. |
| [0.3.3](docs/archive/UPDATE-0.3.3.md) | Compressed backups with independent storage and retention limits. |
| [0.3.2](docs/archive/UPDATE-0.3.2.md) | Token time windows and compact workload information. |
| [0.3.1](docs/archive/GLASS-0.3.1.md) | Glass styling for the compact window. |
| [0.3.0](docs/archive/RELEASE-NOTES-0.3.0.md) | Central Hub, boot-time Host Agents and fleet monitoring. |
| [0.2.2](docs/archive/RELEASE-NOTES-0.2.2.md) | Expanded Overview, capacity, activity and network monitoring. |
| [0.2.1](docs/archive/RELEASE-NOTES-0.2.1.md) | Denser compact dashboard with active agents and daily tokens. |
| [0.2.0](docs/archive/RELEASE-NOTES-0.2.0.md) | Horizontal and vertical compact layouts and expanded navigation. |
| [0.1.0](docs/archive/RELEASE-NOTES-0.1.0.md) | Initial desktop preview with hardware, loaded models and usage monitoring. |
