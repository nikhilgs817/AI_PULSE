![AI Pulse](docs/images/logo.png)

# AI Pulse

**See what your AI computers are doing: hardware, local models, agents, tokens and plan limits, on one page.**

![A problem on the Overview, what caused it, and the log lines around it](docs/new-look/see-why.gif)

Your GPU is hot. Two seconds on the Overview tell you so, and one press shows which model kept it busy, which agent asked for it and what it cost. AI Pulse runs on your own computer, keeps its history there and needs no account.

## Download

Get the newest version from **[Releases](https://github.com/nikhilgs817/AI_PULSE/releases)**.

| You have | Take |
|---|---|
| Windows | The setup `.exe`, or the portable `.zip` |
| Ubuntu | The `.deb`, or the `.AppImage` for another Linux desktop |
| Red Hat and its relatives | The `.rpm` |
| A server or Kubernetes | The [container image, Compose file or Helm chart](docs/SERVER.md) |

Everything it needs is inside. The Windows files are not signed yet, so Windows warns about them: [what to check first](docs/INSTALL.md#windows).

## Quick start

1. Install it and open **AI Pulse**. Readings start by themselves.
2. Ollama on its usual address is found by itself, and its loaded models appear.
3. Open **Automation Hub**. Every counter and job is there. Press **Turn on** beside what you want counted.

To look around first, with invented data and nothing of yours: `AiPulse --demo`.

## What it does

| | |
|---|---|
| ![Overview](docs/new-look/overview.jpg) | **Overview.** Load, heat, memory, models, agents, tokens and plan limits. |
| ![Investigate](docs/new-look/investigate.jpg) | **Investigate.** Pick a moment and see every reading, model, agent and log line of it on one time line. |
| ![Token usage](docs/new-look/usage.jpg) | **Token usage.** Claude Code, Codex, Antigravity, Ollama and vLLM, by source and by model. |
| ![Alerts](docs/new-look/alerts-light.jpg) | **Alerts.** Your own rules, sent by email, Discord, Telegram or webhook, also while AI Pulse is closed. |
| ![Automation Hub](docs/new-look/automation.jpg) | **Automation Hub.** Everything AI Pulse does by itself, with its last result, next run and **Run now**. |

It also watches [several computers](docs/CONNECT.md#several-computers), makes [dashboards](docs/USER-GUIDE.md#dashboards), finds [what fills your disk](docs/USER-GUIDE.md#disk), and compares [lab runs and question sets](docs/FEATURES.md).

## How it fits together

```mermaid
flowchart LR
  T["Claude Code, Codex,<br/>Ollama, vLLM"] --> A
  H["Sensors of<br/>this computer"] --> A["AI Pulse<br/>reads and counts"]
  O["Other computers<br/>Host Agent"] -->|HTTPS, paired| B["Hub<br/>on a computer or a server"]
  A --> D[("History<br/>on your disk")]
  B --> D
  D --> W["The page<br/>127.0.0.1, or your server<br/>behind a sign-in"]
  C["Command Center"] -->|lists and starts jobs| W
  W -.->|only when you ask| I["The AI you chose"]
  classDef src fill:#e3e9f5,stroke:#56637a,color:#1f2a3d
  classDef app fill:#d9f3f8,stroke:#1390a8,color:#1f2a3d
  classDef data fill:#d8f2e5,stroke:#1c8a5c,color:#1f2a3d
  classDef page fill:#e3d9ff,stroke:#6a50c4,color:#1f2a3d
  classDef out fill:#fce8cf,stroke:#b8701a,color:#1f2a3d
  class T,H,O src
  class A,B app
  class D data
  class W page
  class C,I out
```

## AI, if you want it

AI Pulse works with **no AI**, and that is how it starts. For **Ask Pulse** and written explanations you can choose a model on this computer, your own Anthropic, OpenAI or Gemini key, or AI Bridge. An AI is asked only when you press a button, unless you let it explain critical alerts. Keys stay in the credential store of your system.

## Guides

| Guide | For |
|---|---|
| [Install](docs/INSTALL.md) | Windows, Ubuntu, Red Hat, deep sensors, updates, removal |
| [Connect](docs/CONNECT.md) | Ollama, Claude Code, Codex, Gemini, more computers, your phone, Command Center |
| [Use](docs/USER-GUIDE.md) | Every page, with pictures |
| [Operate](docs/OPERATIONS.md) | Jobs, clean-up, backup, restore, going back a version |
| [Run it on a server](docs/SERVER.md) | Docker Compose and Kubernetes |
| [How it is built](docs/ARCHITECTURE.md) | Parts, data, ports and trust |
| [Everything it does](docs/FEATURES.md) · [Settings](docs/CONFIGURATION.md) · [What the numbers mean](docs/METRICS.md) · [Limits](docs/LIMITATIONS.md) | Reference |
| [Develop](docs/DEVELOPMENT.md) · [Design](DESIGN.md) · [Changes](CHANGELOG.md) | For contributors |

## Exceptions to the standard

- **Its own colours.** AI Pulse keeps the navy look it always had instead of the shared palette of its sister apps.
- **Unsigned on Windows.** An application for free signing is open. See the [signing policy](CODE_SIGNING_POLICY.md).
- **No Mac version.** Sensors of a Mac are not read yet.

## Licence

[MIT](LICENSE). Bundled parts keep [their own licences](THIRD-PARTY-NOTICES.md). [Privacy](PRIVACY.md) · [Security](SECURITY.md). When you report a problem, add the version, the system and the hardware, and never a prompt, a key or a session file.
