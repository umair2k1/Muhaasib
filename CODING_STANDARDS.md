# Coding Standards & Engineering Principles

This document defines the engineering rules for the backend (ASP.NET Core + PostgreSQL) and Android client (Kotlin + Jetpack Compose + Room). Every rule exists to protect financial accuracy, prevent stock corruption, and keep the codebase simple to change.

---

## 1. Core Engineering Philosophy

### Pragmatic YAGNI (Build Only What `requirements.md` Requires)
- **No speculative abstractions.** Do not add generic repository wrappers over EF Core (`IAppDbContext` is already the Unit of Work and Repository), event buses, microservices, Redis, GraphQL, or multi-tenant SaaS scaffolding.
- **No pass-through boilerplate.** Do not create an interface for a class that has a single implementation unless it crosses an I/O boundary needed for testing (clock, object storage, payment verification provider, printer transport).
- **No empty Android `UseCase` classes.** Only introduce a domain `UseCase` when coordinating multiple repositories or non-trivial client logic; simple reads/writes go directly from `ViewModel` to `Repository`.
- **Delete dead code.** Never leave commented-out code, legacy `Repairs` remnants, or unused feature flags in the repo.

### OOP & SOLID Where It Matters
- **Rich domain entities over anemic setters:** Financial and stock entities (`Sale`, `StockBalance`, `StockTransfer`, `CustomerSavingsAccount`, `WasooliCollection`) must keep `private set` on state properties and expose explicit domain methods (`Dispatch()`, `Receive()`, `RecordPayment()`, `Reverse()`) that enforce invariants.
- **Single Responsibility via Vertical Slices (CQRS):** One folder per use case (`Command`/`Query` + `Validator` + `Handler`). Keep handlers focused on orchestrating one transaction. Never build multi-thousand-line `SalesService` or `InventoryManager` god-classes.
- **Open/Closed via Pipeline Behaviors:** Cross-cutting concerns (validation, live DB permission checks, token/device revocation, idempotency) live in MediatR pipeline behaviors—never copy-pasted across handlers.
- **Dependency Inversion at Boundaries:** `Domain` has zero framework or package dependencies. `Application` depends only on `Domain` and slim infrastructure abstractions. `Infrastructure` and `Api` depend inward.

---

## 2. Non-Negotiable Financial, Stock & Sync Rules

1. **Money precision:** Always use `decimal` in C# (`numeric(18,2)` in PostgreSQL) and `Money` value objects in `Domain`. On Android, use `BigDecimal` or integer paise (`Long`). **Never use `float` or `double`** for money, tax, discounts, or unit costs.
2. **Append-only financial records:** Completed sales, purchases, payments, returns, transfers, and ledger entries are **immutable**. Never `UPDATE` or `DELETE` posted financial rows. Corrections must create linked reversal, credit note, debit note, or adjustment transactions.
3. **Explicit accounting separation:** Never mix or auto-net:
   - Sales revenue vs. cash received
   - Customer *udhaar* (receivable) vs. customer savings scheme (liability)
   - Shop cash vs. *wasooli* worker cash-in-hand
   - Employee advances/loans (receivable) vs. salary expense
   - Confirmed bank/UPI receipts vs. `PENDING_VERIFICATION` offline UPI/card clearing balances
4. **Non-negative inventory:** Recorded available stock must never drop below `0` (enforced in both domain code and a PostgreSQL `CHECK (available_qty >= 0)` constraint). Zero-stock sales keep `available_qty = 0` and atomically create a linked `PendingStockDiscrepancy`.
5. **Weighted-average costing:** Maintain a single **business-wide pooled weighted-average cost** per SKU/variant, updated on purchase receipts (with optional landed-cost adjustments). Stock transfers carry source cost and never trigger cost recalculation or profit/loss.
6. **Atomic multi-record writes:** Every business operation that touches more than one table (e.g., sale + payment + stock movement + ledger + audit) must commit inside one explicit database transaction.
7. **Idempotent writes:** Every write command must accept a client-generated `OperationId` (`Idempotency-Key`) and enforce uniqueness in PostgreSQL so retries never duplicate bills, payments, or stock movements.
8. **Time handling:** Store all instants in UTC (`DateTimeOffset` / `timestamptz`) and business/accounting dates as `DateOnly` (shop local IST day). Direct calls to `DateTime.Now`, `DateTime.UtcNow`, `DateTime.Today`, `DateTimeOffset.Now`, or `DateTimeOffset.UtcNow` are banned (`backend/src/BannedTimeSymbols.txt` & `backend/src/Muhaasib.Domain/BannedSymbols.txt`); inject `TimeProvider` or `IBusinessClock`.

