# Usage setup

These profiles configure observation without bundling a model, changing API credentials or replacing your existing monitoring system. Use AIPULSE 0.3.6 or newer on every fleet role for agent-spawn replication.

## Quick verification

Start AIPULSE, open **Token**, and check each source's state and last observation. The default OTLP/HTTP receiver is `http://127.0.0.1:4319`; its `/health` endpoint identifies the service. The gateway is `http://127.0.0.1:11435`. A healthy listener does not prove that a client is using it.

For a local diagnostic report, run the installed executable with `--usage-diagnostics --data-dir "YOUR DATA FOLDER"`. It writes `usage-diagnostics.json` locally with engine version, effective paths, latest records and query error codes. Keep that file private unless you review its host/path metadata.

## Your own services

Spans sent to `/v1/traces` appear under Agents and Investigate. Log lines sent to `/v1/logs` are discarded unless the service sets the resource attribute `aipulse.logs=store`. See [log search](../monitoring-releases.md#search-logs) for the settings and privacy limits.

## Ollama: choose one capture route

For explicit client routing, leave Ollama at 11434 and point compatible clients to AIPULSE at 11435. OpenAI clients use `http://127.0.0.1:11435/v1`. This observes only routed calls. It does not rewrite every other client's configuration.

For Windows default-port capture, quit AIPULSE with Ctrl+Q and run the supplied `Enable-OllamaCapture.ps1` with the installed app path and `-RestartOllama`. Example in PowerShell:

```powershell
& '.\docs\telemetry\Enable-OllamaCapture.ps1' -App '.\AiPulse.exe' -RestartOllama
```

The setup is per user, requires installed Ollama, restarts its processes and unloads resident models. It preserves model files and the original startup shortcut/settings in the **local data folder**. It starts the relay at sign-in and gives only the managed backend a process-scoped `OLLAMA_HOST=127.0.0.1:11436`. Clients keep their ordinary 11434 address. The app checks that IPv4 and IPv6 loopback reach one relay and a ready private backend. A conflicting direct listener stays available and appears as partial coverage. Launch AIPULSE again to import captured metadata. Keep clients on port 11434 while using default-port capture.

To restore the original Ollama startup, quit AIPULSE and run the same command with `-Disable -RestartOllama`. Original startup configuration and retained usage are preserved. The relay owns its backend process: stopping/replacing the relay requires an idle workload and one backend restart. For upgrades, quit the dashboard, disable capture with the old setup, install the update and re-enable it. Do not copy over running relay binaries.

On Linux the relay mode is available, but the Windows setup script is not. Configure the existing Ollama service to bind private loopback 11436, then configure one unprivileged relay at 11434 with `LaunchBackend=false` and an absolute app `--usage-relay --data-dir ...` command under your service manager. Keep the private `usage-relay.json` in the same root used by the desktop/host-agent. Generate a 32-byte random read key, retain 11434/11436 separation and restart the backend only when jobs are idle. Do not run a model server as root or expose its private port. An automatic Linux relay installer has not been validated.

## Claude Code terminal sessions

The Windows and shell launchers enable logs for **only the new Claude Code process**, using HTTP/JSON. They preserve existing persistent settings and keep prompt/tool content off. A running session must be relaunched through the profile to inherit it. Existing supported JSONL sessions continue importing without telemetry setup.

```powershell
& '.\docs\telemetry\Start-ClaudeWithTelemetry.ps1'
```

```sh
sh docs/telemetry/start-claude-with-telemetry.sh
```

The launchers replace the log exporter destination for that child process only. If your organization already requires another exporter, route through its Collector instead of the launcher. Do not overwrite managed settings, disable corporate policy, or copy credentials into these files.

## Claude Desktop: Code and Cowork are different

**Code tab:** configure native telemetry in the managed settings that actually reach that local/SSH/cloud environment. A prepared metadata-only `claude-code-managed-settings.example.json` is included; merge its `env` entries through your existing policy delivery method. It is an example, not an auto-installed policy. Desktop cloud sessions do not read a file placed on your PC. A VM's `127.0.0.1` means the VM, not your Windows desktop: use a reachable authenticated TLS Collector, or a Collector in the execution environment forwarding through the fleet agent. Confirm new request events arrive before calling the setup complete.

**Cowork:** official OTLP monitoring is a Team/Enterprise admin capability. Configure a reachable Collector in Cowork organization settings, use HTTP/JSON or HTTP/protobuf, keep content capture empty (`[]`) and start a new session. AIPULSE accepts official `cowork` / `api_request` usage metadata; it does not count user prompts or model text as token usage. For cloud sessions the endpoint must be reachable from Anthropic's environment. A loopback desktop address is unsuitable. The personal-plan cloud Cowork activity that has no exported/readable usage cannot be reconstructed from local process activity. Subscription percentages remain a separate concept.

For remote delivery, put a standard Collector with a valid TLS certificate and authentication in front of a local AIPULSE host-agent. Forward to that agent's loopback 4319, then use the existing authenticated fleet transport. Do not expose the embedded receiver directly, put authentication secrets in Git, weaken certificate validation or change account security settings. A hosted public Collector is optional infrastructure and is not silently deployed by AIPULSE.

## vLLM on a host

Use official **OpenTelemetry Collector Contrib 0.165.0** with `otelcol-vllm-local.yaml`. Set the actual vLLM target, keep the Collector beside the AIPULSE host-agent and run:

```sh
otelcol-contrib validate --config=otelcol-vllm-local.yaml
otelcol-contrib --config=otelcol-vllm-local.yaml
```

The first cumulative observation establishes a baseline. Wait for a scrape, make an inference request, then wait for the next scrape. **vLLM tokens today** in compact mode and **vLLM server tokens** in Token show the measured input and output deltas. The model, replica, engine and cache breakdown is under **Server / tool counters**. Older vLLM versions can expose fewer fields. Cached input and `input.*` rows are subsets of input.

## K3s / Kubernetes

Use the same metric profile with Kubernetes pod discovery (`otelcol-vllm-kubernetes.yaml`). Run **one** Collector for these targets; multiple collectors scraping the same series can introduce overlapping observation streams. Run a persistent AIPULSE host-agent beside it in the same pod/network namespace, allowing OTLP export to loopback without publishing a port. Supply the host-agent's normal enrolled `agent.json` privately, give its data/outbox a persistent volume and connect it to the existing HTTPS hub. Name this logical agent for the cluster's AI workloads; container hardware is not node hardware. Install native Host Agents separately for actual node resources.

Apply the read-only pod-discovery RBAC to the correct namespace/service account. The example defaults to `default`. Add this annotation to selected vLLM pod templates:

```yaml
metadata:
  annotations:
    aipulse.io/vllm: 'true'
spec:
  containers:
    - name: vllm
      ports:
        - name: metrics
          containerPort: 8000
```

Change the metric port to the deployed server's actual port. The collector carries the pod UID and container identity across the Prometheus-to-OTLP conversion. AIPULSE uses them with the model and engine labels to keep replica baselines independent. Keep Kubernetes credentials and fleet configuration outside the repository. RBAC grants pod get/list/watch only; it grants no secrets, exec, cluster writes or administrative access.

For Ollama workloads, run one capture relay per Ollama instance alongside its AIPULSE Host Agent. Route inference clients through the relay and keep the Ollama backend private. Select the reporting host on the central dashboard to see its usage.

## Agent starts

**Agents → Agent spawns today** shows distinct child starts since local midnight, grouped by source. The separate **Active agents** count uses recent session activity. Codex child-thread metadata and Claude Code sidechain transcripts are imported from supported local logs. Historical starts appear as the importer catches up.

For custom orchestrators on a host, K3s or Kubernetes, send an OTLP log with event name `aipulse.agent.started`, an event timestamp, resource attribute `service.name`, and log attribute `gen_ai.agent.id`. Use a stable unique ID for each created agent instance across retries. Set `k8s.cluster.name` for multi-cluster exports. The receiver stores a hashed identity, source and timestamp. Export events when the orchestrator creates an agent. A model request, pod start, or loaded model does not establish that an agent was spawned.

## Naming agents on model calls (local models)

Local agent frameworks call Ollama (or vLLM) directly, so nothing tells AI Pulse which agent made a request. Add two headers to each model request that goes through the relay (11434) or the gateway (11435):

- `X-Agent-Name`: the agent's name, for example `planner` (1–80 letters, digits, space or `_ . : / @ # + -`).
- `X-Agent-Run` (optional): one ID per agent run or task, so the timeline groups that run's calls.

With `httpx` (Phoenix-style clients): `httpx.Client(base_url=..., headers={"X-Agent-Name": "planner", "X-Agent-Run": run_id})`. The headers are forwarded to Ollama and ignored there. AI Pulse stores only the name, run ID, timings and token counts.

Then **Agents → Working now** lists agents with calls in progress, **Agent timeline** shows each run's model calls on a time axis, and the Overview **Active agents** count includes named agents active within 5 minutes.

Frameworks instrumented with OpenTelemetry can send traces instead: export OTLP over **HTTP** (`OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`, endpoint `http://127.0.0.1:4319`). AI Pulse reads OTel GenAI agent spans (`gen_ai.operation.name=invoke_agent`, `gen_ai.agent.name`) and OpenInference spans (`openinference.span.kind=AGENT|LLM`, `llm.token_count.*`, `llm.model_name`). The gRPC port 4317 is not served.

## Timing, context and VRAM

Every request through the relay or gateway records time to first token (TTFT), and for Ollama-native endpoints also load, prompt-processing and generation time. **Models** shows TTFT p50/p90, prompt and generation tok/s per model, a context-window gauge (last request versus the loaded context length), and VRAM residency events. An *Evicted* model was unloaded so another could load. Three evictions in 30 minutes raise a "models are swapping" alert. A model with part of its weights outside VRAM raises a CPU-offload alert.

## vLLM without a Collector

`VllmEndpoints` in `settings.json` (default `["http://127.0.0.1:8000"]`) lists vLLM servers read directly from `/metrics` and `/v1/models`: running and waiting requests, KV-cache usage, preemptions, TTFT, end-to-end latency and token throughput. Their token counters feed the same **vLLM tokens** ledger as the OTLP path. Use one path per server: do not also export the same server's counters through a Collector. Addresses that are not vLLM are re-checked once a minute. Alerts fire for KV cache ≥ 90%, preemptions, and 4 or more queued requests.

## Coverage health and repair

**Token** and **Alerts** show the status and last observation for each source. **Retry capture** runs `Enable-OllamaCapture.ps1 -Repair` to start the relay and re-register its watchdog. An occupied loopback route stays outside capture. After Ollama jobs finish, run `Enable-OllamaCapture.ps1 -Repair -RestartOllama` to migrate a listener and park any restored Ollama startup entry. Both enable and repair register a per-user **AIPULSE Usage Relay Watchdog** task that relaunches the relay every 5 minutes if it stopped. The relay retries missing addresses and restarts an exited managed backend with back-off. Backend request and error lines go to `relay/ollama-backend.log`. The **Ollama request log** source compares those logs and Ollama's own server logs with captured usage to show requests that bypassed capture.

## Lab sessions

**Agents → Lab session** records a window: press **Start recording** before a lab and **Stop and build report** after it. The Markdown report in `exports/` lists tokens per model and agent, TTFT and tokens/s, errors, VRAM/GPU/CPU peaks, model evictions, vLLM counters, and what the same local tokens would cost at the API rates in `lab-pricing.json`. Edit that file to add or change reference models, then use **Rebuild**.

The shipped files are validated configuration profiles, not an automatically installed cluster stack. Before deployment, choose the namespace, signed/trusted images, persistent volume, hub reachability, workload target labels and network policy. The user's future cluster has not yet been connected, so pod discovery and real vLLM counters still need validation there.

## Retention and interruptions

Received usage follows the normal 90-day default / 365-day optional retention. The local relay's metadata survives a dashboard restart. An external Collector's example queue is memory-backed; for unattended recovery across Collector/pod restarts, enable its `file_storage` extension with a persistent volume and appropriate disk limits. No system can recover unobserved calls from a server that never exported historical counts.

See [the accounting design and source review](../TOKEN-COLLECTION.md) for normalization, coverage, deduplication and tested limits. See [Claude Code monitoring](https://code.claude.com/docs/en/monitoring-usage), [Desktop policy scope](https://code.claude.com/docs/en/desktop#managed-settings), and [Cowork monitoring](https://claude.com/docs/cowork/monitoring) for provider-side setup.
