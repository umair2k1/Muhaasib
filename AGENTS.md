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
- `frontend/` — Angular web client (**deferred to post-pilot** per `requirements.md` §1, §25; do not edit, build, test, or review unless explicitly requested by the user).
- `android/` — Kotlin + Jetpack Compose + Room + WorkManager cloud-first client (**sole active client**; base app, UI parity, M3 Expressive UI, on-device OCR module, and in-app auto-updater are implemented) with durable transactional outbox and offline Bluetooth/Wi-Fi printing.

## 3. Hard Guardrails (Never Violate)
- **No `Repairs` or public SaaS code:** This is a private single-business system. Do not reintroduce repair-shop modules or multi-tenant SaaS signup/subscription flows.
- **No `frontend/` work unless explicitly requested:** Per `requirements.md` §1 and §25, Android is the active client and the Angular `frontend/` web client is deferred to **post-pilot**. Do **not** implement Angular UI features, edit `frontend/`, run Vitest/Playwright, or regenerate `frontend/src/app/core/api/generated-client.ts` unless explicitly asked by the user (only export the backend `openapi.json` snapshot when API contracts change).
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
6. **Always verify before finishing:** Run targeted build and tests for the layers you changed (and full solution/integration tests for backend DB, money, stock, or sync changes) and report exact command results. Do not claim a task is complete if compilation or tests fail.

## 5. Verification Commands
- Backend build: `dotnet build Muhaasib.sln`
- Backend tests: `dotnet test Muhaasib.sln` (fast unit tests: `dotnet test backend/tests/Muhaasib.Domain.Tests`)
- Local Postgres integration tests on rootless Podman: `DOCKER_HOST="unix:///run/user/$(id -u)/podman/podman.sock" TESTCONTAINERS_RYUK_DISABLED=true dotnet test backend/tests/Muhaasib.IntegrationTests` (same env vars for `Muhaasib.ConcurrencyTests`)
- Android unit tests & lint: `cd android && ./gradlew testDebugUnitTest lint` (add `ANDROID_HOME=/home/neo/Android/Sdk` if `android/local.properties` is not set)
- Android API parity check (when adding/changing backend controllers): `python3 tools/check_android_parity.py`
- OpenAPI spec export (when API contracts change): `backend/src/Muhaasib.Api/generate-client.sh` (exports `frontend/src/app/core/api/openapi.json`; pass `--with-frontend` only when explicitly doing post-pilot web work to regenerate `generated-client.ts`)
- Frontend build & tests *(post-pilot / explicit user request only)*: `npm run build --prefix frontend -- --configuration production` and `npm test --prefix frontend -- --watch=false`

## 6. Direct Feature & Bugfix Workflow
- The base app is implemented and all initial backlog GitHub issues are closed. Development is now **user-directed**: work directly on the bugs, adjustments, and new features the user asks for in chat.
- Follow `.agents/skills/muhaasib-dev-workflow/SKILL.md` for inner-loop commands and engineering checks.
- **No automatic GitHub issue orchestration:** Do **not** pull tasks from `tools/issue_graph.json`, run `tools/muhaasib_dev.py status/next/start/block/prove-and-pr`, create GitHub issues, or update trackers `#1`/`#95` unless the user explicitly asks for them. (`tools/muhaasib_dev.py` and `tools/issue_graph.json` remain in the repo as legacy tooling; `tools/test_muhaasib_dev.py` still runs in CI.)
- **Conflict & ambiguity gate:** Before editing code, if a user request conflicts with `requirements.md`, `CODING_STANDARDS.md`, or existing code—or involves ambiguous accounting, GST/tax, savings, *wasooli*, or offline sync behavior—**stop and ask the user** before making assumptions. Note that `O-01` (`FY_CONSECUTIVE` invoice format) and `O-02` (draft flat GSTR-1 CSV export) in `docs/prompts/_shared/DECISIONS.md` are interim owner defaults still awaiting formal CA sign-off before production use/GST filing.
- **Branching & PRs:** Make minimal, focused edits on the current working branch unless the user asks for a dedicated branch or PR. When opening a PR:
  - Verify relevant CI checks are green.
  - **CodeRabbit PR review gate:** Wait for CodeRabbit AI to finish its review (do not merge while the `CodeRabbit` check is still pending, even if GitHub Actions CI is green) and address actionable findings until resolved or explicitly dismissed with justification.
- **Verification & handoff:** Run the relevant verification commands above (plus `python3 -c 'import tools.muhaasib_dev as m; r = m.scan_forbidden_patterns(); assert r.passed, r.output_excerpt'` when checking guardrails), report exact command results, and include brief manual testing steps when helpful (e.g., `python3 tools/run_local.py` or Android debug install).
