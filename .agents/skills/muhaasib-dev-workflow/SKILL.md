---
name: muhaasib-dev-workflow
description: >-
  Use this skill when fixing bugs, making enhancements, or building new
  features requested by the user in the Muhaasib repository. Enforces
  conflict/ambiguity escalation, backend/Android engineering invariants,
  local environment setup, OpenAPI export, and targeted verification checks.
---

# Muhaasib Direct Feature & Bugfix Workflow

The base Muhaasib app is implemented. Follow this workflow for user-requested fixes, tweaks, and new features instead of autonomous GitHub issue-graph orchestration.

## 1. Understand Request & Check for Conflicts

1. Read the user's request carefully and inspect the relevant existing files, `requirements.md`, and `CODING_STANDARDS.md`.
2. Stop and ask the user before writing code if you hit ANY of the following:
   - Contradiction between the user's request, `requirements.md`, `AGENTS.md`, `CODING_STANDARDS.md`, or existing code.
   - Ambiguous accounting, GST/tax rounding, credit/savings/*wasooli* treatment, or offline sync conflict rule (never guess business rules).
   - Changes touching `O-01` (`FY_CONSECUTIVE` invoice format) or `O-02` (draft flat GSTR-1 CSV export) in `docs/prompts/_shared/DECISIONS.md` (still interim owner defaults pending formal CA sign-off before production/GST filing).
   - Destructive schema/data changes or unrequested scope in `frontend/` (Angular web client remains deferred to post-pilot unless explicitly asked).

## 2. Plan & Implement Cleanly

1. For schema changes, new modules, or refactors touching >3 files, inspect existing vertical slices first and share a concise plan.
2. Check every relevant item in [the Best-Practices Checklist](./references/best-practices-checklist.md).
3. Implement minimal, focused vertical-slice changes (`Domain` -> `Application` -> `Infrastructure` -> `Api` -> OpenAPI export -> `android/` as needed).
4. Add or update targeted tests:
   - Backend unit tests (`Muhaasib.Domain.Tests`) for domain logic and calculations.
   - Real PostgreSQL integration/concurrency tests (`Muhaasib.IntegrationTests`, `Muhaasib.ConcurrencyTests`) for DB, RLS, migration, money, stock, or sync behavior — never EF Core InMemory.
   - Android unit tests (`./gradlew testDebugUnitTest`) for ViewModel/repository/Room/outbox/UI-logic changes.
   - Update `requirements.md` when an agreed product rule changes.
5. **Local inner-loop environment:**
   - Prepend .NET SDK & tools: `export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"`
   - EF Core migrations require explicit context: `--context Muhaasib.Infrastructure.Persistence.MuhaasibDbContext`
   - Filtered PostgreSQL integration tests on rootless Podman require: `DOCKER_HOST="unix:///run/user/$(id -u)/podman/podman.sock" TESTCONTAINERS_RYUK_DISABLED=true dotnet test ...`
   - Android SDK (if `android/local.properties` is unset): `ANDROID_HOME=/home/neo/Android/Sdk`
   - Recursive code searches should exclude build/dependency folders: `grep -rn --exclude-dir=bin --exclude-dir=obj --exclude-dir=node_modules --exclude-dir=build ...`
   - *(Post-pilot / explicit web request only)* Direct Vitest runs on Node >= 25 require: `NODE_OPTIONS="--no-experimental-webstorage" npm test --prefix frontend -- --watch=false`
   - When API contracts or DTOs change, run `./backend/src/Muhaasib.Api/generate-client.sh` to update `frontend/src/app/core/api/openapi.json` (pass `--with-frontend` only when explicitly doing post-pilot Angular work).

## 3. Diff Self-Review

Inspect `git diff` against [the Best-Practices Checklist](./references/best-practices-checklist.md):
- Zero duplicated logic, shallow nesting, early returns, explicit error codes in `ErrorCatalog`.
- No `float`/`double` for money, no `DateTime.Now`/`UtcNow`, no mutating/deleting posted ledger rows, no negative stock, no secrets in logs, no edits to existing applied EF migrations.
- Run the fast forbidden-pattern guardrail check when changing production code:
  ```bash
  python3 -c 'import tools.muhaasib_dev as m; r = m.scan_forbidden_patterns(); assert r.passed, r.output_excerpt'
  ```

## 4. Verify & Hand Off

1. Run the checks matching your changes and report exact command results:
   - Backend build & unit tests: `dotnet build Muhaasib.sln` and `dotnet test backend/tests/Muhaasib.Domain.Tests`
   - Backend DB/money/stock/sync changes: relevant `Muhaasib.IntegrationTests` / `Muhaasib.ConcurrencyTests` (plus `tools/pz-migrate.Tests` / `tools/seed.Tests` if schema/backup/seed changed)
   - API contract changes: `./backend/src/Muhaasib.Api/generate-client.sh` (and `git diff --exit-code frontend/src/app/core/api/openapi.json` after committing/checking)
   - Backend controller additions/removals: `python3 tools/check_android_parity.py`
   - Android changes: `cd android && ./gradlew testDebugUnitTest lint`
   - Full solution when broad changes warrant it: `dotnet test Muhaasib.sln`
2. Do **not** create GitHub issues, run `tools/muhaasib_dev.py` issue commands, or open PRs unless the user asks.
3. If the user asks to open/merge a PR:
   - Ensure CI checks pass.
   - Wait for the `CodeRabbit` review check to complete (do not merge while pending, even if CI is green) and address actionable findings until resolved or explicitly dismissed with justification.
   - Evaluate `Architecture Findings` strictly against PR scope and real code defects; skip hypothetical binary-rollback / deployment-skew speculation with a concise explanation.
4. Include concise manual verification steps when relevant (`python3 tools/run_local.py`, noting `--migrate`/`--force-seed` if schema or seed data changed, or Android debug install instructions).
