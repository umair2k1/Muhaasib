# Agent Instructions

This repository is a private, single-business, multi-location retail & inventory management system (2–5 shops + central warehouse, up to 10 concurrent Android devices) forked from `StoreOS`.

## 1. Source of Truth (Read Before Editing)
Before designing or changing code, consult:
1. `requirements.md` — authoritative product, accounting, offline sync, and security specification.
2. `CODING_STANDARDS.md` — engineering rules, YAGNI/SOLID conventions, MediatR/EF Core/RLS invariants, and testing bar.
3. `backend/src/Muhaasib.Domain/BannedSymbols.txt`, `backend/src/BannedTimeSymbols.txt`, and `backend/Directory.Packages.props` — enforced compiler bans and centralized package versions.

If a requirement is ambiguous, check `requirements.md` first. Never invent accounting rules, tax behavior, or conflict-resolution shortcuts.

## 2. Architecture Map
- `backend/src/Muhaasib.Domain` — Pure C# domain models, value objects (`Money`), and invariants. Zero external/EF dependencies.
- `backend/src/Muhaasib.Application` — CQRS vertical slices (Commands, Queries, FluentValidation validators, MediatR handlers) and pipeline behaviors (`IdempotencyBehavior`, `LiveDbPermissionBehavior`, `AuthorizationBehavior`, `TokenVersionBehavior`, `ValidationBehavior`). Never references `Muhaasib.Infrastructure`.
- `backend/src/Muhaasib.Infrastructure` — EF Core `MuhaasibDbContext`, PostgreSQL configurations/migrations, Hangfire jobs, backups, PDF rendering, and object storage.
- `backend/src/Muhaasib.Api` — Thin ASP.NET Core controllers, `CorrelationIdMiddleware`, `ExceptionHandlingMiddleware`, `BranchContextMiddleware`, `ErrorCatalog`, and OpenAPI spec export (`generate-client.sh`).
- `frontend/` — Angular web client (**deferred to post-pilot** per `requirements.md` §1, §25; do not edit, build, test, or review until Android Phase 7 and pilot are complete).
- `android/` — Kotlin + Jetpack Compose + Room + WorkManager cloud-first client (**sole active client through Phase 7**, including Android UI Parity Waves 0–D `#82`–`#94`) with durable transactional outbox and offline Bluetooth/Wi-Fi printing.

## 3. Hard Guardrails (Never Violate)
- **No `Repairs` or public SaaS code:** This is a private single-business system. Do not reintroduce repair-shop modules or multi-tenant SaaS signup/subscription flows.
- **No `frontend/` work until post-pilot:** Per `requirements.md` §1 and §25, Android must be completed first (**Phase 7** includes Android UI Parity Waves 0–D `#82`–`#94`), and the Angular `frontend/` web client is deferred to **post-pilot**. Do **not** implement Angular UI features, edit `frontend/`, run Vitest/Playwright, or regenerate `frontend/src/app/core/api/generated-client.ts` on active issues/PRs (only export the backend `openapi.json` snapshot when API contracts change).
- **No direct DB access from clients:** Android and web clients communicate exclusively through the versioned REST API.
- **No `float` or `double` for money/cost/tax:** Always use `decimal` / `Money` (`numeric(18,2)` in PostgreSQL) and `BigDecimal`/paise on Android.
- **No mutating or deleting posted financial/ledger rows:** Corrections must be append-only linked reversals, credit/debit notes, or adjustments.
- **No negative recorded stock:** Keep `available_qty >= 0` (domain + DB `CHECK` constraint). Zero-stock sales create a `PendingStockDiscrepancy`.
- **No `DateTime.Now` / `DateTime.UtcNow`:** Always use injected `TimeProvider` or `IBusinessClock` (enforced by `BannedTimeSymbols.txt`).
- **No silently dropped offline operations:** Conflicts and permission failures move to `NEEDS_ATTENTION` or `FAILED` with an explicit reason; never auto-merge or overwrite financial transactions (especially same-shop, same-customer, same-SKU offline duplicates).
- **No conflating sync with payment verification:** Offline UPI/card records upload with `PENDING_VERIFICATION` until reconciled.
- **No EF Core InMemory tests:** Use real PostgreSQL integration tests.
- **No secrets in logs or code:** Never log tokens, passwords, keys, or full payment details.
- **No stubbing:** Never leave `TODO`, `FIXME`, `NotImplementedException`, or mock-data stubs in production code.
- **PostgreSQL RLS & roles:** Preserve the two-role split (`storeos_owner` for migrations/tools, `storeos_app` with `NOSUPERUSER NOBYPASSRLS`) and the mandatory RLS tenant guard `NULLIF(current_setting('app.tenant_id', true), '')::uuid`.

