# Use AI Pulse

AI Pulse is a page that runs on your own computer and answers only there, at `127.0.0.1`. On a [server](SERVER.md) it is the same page behind a sign-in. All pictures here use demo data, which you can open yourself with `AiPulse --demo`.

**Common tasks:** [find out why something is hot or slow](#overview) · [run a job by hand](#automation-hub) · [get a message when something is wrong](#alerts) · [save your token use](#token-usage) · [arrange a dashboard](#dashboards) · [find any page or reading](#find-anything) · [add a computer](CONNECT.md#several-computers)

## Start it

Install AI Pulse as usual and open it. Nothing else has to be installed.

| Start | What you get |
|---|---|
| `AiPulse` | This interface, on your data |
| `AiPulse --demo` | The same with invented data, in a temporary folder that is removed when it closes |
| `AiPulse --classic` | The earlier window. [Its guide](archive/EARLIER-WINDOW.md) |
| `AiPulse --web --source <folder>` | Reads another AI Pulse's history without changing it, with its own files in a folder beside it |

| Option | What it does |
|---|---|
| `--data-dir <folder>` | Uses this data folder |
| `--port <number>` | Uses this port instead of 11450 |
| `--no-window` | Does not open a window |

The interface and the earlier window use the same history and settings, so only one of them is open at a time. Starting the second shows the first.

Close the window and AI Pulse keeps working in the tray, beside the clock. Choose **Quit** there to stop it, or switch the tray icon off in **Settings**.

## Find anything

Press **Ctrl K** and type a page, sensor, model or agent. Enter opens the first one.

![Typing part of a name and opening the result](new-look/find-anything.gif)

## The pages

### Overview

Look here first. A card with a red edge is an open problem, with its likely cause. Press **Investigate** to see that moment on every graph.

Choose the time above the graphs, or press **Custom** for a start and an end of your own. Drag over a graph to zoom in on all of them. Point at one and every graph shows the same moment.

![Opening a problem and seeing what ran at that moment](new-look/see-why.gif)

| Dark | Light |
|---|---|
| ![Overview, dark](new-look/overview.jpg) | ![Overview, light](new-look/overview-light.jpg) |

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

Press the name to choose one of nine templates or **New board**. **Edit layout** adds, moves, resizes and removes. The same menu saves all boards to a file and opens one. [More about dashboards](monitoring-releases.md#700--dashboards-for-each-job).

![Opening the list of boards, then changing the layout](new-look/change-a-dashboard.gif)

| Dark | Light |
|---|---|
| ![Dashboards, dark](new-look/dashboards.jpg) | ![Dashboards, light](new-look/dashboards-light.jpg) |

### Hardware

What the computer has and how much of it is in use. GPU memory that is shared with the system is part of system memory, so do not add the two. [What the numbers mean](METRICS.md).

| Dark | Light |
|---|---|
| ![Hardware, dark](new-look/hardware.jpg) | ![Hardware, light](new-look/hardware-light.jpg) |

### Sensors

Press the heart to keep a sensor at the top. Press a name to open its graph. A dash means that the sensor gives no reading, which is not the same as zero. No CPU temperature on Windows? [Allow the deep sensors](INSTALL.md#deep-sensors-on-windows).

| Dark | Light |
|---|---|
| ![Sensors, dark](new-look/sensors.jpg) | ![Sensors, light](new-look/sensors-light.jpg) |

### Cluster

Nodes, pods and GPU readings of a Kubernetes cluster, from its Prometheus. [Connect it](K3S.md).

| Dark | Light |
|---|---|
| ![Cluster, dark](new-look/cluster.jpg) | ![Cluster, light](new-look/cluster-light.jpg) |

### Models

The models that are loaded, their memory and who used them, and the models on disk with a verdict on whether they fit. **Loaded** means in memory. It does not mean that it is answering.

| Dark | Light |
|---|---|
| ![Models, dark](new-look/models.jpg) | ![Models, light](new-look/models-light.jpg) |

### Agents

Sessions of Claude Code, Codex and others, lab runs you can compare, and tests: a speed test at rising load, and your own questions with right answers. Agent sessions show what the tool wrote down. AI Pulse never saves prompts or replies.

| Dark | Light |
|---|---|
| ![Agents, dark](new-look/agents.jpg) | ![Agents, light](new-look/agents-light.jpg) |

### Token usage

Choose the time, then look by source, by model, or at what went in and came out. Local models and tools are counted apart, because one request can pass through both. Cache is part of what went in. **Save as CSV** uses the same time and filter.

![A week of tokens by model, saved as a file](new-look/save-usage.gif)

| Dark | Light |
|---|---|
| ![Token usage, dark](new-look/usage.jpg) | ![Token usage, light](new-look/usage-light.jpg) |

### History

Any reading over as long as you keep it: 90 days at first, up to a year. You choose which graphs are here.

| Dark | Light |
|---|---|
| ![History, dark](new-look/history.jpg) | ![History, light](new-look/history-light.jpg) |

### Investigate

Pick a moment that looked odd. The page shows what was running then, which agent and model used it, and the log lines around it. Everything is also on other pages; here it is lined up for one moment. That two things happened together does not prove that one caused the other. [How to read it](monitoring-releases.md#how-to-read-the-result).

| Dark | Light |
|---|---|
| ![Investigate, dark](new-look/investigate.jpg) | ![Investigate, light](new-look/investigate-light.jpg) |

### Alerts

Press **Add a rule**, start from an example, choose where the message goes and press **Check the last 7 days** to see how often it would have fired. AI Pulse only tells you. It never stops a model. [Channels and quiet times](monitoring-releases.md#600--alerts-that-reach-you).

![Starting a rule from an example](new-look/make-a-rule.gif)

| Dark | Light |
|---|---|
| ![Alerts, dark](new-look/alerts.jpg) | ![Alerts, light](new-look/alerts-light.jpg) |

### Disk

What fills a drive, with the caches of AI tools named. Hold **Delete** for one second. The folder goes to the Recycle Bin.

| Dark | Light |
|---|---|
| ![Disk, dark](new-look/disk.jpg) | ![Disk, light](new-look/disk-light.jpg) |

### Drive

The same for Google Drive, after you [connect it](CONFIGURATION.md). Deleted files go to the trash of Drive.

| Dark | Light |
|---|---|
| ![Drive, dark](new-look/drive.jpg) | ![Drive, light](new-look/drive-light.jpg) |

### Automation Hub

Everything AI Pulse does is in one list: what runs all the time, what has a schedule and what you start yourself. Each row shows the last result, the last good run and the next run, with a button to run it now. A row turns red when a run failed or was missed. [What each job does](OPERATIONS.md#the-jobs).

![Counting tokens again by hand](new-look/run-a-job.gif)

| Dark | Light |
|---|---|
| ![Automation Hub, dark](new-look/automation.jpg) | ![Automation Hub, light](new-look/automation-light.jpg) |

### Settings

Which AI to use, or none; your computers; how long to keep history; and what is counted.

| Dark | Light |
|---|---|
| ![Settings, dark](new-look/settings.jpg) | ![Settings, light](new-look/settings-light.jpg) |

### On a narrow screen

![Overview in a narrow window](new-look/phone.jpg)

## If something is wrong

| You see | Do this |
|---|---|
| "Windows protected your PC" | The program is not signed yet. [Check the file](INSTALL.md#windows) before you choose to run it |
| The window does not open | Open the address in the file `web.port` of the [data folder](DATA-AND-BACKUPS.md#default-locations): `http://127.0.0.1:<number>/` |
| No models | Is Ollama running, and is a model loaded, not only installed? |
| No tokens from Ollama | Press **Repair** beside **Count Ollama tokens**. Requests straight to port 11434 are not counted unless the counter stands there |
| A counter says "Off in the settings" | Press **Turn on** beside it |
| No CPU temperature | Press **Run now** beside **Keep the deep sensors on**. The result says what is missing |
| A plan limit shows a dash | The reading is missing or older than 15 minutes. [Connect that plan](CONNECT.md#plan-limits) |
| A gap in a graph | The computer was asleep or off, or the reader stopped. Nothing is made up |
| "The hub is an older version" | Update the hub, then the Host Agents |
| A computer is offline | [Check the pairing](CONNECT.md#several-computers). It keeps its readings and sends them later |
