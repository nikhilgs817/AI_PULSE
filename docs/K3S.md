# K3s and Kubernetes monitoring

AI Pulse can read an existing cluster's Prometheus installation from the **Cluster** page. Prometheus continues to collect while the desktop is offline. The chart reads Prometheus history, so set Prometheus or its compatible backend to keep at least 90 days when you need the full range. Local AI Pulse retention applies to local and fleet data.

## Connect a cluster

1. Use your cluster's existing Prometheus and exporters. AI Pulse does not need a Kubernetes credential file or permissions to change the cluster.
2. Use a private HTTPS query endpoint or forward the Prometheus Service to localhost. For a kube-prometheus-stack installation, the service name will depend on the Helm release. Verify it with `kubectl -n monitoring get services`, then use `kubectl -n monitoring port-forward svc/<prometheus-service> 9090:9090` while developing locally.
3. In **Settings → Cluster Prometheus URL**, enter `http://127.0.0.1:9090` for a local forward. Save, then open **Cluster**. AI Pulse uses the instant and range query APIs. It shows the time of the last query and clears unavailable readings. URLs cannot contain credentials or access tokens. [Prometheus query API](https://prometheus.io/docs/prometheus/latest/querying/api/)

## Measurements

| Source | Cluster page |
| --- | --- |
| node-exporter | Node CPU in cores, memory used, total CPU historical chart |
| kube-state-metrics | Node readiness, CPU and memory capacity, pod readiness, container restart counts |
| kubelet/cAdvisor | Container CPU rate and memory working set by namespace, pod, and container |
| NVIDIA DCGM Exporter | GPU utilization, core temperature, and used VRAM where emitted |
| AMD Device Metrics Exporter | Graphics activity, edge temperature, and used VRAM where emitted |

Configure Prometheus to scrape each target once or query a backend that deduplicates replicas. The node-exporter `instance` label identifies the scrape target. Kubernetes readiness and capacity use the `node` label. When an exporter omits a measurement, the corresponding section can be empty. The desktop returns up to 250 series per section. [Kubernetes node metrics](https://kubernetes.io/docs/reference/instrumentation/node-metrics/) · [Kube-state-metrics pod metrics](https://github.com/kubernetes/kube-state-metrics/blob/main/docs/metrics/workload/pod-metrics.md) · [NVIDIA exporter metrics](https://docs.nvidia.com/datacenter/dcgm/latest/reference/dcgm-exporter-metrics.html) · [AMD exporter metrics](https://instinct.docs.amd.com/projects/device-metrics-exporter/en/main/configuration/metricslist.html)

## Models, tokens, and agent starts

- Add each reachable Ollama service under **Remote Ollama endpoints** for installed and resident model discovery. For prompt and output counts, pass inference through an instrumented gateway or export metrics from the runtime.
- Use the [vLLM Collector profiles](telemetry/README.md) to attribute token counters to model-serving replicas. The direct vLLM reader is useful with a per-server address. Use one token ingestion path per replica so sums remain accurate.
- Configure your orchestrator to export [Agent lifecycle events](telemetry/README.md) for exact observed starts. Kubernetes pod restarts measure container activity.
- Install a [Host Agent](FLEET-ARCHITECTURE.md) when you also want an independent host-level hardware timeline with offline buffering.

This integration assumes a reachable query endpoint and working exporters. Validate readings against Prometheus and the inference runtime after connecting your cluster.
