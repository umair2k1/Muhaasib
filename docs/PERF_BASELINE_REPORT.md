# Muhaasib Performance Baseline Report (#34)

- **Date (UTC):** 2026-12-25 16:02:07Z
- **Git Revision (API & Harness):** `2f2ff91 (dirty)`
- **Environment:** Local ephemeral postgres:16-alpine (storeos_app, RLS enforced) + Muhaasib.Api Kestrel (8 CPU cores)
- **Scale:** 5 shops (+ 1 central godown), 10 devices, 5,000 SKUs, 200 customers, 10 suppliers
- **Seed Duration:** 10,251 ms | **API Startup:** 10,794 ms
- **Overall Result:** **PASS**

## Budget Notes

- `requirements.md` §22.1 defines target scale and responsiveness expectations without fixed millisecond thresholds.
- `checkout p95 <= 1000 ms` is sourced from `docs/StoreOS-Cloud-Implementation-Plan.md` (business alert threshold).
- All other P95 thresholds below are proposed engineering budgets documented for §22.1 validation and pre-go-live regression checks.

## Scenario A & Watch-List Hot Paths

| Operation | Count | 2xx | 4xx | 429 | 5xx | Min (ms) | P50 (ms) | P95 (ms) | P99 (ms) | Max (ms) | Budget P95 | Status |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: |
| `steady.pos_checkout` | 500 | 500 | 0 | 0 | 0 | 63 | 163 | 292 | 1882 | 1938 | <= 1000 ms | PASS |
| `steady.pos_search` | 90 | 90 | 0 | 0 | 0 | 40 | 68 | 118 | 159 | 159 | <= 300 ms | PASS |
| `steady.products_list` | 90 | 90 | 0 | 0 | 0 | 43 | 82 | 193 | 201 | 201 | <= 300 ms | PASS |
| `steady.barcode_lookup` | 80 | 80 | 0 | 0 | 0 | 21 | 39 | 82 | 127 | 127 | <= 250 ms | PASS |
| `steady.inventory_query` | 80 | 80 | 0 | 0 | 0 | 56 | 90 | 140 | 180 | 180 | <= 300 ms | PASS |
| `steady.sales_list` | 80 | 80 | 0 | 0 | 0 | 27 | 51 | 100 | 111 | 111 | <= 400 ms | PASS |
| `steady.sync_policy_eval` | 80 | 80 | 0 | 0 | 0 | 14 | 27 | 86 | 140 | 140 | <= 300 ms | PASS |
| `watchlist.purchase_wac` | 20 | 20 | 0 | 0 | 0 | 36 | 69 | 146 | 916 | 916 | <= 1000 ms | PASS |
| `watchlist.day_end_closing` | 10 | 10 | 0 | 0 | 0 | 275 | 332 | 808 | 808 | 808 | <= 1500 ms | PASS |
| `watchlist.dashboard_report` | 10 | 10 | 0 | 0 | 0 | 68 | 79 | 253 | 253 | 253 | <= 1000 ms | PASS |
| `drain.sync_policy_eval` | 550 | 550 | 0 | 0 | 0 | 6 | 20 | 35 | 48 | 58 | <= 300 ms | PASS |
| `drain.pos_checkout` | 550 | 550 | 0 | 0 | 0 | 17 | 135 | 217 | 320 | 418 | <= 1000 ms | PASS |

## Scenario B — Offline Backlog Drain (10 Devices Reconnecting)

- **Result:** **PASS**
- **Total Queued Bills Attempted:** 550 (530 unique + 20 intentional idempotent retries)
- **Contention Bills (same SKU across sibling devices):** 10
- **Zero-Stock Discrepancy Bills:** 30 sent, 30 returned `HasStockDiscrepancies=true`
- **Accepted (2xx):** 550 | **Idempotent Replays:** 20
- **Final Bill Errors:** 4xx=0, 429=0, 5xx/Transport=0
- **Attempt-Level Transient Failures (incl. recovered retries):** 429=0, 5xx=0, transport=0
- **Retries:** total=0, max on single bill=0
- **Wall-Clock Completed Drain Time:** 9,218 ms (budget <= 60,000 ms) — **59.67 bills/sec** (includes intentional duplicate retries)
- **Realtime SSE Fan-Out:** 10/10 streams opened, 10 connected events, 6360 workload refresh events received, 0 stream errors

## Findings & Follow-Up Tickets

All hot-path latency budgets and offline-drain reliability checks passed at §22.1 target scale.

## Reproduce

```bash
DOCKER_HOST="unix:///run/user/$(id -u)/podman/podman.sock" TESTCONTAINERS_RYUK_DISABLED=true \
  dotnet run --project tools/loadtest/Muhaasib.LoadTest -c Release -- \
  --report-md docs/PERF_BASELINE_REPORT.md
```
