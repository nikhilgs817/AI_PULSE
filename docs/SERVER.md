# Run AI Pulse on a server

The hub and the page in one container, for a home server or a Kubernetes cluster. Your computers send their readings to it, and you open the page from anywhere after signing in. To watch one computer, you don't need this: [install AI Pulse](INSTALL.md) there.

```mermaid
flowchart LR
  Y([You, in a browser]) -->|HTTPS| S["Sign-in<br/>Google or a gateway"]
  S --> L{On the list?}
  L -->|yes| W["The page<br/>port 11450"]
  L -->|no| X[Refused]
  C["Your computers<br/>Host Agent"] -->|"HTTPS 11440,<br/>private network only"| H["The hub"]
  H --> D[("One data volume:<br/>history and copies")]
  D --> W
  W -.->|only if you chose one| AI["AI with your key"]
  classDef who fill:#e3e9f5,stroke:#56637a,color:#1f2a3d
  classDef door fill:#fce8cf,stroke:#b8701a,color:#1f2a3d
  classDef app fill:#e3d9ff,stroke:#6a50c4,color:#1f2a3d
  classDef data fill:#d8f2e5,stroke:#1c8a5c,color:#1f2a3d
  class Y,C who
  class S,L,X door
  class W,H,AI app
  class D data
```

## What you need

- A server with 1 GB of free memory and 10 GB of disk. `amd64` and `arm64` both work.
- An address with HTTPS for the page, such as `https://pulse.example.com`.
- An address your computers can reach in your private network, for port 11440.

## Sign-in

Nobody gets in until all of this is set. Until then the page names the setting that is missing.

1. Choose the address. The page answers to that host name only.
2. Choose how people sign in:
   - **Google** (or another OpenID Connect provider): make an OAuth client of the type "Web application" with the redirect address `https://pulse.example.com/signin/callback`. Keep its client ID and secret.
   - **A gateway** that signs people in for you, such as Cloudflare Access: note its certificates address, the application's audience tag and its issuer. The gateway's signature is checked on every request.
3. List the email addresses that may come in. An empty list lets nobody in. Everyone on the list sees all computers.

A sign-in lasts 24 hours. The list is checked on every request, so taking an address off it and restarting shuts that person out. To sign out, open `/signin/out`.

## Settings

All of them come from the environment. Put secrets in `server.env` (Compose) or a Kubernetes Secret, never in the repository.

| Name | For |
|---|---|
| `AIPULSE_PUBLIC_URL` | The address people open |
| `AIPULSE_ALLOWED_EMAILS` | Who may sign in, with commas between |
| `AIPULSE_OIDC_CLIENT_ID`, `AIPULSE_OIDC_CLIENT_SECRET` | Google or OpenID Connect sign-in |
| `AIPULSE_OIDC_ISSUER` | A provider other than Google |
| `AIPULSE_GATEWAY_JWKS_URL`, `_AUDIENCE`, `_ISSUER` | A gateway, instead of the three above |
| `AIPULSE_GATEWAY_HEADER` | The header the gateway signs, if it isn't Cloudflare's |
| `AIPULSE_SESSION_KEY` | 32 random characters or more. Without it everyone signs in again after a restart |
| `AIPULSE_SESSION_HOURS` | How long a sign-in lasts (24) |
| `AIPULSE_HUB_ADDRESS` | The name or private address your computers use, with a port when it isn't 11440 |
| `AIPULSE_HUB_NETWORK` | `Private LAN` (the default) or `VPN` |
| `AIPULSE_ALERT_WEBHOOK` | Where alerts are sent |
| `ANTHROPIC_API_KEY`, `OPENAI_API_KEY`, `GEMINI_API_KEY` | Your own AI key. Choose the AI in **Settings** |
| `TZ` | The time zone of the daily jobs, such as `Europe/London` |

To make a session key: `openssl rand -hex 32`.

## With Docker Compose

1. Get `compose.yaml` and `server.env.example` from the repository.
2. Copy `server.env.example` to `server.env`, fill it in, and make it readable by you only (`chmod 600 server.env`). Set `AIPULSE_HUB_BIND` to the server's private address, so that your computers can reach port 11440 there.
3. Start it:

   ```bash
   docker compose --env-file server.env up -d
   ```

4. `docker compose ps` shows `healthy` within a minute.

The page is published on the server itself, at `127.0.0.1:11450`. Put your HTTPS proxy in front of it, or set `AIPULSE_DOMAIN` to a domain that points at the server and add `--profile https` to get one with a certificate.

**Update:** change the version in `compose.yaml`, or set `AIPULSE_IMAGE`, and run the same command. **Go back:** the same, with the version before. Your data stays in the `data` volume.

## With Kubernetes

1. Make the Secret from a file of `NAME=value` lines, then delete the file or keep it somewhere safe:

   ```bash
   kubectl create secret generic ai-pulse --from-env-file=ai-pulse.env
   ```

   It takes `AIPULSE_OIDC_CLIENT_ID`, `AIPULSE_OIDC_CLIENT_SECRET`, `AIPULSE_SESSION_KEY`, and `AIPULSE_ALERT_WEBHOOK` and AI keys if you use them.
