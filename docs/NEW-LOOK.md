# The new look, beside the current AI Pulse

![A GPU that is too hot, traced to its cause, then the Automation Hub](new-look/see-why.gif)

The new look is a second window for AI Pulse. It reads the same history as the AI Pulse you already use, so you can put both next to each other and compare them. Nothing is switched over: your current AI Pulse keeps collecting, alerting and backing up as before.

All pictures on this page use demo data.

## Start it

You need Windows x64. Nothing else has to be installed.

1. Extract the ZIP to a new folder. Do not extract it over your current AI Pulse.
2. Keep your current AI Pulse open.
3. Start **AI Pulse new look.exe**. It opens in its own window.
4. To see it with invented data only, start **AI Pulse demo.exe**.

From the source, run `AiPulse --web` or `AiPulse --demo`. The page answers only on this computer, at `127.0.0.1`.

| Option | What it does |
|---|---|
| `--web` | Opens the new look on the data of the current AI Pulse |
| `--demo` | Opens it with demo data in a temporary folder, removed when it closes |
| `--source <folder>` | Reads another AI Pulse data folder |
| `--data-dir <folder>` | Keeps the new look's own files somewhere else |
| `--port <number>` | Uses this port |
| `--no-window` | Does not open a window |

To remove it, close it and delete the extracted folder. Its own files are in a folder called **AI Pulse new look** beside the data folder of the current app.

## What it does with your data

- It opens the current history read-only. It never writes to the current app's database or settings.
- Alert rules, quiet times, settings and restoring a backup stay with the current app. The new look shows them and says so.
- It keeps its own boards, reports, backups and AI choice in its own folder.
- If the current AI Pulse is not running, the new look still shows the history, but no new readings arrive.

## Compare old and new

Open **Old and new**. Each line names a number, the page where the current AI Pulse shows it, and the value it should have. Mark it **Same** or **Different**. Your marks are kept.

![The comparison list](new-look/old-and-new.jpg)

Live numbers such as GPU load change every second or two, so the two windows can be one reading apart.

### Where each page went

| Current AI Pulse | New look |
|---|---|
| Overview | Overview |
| Dashboards | Overview, open the menu beside the title |
| Compact mode | The small window button, top right |
| Hardware | Hardware, Live and Apps |
| Sensors | Hardware, Sensors and Parts |
| Cluster | Hardware, Cluster |
| Models | Models |
| Agents | Agents, Working now and Runs |
| Agents, the lab card | Agents, Labs |
| Agents, speed tests and question sets | Agents, Tests |
| Token | Usage |
| History | History |
| Investigate | History, click any moment |
| Alerts | Alerts |
| Disk | Storage |
| Google Drive | Storage, Google Drive |
| Ask Pulse | The speech bubble, top right, on every page |
| Settings | Settings |
| Backups in Settings | Automation Hub |

### Still only in the current window

- Setting up a hub, connecting to one, and installing or removing the hub and agent services.
- Importing a pairing file.
- Using your own Google sign-in client for Drive.
- Downloading a model for the assistant from Ollama.
- Shrinking backups that already exist.
- The icon beside the clock and its menu.
- Hub backup settings and its second copy.
- Choosing the Wi-Fi adapter, extra folders for agent usage, the backup folder, and the Prometheus address of a cluster.
- Repairing the exact token counts of Ollama.
- Searching the log of all computers at once.
- Moving, hiding and sizing single graphs in History. Boards in the new look have widgets in one or two columns, not free sizes.

These have to move, or stay in a small installed helper, before the current window can go.

## The pages

### Overview

One timeline for the GPU, temperature, memory, CPU and loaded models. What needs you is on the right, with the 5-hour and weekly limits of Claude, ChatGPT and Gemini and when each one resets.

![Overview, dark](new-look/overview.jpg)
![Overview, light](new-look/overview-light.jpg)

Press **Custom** beside the times for 15 minutes, 7 or 30 days, or a time of your own. Leave **To** empty to follow the time until now.

![A time of your own](new-look/custom-time.jpg)

The small window, top right, shows the main readings and both limits of each service.

