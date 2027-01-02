# Connect AI Pulse

What AI Pulse can read, and how to let it. Everything here is optional, and every counter can be switched off again in the **Automation Hub**.

```mermaid
flowchart LR
  CC["Claude Code, Codex,<br/>Antigravity"] -->|session files,<br/>numbers only| P["AI Pulse"]
  OL["Ollama clients"] -->|port 11435| P --> OS["Ollama<br/>port 11434"]
  VL["vLLM, Prometheus"] --> P
  OT["Tools with OpenTelemetry"] -->|port 4319| P
  HA["Host Agent on<br/>another computer"] -->|HTTPS 11440| P
  classDef s fill:#e3e9f5,stroke:#56637a,color:#1f2a3d
  classDef p fill:#e3d9ff,stroke:#6a50c4,color:#1f2a3d
  classDef o fill:#d8f2e5,stroke:#1c8a5c,color:#1f2a3d
  class CC,OL,VL,OT,HA s
  class P p
  class OS o
```

## Claude Code, Codex and Antigravity

Open **Automation Hub** and press **Turn on** beside the tool. AI Pulse reads the files that the tool writes on this computer, and keeps models, times and token counts. It does not keep prompts or replies. **Run now** goes through every saved session, also old ones.

## Ollama

AI Pulse finds Ollama at `http://127.0.0.1:11434` and shows what is loaded. To count tokens, requests must pass AI Pulse. Point your program at `http://127.0.0.1:11435` (for OpenAI clients `http://127.0.0.1:11435/v1`). Or let a small counter stand in Ollama's own place, so that nothing else changes and it also counts while AI Pulse is closed: [set up the counter](telemetry/README.md).

## vLLM and your own programs

vLLM, Kubernetes and programs that send OpenTelemetry: [token sources](telemetry/README.md), [Kubernetes](K3S.md).

## Plan limits

How much is left of the five hours and the week.

**Claude.** In **Settings**, press **Connect** beside **Claude plan limits**. AI Pulse reads the numbers that Claude Code shows in its status line. It makes a copy of your Claude Code settings first and keeps a status line of your own working. [Details](CONFIGURATION.md).

**ChatGPT.** These are the limits that Codex reports for the account it is signed in with.

**Gemini.** Google offers no other way than its page, so a small browser extension reads it:

1. Setting it up is still in the earlier window. Quit AI Pulse, start `AiPulse --classic`, and choose **Token**, **Set up Gemini extension…** (with a hub: **Set up browser limits…**). This registers a receiver on this computer and opens the folder of the extension. Then go back to the normal window.
2. In a Chrome profile signed in to the correct Google account, go to `chrome://extensions` (Windows Edge also supports `edge://extensions`). Enable **Developer mode**, choose **Load unpacked**, then select the **GeminiExtension** folder that opened. Use one profile only.
3. Leave a normal browser window running. You can close the Gemini app and web page. The extension checks the English [Usage limits page](https://gemini.google.com/usage?hl=en) on installation, at browser startup and every five minutes. A temporary inactive tab may appear. Click the extension icon for an immediate check. The desktop reads the result within 15 seconds while displaying the meters.

A **?** badge means missing limits. Check Google sign-in, plan availability and the English page format. **!** indicates a connection or settings problem. Retry setup after moving the app. Disable the extension to stop checks. The extension needs no access to browser cookies. This is a page reader and can break if Google changes its layout.

The [current window](https://support.google.com/gemini/answer/16275805?gl=US&hl=en) lasts five hours. A reading of 5% used appears as 95% left. Missing or expired values show a dash. Readings age out after 15 minutes from the reported update. A separate weekly **Antigravity CLI** value appears on Token when available from `agy usage --json`. Neither meter represents API billing.


## Several computers

One of them is the **hub** and holds the history of all. It can also be a [server](SERVER.md). Each other computer runs a **Host Agent**, which starts with the computer, connects out to the hub and keeps its readings while the hub is away.

1. On the hub: open **Settings**, **Set up more computers**, type the name or address the others use and press **Set up the hub**. Windows asks for administrator approval once. A server is a hub already.
2. **Settings**, **Add a computer**. Type its name and press **Make the file**. The pairing file works once, for 10 minutes.

   ![Making a pairing file](new-look/add-a-computer.gif)
3. Bring the file to the other computer in a private way, such as a USB stick.
4. There, install AI Pulse, open **Settings**, **Set up more computers**, choose the file under **Send this computer's readings to a hub** and press **Install the agent**. On a Linux computer without a screen: `sudo ai-pulse --join-hub <file>` ([all options](INSTALL.md#red-hat-enterprise-linux)).
5. The computer appears in the list at the top of the page within a minute.

![The hub and its services in Settings](new-look/hub-and-services.jpg)

**If it stays offline:** the hub's port 11440 must be open on your private network. Never open it to the internet. Is the hub's name unknown to the other computer? Use its IP address, and give it a fixed one in your router. [Networks, services and removal](CENTRAL-MONITORING.md).

## Your phone

**Settings**, **Open on your phone** makes a link for a small read-only page: problems, temperatures, models and one hour of graphs. It works in your own network for 8 hours, or until you press **Stop phone access**. This needs a hub. For the whole page on a phone, use a [server](SERVER.md) or your own web address, below.

## Your own web address

Open the same page from a phone or another computer, through a Cloudflare tunnel with sign-in. Anyone who gets into an allowed account can see your readings and run jobs, so turn on two-step sign-in for it.

1. In Cloudflare Zero Trust, add a self-hosted Access application for your address, for example `pulse.example.com`, with a policy that allows only your email. Note the team domain and the Audience (AUD) tag.
2. Quit AI Pulse from its icon by the clock. Add these to `web.json` in its data folder:
   `"PublicHost": "pulse.example.com", "AccessTeam": "example.cloudflareaccess.com", "AccessAudience": "<AUD tag>", "AllowedEmails": ["you@example.com"]`
3. Turn on **Start at login** in Settings, and start AI Pulse again.
4. Only then add the tunnel's public hostname: service HTTP, `127.0.0.1:11450`.

AI Pulse checks Cloudflare's signed token and your list on every request. With any of the four values missing, the address stays closed. It works while the computer is on and AI Pulse runs. Deleting, restoring, keys, pairing and installing stay on the computer itself.


## Command Center

Command Center finds AI Pulse by `commandcenter.json` and starts it with `AiPulse --mcp`. It then shows its vital readings and lists the same jobs as the Automation Hub, with their last good run and missed runs, also while AI Pulse is closed. Jobs can be started from there while AI Pulse is open. AI Pulse keeps the only schedule, so nothing runs twice. Approving a clean-up, choosing a copy to restore and choosing a model stay on the page.

Command Center can also ask what happened at a moment: [the questions it can ask](monitoring-releases.md#ask-from-command-center-or-an-ai-agent). If Command Center reads your plan limits, AI Pulse uses its numbers and does not ask a second time.

AI Pulse does not need Command Center. On a server, Command Center reads it over the private network: [set it up](SERVER.md#see-it-in-command-center).
