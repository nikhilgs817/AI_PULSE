# AIPULSE privacy policy

AIPULSE has no advertising, usage analytics or account sign-in. It stores hardware readings, process names/IDs and resource measurements, model identifiers, token counts, session identifiers, observation times and diagnostic status in local SQLite databases and backups. These values can still identify activity, so review screenshots and exports before sharing them.

## AI tools and local gateway

The supported Codex, Claude Code and Antigravity readers parse allowlisted usage metadata (counts, model names and times) from readable local files. They do not persist prompts, replies or tool-body content. Windows service metadata access is scoped to the configured signed-in user's permissions; it waits when that user is unavailable. A service counts tokens only after you turn that on, and Windows asks for administrator approval first. AIPULSE does not collect AI provider account passwords or subscription billing data.

The optional loopback Ollama gateway forwards the request/response bytes needed for inference to the configured Ollama server. Those bytes can contain prompts and generated content, but only allowlisted usage metadata is persisted by AIPULSE. Its default destination is local. An operator choosing a remote model endpoint is responsible for that server's policy. AIPULSE is independent of Ollama, OpenAI and Anthropic; their software and services have their own privacy policies.

## Monitoring events and optional notifications

Version 4 records event labels, user-written notes, alert state transitions and worker status. Keep sensitive details out of marker text. Notifications are sent only to channels you add and select in a rule: your mail server, Discord, Telegram or a webhook. A message contains the rule name, severity, host label, time, condition, observed value and up to six findings, which can name models, agents and programs. Those services have their own privacy policies. **Explain with AI** sends the incident, readings, model and agent names, events and stored log lines to AI Bridge on your computer, which can pass them to a hosted model. It runs only when you press it or turn on automatic explanations. The JSONL route writes incident fields under exports. Delete exported files separately. Configured Kubernetes monitoring queries Prometheus even when the Cluster tab is closed.

## Logs, crash records and investigations

Version 5 stores operational log lines for search: AIPULSE component names and error types, Ollama warnings, errors and failed request paths, and Windows records of AI program crashes, GPU driver resets and unexpected restarts. It reads names and codes from Windows records, not dumps or stack text. Log bodies sent over OTLP are stored only when the sending service sets `aipulse.logs=store`. Prompt and tool events are excluded even then. AIPULSE removes recognizable credentials before storage, but a service you opt in can still log personal data.

Lines are kept for 14 days by default. In central mode a Host Agent sends them to your hub with its other metadata, and the hub administrator can search them. Command Center and AI agents connected to it can read them through the read-only tools `investigate`, `search_logs` and `trace`, so their text can reach the AI service behind that agent. Turn off **Collect operational logs** in Settings to stop collection. Saved investigation reports stay under exports until you delete them.

## Network destinations

The app probes the configured local Ollama endpoint to discover models. Named remote endpoints and the central hub are contacted only when configured by the user or installer/operator. In central mode the Host Agent transfers allowlisted hardware, process, model and optional usage metadata to the chosen hub using verified HTTPS. The hub administrator can query enrolled hosts' metadata. Prompts, arbitrary files and remote execution commands are not part of that telemetry protocol.

This program will not transfer information to other networked systems unless specifically requested by the user or the person installing or operating it. Configuring an endpoint or enabling an explicitly described integration is such a request. No cloud backup destination is enabled by default.

## Storage, exports and removal

Hardware details are retained for seven days; summaries and usage default to 90 days and can be configured up to a year. Backups can contain records older than the live query interval. Data folders, backups, settings and credentials are never intended for release packages. CSV export and backup copying are user initiated.

Uninstalling the desktop app preserves personal data and independent fleet services. Service removal preserves history and credentials until the administrator explicitly deletes them. See [data locations, retention and backups](docs/DATA-AND-BACKUPS.md) and [service removal](docs/CENTRAL-MONITORING.md#services-upgrades-and-removal).

## Signing and distribution

If SignPath accepts this project, CI signing will send only allowlisted application/installer binaries and build-origin metadata to SignPath. It will not send the development machine's monitoring database, local endpoint settings or model conversations. Existing screenshots in the source documentation can show the maintainer's hardware configuration and example monitoring values; synthetic datasets are labelled.

## Changes and contact

This policy describes the implemented 5.0 telemetry and proposed signing integration. New chatbot, Kubernetes and platform integrations must document their additional destinations and permissions before release. Contact [the maintainer](https://github.com/nikhilgs817) for privacy questions without posting private logs or credentials publicly.

## Shared subscription limits and browser extension

In standalone mode, Gemini collection requires local usage metadata. With Command Center, AIPULSE reads shared percentages and timestamps. Its display setting does not stop other apps collecting data. The browser extension checks Gemini and, when Command Center requests a Claude fallback, Claude in temporary tabs every five minutes. Claude can display its usage settings on /new. The script responds to the extension worker in its temporary tab and identifies the usage panel by its meter labels. It sends percentages, update age and reset information to the local receiver. It does not send chats, browser cookies or passwords. Disable the extension to stop browser checks.

Command Center stores the latest subscription readings under %LOCALAPPDATA%/InstallHub/subscriptions, accessible to local programs running as that user and through its subscription_usage MCP tool. Without Command Center the Gemini receiver stores gemini-limits.json in the local app data folder.

## Phone view and exported dashboards

The phone view is off until you create a link. Anyone who has the link can read, until it expires or you revoke it: computer names and state, load, memory, temperatures, loaded model names, token counts for today, one hour of load history and open incidents. The key is kept in the phone browser's session storage and removed when the tab closes. An exported dashboard file holds layout only. It can contain sensor IDs, which can name a device.