![The small window](new-look/small-window.jpg)

Open the menu beside the title to make a board of your own, start from a template, or load a board file.

### Hardware

In **Sensors**, press the heart to keep a sensor at the top of the list.

![Hardware](new-look/hardware.jpg)

### Models

![Models](new-look/models.jpg)

### Agents

![Agents](new-look/agents.jpg)

### Usage

Choose 24 hours, 7 days, 30 days, all, or **Custom** with a first and a last day. **Save as CSV** uses the same time.

![Usage](new-look/usage.jpg)

### History

Click any moment to see which model, agent and app were busy.

![History](new-look/history.jpg)

### Alerts

![Alerts](new-look/alerts.jpg)

### Storage

**Show** opens a folder in your file manager. Hold **Delete** for one second. The folder goes to the Recycle Bin.

![Storage](new-look/storage.jpg)

### Automation Hub

Everything AI Pulse does is in one list: what runs all the time, what runs on a schedule and what you start yourself. Each row shows the last result, the last good run and the next run, with a button to run it again. A row turns red when a run failed or was missed. Jobs run while the new look is open, and a time that was missed is caught up once.

![Automation Hub](new-look/automation.jpg)

| Job | When | Starts on |
|---|---|---|
| Read the sensors | All the time | Yes, **Show all** lists every reader |
| Check the alert rules | All the time | Yes |
| Back up the history | Every day | Yes |
| Copy backups to a second place | Every day | No, choose a folder first |
| Test that a copy can be put back | Every month | Yes |
| Clean up old readings and log lines | Every hour | Yes |
| Clean up test answers and leftovers | Every week | No, press **Review** first |
| Measure what AI Pulse itself uses | Every week | Yes |
| Clean up old reports | Every week | No, press **Review** first |
| Look for a new version | Every day | No |
| Speed test, question test | When you press it | |
| Put a copy back | When you press it, after the switch | |
| Restart, reset | When you press it | |

**Review** lists the files a clean-up would take now and touches nothing. The rule stays off until you approve it there.

While the current AI Pulse runs, it does its own backup and clean-up. The new look shows those results and does not run them a second time. When they were missed, the row says so. Files that a clean-up removes wait seven days in a hold folder first.

**In Command Center.** `AiPulse --mcp` lists the same jobs with their last good run, next run and missed runs, also while the new look is closed. A job can be started from there while the new look is open. Approving a clean-up and choosing a copy or a model stay on this page.

### Settings

Choose no AI, a model on this computer, your own Anthropic, OpenAI or Gemini key, or AI Bridge. An AI is asked only when you press a button, unless you switch on the next option. You can also let it explain each new critical alert by itself; that is off until you switch it on. Keys go to the credential store of your system.

![Settings](new-look/settings.jpg)

### On a narrow screen

![Overview in a narrow window](new-look/phone.jpg)

## How it fits together

```mermaid
flowchart LR
  A["Current AI Pulse<br/>collects, alerts, backs up"] -->|writes| D[("History<br/>pulse.db")]
  D -->|reads only| N["New look<br/>127.0.0.1"]
  N -->|own files| O[("Boards, reports,<br/>jobs, AI choice")]
  N --> W["Window on this computer"]
  N -.->|only when you press a button| AI["The AI you chose"]
  classDef keep fill:#e2e8f0,stroke:#64748b,color:#0f172a
  classDef neu fill:#fbe4e2,stroke:#d23f35,color:#4a1410
  class A,D keep
  class N,O,W neu
```

## Retake the pictures

```
AiPulse --demo --no-window --port 11462
node scripts/new-look-pictures.cjs 11462
```

## If something is wrong

| You see | Do this |
|---|---|
| "Windows protected your PC" | The program is not signed yet. Check the SHA-256 of the ZIP against the published one before you choose to run it. |
| No live readings | Open your current AI Pulse. The new look does not collect while it reads the history of another one. |
| The window does not open | Open the address in `web.port` of the new look's folder: `http://127.0.0.1:<number>/`. |
| A number differs | Mark it **Different** and note both values. |
