# Muhaasib Engineering & Best-Practices Checklist

Verify every item below before running `python3 tools/muhaasib_dev.py verify <N>`:

## 1. Architecture & Layering (`CODING_STANDARDS.md`)
- `Muhaasib.Domain`: pure C#, `private set` + invariant-enforcing domain methods, `Money` / `decimal` only (`numeric(18,2)`), zero EF/ASP.NET dependencies.
- `Muhaasib.Application`: CQRS vertical slices (`Command`/`Query` + `Validator` + `Handler`), zero references to `Muhaasib.Infrastructure` or `Muhaasib.Api`.
- Reuse existing MediatR pipeline behaviors in order: `ValidationBehavior` -> `SerializationRetryBehavior` -> `AuthorizationBehavior` -> `TransactionBehavior` -> `TokenVersionBehavior` -> `LiveDbPermissionBehavior` -> `IdempotencyBehavior`.
- Thin controllers only: bind input, dispatch MediatR, map response. Zero `DbContext` calls or business rules in controllers.

## 2. Financial, Stock & Sync Invariants (`requirements.md` §23)
- **Immutability:** Never `UPDATE` or `DELETE` posted financial/ledger rows; corrections use linked reversals, credit/debit notes, or adjustment rows.
- **Account separation:** Never net or conflate sales revenue vs. cash received, *udhaar* vs. savings liability, shop cash vs. *wasooli* worker cash, employee advances vs. salary expense, or confirmed bank/UPI vs. `PENDING_VERIFICATION`.
- **Non-negative stock:** `available_qty >= 0` enforced in domain + PostgreSQL `CHECK` constraint. Out-of-stock sales clamp at `0` and create a linked `PendingStockDiscrepancy`.
- **Pooled WAC:** Business-wide pooled weighted-average cost updated on purchase receipt (incl. landed costs); transfers carry source cost without P&L or WAC recalculation.
- **Idempotency & Concurrency:** Offline/financial write commands implement `IIdempotentRequest` (`Idempotency-Key` / `OperationId`). Mutable entities use `xmin` (`IsRowVersion()`) or `SELECT ... FOR UPDATE`.
- **Time:** Inject `TimeProvider` or `IBusinessClock` — never call `DateTime.Now` / `DateTime.UtcNow`.

## 3. PostgreSQL RLS, Migrations & OpenAPI
- Never edit or delete an already-applied EF Core migration; create a new migration and ensure `RlsCoverageTests` passes (`FORCE ROW LEVEL SECURITY` + `NULLIF(current_setting('app.tenant_id', true), '')::uuid`, no `IS NULL` bypasses).
- Append-only ledger tables revoke `UPDATE, DELETE, TRUNCATE` from `storeos_app` via `deploy/db/post-migrate.sql` (and a new migration when adding new append-only tables).
- Regenerate OpenAPI & TypeScript client (`backend/src/Muhaasib.Api/generate-client.sh`) whenever API contracts or DTOs change.

## 4. Code Craftsmanship & Testing
- Extract shared helpers rather than duplicating logic; keep methods single-purpose with shallow nesting and early returns.
- Document new public types/methods concisely; comment *why*, not *what*.
- Zero `TODO`, `FIXME`, `NotImplementedException`, or mock fallbacks.
- Test invariants with real PostgreSQL (Testcontainers / local Postgres) — never EF Core InMemory.
- No secrets, tokens, keys, passwords, or full payment details in logs or code.
