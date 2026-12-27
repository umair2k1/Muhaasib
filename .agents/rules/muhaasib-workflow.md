---
description: Enforce user-directed development, conflict escalation, engineering invariants, and verification checks for Muhaasib.
---

# Muhaasib Development Rules

- **Source of Truth:** Consult `requirements.md`, `AGENTS.md`, `CODING_STANDARDS.md`, and the user's request before writing code.
- **User-Directed Workflow:** The base app is implemented. Work directly on the bugs, changes, and features requested by the user—do **not** pull tasks from `tools/issue_graph.json`, run `tools/muhaasib_dev.py` issue commands (`status`/`next`/`start`/`block`/`prove-and-pr`), create GitHub issues, or update trackers `#1`/`#95` unless explicitly asked.
- **No Unchecked Assumptions:** If a user request conflicts with `requirements.md`, `CODING_STANDARDS.md`, or existing code—or leaves an accounting, tax/GST (`O-01`/`O-02` remain interim defaults pending CA sign-off), savings, *wasooli*, or offline sync rule ambiguous—**stop and ask the user** before implementing.
- **Scope Discipline:** Android and backend are active; Angular `frontend/` remains deferred to post-pilot unless explicitly requested. Only export `openapi.json` when API contracts change.
- **Verify Before Finishing:** Run relevant build, guardrail, and test commands for the touched layers (real PostgreSQL integration tests for DB/money/stock/sync changes; OpenAPI export for API changes; `./gradlew testDebugUnitTest lint` and `tools/check_android_parity.py` as applicable for Android/controller changes) and report exact command results.
- **PR & Review Gate (When Opening a PR):** Confirm CI checks pass, wait for the `CodeRabbit` review check to complete before merging, and address actionable findings until resolved or explicitly dismissed with justification.
