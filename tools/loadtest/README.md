# Muhaasib Target-Scale Load Harness (`#34`)

Reproducible performance and offline-backlog-drain benchmark validating `requirements.md` §22.1 target scale:

- **2–5 shops** (default: 5 shops + 1 central godown)
- **~10 concurrent devices** (default: 10 approved devices, 2 per shop)
- **~5,000 SKUs/variants** (with barcodes, branch stock balances, and pooled WAC cost pools)
- **300–500 bills/day** (default: 500 steady-state mixed bills + 550 offline-drain queued bills)

## Run Self-Contained (Ephemeral PostgreSQL + Real `Muhaasib.Api` Kestrel Process)

On rootless Podman (Linux):

```bash
DOCKER_HOST="unix:///run/user/$(id -u)/podman/podman.sock" TESTCONTAINERS_RYUK_DISABLED=true \
  dotnet run --project tools/loadtest/Muhaasib.LoadTest -c Release -- \
  --report-md docs/PERF_BASELINE_REPORT.md \
  --report-json artifacts/loadtest/report.json
```

On Docker, omit `DOCKER_HOST` and `TESTCONTAINERS_RYUK_DISABLED`:

```bash
dotnet run --project tools/loadtest/Muhaasib.LoadTest -c Release -- \
  --report-md docs/PERF_BASELINE_REPORT.md
```

## Run Against an Existing API Deployment (Pre-Go-Live Gate)

Use a disposable/blank staging database (single-business mode allows only one active business per database). Non-loopback targets **must** use `https://`:

```bash
dotnet run --project tools/loadtest/Muhaasib.LoadTest -c Release -- \
  --base-url https://staging.example.com \
  --owner-cs "<owner-connection-string>" \
  --jwt-signing-key "<matching-signing-key>" \
  --report-md docs/PERF_STAGING_REPORT.md
```

## Options

| Flag | Default | Description |
| --- | --- | --- |
| `--shops` | `5` | Number of shop branches (plus 1 central godown; valid range 2–10) |
| `--devices` | `10` | Number of concurrent users/approved devices |
| `--skus` | `5000` | Number of seeded products/variants/barcodes |
| `--customers` | `200` | Number of shared customers |
| `--suppliers` | `10` | Number of suppliers |
| `--steady-bills` | `500` | Scenario A bills across concurrent devices |
| `--offline-bills` | `550` | Scenario B queued bills drained concurrently on reconnect |
| `--purchases` | `20` | Watch-list pooled WAC purchase probes (`#4`) |
| `--reports` | `10` | Watch-list report probes (`day-end-closing`, `dashboard`) |
| `--skip-api-build` | `false` | Reuse an existing `Muhaasib.Api` Release build instead of rebuilding from the current checkout |
| `--report-md` | *(none)* | Output path for Markdown report |
| `--report-json` | *(none)* | Output path for JSON report (credentials are excluded from report output) |

## Exit Code

- `0`: All P95 latency budgets and offline-drain reliability checks passed.
- `1`: One or more latency budgets or reliability checks failed (inspect findings and file dedicated perf issues referencing `#34`).
