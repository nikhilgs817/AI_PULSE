# Install AI Pulse

Get the files from [Releases](https://github.com/nikhilgs817/AI_PULSE/releases). Everything AI Pulse needs is inside: no Python, .NET, Docker or database to install. For a server or Kubernetes, see [run it on a server](SERVER.md).

## Windows

Windows 10 or 11, x64.

1. Download the setup `.exe`. The `.zip` is the same without installing: unpack it and open `AiPulse.exe`.
2. **Check the file.** It is not signed yet, so Windows shows "Windows protected your PC". In PowerShell, run `Get-FileHash .\<the file>` and compare the result with the line in `SHA256SUMS.txt` of the same release. If it is the same, press **More info**, then **Run anyway**. If it is not, delete the file.
3. Follow the steps. It installs for your account only and asks for no administrator rights.
4. Open **AI Pulse** from the Start menu. The Overview fills within a few seconds.

![The Overview after the first start](new-look/overview.jpg)

A computer of a company or school can refuse unsigned programs altogether. Ask its administrator, and don't switch the protection off.

## Ubuntu

Ubuntu 24.04 or newer, x64, with a desktop.

```bash
sudo apt install ./ai-pulse_8.3.0_amd64.deb
ai-pulse
```

Later, open it from the applications menu. For another Linux desktop take the `.AppImage`: allow it to run in its Properties, then open it.

Sensors are read as the system offers them. Don't run AI Pulse as root to get more.

## Red Hat Enterprise Linux

For RHEL 9 and 10 on x64, and systems built from it. Every build installs the package on clean AlmaLinux 9 and 10 systems. Those tests run in containers, without SELinux.

```bash
sudo dnf install https://github.com/nikhilgs817/AI_PULSE/releases/download/v8.3.0/ai-pulse-8.3.0-1.x86_64.rpm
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

## Deep sensors on Windows

CPU/board/drive sensors may need privileged hardware access. AI Pulse uses the signed [PawnIO driver](https://pawnio.eu/) through [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor).

1. Install the official **signed** PawnIO distribution if it is not already installed. Do not choose its unrestricted/unsigned edition.
2. In AI Pulse, open **Sensors** and press **Allow**, or press **Allow** beside **Keep the deep sensors on** in the Automation Hub.
3. Approve the Windows administrator question. It comes once.

The permission copies a small helper to `Program Files\AIPULSE Services\sensors`, where only administrators can change it, and makes a Windows task called **AI Pulse sensors**. AI Pulse starts that task when it opens. The helper only reads hardware, sends the readings to your own AI Pulse, takes no commands, and ends when AI Pulse closes. AI Pulse itself keeps running without administrator rights. When the readings go missing, for example after sleep, AI Pulse opens them again by itself.

With a hub, the Host Agent reads the deep sensors as a service, so no question comes at all.

To take the permission back, open a terminal as administrator and run `AiPulse --remove-sensor-task`, or delete the task in Windows Task Scheduler.

On Windows, AI Pulse can use the AMD display driver's ADLX interface for **GPU edge temperature** when LibreHardwareMonitor has no GPU core reading. This works in a regular session on the tested Radeon 8060S. **GPU VR SoC** is the voltage regulator temperature and remains a separate reading. CPU Tctl/Tdie and drive temperatures on the test system require the deep-sensor helper.

## Update

Install the new version over the old one. Quit AI Pulse first, from its icon by the clock. Your history and settings stay.

With several computers, update the hub first, then each Host Agent. Installing a new version on a computer doesn't touch a service that is already running there. Update it with [the command](CENTRAL-MONITORING.md#services-upgrades-and-removal). Coming from a version before 8? [Older notes](archive/UPGRADES.md).

To go back, install the older version over it. [More](OPERATIONS.md#update-and-go-back).

## Remove

- **Windows:** Settings, Apps, Installed apps, AI Pulse.
- **Ubuntu:** `sudo apt remove ai-pulse`. **Red Hat:** `sudo dnf remove ai-pulse`.

The history stays, in case you come back. To remove it too, delete the [data folder](DATA-AND-BACKUPS.md#default-locations). A Host Agent or a hub is a service of its own: remove it first, in **Settings**, **Hub and services**.

## Give it to someone else

Share the installer, never your data folder. Each copy starts empty and finds what is on its own computer.

Next: [connect your tools](CONNECT.md).
