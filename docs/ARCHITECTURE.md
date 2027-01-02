# How AI Pulse is built

One program in C# on .NET 10, with SQLite inside. The same file is the page, the collector, the hub, the Host Agent and the Command Center connection. Which one it is depends on how it is started.

```mermaid
flowchart TB
  subgraph PC["A computer"]
    direction LR
    HW["Hardware readers<br/>sensors, disks, network"] --> COL
    LOG["Session and log readers<br/>numbers only"] --> COL
    GW["Ollama counter<br/>127.0.0.1:11435"] --> COL
    OTL["OpenTelemetry receiver<br/>127.0.0.1:4319"] --> COL["Collector"]
    COL --> DB[("pulse.db")]
    SH["Sensor helper<br/>administrator rights,<br/>takes no commands"] -->|private pipe| COL
  end
  subgraph HUB["The hub: a computer or a server"]
    direction LR
    IN["Hub API<br/>HTTPS 11440"] --> HDB[("One pulse.db<br/>for each computer")]
    HDB --> AL["Alert engine"]
  end
  DB -->|"Host Agent, outbound,<br/>paired once"| IN
  subgraph PAGE["The page"]
    direction LR
    API["Web API<br/>port 11450"] --> UI["HTML, CSS, JavaScript<br/>src/AiPulse/Web"]
    JOB["Automation Hub<br/>jobs and schedule"] --> API
  end
  DB --> API
  HDB --> API
  AL -->|"email, Discord,<br/>Telegram, webhook"| MSG["You"]
  API -.->|only when asked| AI["The AI you chose"]
  MCP["Command Center<br/>--mcp"] --> JOB
  classDef read fill:#e3e9f5,stroke:#56637a,color:#1f2a3d
  classDef core fill:#d9f3f8,stroke:#1390a8,color:#1f2a3d
  classDef data fill:#d8f2e5,stroke:#1c8a5c,color:#1f2a3d
  classDef page fill:#e3d9ff,stroke:#6a50c4,color:#1f2a3d
  classDef out fill:#fce8cf,stroke:#b8701a,color:#1f2a3d
  classDef guard fill:#fbdfe3,stroke:#c03a52,color:#1f2a3d
  class HW,LOG,GW,OTL read
  class COL,IN,AL core
  class DB,HDB data
  class API,UI,JOB page
  class MSG,AI,MCP out
  class SH guard
```

## The parts

| Part | Code |
|---|---|
| Page: HTML, CSS, JavaScript without a build step | `src/AiPulse/Web/` |
| Web API, actions and jobs | `WebApi.cs`, `WebActions.cs`, `WebJobs.cs` |
| Start of the page on a computer, and its own web address | `WebMode.cs`, `CfAccess.cs` |
| Start on a server, and its sign-in | `WebServer.cs`, `ServerDoor.cs` |
| Readers | `Hardware.cs`, `WindowsSensors.cs`, `AgentUsage.cs`, `Gateway.cs`, `TelemetryReceiver.cs` |
| History, backup, restore | `Storage.cs`, `Backups.cs`, `HubBackups.cs`, `HubRestore.cs` |
| Hub and Host Agent | `FleetHub.cs`, `FleetAgent.cs`, `FleetStorage.cs` |
| Rules and messages | `Alerting.cs`, `AlertDelivery.cs` |
| Command Center | `CcMcp.cs`, `commandcenter.json` |
| The earlier window, Avalonia | `MainWindow.cs`, `*View.cs` |

## Who is trusted with what

| Port | Who can reach it | What guards it |
|---|---|---|
| 11450, the page on a computer | This computer | Listens on `127.0.0.1`, refuses other host names and other sites |
| 11450, the page on a server | The people on your list | Sign-in with a signed token, checked on every request. Closed until everything is set |
| 11440, the hub | Paired computers in your network | HTTPS with a pinned certificate, one credential for each computer |
| 11435 and 4319, the counters | This computer | Listen on `127.0.0.1` |

- A Host Agent connects out. The hub can ask it to run a fixed list of counting jobs, and nothing else.
- The sensor helper has administrator rights, so it only sends readings and takes no commands.
- Prompts and replies pass through the Ollama counter and are not kept. [What is stored](../PRIVACY.md).

## More

[How the hub delivers without losing readings](FLEET-ARCHITECTURE.md) · [Why a hub and agents](adr/0001-central-hub-and-host-agents.md) · [Build and test](DEVELOPMENT.md) · [Design](../DESIGN.md)
