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

These have to move, or stay in a small installed helper, before the current window can go.

## The pages

### Overview

One timeline for the GPU, temperature, memory, CPU and loaded models. What needs you is on the right.

![Overview, dark](new-look/overview.jpg)
![Overview, light](new-look/overview-light.jpg)

Open the menu beside the title to make a board of your own, start from a template, or load a board file.

### Hardware

![Hardware](new-look/hardware.jpg)

### Models

![Models](new-look/models.jpg)

### Agents

![Agents](new-look/agents.jpg)

### Usage

![Usage](new-look/usage.jpg)

### History

Click any moment to see which model, agent and app were busy.

![History](new-look/history.jpg)

### Alerts

![Alerts](new-look/alerts.jpg)

### Storage

Hold **Delete** for one second. The folder goes to the Recycle Bin.

![Storage](new-look/storage.jpg)

### Automation Hub

Every job has a switch, a schedule, **Run now**, its last result and its history. Jobs run while the new look is open. A time that was missed is caught up once.

![Automation Hub](new-look/automation.jpg)

| Job | When | Starts on |
|---|---|---|
| Back up the history | Every day | Yes |
| Copy backups to a second place | Every day | No, choose a folder first |
| Test that a copy can be put back | Every month | Yes |
| Clean up old readings and log lines | Every hour | Yes |
| Clean up test answers and leftovers | Every week | No, needs your approval once |
| Measure what AI Pulse itself uses | Every week | Yes |
| Clean up old reports | Every week | No, needs your approval once |
| Look for a new version | Every day | No |
| Restart, reset | When you press it | |

While the current AI Pulse runs, it does its own backup and clean-up. The new look shows those results and does not run them a second time. Files that a clean-up removes wait seven days in a hold folder first.

### Settings

Choose no AI, a model on this computer, your own Anthropic, OpenAI or Gemini key, or AI Bridge. An AI is asked only when you press a button. Keys go to the credential store of your system.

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
  classDef keep fill:#dfe7f3,stroke:#4d6484,color:#10192b
  classDef neu fill:#e6dcfa,stroke:#6a42c1,color:#24124f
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
