# For coding agents

AI Pulse watches computers that run AI: hardware, local models, agents, tokens and plan limits. C# on .NET 10 with SQLite. The page is plain HTML, CSS and JavaScript in `src/AiPulse/Web`, without a build step.

## Run and test

```bash
dotnet run --project src/AiPulse -- --demo          # invented data, in a folder of its own
dotnet test tests/AiPulse.Tests                     # unit tests; add --filter "~Server" for one part
dotnet run --project src/AiPulse -- --self-test --data-dir build/self-test
python3 -m unittest discover tests                  # release scripts
helm lint deploy/chart
node scripts/new-look-pictures.cjs 11462            # retakes the pictures; see docs/DEVELOPMENT.md
```

## Where things are

See [ARCHITECTURE.md](docs/ARCHITECTURE.md). `deploy/chart/charts/app-base` is shared with other apps: copy it in unchanged, don't edit it here.

## Rules

- Never commit a real history, session file, name, address, path or key. Tests, pictures and examples use made-up ones.
- On a computer the page listens on `127.0.0.1` only. On a server everything except `/healthz` and `/readyz` is behind sign-in, and nobody gets in until all settings are there.
- Never keep a prompt or a reply. Unknown is not zero: a missing reading shows a dash.
- Keys go to the credential store of the system, or come from the server's environment. Never into a file or a log.
- Anything that runs by itself is a job in `WebActions.cs`, with a switch, a time, Run now and a history. A job that removes files stays off until the person has reviewed it.
- It must work with no AI. Never call a paid AI without the person choosing it.
- A change of the look or of how something works is shown to the owner as a working preview first. Follow [DESIGN.md](DESIGN.md).
- Change the docs in the same pull request as the code. The [documentation rules](docs/DEVELOPMENT.md#documentation-rules) say which file, and a test checks the links and the version.
