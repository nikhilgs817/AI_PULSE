# The AI Pulse interface

![Overview, an investigation, then counting tokens by hand from the Automation Hub](new-look/see-why.gif)

Since 8.0, AI Pulse opens this interface. It is a page that runs on your own computer and answers only there, at `127.0.0.1`, unless you give it [your own web address](#your-own-web-address). All pictures here use demo data.

## Start it

Install AI Pulse as usual and open it. Nothing else has to be installed.

| Start | What you get |
|---|---|
| `AiPulse` | This interface, on your data |
| `AiPulse --demo` | The same with invented data, in a temporary folder that is removed when it closes |
| `AiPulse --classic` | The earlier window. **AI Pulse, earlier window** in the Start menu does the same |
| `AiPulse --web --source <folder>` | Reads another AI Pulse's history without changing it, with its own files in a folder beside it |

| Option | What it does |
|---|---|
| `--data-dir <folder>` | Uses this data folder |
| `--port <number>` | Uses this port instead of 11450 |
| `--no-window` | Does not open a window |

The interface and the earlier window use the same history and settings, so only one of them is open at a time. Starting the second shows the first.

Close the window and AI Pulse keeps working in the tray, beside the clock. Choose **Quit** there to stop it, or switch the tray icon off in **Settings**.

## Automation Hub

Everything AI Pulse does is in one list: what runs all the time, what has a schedule and what you start yourself. Each row shows the last result, the last good run and the next run, with a button to run it now. A row turns red when a run failed or was missed.

![Automation Hub](new-look/automation.jpg)

| Job | When | Button |
|---|---|---|
| Read the sensors | All the time | **Show all** lists every reader, **Restart** when one stopped |
| Check the alert rules | All the time | **Check now** |
| Keep the deep sensors on | All the time | **Allow** the first time, then **Run now** |
| Count Claude Code, Codex and Antigravity tokens | Every few seconds | **Run now** goes through every saved session. **Turn on** when counting is off |
| Count Ollama tokens | With each request | **Repair** sets the counter up again |
| Receive counts from other tools | All the time | **Check now** tests that it listens |
| Read the limits of Claude, ChatGPT, Gemini and Antigravity | Every 2 to 5 minutes | **Read now** |
| Back up the history | Every day | **Run now** |
| Copy backups to a second place | Every day, once you chose a folder | **Run now** |
| Test that a copy can be put back | Every month | **Test now** |
| Clean up old readings and log lines | Every hour | **Run now** |
| Clean up test answers, old reports | Every week, after you approved the rule | **Review** first |
| Measure what AI Pulse itself uses | Every week | **Run now** |
| Look for a new version | Every day, off at first | **Run now** |
| Your scripts from Windows | As set in Windows | **Run now** |
| Speed test, question test, restart, reset, put a copy back | When you press it | |

**Review** lists the files a clean-up would take now and touches nothing. The rule stays off until you approve it. Files that a clean-up removes wait seven days in a hold folder first.

**Your scripts from Windows.** Press **Add or remove** to put any task of Windows Task Scheduler on the list. Windows keeps the schedule, so nothing runs twice.

**With a hub.** The Host Agent on each computer counts and reads the sensors, also while AI Pulse is closed. **Run now** asks the agent through the hub and shows its answer. An agent that was installed without token counting shows **Turn on**. Windows then asks for administrator approval once.

**The deep sensors.** CPU temperature and power need more rights than AI Pulse has. Windows asks you once. After that they start with AI Pulse and are opened again when they go missing. [What the permission does](INSTALLATION.md#deep-sensors-on-windows).

**In Command Center.** `AiPulse --mcp` lists the same jobs with their last good run, next run and missed runs, also while AI Pulse is closed. Jobs can be started from there while AI Pulse is open. Approving a clean-up and choosing a copy or a model stay on this page.

## The pages

### Overview

![Overview, dark](new-look/overview.jpg)
![Overview, light](new-look/overview-light.jpg)

Choose the time above the graphs, or press **Custom** for a start and an end of your own. Drag over a graph to zoom in on all of them. Point at one and every graph shows the same moment.

**Filter**, at the top, limits every page to one model, one agent or one lab.

![The filter](new-look/filter.jpg)

**Compact** shrinks the dashboard into a small see-through window that stays on top of your work: the main readings, what is left of the 5 hours and the week for Claude, ChatGPT and Gemini, and today's counts.

![The dashboard shrinks into the glass window and grows back](new-look/glass-move.gif)

![The small window, light and dark, over text and over code, at several settings of the slider](new-look/glass-window.png)

- **Drag it** anywhere. It opens there again next time.
- **Models** opens the list of loaded models, with their memory on the GPU, and which one is answering.
- **The table** shows what is left. The small text beside it says when the limit starts again: in how many hours, or on which day. Point at it for the exact time.
- **The sliders button** opens the settings: the window opacity from clear (28%) to solid (100%), light or dark, wide or tall. What is behind the window stays sharp, and the text stays strong at every setting.
- **The arrows button** or Escape brings the dashboard back.
- A problem adds a card with a red edge and one line that says what is wrong.

This window needs Windows and the AI Pulse icon by the clock. Without them, Compact makes the AI Pulse window itself small, and in a browser tab it opens a small window:

![The small window](new-look/small-window.jpg)

### Dashboards

Make your own, or start from a template.

![Dashboards](new-look/dashboards.jpg)

### Hardware

![Hardware](new-look/hardware.jpg)

### Sensors

Press the heart to keep a sensor at the top. Press a name to open its graph.

![Sensors](new-look/sensors.jpg)

### Cluster

![Cluster](new-look/cluster.jpg)

### Models

![Models](new-look/models.jpg)

### Agents

![Agents](new-look/agents.jpg)

### Token usage

**Save as CSV** uses the same time and filter.

![Token usage](new-look/usage.jpg)

### History

![History](new-look/history.jpg)

### Investigate

Pick a moment that looked odd. The page shows what was running then, which agent and model used it, and the log lines around it. Everything is also on other pages; here it is lined up for one moment.

![Investigate](new-look/investigate.jpg)

### Alerts

![Alerts](new-look/alerts.jpg)

### Disk

Hold **Delete** for one second. The folder goes to the Recycle Bin.

![Disk](new-look/disk.jpg)

### Drive

![Google Drive](new-look/drive.jpg)

### Settings

Choose no AI, a model on this computer, your own Anthropic, OpenAI or Gemini key, or AI Bridge. An AI is asked only when you press a button, unless you let it explain critical alerts by itself. Keys go to the credential store of your system.

![Settings](new-look/settings.jpg)

### On a narrow screen

![Overview in a narrow window](new-look/phone.jpg)

## How it fits together

```mermaid
flowchart LR
  S["Sensors, Ollama,<br/>session files"] --> C["AI Pulse, or a Host Agent<br/>counts and collects"]
  C --> D[("History<br/>pulse.db")]
  D --> W["This interface<br/>127.0.0.1"]
  W -->|Run now| C
  CC["Command Center"] -->|lists and starts jobs| W
  W -.->|only when you press a button| AI["The AI you chose"]
  classDef base fill:#121c2b,stroke:#40d5ed,color:#e9effa
  classDef ui fill:#443477,stroke:#7a62c9,color:#ffffff
  classDef out fill:#18243a,stroke:#59dfae,color:#e9effa
  class S,C,D base
  class W ui
  class CC,AI out
```

## Retake the pictures

```
AiPulse --demo --no-window --port 11462
node scripts/new-look-pictures.cjs 11462
```

## Your own web address

Open the same page from a phone or another computer, through a Cloudflare tunnel with sign-in. Anyone who gets into an allowed account can see your readings and run jobs, so turn on two-step sign-in for it.

1. In Cloudflare Zero Trust, add a self-hosted Access application for your address, for example `pulse.example.com`, with a policy that allows only your email. Note the team domain and the Audience (AUD) tag.
2. Quit AI Pulse from its icon by the clock. Add these to `web.json` in its data folder:
   `"PublicHost": "pulse.example.com", "AccessTeam": "example.cloudflareaccess.com", "AccessAudience": "<AUD tag>", "AllowedEmails": ["you@example.com"]`
3. Turn on **Start at login** in Settings, and start AI Pulse again.
4. Only then add the tunnel's public hostname: service HTTP, `127.0.0.1:11450`.

AI Pulse checks Cloudflare's signed token and your list on every request. With any of the four values missing, the address stays closed. It works while the computer is on and AI Pulse runs. Deleting, restoring, keys, pairing and installing stay on the computer itself.

## If something is wrong

| You see | Do this |
|---|---|
| "Windows protected your PC" | The program is not signed yet. Compare its SHA-256 with `SHA256SUMS` of the release before you choose to run it. |
| The window does not open | Open the address in the file `web.port` of the data folder: `http://127.0.0.1:<number>/`. |
| No CPU temperature | Press **Run now** beside **Keep the deep sensors on**. The result says what is missing. |
| A counter says "Off in the settings" | Press **Turn on** beside it. |
| "The hub is an older version" | Update the hub, then the Host Agents. |
