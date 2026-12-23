# Muhaasib Performance Baseline Report (#34)

- **Date (UTC):** 2026-12-23 22:54:00Z
- **Git Commit:** `f3e0000`
- **Environment:** Local ephemeral postgres:16-alpine (storeos_app, RLS enforced) + Muhaasib.Api Kestrel (8 CPU cores)
- **Scale:** 5 shops (+ 1 central godown), 10 devices, 5,000 SKUs, 200 customers, 10 suppliers
- **Seed Duration:** 7,441 ms | **API Startup:** 2,872 ms
- **Overall Result:** **FAIL (see findings)**

## Budget Notes

- `requirements.md` §22.1 defines target scale and responsiveness expectations without fixed millisecond thresholds.
- `checkout p95 <= 1000 ms` is sourced from `docs/StoreOS-Cloud-Implementation-Plan.md` (business alert threshold).
- All other P95 thresholds below are proposed engineering budgets documented for §22.1 validation and pre-go-live regression checks.

## Scenario A & Watch-List Hot Paths

| Operation | Count | 2xx | 4xx | 429 | 5xx | Min (ms) | P50 (ms) | P95 (ms) | P99 (ms) | Max (ms) | Budget P95 | Status |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: |
| `steady.pos_checkout` | 500 | 220 | 280 | 0 | 0 | 65 | 482 | 617 | 2109 | 2144 | <= 1000 ms | FAIL |
| `steady.pos_search` | 90 | 90 | 0 | 0 | 0 | 23 | 48 | 111 | 117 | 117 | <= 300 ms | PASS |
| `steady.products_list` | 90 | 90 | 0 | 0 | 0 | 25 | 53 | 78 | 104 | 104 | <= 300 ms | PASS |
| `steady.barcode_lookup` | 80 | 80 | 0 | 0 | 0 | 14 | 29 | 48 | 70 | 70 | <= 250 ms | PASS |
| `steady.inventory_query` | 80 | 80 | 0 | 0 | 0 | 47 | 66 | 86 | 95 | 95 | <= 300 ms | PASS |
| `steady.sales_list` | 80 | 80 | 0 | 0 | 0 | 22 | 33 | 52 | 61 | 61 | <= 400 ms | PASS |
| `steady.sync_policy_eval` | 80 | 80 | 0 | 0 | 0 | 8 | 20 | 34 | 147 | 147 | <= 300 ms | PASS |
| `watchlist.purchase_wac` | 20 | 20 | 0 | 0 | 0 | 25 | 35 | 51 | 478 | 478 | <= 1000 ms | PASS |
| `watchlist.day_end_closing` | 10 | 10 | 0 | 0 | 0 | 88 | 104 | 392 | 392 | 392 | <= 1500 ms | PASS |
| `watchlist.dashboard_report` | 10 | 10 | 0 | 0 | 0 | 31 | 33 | 138 | 138 | 138 | <= 1000 ms | PASS |
| `drain.sync_policy_eval` | 550 | 550 | 0 | 0 | 0 | 4 | 13 | 25 | 33 | 36 | <= 300 ms | PASS |
| `drain.pos_checkout` | 550 | 455 | 95 | 0 | 0 | 9 | 104 | 434 | 536 | 579 | <= 1000 ms | FAIL |

### Sample Errors

- `steady.pos_checkout` (280x): `HTTP 409: {"type":"https://muhaasib.io/errors/serialization_conflict","title":"The system is busy processing a conflicting change. Please try again.",`
- `drain.pos_checkout` (95x): `HTTP 409: {"type":"https://muhaasib.io/errors/serialization_conflict","title":"The system is busy processing a conflicting change. Please try again.",`

## Scenario B — Offline Backlog Drain (10 Devices Reconnecting)

- **Result:** **FAIL**
- **Total Queued Bills Attempted:** 550 (530 unique + 20 intentional idempotent retries)
- **Contention Bills (same SKU across sibling devices):** 10
- **Zero-Stock Discrepancy Bills:** 30 sent, 24 returned `HasStockDiscrepancies=true`
- **Accepted (2xx):** 455 | **Idempotent Replays:** 18
- **Errors:** 4xx=95, 429=0, 5xx/Deadlock=0
- **Retries:** total=0, max on single bill=0
- **Wall-Clock Drain Time:** 11,377 ms (budget <= 60,000 ms) — **48.34 bills/sec**
- **Realtime SSE Fan-Out:** 10 streams opened, 5254 refresh events received, 0 stream errors

## Findings & Follow-Up Tickets

- **Filed [#105](https://github.com/umair2k1/Muhaasib/issues/105) — POS checkout 409 `serialization_conflict` storm under concurrent multi-device load:**
  - `steady.pos_checkout` had **280 / 500 (56.0%)** HTTP 409 `serialization_conflict` responses (P99 2,109 ms, max 2,144 ms).
  - `drain.pos_checkout` had **95 / 550 (17.3%)** HTTP 409 `serialization_conflict` responses.
  - Idempotent replay mismatch in Scenario B: expected 20, observed 18 (2 retries hit 409).
  - Zero-stock discrepancy mismatch in Scenario B: expected 30, observed 24 (6 bills hit 409).
  - PostgreSQL conflict routine counts from API logs:
    - `OnConflict_CheckForSerializationFailure`: **3,243**
    - `CheckForSerializableConflictIn`: **204**
    - `CheckForSerializableConflictOutNeeded`: **192**
    - `ExecUpdate`: **30**
    - `ExecLockRows`: **6**
  - Root cause: `InvoiceSequenceAllocator.AllocateNextAsync` (`backend/src/Muhaasib.Infrastructure/Sales/InvoiceSequenceAllocator.cs:21-40`) executes a branch-wide `MAX(regexp_replace(...))` scan of `sales` + `INSERT ... ON CONFLICT DO UPDATE` on `invoice_sequences` inside `CheckoutCommand`'s `IsolationLevel.Serializable` transaction (`CheckoutHandler.cs:537`), while `SerializationRetryBehavior` retries only 3 times (`SerializationRetryBehavior.cs:18`).
- **Passing watch-list items:** pooled WAC purchase ingestion (`#4`, P95 **51 ms** <= 1,000 ms), daily close aggregation (`#12`, P95 **392 ms** <= 1,500 ms), owner dashboard (P95 **138 ms** <= 1,000 ms), all catalog/inventory/sales/barcode reads (P95 **48–111 ms**), sync policy evaluation (P95 **25–34 ms**), and 10-device SSE fan-out (**5,254** events, **0** errors).
- **Pre-go-live gate:** Re-run the harness after `#105` lands and attach the green report before production rollout.

## Reproduce

```bash
DOCKER_HOST="unix:///run/user/$(id -u)/podman/podman.sock" TESTCONTAINERS_RYUK_DISABLED=true \
  dotnet run --project tools/loadtest/Muhaasib.LoadTest -c Release -- \
  --report-md docs/PERF_BASELINE_REPORT.md
```