## 4. Working Rules for Agents
1. **Plan before large edits:** For schema changes, new modules, or refactors touching >3 files, inspect existing vertical slices first and present a concise plan.
2. **Follow existing patterns:** Reuse existing MediatR pipeline behaviors, `ErrorCatalog`, `IIdempotentRequest`, and `IRequiresPermission` instead of inventing parallel mechanisms.
3. **Keep changes minimal and YAGNI:** Do not add speculative abstractions, extra layers, or unrelated formatting churn outside the task scope.
4. **Central package management:** Add backend packages only via `backend/Directory.Packages.props`; do not put version numbers in `.csproj` files.
5. **Migration discipline:** Never modify an existing applied EF Core migration. Create a new migration and verify it applies cleanly.
6. **Always verify before finishing:** Run build and tests after every change and report exact command results. Do not claim a task is complete if compilation or tests fail.

## 5. Verification Commands
- Backend build: `dotnet build Muhaasib.sln`
- Backend tests: `dotnet test Muhaasib.sln` (fast unit tests: `dotnet test backend/tests/Muhaasib.Domain.Tests`)
- Frontend build & tests *(post-pilot / `--with-frontend` only — do not run during Phases 1–7)*: `npm run build --prefix frontend -- --configuration production` and `npm test --prefix frontend -- --watch=false`
- Android unit tests (once initialized): `./gradlew testDebugUnitTest`
- OpenAPI spec export (when API contracts change): `backend/src/Muhaasib.Api/generate-client.sh` (exports `frontend/src/app/core/api/openapi.json`; pass `--with-frontend` only for post-pilot web work to regenerate `generated-client.ts`)

## 6. Autonomous Issue-Driven Workflow
- All feature and bugfix work is tracked via GitHub issues (master tracker `#1`, Android UI parity tracker `#95`) and ordered by `tools/issue_graph.json`.
- Follow `.agents/skills/muhaasib-issue-driver/SKILL.md` and use `tools/muhaasib_dev.py`:
  - `python3 tools/muhaasib_dev.py status` / `next` — inspect queue and pick next unblocked issue (`#7` and `#18` are merged on 2026-12-25 interim owner decisions pending formal CA sign-off on `O-01`/`O-02` before production/GST filing; `#35` is deferred `later-phase`).
  - `python3 tools/muhaasib_dev.py start <N>` — branch from up-to-date `main` (`feat/issue-<N>-<slug>`) and mark `#N` `in-progress`.
  - If any conflict, ambiguity, or logic gap appears between `#N`, `requirements.md`, and code, **stop and ask the user** (or pause via `python3 tools/muhaasib_dev.py block <N> "<reason>"`) and update issue documentation before coding.
  - `python3 tools/muhaasib_dev.py verify <N>` — run guardrails, migration immutability, Solution build, Domain/Integration/Concurrency/Tooling tests, and decoupled `openapi.json` spec drift check, saving commit-bound proof (Frontend build/Vitest/Playwright E2E/`generated-client.ts` are skipped by default — deferred to post-pilot; pass `--with-frontend` only for post-pilot web work).
  - `python3 tools/muhaasib_dev.py prove-and-pr <N> --merge` — post SHA-bound verification proof to `#N`, open PR (`Closes #<N>`), verify CI green, merge, and update tracker `#1`.
  - **CodeRabbit PR review gate:** Before merging any PR, **wait for CodeRabbit AI to finish its review** (do not merge while the `CodeRabbit` check is still pending, even if GitHub Actions CI is green) and address its review findings for at least **2–3 rounds** until resolved or explicitly dismissed with justification.
