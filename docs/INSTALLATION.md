# Installation

This guide covers the 5.0.0 source version. Check the tag on [Releases](https://github.com/nikhilgs817/AI_PULSE/releases) for downloadable versions. The examples below use 5.0.0 filenames. Replace the version with the one you downloaded. See [all dashboard screenshots](SCREENSHOTS.md).

## Upgrading a fleet to 5.0

Take a verified backup, then update all dashboards, the Hub and each Host Agent, in that order. A 5.0 Host Agent sends log lines that an older Hub or dashboard rejects. A 5.0 dashboard works with an older Hub, but investigations then use only its local copy and cover one host.

## Upgrading a fleet to 7.0

Update dashboards, then the Hub. Host Agents from 5.0 need no change. The new phone view needs a 7.0 Hub. Existing layouts are kept.

## Upgrading a fleet to 7.1

Update dashboards, then the Hub, then Host Agents. Older parts keep working together, but restoring a Hub backup needs a 7.1 Host Agent to fill the gap.

## Upgrading a fleet to 7.0.2

Update dashboards, then the Hub. Host Agents from 5.0 need no change. The Hub then keeps up to 4 GiB of backups per host, so check its free space.

## Upgrading a fleet to 7.0.1

Update dashboards, then the Hub. Host Agents from 5.0 need no change. The Hub then reports its own backups.

## Upgrading a fleet to 6.0

Take a verified backup, then update all dashboards and the Hub. Host Agents from 5.0 need no change. Custom rules keep running in the dashboard until the Hub runs 6.0, then move there with their channels. The previous copy stays as `alerting.json.moved`.

## Upgrading a fleet to 4.0

Keep the original pairing files and take a verified backup before upgrading. Update all dashboards first, then the Hub, then each Host Agent. The new operation event requires a 4.0 Hub and reader. A 3.x Hub can reject uploads containing it. Installing the desktop alone leaves the separate services untouched. Follow the [service upgrade instructions](CENTRAL-MONITORING.md#services-upgrades-and-removal) and reuse each existing configuration. Check **All hosts** for Live status and **Alerts** for collector heartbeats and recent incidents. Confirm the queue drains on each host. Existing records remain available. New event types start when their collectors upgrade.

For standalone installations, update the desktop and keep the same data directory. See the [4.0 guide](monitoring-releases.md).

## Windows

1. Download the Windows x64 setup EXE from [Releases](https://github.com/nikhilgs817/AI_PULSE/releases).
2. Open it. The installer includes the application runtime and SQLite, creates a Start menu entry, and offers a desktop shortcut.
3. Launch **AI Pulse**. The first launch creates your data folders and starts hardware/model discovery.
4. Open **Settings** to enable sign-in startup, connect model endpoints or change the temperature warning threshold.

The installer and application are unsigned. Windows may identify an unknown publisher. Obtain them only from the intended repository/release and compare the published checksum; a matching checksum verifies the download, not publisher trust or policy approval. This project currently distributes unsigned builds and does not require you to purchase a signing subscription.

Devices with Application Control policies may block the unsigned app entirely, including after a successful installation. This occurred with 0.3.0 on the development PC; 0.2.2 was restored. The portable ZIP does not avoid that policy. If blocked, use a build approved by the device administrator; the installer cannot override the policy. Do not disable Windows security protections to run this app. See the [validation report](VALIDATION.md).

The default install is per-user. Ordinary monitoring does not require administrator privileges. The portable ZIP can be extracted into a writable folder and launched by opening `AiPulse.exe`.

### First launch and accounts

Use **Ctrl+D** to expand. Open **Settings** to configure the desktop or create a hub. Standalone users can skip the fleet controls.

![Settings and hub setup](images/v3/settings.png)

To show account limits, enable local usage metadata in Settings and sign in to the provider tools you use. ChatGPT uses Codex, Claude uses Claude Code or the Command Center browser fallback, and Gemini uses the [optional browser extension](USER-GUIDE.md#automatic-gemini-apps-limits). Choose **Token → Set up browser limits…** (standalone **Set up Gemini extension…**) and load it once in Chrome or Windows Edge. Select **Token → Compact meters…** to choose providers. [Usage and troubleshooting](USER-GUIDE.md#compact-mode)

![Account limits with sample values](images/v3/token-subscription-quotas.png)

### Deep sensors on Windows

CPU/board/drive sensors may need privileged hardware access. AI Pulse uses the signed [PawnIO driver](https://pawnio.eu/) through [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor).

1. Install the official **signed** PawnIO distribution if it is not already installed. Do not choose its unrestricted/unsigned edition.
2. In AI Pulse, open **Sensors** and press **Allow**, or press **Allow** beside **Keep the deep sensors on** in the Automation Hub.
3. Approve the Windows administrator question. It comes once.

The permission copies a small helper to `Program Files\AIPULSE Services\sensors`, where only administrators can change it, and makes a Windows task called **AI Pulse sensors**. AI Pulse starts that task when it opens. The helper only reads hardware, sends the readings to your own AI Pulse, takes no commands, and ends when AI Pulse closes. AI Pulse itself keeps running without administrator rights. When the readings go missing, for example after sleep, AI Pulse opens them again by itself.

With a hub, the Host Agent reads the deep sensors as a service, so no question comes at all.

To take the permission back, open a terminal as administrator and run `AiPulse --remove-sensor-task`, or delete the task in Windows Task Scheduler.

On Windows, AI Pulse can use the AMD display driver's ADLX interface for **GPU edge temperature** when LibreHardwareMonitor has no GPU core reading. This works in a regular session on the tested Radeon 8060S. **GPU VR SoC** is the voltage regulator temperature and remains a separate reading. CPU Tctl/Tdie and drive temperatures on the test system require the deep-sensor helper.

### Upgrade or uninstall

Open a newer installer to upgrade. Close AI Pulse with **Ctrl+Q** or its tray **Quit AI Pulse** action first. Your data lives outside installed program files and is preserved. Use Windows **Installed apps** or the Start menu uninstaller to remove the app. The uninstaller removes a sign-in entry pointing to that installation. Data and backups are not automatically deleted.

## Ubuntu

Target platforms are Ubuntu Desktop x64 24.04 and 26.04; check the [validation report](VALIDATION.md) for which environments have actually run tests.

Download `ai-pulse_5.0.0_amd64.deb`. If your desktop has a graphical installer for local DEB packages, open it and select Install. Some Ubuntu installations do not associate DEB files with a graphical installer. In that case:

```bash
sudo apt install ./ai-pulse_5.0.0_amd64.deb
ai-pulse
```

APT resolves standard system-library dependencies. It does not install a separate .NET runtime: the app includes one. Internet access can be needed for missing OS packages. Launch subsequent sessions from the applications menu.

For an AppImage, allow execution in the file's Properties, then open it. A system without compatible FUSE support may use AppImage's extraction/run option or the DEB instead. An AppImage does not remove dependencies on a functioning Linux desktop and graphics stack.

Ubuntu sensors use procfs, hwmon and DRM interfaces exposed by the kernel. No Windows driver is installed on Linux. Missing/read-restricted sensors are unavailable. Pinning, exact window positioning, tray icons and notifications depend on the desktop/compositor. Wayland may limit application-controlled placement; use the desktop's “Always on top” option when needed. Do not run the entire dashboard as root to work around this.

To upgrade, install the new DEB. To remove app files:

```bash
sudo apt remove ai-pulse
```

## Red Hat Enterprise Linux

For RHEL 9 and 10 on x64, and systems built from it. Every build installs the package on clean AlmaLinux 9 and 10 systems. Those tests run in containers, without SELinux.

```bash
sudo dnf install https://github.com/nikhilgs817/AI_PULSE/releases/download/v8.2.0/ai-pulse-8.2.0-1.x86_64.rpm
```

On a server without a desktop, add it to your hub with one pairing file. Make the file on the hub's computer: **Settings**, then add a computer. It works once, for 10 minutes. Copy it to the server and run:

```bash
sudo ai-pulse --join-hub host-agent-pairing.json
```

- If the server doesn't know the hub's name, add `--hub-address 192.0.2.10` with the hub's own IP address. Give that computer a fixed address in your router, because the server keeps using it.
- Add `--count-tokens` to count the tokens of Claude Code and Codex for the account that types `sudo`.

The command checks that the hub answers before it installs anything. It then starts the Host Agent, which also starts after every reboot and needs no open port on the server. Where SELinux is on, its program gets the label that services need.

```bash
systemctl status aipulse-agent
sudo ai-pulse --install-fleet agent --source-config /var/lib/aipulse-agent   # after installing a newer RPM
sudo ai-pulse --remove-fleet agent                                          # history and pairing stay in /var/lib/aipulse-agent
```

Personal history remains in your user data folder.

## Sharing with friends and family

Share a release installer, DEB, AppImage or portable ZIP. Do not share your `data`, `backups` or settings folders. Each installation initializes a fresh database, auto-detects its own hardware and looks for local tools. A user without Ollama or agent tools can still use hardware monitoring. Model weights and third-party AI applications are not bundled.

One installer cannot run on both operating systems: choose the matching platform download. ARM64 is not a tested target for this release.


## Central monitoring roles

Install the hub once on the main computer. Install one agent per monitored machine, including the main computer if its hardware should appear. Approve the service installation when prompted. Keep the original pairing data and certificates private. Upgrading the desktop alone leaves existing service binaries unchanged. Upgrade the hub first, followed by each agent. Verify a new sample and a draining queue before moving to the next host.

![Fleet status after pairing](images/v3/fleet-all-hosts.png)

![Compact host picker](images/v3/fleet-compact.png)


The installer bundles the dashboard, hub and Host Agent runtime. Service installation is an optional, administrator-authorized step in Settings; it starts background collection before sign-in. Follow the [central setup guide](CENTRAL-MONITORING.md), including host pairing, network profiles, history migration and independent service removal. Uninstalling only the desktop application leaves those services and their data intact.