---

## 3. Backend Standards (ASP.NET Core + EF Core + PostgreSQL)

### 3.1 Project & Folder Structure
- **`Muhaasib.Domain`**: Pure C# entities, value objects (`Money`), enums, domain exceptions, and invariant logic. Zero NuGet dependencies beyond standard analyzers.
- **`Muhaasib.Application`**: Vertical slices grouped by business domain (`Catalog`, `Inventory`, `Sales`, `Customers`, `Savings`, `Suppliers`, `Wasooli`, `FinanceOps`, `Sync`, `Reporting`, `Identity`, `Devices`, `Locations`).
- **`Muhaasib.Infrastructure`**: EF Core `MuhaasibDbContext`, entity configurations (`IEntityTypeConfiguration<T>`), migrations, PostgreSQL queries, Hangfire jobs, object storage, QuestPDF renderers, and encryption/backup services.
- **`Muhaasib.Api`**: Thin controllers, middleware, OpenAPI setup, and serialization. Controllers must **only** bind input, dispatch via MediatR, and map the response—zero business logic or `DbContext` calls in controllers.

### 3.2 C#, EF Core & PostgreSQL RLS Conventions
- Enable `<Nullable>enable</Nullable>` and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` across all backend projects.
- Use `record` types for Commands, Queries, DTOs, and Value Objects.
- Use `FluentValidation` for input shape validation (`Validator.cs`); enforce business invariants inside `Domain` and `Handler.cs`.
- Use `.AsNoTracking()` on all read-only queries and project directly to DTOs (`Select(...)`) instead of loading full entity graphs into memory.
- Always pass `CancellationToken` through controllers, handlers, and EF Core calls.
- Prevent lost updates on mutable records (products, customer profiles, stock rows, credit limits) using PostgreSQL `xmin` concurrency tokens (`IsRowVersion()`) or `SELECT ... FOR UPDATE` inside short transactions.
- Never edit an already-applied EF Core migration. Always generate a new migration and keep `Up()`/`Down()` clean and reversible where feasible.
- **Row-Level Security (RLS) scoping:** All application database access must occur inside transactions where `RlsSessionInterceptor` sets `app.tenant_id`. The runtime role `storeos_app` has `FORCE ROW LEVEL SECURITY`; queries outside an RLS transaction evaluate `app.tenant_id` as `NULL` and return 0 rows.
- **Branch-nullable composite keys:** Tables with nullable branch assignments (such as `user_role_assignments` where `branch_id IS NULL` denotes business-wide access) use generated zero-sentinel columns in PostgreSQL (`branch_id_key`).
  - *Querying:* Avoid materializing entities with nullable composite keys via `.ToListAsync()`. Use scalar projection or a SQL `LEFT JOIN` on `branches`.
  - *Inserting:* When inserting business-wide assignments with `branch_id = null`, use `_db.ExecuteRawSqlAsync(...)` to bypass EF Core composite-key null tracking constraints.
- **Nullable branch RLS policy expression:** Never use `branch_id IS NULL` or `current_setting(...) IS NULL` in RLS policies (`RlsCoverageTests` strictly forbids `IS NULL` bypasses). Use the sentinel UUID pattern instead:
  `COALESCE(branch_id, '00000000-0000-0000-0000-000000000000'::uuid) = '00000000-0000-0000-0000-000000000000'::uuid`
- **Entity-before-reservation invariant:** When creating transactional aggregates with child items that allocate stock or serials/IMEIs (e.g., `CheckoutHandler` with `Sale` and `SaleItem`), construct child line entities client-side FIRST so their real IDs (`Guid.NewGuid()`) exist before invoking stock/IMEI services. Never pass placeholder `Guid.Empty`.

### 3.3 MediatR Pipeline, Permissions & Session Cache
- **Open behavior constraints:** Always constrain open pipeline behaviors with `where TRequest : notnull` (not `where TRequest : IRequest<TResponse>`, which silently misses non-generic `MediatR.IRequest` commands under MS DI).
- **Pipeline registration order (`Program.cs`):** Keep behaviors registered in this verified sequence:
  1. `ValidationBehavior<,>` — FluentValidation input check (`400 Bad Request`).
  2. `SerializationRetryBehavior<,>` — retries PostgreSQL serialization failures (`40001` / `40P01`).
  3. `AuthorizationBehavior<,>` — claims-based `IRequiresPermission` check without DB access (`401`/`403`).
  4. `TransactionBehavior<,>` — opens DB transaction and sets PostgreSQL RLS session variables (`app.tenant_id`, `app.branch_ids`, `app.all_branches`).
  5. `TokenVersionBehavior<,>` — 30-second cached `token_version` revocation check under the active RLS transaction.
  6. `LiveDbPermissionBehavior<,>` — uncached live DB check for `IHighImpactOperation` commands under the active RLS transaction.
  7. `IdempotencyBehavior<,>` — verifies `IIdempotentRequest` inside the active transaction.
  8. Request Handler.
  *(Rule: Any behavior querying RLS-protected tables MUST be registered after `TransactionBehavior`.)*
- **Permission markers:** Use `IRequiresPermission` for routine claims-checked operations and `IHighImpactOperation` for destructive/sensitive operations (`sales:void`, `sales:refund`, `inventory:adjustments`, `settings:manage`, `branches:manage`) requiring an uncached live DB check; avoid duplicating markers unnecessarily.
- **Token version cache eviction:** Whenever user auth state changes (`user.BumpTokenVersion()` or `user.Deactivate()`), immediately evict `_cache.Remove($"token_version:{userId}")` alongside persisting the DB update so revocations take effect without waiting for the 30-second TTL.

### 3.4 API, Middleware, Security & Observability
- **API-first contract:** Maintain a versioned OpenAPI spec (`/api/v1/...`, `frontend/src/app/core/api/openapi.json`) exported via `backend/src/Muhaasib.Api/generate-client.sh` whenever contracts change. Angular TypeScript client regeneration (`generated-client.ts`) and `frontend/` UI work are deferred to **post-pilot** (`--with-frontend`).
- **Branch context enforcement:** `BranchContextMiddleware` enforces an explicit branch context (`X-Branch-Id` header or user's default branch in `user_branches`) for authenticated HTTP mutations (`POST`, `PUT`, `PATCH`, `DELETE`), excluding `/api/auth/*`.
- **Live authorization:** Enforce permissions and device validity on the backend on every request via `LiveDbPermissionBehavior` and `TokenVersionBehavior`. Never rely on UI hiding or stale JWT claims for security.
- **Anti-enumeration responses:** Credential failures (wrong password, unknown email, inactive user) must return identical generic `401` responses with code `"invalid_credentials"` and title `"Invalid email or password."`.
- **Unified error format:** All errors go through `ExceptionHandlingMiddleware` and `ErrorCatalog`, returning RFC 7807 `ProblemDetails` with a stable `errorCode` and `correlationId`.
- **Structured JSON logging:** Include `correlationId`, `operationId`, `userId`, `deviceId`, `module`, and `action`. **Never log** passwords, JWTs, refresh tokens, encryption keys, or full payment credentials.
- **Fault isolation:** A logging or diagnostic failure must never abort or roll back a valid business transaction.

### 3.5 Document & PDF Generation (QuestPDF)
- **DTO purity:** PDF renderers (`InvoicePdfRenderer`, `SupplierReturnPdfRenderer`, `ReportPdfRenderer`) accept only flat, print-ready DTOs—never `DbContext`, domain entities, or storage services. Keep templates deterministic for unit testing.
- **Branding fallback (`ShopBrandingHelper`):** Resolve branding from `"shop_profile"` settings JSON and gracefully fall back to `Branch` / `Tenant` master data so missing or malformed JSON never fails printing.
- **Post-commit generation:** Generate PDFs strictly read-only after business transactions commit; printing failures must never roll back completed sales or inventory operations.

---

## 4. Android Standards (Kotlin + Jetpack Compose + Room + WorkManager)

### Architecture & UI
- **Single-Activity Jetpack Compose** with Material 3. Keep composables stateless: pass `UiState` down and lambda events up (Unidirectional Data Flow).
- **ViewModels** expose a single immutable `StateFlow<ScreenUiState>` and one-shot `Channel`/`SharedFlow` for navigation or snackbar effects.
- **Fast shop-floor UX:** Billing, barcode scanning, and *wasooli* screens must minimize taps and never block the main thread. Run all Room, network, and Bluetooth/Wi-Fi printer I/O on `Dispatchers.IO`.
- **Localization:** Zero hardcoded user-facing strings in Composables. Use string resources supporting English, Hindi, Hinglish, and Urdu. Keep canonical business codes/enums language-neutral.

### Offline Queue & Sync Discipline
- **Cloud-first, queue-backed:** When online, submit directly to the API. When offline, save the local record and its `OutboxOperationEntity` inside a **single Room `@Transaction`** so neither can be lost on crash or reboot.
- **Explicit sync states:** Track every queued operation with `DRAFT`, `PENDING_SYNC`, `SYNCING`, `SYNCED`, `NEEDS_ATTENTION`, and `FAILED`. Never silently drop a failed or conflicted operation.
- **Honest UI state:** Display the persistent connection/sync indicator (`Online`, `Offline`, `Syncing`, `Pending Sync`, `Needs Attention`, `All Synced`) globally. Show last-synced timestamps on cached stock/balances.
- **Separate sync from payment verification:** Never present a `SYNCED` offline UPI/card entry as `VERIFIED` until the server confirms merchant-side or owner reconciliation.
- **Local printing:** Bluetooth/Wi-Fi receipt and invoice printing must operate completely offline without touching the API.

---

## 5. Testing Standards (High Signal, Zero Theater)

- **Test invariants, not boilerplate.** Do not write tests for auto-properties, trivial getters, or framework wiring.
- **No EF Core InMemory provider.** Always run backend integration tests against real PostgreSQL (e.g., Testcontainers) so `CHECK` constraints, transactions, `jsonb`, and concurrency conflicts behave identically to production.
- **Mandatory test coverage for every PR touching money, stock, or sync:**
  1. Unit tests for domain math (weighted-average cost + landed cost, GST rounding, price floor & discount thresholds, savings 5% non-stackable rule, *wasooli* cash-in-hand math).
  2. Integration tests for atomic rollback on partial failure, zero-stock discrepancy creation, transfer dispatch/partial receipt, idempotent duplicate `OperationId` replay, same-customer/same-SKU offline conflict flagging (`NEEDS_ATTENTION`), and revoked device rejection.
  3. Android Room + Outbox tests verifying atomic queue insertion, dependency-ordered sync, and retry behavior without duplicate operations.

---

## 6. Git & Code Review Hygiene

- **Active client scope (`requirements.md` §1, §25):** Android is the active client (the base app and Android UI parity are implemented). Angular `frontend/` remains deferred to **post-pilot**; do **not** implement Angular UI features, edit `frontend/` source/tests, run Vitest/Playwright, or regenerate `generated-client.ts` unless explicitly requested by the user (export `openapi.json` only when API contracts change).
- **Small, vertical PRs/commits:** One feature slice or refactor per commit (e.g., `feat(savings): add deposit and redemption ledger endpoints`).
- **Definition of Done before claiming completion:**
  - Backend: `dotnet build Muhaasib.sln` (zero code warnings) and `dotnet test Muhaasib.sln` pass (plus `openapi.json` spec drift clean).
  - Android: `./gradlew testDebugUnitTest` and lint/compile checks pass.
  - No invariant from `requirements.md` Section 23 is violated.
