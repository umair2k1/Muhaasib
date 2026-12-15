---
description: Enforce GitHub issue-driven development, conflict escalation, and verification proof gates for Muhaasib.
---

# Muhaasib Issue-Driven Development Rules

- **Source of Truth:** Consult `requirements.md`, `AGENTS.md`, `CODING_STANDARDS.md`, and the target GitHub issue (`gh issue view <N>`) before writing code.
- **No Unchecked Assumptions:** If a requirement, tax/accounting rule, or issue acceptance criterion conflicts with existing code or has a logic gap, **stop and ask the user** (or pause via `python3 tools/muhaasib_dev.py block <N> "<reason>"`) and update the GitHub issue documentation once resolved.
- **Follow Dependency Order:** Use `python3 tools/muhaasib_dev.py status` / `next` / `start <N>`. Do not pick up `needs-human` issues (`#7`, `#18` awaiting CA decisions `O-01`/`O-02`) or `later-phase` (`#35`) unless explicitly unblocked by the user.
- **Proof Before Closure:** Never close a GitHub issue or merge a PR until `python3 tools/muhaasib_dev.py verify <N>` succeeds on the exact `HEAD` commit SHA and `prove-and-pr <N>` posts the verification proof comment to the issue.
- **Clean PR Merge & Tracker Sync:** Before merging via PR tools, confirm CI checks pass and inspect all comment pages and follow-up bot replies for `0` unresolved/actionable findings. When merging outside `prove-and-pr <N> --merge`, explicitly remove `in-progress`, check off `- [x] #<N>` in tracker `#1`, sync `main`, and unwatch the PR.
