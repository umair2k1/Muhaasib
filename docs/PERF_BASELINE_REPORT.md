# Muhaasib Performance Baseline Report (#34)

- **Date (UTC):** 2026-12-23 23:25:50Z
- **Git Revision (API & Harness):** `ad33729`
- **Environment:** Local ephemeral postgres:16-alpine (storeos_app, RLS enforced) + Muhaasib.Api Kestrel (8 CPU cores)
- **Scale:** 5 shops (+ 1 central godown), 10 devices, 5,000 SKUs, 200 customers, 10 suppliers
- **Seed Duration:** 7,990 ms | **API Startup:** 56,543 ms
- **Overall Result:** **FAIL (see findings)**

## Budget Notes

- `requirements.md` §22.1 defines target scale and responsiveness expectations without fixed millisecond thresholds.
- `checkout p95 <= 1000 ms` is sourced from `docs/StoreOS-Cloud-Implementation-Plan.md` (business alert threshold).
- All other P95 thresholds below are proposed engineering budgets documented for §22.1 validation and pre-go-live regression checks.

## Scenario A & Watch-List Hot Paths

| Operation | Count | 2xx | 4xx | 429 | 5xx | Min (ms) | P50 (ms) | P95 (ms) | P99 (ms) | Max (ms) | Budget P95 | Status |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: |
| `steady.pos_checkout` | 500 | 331 | 169 | 0 | 0 | 30 | 312 | 688 | 2274 | 2414 | <= 1000 ms | FAIL |
| `steady.pos_search` | 90 | 90 | 0 | 0 | 0 | 16 | 49 | 155 | 170 | 170 | <= 300 ms | PASS |
| `steady.products_list` | 90 | 90 | 0 | 0 | 0 | 23 | 60 | 93 | 134 | 134 | <= 300 ms | PASS |
| `steady.barcode_lookup` | 80 | 80 | 0 | 0 | 0 | 9 | 27 | 49 | 58 | 58 | <= 250 ms | PASS |
| `steady.inventory_query` | 80 | 80 | 0 | 0 | 0 | 30 | 67 | 96 | 106 | 106 | <= 300 ms | PASS |
| `steady.sales_list` | 80 | 80 | 0 | 0 | 0 | 11 | 35 | 58 | 68 | 68 | <= 400 ms | PASS |
| `steady.sync_policy_eval` | 80 | 80 | 0 | 0 | 0 | 5 | 21 | 36 | 150 | 150 | <= 300 ms | PASS |
| `watchlist.purchase_wac` | 20 | 20 | 0 | 0 | 0 | 27 | 36 | 52 | 481 | 481 | <= 1000 ms | PASS |
| `watchlist.day_end_closing` | 10 | 10 | 0 | 0 | 0 | 58 | 89 | 371 | 371 | 371 | <= 1500 ms | PASS |
| `watchlist.dashboard_report` | 10 | 10 | 0 | 0 | 0 | 30 | 33 | 139 | 139 | 139 | <= 1000 ms | PASS |
| `drain.sync_policy_eval` | 550 | 550 | 0 | 0 | 0 | 4 | 13 | 23 | 29 | 47 | <= 300 ms | PASS |
| `drain.pos_checkout` | 550 | 440 | 110 | 0 | 0 | 10 | 185 | 458 | 510 | 693 | <= 1000 ms | FAIL |

### Sample Errors

- `steady.pos_checkout` (169x): `HTTP 409: {"type":"https://muhaasib.io/errors/serialization_conflict","title":"The system is busy processing a conflicting change. Please try again.",`
- `drain.pos_checkout` (110x): `HTTP 409: {"type":"https://muhaasib.io/errors/serialization_conflict","title":"The system is busy processing a conflicting change. Please try again.",`

## Scenario B — Offline Backlog Drain (10 Devices Reconnecting)

- **Result:** **FAIL**
- **Total Queued Bills Attempted:** 550 (530 unique + 20 intentional idempotent retries)
- **Contention Bills (same SKU across sibling devices):** 10
- **Zero-Stock Discrepancy Bills:** 30 sent, 23 returned `HasStockDiscrepancies=true`
- **Accepted (2xx):** 440 | **Idempotent Replays:** 14
- **Final Bill Errors:** 4xx=110, 429=0, 5xx/Transport=0
- **Attempt-Level Transient Failures (incl. recovered retries):** 429=0, 5xx=0, transport=0
- **Retries:** total=0, max on single bill=0
- **Wall-Clock Attempt Time (incomplete drain):** 13,200 ms (budget <= 60,000 ms) — **41.67 attempts/sec** (includes failed checkouts and intentional duplicate retries; completed drain time not measured)
- **Realtime SSE Fan-Out:** 10/10 streams opened, 10 connected events, 5112 workload refresh events received, 0 stream errors

## Findings & Follow-Up Tickets

- **Filed [#105](https://github.com/umair2k1/Muhaasib/issues/105) — POS checkout 409 `serialization_conflict` storm under concurrent multi-device load:**
  - `steady.pos_checkout` had **169 / 500 (33.8%)** HTTP 409 `serialization_conflict` responses (P99 2,274 ms, max 2,414 ms).
  - `drain.pos_checkout` (with `X-Offline-Sync: true`, `X-Sync-Mode: offline`, `X-Operation-Id`, `X-Retry-Count`) had **110 / 550 (20.0%)** HTTP 409 `serialization_conflict` responses.
  - Idempotent replay mismatch in Scenario B: expected 20, observed 14 (6 retries hit 409).
  - Zero-stock discrepancy mismatch in Scenario B: expected 30, observed 23 (7 bills hit 409).
  - PostgreSQL conflict routine counts from API logs:
    - `OnConflict_CheckForSerializationFailure`: **2,241**
    - `CheckForSerializableConflictOutNeeded`: **249**
    - `CheckForSerializableConflictIn`: **213**
    - `ExecUpdate`: **42**
  - Root cause: `InvoiceSequenceAllocator.AllocateNextAsync` (`backend/src/Muhaasib.Infrastructure/Sales/InvoiceSequenceAllocator.cs:21-40`) executes a branch-wide `MAX(regexp_replace(...))` scan of `sales` + `INSERT ... ON CONFLICT DO UPDATE` on `invoice_sequences` inside `CheckoutCommand`'s `IsolationLevel.Serializable` transaction (`CheckoutHandler.cs:537`), while `SerializationRetryBehavior` retries only 3 times (`SerializationRetryBehavior.cs:18`).
- **Passing watch-list items:** pooled WAC purchase ingestion (`#4`, P95 **52 ms** <= 1,000 ms), daily close aggregation (`#12`, P95 **371 ms** <= 1,500 ms), owner dashboard (P95 **139 ms** <= 1,000 ms), all catalog/inventory/sales/barcode reads (P95 **49–155 ms**), sync policy evaluation (P95 **23–36 ms**), and 10-device SSE fan-out (**10/10** opened, **10** `connected`, **5,112** workload `refresh` events, **0** errors).
- **Pre-go-live gate:** Re-run the harness after `#105` lands and attach the green report before production rollout.

## Reproduce

```bash
DOCKER_HOST="unix:///run/user/$(id -u)/podman/podman.sock" TESTCONTAINERS_RYUK_DISABLED=true \
  dotnet run --project tools/loadtest/Muhaasib.LoadTest -c Release -- \
  --report-md docs/PERF_BASELINE_REPORT.md
```