2. Write your `values.yaml`:

   ```yaml
   ingress:
     enabled: true
     className: nginx                  # your ingress class
     host: pulse.example.com
     tlsSecret: pulse-tls
   signIn:
     allowedEmails: [you@example.com]
   secrets: [ai-pulse]
   hubAddress: 192.0.2.10              # what your computers use; add :port when it isn't 11440
   private:
     type: LoadBalancer                # or NodePort, with its port in hubAddress
   env:
     TZ: Europe/London
   ```

3. Install the chart from the [release](https://github.com/nikhilgs817/AI_PULSE/releases):

   ```bash
   helm install ai-pulse ai-pulse-8.3.0.tgz -f values.yaml
   ```

| Later | Command |
|---|---|
| Update | `helm upgrade ai-pulse ai-pulse-<new version>.tgz -f values.yaml` |
| Go back | `helm rollback ai-pulse` |
| Remove | `helm uninstall ai-pulse`. The data volume stays; delete it yourself when you're sure |

Without `ingress.enabled` the page has no public address at all. Port 11440 is for your private network only: never give it a public load balancer. One copy runs, and the old one stops before the new one starts, so two never write to the same history. Every release is tried in a new cluster first: install, sign-in, a paired computer, restart, upgrade and roll back.

## Add your computers

1. Open the page and sign in. Press **Add a computer**.

   ![The page before the first computer](new-look/server-first.jpg)
2. Type its name, press **Make the file**, then **Download the file**. It works once, for 10 minutes.

   ![The pairing file is ready](new-look/server-pair.jpg)
3. On that computer, install AI Pulse. In **Settings**, press **Set up more computers** and choose the file. On Linux without a screen: `sudo ai-pulse --join-hub <file>`.

From then on the page looks as in [the guide](USER-GUIDE.md#the-pages). A computer that loses the server keeps its readings and sends them when it is back.

## See it in Command Center

[Command Center](https://github.com/nikhilgs817/command-center/blob/main/docs/SERVER.md) 2.4.0 or later on the same server can show this app, its jobs and their history. It comes in over the private network with a key. Whoever has that key can also run the jobs, so give it to nobody else.

1. Make a key: `openssl rand -hex 32`. Set it here as `CC_MCP_TOKEN`, and in Command Center as `COMMAND_CENTER_TOKEN_AI_PULSE`.
2. Open the port:
   - **Kubernetes:** set `commandCenter.enabled: true`. The address is `http://<release>-ai-pulse-control:8799/mcp`.
   - **Docker Compose:** set `CC_PRIVATE_PORT=8799` in `server.env`, and join Command Center's network as [its guide](https://github.com/nikhilgs817/command-center/blob/main/docs/SERVER.md#with-docker-compose) shows.

Without these settings the port is closed. Never give it a public address.

## Back up, and put a copy back

The hub copies the history of each computer every day and keeps 3 daily and 4 weekly copies, on the same volume. Back the volume up elsewhere as well, or you lose both with the disk.

To put back a computer's newest copy:

```bash
kubectl exec deploy/ai-pulse -- dotnet /opt/ai-pulse/AiPulse.dll --data-dir /data --restore-hub-next NAME
kubectl rollout restart deploy/ai-pulse
```

With Compose: `docker compose exec app dotnet /opt/ai-pulse/AiPulse.dll --data-dir /data --restore-hub-next NAME`, then `docker compose restart app`. Add `--from <file>` for an older copy, and `--any-host` when the computer was paired again since. The history it replaces stays beside it, and the computer sends again what came after the copy.

## What is different on a server

- **The server itself is not watched.** To see its own sensors, install a Host Agent on it.
- **Deleting files, Google Drive, pairing this machine elsewhere and closing AI Pulse** are not offered from the page. Putting a copy back is the command above.
- **Update** is a new image, as above.
- **Keys** come from the server's secret store, not from the page.
- **Plan limits** need a program that is signed in on a computer, so they stay on that computer's own page.
- **AI Bridge** works with AI Pulse on a computer.

## Something is wrong

| What you see | What to do |
|---|---|
| "Set AIPULSE_…" | That setting is missing. Set it and restart |
| A page that refuses the address | Open it under exactly the host name in `AIPULSE_PUBLIC_URL`. The proxy must pass the host name on |
| Google says "redirect_uri_mismatch" | The redirect address in the OAuth client must be your address with `/signin/callback` |
| You are signed in but refused | Your address isn't in `AIPULSE_ALLOWED_EMAILS` |
| "The computers can't find this server yet" | Set `AIPULSE_HUB_ADDRESS` and restart |
| A paired computer stays away | Can it reach port 11440 at that address? Test with `curl -k https://<address>:11440/` from there: any answer is good |
| Anything else | `docker compose logs app`, or `kubectl logs deploy/ai-pulse` |
