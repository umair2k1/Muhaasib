# GitHub Issue Proof & Conflict Templates

## 1. Acceptance Criteria Mapping (Append Before `prove-and-pr`)
When updating `#N`'s issue body or posting implementation notes via `--notes`, include an explicit AC-to-evidence mapping:

```markdown
### Acceptance Criteria Evidence
- [x] AC 1 — Implemented in `<file>` (`<Symbol>`); verified by `<TestClass.TestMethod>`.
- [x] AC 2 — Verified via `<IntegrationTest>` against PostgreSQL (`RlsCoverageTests` green).
```

## 2. Verification Proof Comment Format
`tools/muhaasib_dev.py verify <N>` automatically generates and persists `.muhaasib/proofs/issue-<N>.md` bound to the exact `HEAD` commit SHA, and `prove-and-pr <N>` posts it to `#N` and the PR body:

- Verified branch & commit SHA
- UTC timestamp
- Pass/fail table of all executed checks (`Guardrails`, `Migration Immutability`, `Layering`, `Release Build`, `Domain Tests`, `Integration Tests (PostgreSQL + RLS)`, `Concurrency Tests`, `Tooling Tests`, `OpenAPI Spec Drift Check`, `Android Gradle` as applicable; `Frontend Build`, `Vitest`, `Playwright E2E`, and `OpenAPI TypeScript Client Drift Check` only when `--with-frontend` is passed for post-pilot web work)
- Exact observed test counts (never estimated or skipped)

## 3. Conflict / Logic-Gap Escalation Format (`muhaasib_dev.py block`)
```markdown
## Blocked — Conflict / Logic Gap Detected
- **Spec Reference:** `requirements.md` §...
- **Conflicting Code / Issue:** `<file>` / `#<id>`
- **Question for Owner:** <concise decision needed>
- **Recommended Option:** <recommended path and impact>
```
