---
name: muhaasib-issue-driver
description: >-
  Use this skill when implementing GitHub issues, resolving backlog tasks,
  verifying changes, or closing issues in the Muhaasib repository. Enforces
  issue-graph ordering, mandatory conflict/logic-gap user escalation, best
  software engineering practices, and commit-bound verification proof on GitHub
  issues before PR merge and closure.
---

# Muhaasib Autonomous Issue-Driven Workflow

Follow this 7-stage loop strictly for every GitHub issue (`#2`–`#42`). Never skip verification, never invent accounting/tax rules, and never close an issue without SHA-bound proof posted to GitHub.

## Stage 1 — Inspect Queue & Sync Branch

1. Check queue status and next unblocked issue:
   ```bash
   python3 tools/muhaasib_dev.py status
   python3 tools/muhaasib_dev.py next
   ```
2. Read the live GitHub issue (`gh issue view <N>`), referenced sections in `requirements.md`, and `CODING_STANDARDS.md`.
3. Create and check out the issue branch (only when dependencies are closed and no `needs-human` / `later-phase` blocker exists):
   ```bash
   python3 tools/muhaasib_dev.py start <N>
   ```

## Stage 2 — Mandatory Conflict & Logic-Gap Gate (Before Coding)

Check for ANY of the following before writing production code:
- Contradiction between issue `#N`, `requirements.md`, `AGENTS.md`, `CODING_STANDARDS.md`, or existing code. *(Note: per `requirements.md` §1 & §25, `frontend/` Angular work is deferred to **post-pilot**, and Android parity Waves 0–D `#82`–`#94` are **Phase 7**; if an active issue body mentions Angular/web UI, treat web UI as post-pilot and implement backend + Android scope only unless the user explicitly asks otherwise.)*
- Ambiguous accounting, GST/tax rounding, credit/savings/wasooli treatment, or offline sync conflict rule (never guess business rules).
- Open human decisions (`O-01`, `O-02` in `docs/prompts/_shared/DECISIONS.md`) or unrecorded breaking schema/API trade-offs.
- Missing prerequisite discovered in the codebase that is not yet captured in GitHub issues.

If ANY gap or conflict is found:
1. **Stop coding immediately.**
2. Ask the user directly (`ask_question` when options are discrete, or a concise direct question in chat) explaining the exact spec/code conflict and recommended options.
3. If deferred or waiting on async input, pause the issue on GitHub:
   ```bash
   python3 tools/muhaasib_dev.py block <N> "<exact conflict or logic gap>"
   ```
4. Once resolved by the user, run `python3 tools/muhaasib_dev.py unblock <N> --note "<decision>"`, and **update the GitHub issue (`#N`, `#1`, or file a linked issue) and `requirements.md` if needed** before proceeding.

## Stage 3 — Design & Plan

1. Inspect existing vertical slices in the target domain before designing.
2. For schema changes, new modules, or refactors touching >3 files:
   - Check every item in [the Best-Practices Checklist](./references/best-practices-checklist.md).
   - Post a concise implementation plan comment on `#N` (`gh issue comment <N>`) noting affected layers, migrations, and test strategy.

## Stage 4 — Implement & Keep Issue Docs Current

1. Implement vertical slices cleanly (`Domain` -> `Application` -> `Infrastructure` -> `Api` -> OpenAPI spec export via `./backend/src/Muhaasib.Api/generate-client.sh` -> `android/` when applicable). **Do not** implement Angular UI features, edit `frontend/`, run Vitest/Playwright, or regenerate `generated-client.ts` on active issues (`frontend/` is deferred to **post-pilot**).
2. Add comprehensive unit tests (`Domain.Tests`) and real PostgreSQL integration/concurrency tests (`IntegrationTests`, `ConcurrencyTests`), plus Android tests where touched (skip `frontend/` Vitest/Playwright until post-pilot).
3. If implementation uncovers new sub-gaps, split scope, or changes acceptance criteria, update `#N` (and `#1` / file linked follow-up issues + update `tools/issue_graph.json`) right away.
4. **Local inner-loop environment (matching `muhaasib_dev.py`):**
   - Prepend .NET SDK & tools: `export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"`
   - EF Core migrations require explicit context: `--context Muhaasib.Infrastructure.Persistence.MuhaasibDbContext`
   - Filtered PostgreSQL integration tests on rootless Podman require: `DOCKER_HOST="unix:///run/user/$(id -u)/podman/podman.sock" TESTCONTAINERS_RYUK_DISABLED=true dotnet test ...`
   - *(Post-pilot / `--with-frontend` only)* Direct Vitest runs on Node >= 25 require: `NODE_OPTIONS="--no-experimental-webstorage" npm test --prefix frontend -- --watch=false`
   - Recursive code searches must exclude build/dependency folders: `grep -rn --exclude-dir=bin --exclude-dir=obj --exclude-dir=node_modules ...`
   - When API contracts change, run `./backend/src/Muhaasib.Api/generate-client.sh` and commit the updated `frontend/src/app/core/api/openapi.json` **before** running `verify <N>` (pass `--with-frontend` only for post-pilot web work to regenerate `generated-client.ts`).

