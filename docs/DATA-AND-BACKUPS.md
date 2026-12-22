# Data, retention and backups

SQLite is embedded in AI Pulse. There is no database server or separate installer. The app creates its schema and uses a single synchronized writer with WAL transactions.

## Default locations

- Windows: `%LOCALAPPDATA%\AI Pulse`.
- Ubuntu: `$XDG_DATA_HOME/ai-pulse`, or `~/.local/share/ai-pulse` when XDG_DATA_HOME is unset.
- Custom location: launch with `--data-dir "absolute folder"`. The owner installation can keep all app-owned data under its chosen project directory.

Under that root, `data/pulse.db` contains history; `backups/` contains verified snapshots; `exports/` contains CSV exports; `logs/` contains bounded diagnostic logs; `settings.json` contains non-secret preferences/endpoints. The live `-wal` and `-shm` files are SQLite sidecars. Do not copy just `pulse.db` while the writer is active and assume it is a complete backup.

## Retention

- Raw hardware samples: 7 days.
- Minute aggregates: configured retention, 7–365 days; default 90.
- Requests, agent sessions and resolved alerts: same configured retention.
- Dashboards: in `settings.json`, not in the database backup. Export them to keep a copy.
- Incidents: the latest 500. Rules, channels and incidents are in `alerting.json` and `incidents.json` and are not part of the database backup. Copy them separately. Channel secrets must be entered again on a new computer.
- Backup restore points: **3 daily + 4 weekly** by default, deduplicated where one archive serves both roles. The default archive budget is **512 MiB**. Settings lets you choose 1–14 daily points, 0–12 weekly points and 64–8192 MiB. Older points may be removed sooner to meet the budget. The newest verified backup is always retained, even when it alone is larger than the budget.

The default is a rolling 90-day window. Set **Settings → History retention** to up to 365 days for one-year coverage. Increasing retention cannot reconstruct deleted hardware samples; the agent importer replays available local records with deduplication. Reducing retention removes older live records at the next cleanup. History retention and backup restore-point retention are separate: reducing backup copies does not shorten the data stored in the live database or each new snapshot. Cleanup runs about hourly while the app is running. SQLite can reuse freed pages; deleting old records does not necessarily shrink the physical live file immediately. The backup budget applies to managed snapshot archives, not live databases, exports or development artifacts.

