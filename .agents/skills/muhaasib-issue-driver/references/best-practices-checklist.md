# Muhaasib Engineering & Best-Practices Checklist

Verify every item below before running `python3 tools/muhaasib_dev.py verify <N>`:

## 1. Architecture & Layering (`CODING_STANDARDS.md`)
- `Muhaasib.Domain`: pure C#, `private set` + invariant-enforcing domain methods, `Money` / `decimal` only (`numeric(18,2)`), zero EF/ASP.NET dependencies.
- `Muhaasib.Application`: CQRS vertical slices (`Command`/`Query` + `Validator` + `Handler`), zero references to `Muhaasib.Infrastructure` or `Muhaasib.Api`.
- Reuse existing MediatR pipeline behaviors in order: `ValidationBehavior` -> `SerializationRetryBehavior` -> `AuthorizationBehavior` -> `TransactionBehavior` -> `TokenVersionBehavior` -> `LiveDbPermissionBehavior` -> `IdempotencyBehavior`.
- Enforce live DB Owner status (`IRequiresOwner` / `UserAccessLoader.IsLiveOwnerAsync`) rather than JWT claims on all Owner-only mutations; keep legacy branch-scoped rows non-escalating.
- Thin controllers only: bind input, dispatch MediatR, map response. Declare explicit `[ProducesResponseType(..., StatusCodes.Status201Created)]` on `Created`/`CreatedAtAction` endpoints so NSwag generates typed non-null 201 responses. Zero `DbContext` calls or business rules in controllers.

## 2. Financial, Stock & Sync Invariants (`requirements.md` §23)
- **Immutability:** Never `UPDATE` or `DELETE` posted financial/ledger rows; corrections use linked reversals, credit/debit notes, or adjustment rows.
- **Account separation:** Never net or conflate sales revenue vs. cash received, *udhaar* vs. savings liability, shop cash vs. *wasooli* worker cash, employee advances vs. salary expense, or confirmed bank/UPI vs. `PENDING_VERIFICATION`.
- **Non-negative stock:** `available_qty >= 0` enforced in domain + PostgreSQL `CHECK` constraint. Out-of-stock sales clamp at `0` and create a linked `PendingStockDiscrepancy`.
- **Pooled WAC:** Business-wide pooled weighted-average cost updated on purchase receipt (incl. landed costs); transfers carry source cost without P&L or WAC recalculation.
- **Idempotency & Concurrency:** Offline/financial write commands implement `IIdempotentRequest` (`Idempotency-Key` / `OperationId`). Commands reading authoritative capability flags alongside stock/ledger writes implement `ISerializableRequest`; loop-based stock inserts must check `_db.ChangeTracker.Entries<T>()` before querying PostgreSQL to avoid unique-index collisions before `SaveChangesAsync`. Mutable entities use `xmin` (`IsRowVersion()`) or `SELECT ... FOR UPDATE`.
- **Time:** Inject `TimeProvider` or `IBusinessClock` — never call `DateTime.Now` / `DateTime.UtcNow`.

## 3. PostgreSQL RLS, Migrations & OpenAPI
- Never edit or delete an already-applied EF Core migration; create a new migration and ensure `RlsCoverageTests` passes (`FORCE ROW LEVEL SECURITY` + `NULLIF(current_setting('app.tenant_id', true), '')::uuid`, no `IS NULL` bypasses).
- Never compare nullable columns inside EF composite keys directly (`entity.NullableKey == null`); `LEFT JOIN` the target entity and check `(Guid?)target.Id == null`.
- For JSON payloads stored in PostgreSQL `jsonb`, validate decoded keys/strings recursively for NUL (`\0`) while preserving literal `"\\u0000"`, and catch `InvalidOperationException` alongside `JsonException` for lone UTF-16 surrogates.
- In SQL migration string truncation matching FluentValidation `MaximumLength(N)`, budget UTF-16 code units (`4`-byte UTF-8 chars count as 2 units), not PostgreSQL character count.
- Append-only ledger tables revoke `UPDATE, DELETE, TRUNCATE` from `storeos_app` via `deploy/db/post-migrate.sql` (and a new migration when adding new append-only tables).
- Whenever adding/altering tenant tables or FKs, update `deploy/db/post-migrate.sql` (`delete_tenant_data_for_restore`), migration `Up`/`Down`, and backup `Export`/`Import` handlers in lockstep (preserving FK delete order), pre-validate all backup `TenantId`s and intra-tenant FKs before deletion, and test full roundtrip restore after live transactions.
- Export OpenAPI spec (`backend/src/Muhaasib.Api/generate-client.sh`) whenever API contracts or DTOs change; TypeScript client regeneration (`generated-client.ts`) and Angular UI changes are deferred to post-pilot (`--with-frontend`).

## 4. Code Craftsmanship & Testing
- Extract shared helpers rather than duplicating logic; keep methods single-purpose with shallow nesting and early returns.
- Document new public types/methods concisely; comment *why*, not *what*.
- Zero `TODO`, `FIXME`, `NotImplementedException`, or mock fallbacks.
- Test invariants with real PostgreSQL (Testcontainers / local Postgres) — never EF Core InMemory.
- No secrets, tokens, keys, passwords, or full payment details in logs or code.