## Stage 5 — Mandatory Diff Self-Review

- Inspect `git diff origin/main...HEAD` against [the Best-Practices Checklist](./references/best-practices-checklist.md):
  - Zero duplicated logic, shallow nesting, early returns, explicit error codes in `ErrorCatalog`.
  - No `float`/`double` for money, no `DateTime.Now`/`UtcNow`, no mutating/deleting posted ledger rows, no negative stock, no secrets in logs, no edits to existing applied EF migrations.
- Before running the full verification suite, run fast pre-flight checks (~60s total) so trivial failures never burn a full ~7.5m run:
  1. `python3 -c 'import tools.muhaasib_dev as m; r = m.scan_forbidden_patterns(); assert r.passed, r.output_excerpt'`
  2. Export OpenAPI spec (`./backend/src/Muhaasib.Api/generate-client.sh`) if any controller, endpoint, or DTO changed (do not regenerate `generated-client.ts` until post-pilot).
  3. Targeted domain/integration (or Android) specs covering the modified slice (skip `frontend/` Vitest/Playwright until post-pilot).
- Fix all self-review findings before running verification.

## Stage 6 — Verify & Publish Proof

1. Commit clean work on `feat/issue-<N>-<slug>`, then run:
   ```bash
   python3 tools/muhaasib_dev.py verify <N>
   ```
2. Do **not** alter code after `verify` passes (proof is strictly bound to `HEAD` SHA). If any gate fails, fix and re-run `verify <N>`.
3. **Wait for CodeRabbit AI before merging:** Never merge a PR while the `CodeRabbit` check is still pending, even if GitHub Actions CI is already green. Wait for CodeRabbit's review to complete and address its findings for **2–3 rounds** (handling the **entire class of edge cases** in one thorough pass: validate all sibling inputs/fallbacks together, cover omitted `null` vs empty `[]` vs malformed shapes, check both success and rollback/retry paths, test targeted specs first, and re-run `verify <N>` once per cohesive fix batch). Evaluate `Architecture Findings` strictly against PR scope and real code defects; skip hypothetical binary-rollback / deployment-skew speculation with a concise explanation instead of pushing speculative extra commits.
4. Check off verified acceptance-criteria boxes in `#N`'s body (`gh issue edit <N>`), following [the Proof Template](./references/proof-template.md) for per-AC file/test mapping.
5. Post proof, open PR, watch CI, merge, and update tracker `#1`:
   ```bash
   python3 tools/muhaasib_dev.py prove-and-pr <N> --merge
   ```
   - *(Omit `--merge` when pausing for manual PR review. In T3 Code: push with `prove-and-pr <N> --skip-ci-watch`, use PR watch wakeups instead of polling, paginate `pull_request_read` until `nextCursor` is exhausted and inspect latest bot replies even on resolved threads, merge via `pull_request_merge(expectedHeadSha=..., method="squash")`, then remove `in-progress`, run `update_tracker_checkbox(1, <N>)`, pull `main`, delete the feature branch, and call `unwatch_pull_request` before handback.)*

## Stage 7 — Loop & Manual Testing Handoff

1. Verify `gh issue view <N> --json state` is `CLOSED`, run `git fetch --prune` / ensure `main` is current, and run `python3 tools/muhaasib_dev.py status`.
2. Include a concise **Manual Verification** block for testing on `main` via `python3 tools/run_local.py` (noting `--migrate` / `--force-seed` when schema or demo seed data changed, local URLs/accounts, and changed user flows). Continue immediately to the next unblocked issue when working multiple issues; otherwise hand back after a single-issue run.