Log lines are kept separately for 14 days by default, up to 200,000 per host. See [log search](monitoring-releases.md#search-logs).

## Backup

Use **Settings → Back up now**, or leave the app running for its daily UTC snapshot/catch-up. AI Pulse takes a consistent SQLite online snapshot in the OS temporary area, compacts its unused pages, validates database integrity and compresses it with gzip. Only the completed compressed archive and checksum are published to the backup folder; large raw intermediate copies stay outside that folder. Backup work runs separately from live hardware sampling. Keep the **`.db.gz` and matching `.db.gz.sha256`** together. Partial snapshots are not successful backups. Legacy `.db` + `.db.sha256` snapshots remain supported.

**Settings → Optimize existing backups** converts managed legacy snapshots without losing their contents. Each source checksum/database is checked, the compressed copy is decoded and compared byte-for-byte with the original, and only then is the raw copy replaced. Original restore dates are preserved. Rotation then applies your daily/weekly counts and budget. Unrelated files and incomplete archives are left alone. A backup with a nonempty WAL is rejected instead of silently omitting pending changes.

Same-drive backups protect against application/data mistakes; they do not protect against physical drive failure. Copy verified archive/checksum pairs to a second device/NAS if desired. AIPULSE does not upload to a cloud service itself. If your chosen backup folder is inside a sync folder or a backed-up Desktop, that external client can upload the files. Avoid syncing the changing live SQLite database and its WAL/SHM sidecars; keep working data local and sync completed compressed snapshots instead. Retained snapshots may contain records older than the configured live query window. For a central Hub, see [Hub backups](#hub-backups).

## Restore

1. Open **Settings → Restore a verified backup…**.
2. Select the snapshot `.db.gz` (or legacy `.db`); its checksum sidecar must be alongside it.
3. AI Pulse checks checksum, database integrity and schema version.
4. Confirm **Restore and restart**. The collector exits, the restore helper waits for it, preserves the current database as a rollback copy, then starts the restored app.

For recovery if the UI does not open, quit all AI Pulse instances using that data folder and run:

```powershell
AiPulse.exe --restore "C:\path\pulse-snapshot.db.gz" --data-dir "C:\path\AI Pulse"
```

```bash
ai-pulse --restore /path/pulse-snapshot.db.gz --data-dir /path/ai-pulse
```

Ordinary uninstall preserves history. Explicitly remove the data folder only when you want to erase it. Releases contain no personal database, usage records, endpoint settings or source-app session logs.

For unattended backup creation or legacy optimization, close the app using that data folder and use `--backup-now --data-dir <folder>` or `--optimize-backups --data-dir <folder>`. These commands refuse to compete with a running app instance. Neither command downloads a model or changes monitoring retention.

## Privacy

The app stores metric values, model names, session identifiers, timestamps and token categories. The usage readers discard prompts, responses and tool-body content. The gateway temporarily passes request/response bytes but persists only allowlisted usage metadata. Logs store diagnostic component/error types rather than exception bodies that could contain request content. Session/model metadata can still be personal; review exports and screenshots before sharing them.


## Central service data

Fleet installations keep each host in a separate central SQLite database. Windows uses ProgramData\AIPULSE\hub and ProgramData\AIPULSE\agent; Ubuntu uses /var/lib/aipulse-hub and /var/lib/aipulse-agent. The desktop cache is derived data under its existing user data folder. See [central monitoring](CENTRAL-MONITORING.md) for service permissions, optional standalone migration, bounded upload journals, snapshot synchronization and coordinated recovery limitations. The ordinary standalone restore button does not restore the running hub.

The Hub backs up each host once per UTC day, about an hour after it starts, to `hub/hosts/<host id>/backups`. It keeps 3 daily and 4 weekly copies within 4 GiB per host, and always the newest. Before 7.0.2 the limit was 512 MiB. From 7.0.1, Overview and Command Center show when that last worked. **Back up now** under **History & backup** covers only the desktop's own database.

## Hub backups

![Hub backups in Settings](images/v7/hub-backups.png)

Open **Settings → Central dashboard & Host Agents → Hub backups**.

- **Copies and limit.** They apply to the next backup. No administrator is needed.
- **Back up the Hub now.** Backs up every computer. A history of several gigabytes takes a few minutes.
- **Second copy.** Choose a folder on another drive or a network share, then **Save and copy now**. AI Pulse copies each new backup while it is open or in the tray, checks it against the Hub's checksum and keeps the same number of copies. The folder must exist: if a drive is unplugged, the copy fails and is tried again later. Clear the box to turn it off.

### Restore a computer's history

On the Hub computer, open PowerShell as administrator in AI Pulse's `docs` folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\restore-hub.ps1
powershell -ExecutionPolicy Bypass -File .\restore-hub.ps1 -Computer NAME
powershell -ExecutionPolicy Bypass -File .\restore-hub.ps1 -Computer NAME -From "E:\Backups\NAME-1a2b3c4d\pulse-....db.gz"
```

The first line lists the backups. The second restores the newest, and the third a chosen file, such as one from the second copy. On Ubuntu:

```bash
sudo systemctl stop aipulse-hub
sudo -u HUB-ACCOUNT HUB-PROGRAM --restore-hub NAME --data-dir /var/lib/aipulse-hub
sudo systemctl start aipulse-hub
```

`systemctl cat aipulse-hub` shows the account after `User=` and the program after `ExecStart=`. That account must be able to read a file given with `--from`.

1. The backup's checksum, database and owner are checked. A backup of another computer is refused.
2. The replaced history stays beside the new one as `pulse.db.before-restore-…`. Delete it when you no longer need it.
3. When the Hub starts, it asks that computer's Host Agent for everything since the backup, and the agent sends it from its own history. Expect a few minutes for each day.
4. Dashboards load the restored history again by themselves.

The gap comes back as minute averages, tokens, sessions, traces, logs and events, but without one-second samples. If the Host Agent was installed again since the backup, add `-AnyHost`; what only the old installation knew cannot come back. If the whole Hub computer is lost, set up a new Hub, pair the computers again and restore each one from the second copy with `-AnyHost`. The certificate, pairing and alert rules are not in these backups.

### Settings file

The same limits are in `hub.json` in the Hub's data folder. An administrator can edit it and restart the Hub service. Leave a setting out to use its default.

| Setting | Default | Range |
|---|---|---|
| `BackupDailyCopies` | 3 | 1 to 14 |
| `BackupWeeklyCopies` | 4 | 0 to 12 |
| `BackupBudgetMiB` | 4096 | 64 to 65536 |

## Integrity check at startup

The desktop checks its database before it opens, so it can offer recovery. The Hub and Host Agent check databases over 64 MB in the background instead: a history of several gigabytes can take minutes to read after a restart, and monitoring must not wait for it. If that check finds damage, the service stops using the database, writes `database-integrity` to its log and leaves the original files in place.
