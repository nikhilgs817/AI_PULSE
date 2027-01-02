# Operate AI Pulse

## The jobs

Each job of AI Pulse is in the **Automation Hub**, with a switch, its times, the last result, the last good run and a button to run it now. AI Pulse keeps the only schedule. A run that was missed while the computer was off is caught up once.

![Running a job by hand](new-look/run-a-job.gif)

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

**The deep sensors.** CPU temperature and power need more rights than AI Pulse has. Windows asks you once. After that they start with AI Pulse and are opened again when they go missing. [What the permission does](INSTALL.md#deep-sensors-on-windows).

## Clean-up

| What | Kept | How often | Needs your approval |
|---|---|---|---|
| Detailed readings | 7 days | Every hour | No |
| Summaries, tokens and sessions | 90 days, or 7 to 365 as you set | Every hour | No |
| Log lines | 14 days, as you set | Every hour | No |
| Backups | 3 daily and 4 weekly, and always the newest | After each backup | No |
| Reports and saved tables | 180 days, as you set | Every week | Yes, once |
| Answers of question sets | The newest 20 | Every week | Yes, once |
| Alert files | 12 months | Every week | Yes, once |
| Damaged settings files | 30 days | Every week | Yes, once |

**Review** shows the files that would go and touches nothing. After you approve, those files first wait seven days in a hold folder.

## Backup and restore

The history is copied every day and the copy is checked. Once a month AI Pulse tries whether the newest copy can be put back, without touching your history. Choose a **second place** on another drive, because a copy on the same disk is lost with the disk.

To put a copy back, press **Choose** beside **Put a copy back**, then hold **Use this**. AI Pulse checks the copy, keeps your current history beside it, and starts again.

![Choosing a copy](new-look/restore.jpg)

If the page does not open, or for the history on a hub, see [data and backups](DATA-AND-BACKUPS.md). Dashboards, rules and channels are files of their own and are [not in the copy](DATA-AND-BACKUPS.md#retention).

## Start, stop and where things are

- **Start at login** is in **Settings**. It starts quietly, by the clock.
- **Quit** is in the menu of the icon by the clock. Closing the window leaves AI Pulse working.
- History, settings and logs are in `%LOCALAPPDATA%\AI Pulse` on Windows and `~/.local/share/ai-pulse` on Linux. [All locations](DATA-AND-BACKUPS.md#default-locations).
- A Host Agent and a hub are services: `AIPULSEAgent` and `AIPULSEHub` on Windows, `aipulse-agent` and `aipulse-hub` on Linux.

## Update, and go back

**Look for a new version** says when there is one. Install it over the old one: [updates](INSTALL.md#update). With several computers, update the hub first and then the Host Agents.

To go back, install the version before over it. Every release keeps its files and `SHA256SUMS.txt`. If the older version refuses the history, put back the copy that was made before the update. On a server: [go back](SERVER.md#with-kubernetes).

## When it has to work after a disaster

1. Install AI Pulse.
2. Put back the newest copy from the second place.
3. For a hub: pair the computers again and [restore each one](DATA-AND-BACKUPS.md#restore-a-computers-history). Their Host Agents send what came after the copy.
4. Add keys and alert channels again. They are never in a copy.
