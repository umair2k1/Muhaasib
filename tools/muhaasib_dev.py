#!/usr/bin/env python3
"""Muhaasib Autonomous Issue-Driven Development Orchestrator & Verifier.

Replaces the legacy StoreOS prompt-pack vibe.py workflow with GitHub-issue-driven
execution, dependency gating, coding-standard guardrail checks, commit-bound
verification proofs, human-escalation blocks, and PR closure automation.

Pure Python 3 standard library (zero external dependencies).
"""

from __future__ import annotations

import argparse
import dataclasses
import datetime as dt
import functools
import json
import os
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from typing import Any, Callable, Dict, Iterable, List, Optional, Sequence, Tuple


def get_repo_root() -> Path:
    """Resolve the repository root directory."""
    candidate = Path(__file__).resolve().parent.parent
    if (candidate / "Muhaasib.sln").exists() and (candidate / "tools" / "issue_graph.json").exists():
        return candidate
    cwd = Path.cwd().resolve()
    for p in (cwd, *cwd.parents):
        if (p / "Muhaasib.sln").exists() and (p / "tools" / "issue_graph.json").exists():
            return p
    return candidate


ROOT = get_repo_root()
GRAPH_PATH = ROOT / "tools" / "issue_graph.json"
PROOFS_DIR = ROOT / ".muhaasib" / "proofs"

WORKFLOW_LABELS = ("in-progress", "needs-human", "verified", "later-phase")

FORBIDDEN_CODE_PATTERNS: Tuple[Tuple[str, re.Pattern[str]], ...] = (
    ("TODO", re.compile(r"\bTODO\b")),
    ("FIXME", re.compile(r"\bFIXME\b")),
    ("HACK", re.compile(r"\bHACK\b")),
    ("XXX", re.compile(r"\bXXX\b")),
    ("NotImplementedException", re.compile(r"\bNotImplementedException\b")),
    ("NotSupportedException", re.compile(r"\bNotSupportedException\b")),
    ("stub_comment_similar", re.compile(r"//\s*similar to above", re.IGNORECASE)),
    ("stub_comment_omitted", re.compile(r"//\s*rest omitted", re.IGNORECASE)),
    ("mock_data_observable", re.compile(r"of\(mockData\)", re.IGNORECASE)),
)

FLOAT_DOUBLE_PATTERN = re.compile(r"\b(?:float|double)\b")
REPAIRS_PATTERN = re.compile(r"\brepairs\b", re.IGNORECASE)

SCAN_EXTENSIONS = {".cs", ".ts", ".html", ".kt", ".kts", ".py"}
SCAN_IGNORE_DIRS = {
    "bin",
    "obj",
    "node_modules",
    ".git",
    ".angular",
    "dist",
    ".gradle",
    "build",
    "playwright-report",
    "test-results",
    ".muhaasib",
}
SCAN_IGNORE_FILES = {"generated-client.ts", "muhaasib_dev.py", "test_muhaasib_dev.py"}


@dataclasses.dataclass(frozen=True)
class IssueNode:
    """Metadata for a single issue in tools/issue_graph.json."""

    number: int
    phase: int
    order: int
    slug: str
    depends_on: Tuple[int, ...]
    blocked_by_human: Tuple[str, ...]
    later_phase: bool
    profiles: Tuple[str, ...]


@dataclasses.dataclass
class CheckResult:
    """Result of a single verification gate or test suite."""

    name: str
    command: str
    passed: bool
    duration_s: float
    summary: str
    output_excerpt: str = ""


def podman_socket_uri() -> Optional[str]:
    """Return unix:// URI for user podman.socket if present (starting socket if needed)."""
    if sys.platform.startswith("win"):
        return None
    uid = os.getuid() if hasattr(os, "getuid") else 1000
    sock = Path(f"/run/user/{uid}/podman/podman.sock")
    if sock.exists():
        return f"unix://{sock}"
    if shutil.which("podman") and shutil.which("systemctl"):
        subprocess.run(
            ["systemctl", "--user", "start", "podman.socket"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            check=False,
        )
        if sock.exists():
            return f"unix://{sock}"
    return None


def detect_jdk_home(home: Optional[Path] = None) -> Optional[str]:
    """Return a JDK 17/21 home containing javac when JAVA_HOME is missing or points to a JRE."""
    user_home = home or Path.home()
    jdks_dir = user_home / ".jdks"
    if jdks_dir.is_dir():
        candidates = sorted((p for p in jdks_dir.iterdir() if p.is_dir()), key=lambda p: p.name, reverse=True)
        for major in ("21", "17"):
            pattern = re.compile(rf"^(?:[A-Za-z]+[-_])*{major}(?:[.+_-]|$)")
            for candidate in candidates:
                if pattern.match(candidate.name) and (
                    (candidate / "bin" / "javac").is_file() or (candidate / "bin" / "javac.exe").is_file()
                ):
                    return str(candidate)
    return None


def build_env(extra: Optional[Dict[str, str]] = None) -> Dict[str, str]:
    """Return environment with ~/.dotnet, ~/.local/bin, JDK/Android SDK, and Podman vars configured."""
    env = os.environ.copy()
    home = Path.home()
    prepend_dirs = [str(home / ".dotnet"), str(home / ".local" / "bin")]

    java_home = env.get("JAVA_HOME")
    has_javac = bool(java_home and ((Path(java_home) / "bin" / "javac").is_file() or (Path(java_home) / "bin" / "javac.exe").is_file()))
    if not has_javac:
        detected_jdk = detect_jdk_home(home)
        if detected_jdk:
            env["JAVA_HOME"] = detected_jdk
            prepend_dirs.append(str(Path(detected_jdk) / "bin"))

    if not env.get("ANDROID_HOME") and not env.get("ANDROID_SDK_ROOT"):
        android_sdk = home / "Android" / "Sdk"
        if android_sdk.is_dir():
            env["ANDROID_HOME"] = str(android_sdk)

    current_path = env.get("PATH", "")
    path_parts = [p for p in current_path.split(os.pathsep) if p]
    for d in reversed(prepend_dirs):
        if Path(d).is_dir() and d not in path_parts:
            path_parts.insert(0, d)
    env["PATH"] = os.pathsep.join(path_parts)
    env.setdefault("DOTNET_ROLL_FORWARD", "Major")

    if not env.get("DOCKER_HOST") and not shutil.which("docker", path=env["PATH"]):
        sock_uri = podman_socket_uri()
        if sock_uri:
            env["DOCKER_HOST"] = sock_uri
            env.setdefault("TESTCONTAINERS_RYUK_DISABLED", "true")

    if extra:
        env.update(extra)
    return env


def run_cmd(
    cmd: Sequence[str],
    cwd: Optional[Path] = None,
    env: Optional[Dict[str, str]] = None,
    input_text: Optional[str] = None,
    check: bool = False,
) -> subprocess.CompletedProcess[str]:
    """Execute a subprocess and capture UTF-8 stdout/stderr."""
    proc = subprocess.run(
        list(cmd),
        cwd=str(cwd or ROOT),
        env=build_env(env),
        input=input_text,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    if check and proc.returncode != 0:
        raise RuntimeError(
            f"Command failed ({proc.returncode}): {' '.join(cmd)}\n{proc.stdout}\n{proc.stderr}"
        )
    return proc


def load_issue_graph(graph_path: Path = GRAPH_PATH) -> Tuple[int, Dict[int, IssueNode]]:
    """Load and validate tools/issue_graph.json (checking for missing refs or cycles)."""
    raw = json.loads(graph_path.read_text(encoding="utf-8"))
    tracker_issue = int(raw.get("tracker_issue", 1))
    nodes: Dict[int, IssueNode] = {}
    for k, v in raw.get("issues", {}).items():
        num = int(k)
        nodes[num] = IssueNode(
            number=num,
            phase=int(v["phase"]),
            order=int(v["order"]),
            slug=str(v["slug"]),
            depends_on=tuple(int(d) for d in v.get("depends_on", [])),
            blocked_by_human=tuple(str(b) for b in v.get("blocked_by_human", [])),
            later_phase=bool(v.get("later_phase", False)),
            profiles=tuple(str(p) for p in v.get("profiles", [])),
        )

    validate_issue_graph(nodes)
    return tracker_issue, nodes


def validate_issue_graph(nodes: Dict[int, IssueNode]) -> None:
    """Ensure all dependencies exist and the dependency graph is acyclic."""
    for num, node in nodes.items():
        for dep in node.depends_on:
            if dep not in nodes:
                raise ValueError(f"Issue #{num} depends on unknown issue #{dep}.")
            if dep == num:
                raise ValueError(f"Issue #{num} cannot depend on itself.")

    visiting: set[int] = set()
    visited: set[int] = set()

    def dfs(n: int) -> None:
        if n in visited:
            return
        if n in visiting:
            raise ValueError(f"Cycle detected in issue_graph.json involving #{n}.")
        visiting.add(n)
        for dep in nodes[n].depends_on:
            dfs(dep)
        visiting.remove(n)
        visited.add(n)

    for num in nodes:
        dfs(num)


def fetch_github_issues() -> Dict[int, Dict[str, Any]]:
    """Fetch all repository issues via GitHub CLI."""
    proc = run_cmd(
        [
            "gh",
            "issue",
            "list",
            "--state",
            "all",
            "--limit",
            "200",
            "--json",
            "number,title,state,labels,url,updatedAt,body",
        ],
        check=True,
    )
    items = json.loads(proc.stdout)
    return {int(item["number"]): item for item in items}


def fetch_github_prs() -> List[Dict[str, Any]]:
    """Fetch open PRs via GitHub CLI."""
    proc = run_cmd(
        ["gh", "pr", "list", "--state", "open", "--limit", "50", "--json", "number,title,headRefName,url"],
        check=True,
    )
    return json.loads(proc.stdout)


def issue_labels(gh_issue: Dict[str, Any]) -> set[str]:
    """Extract lowercase label names from a GitHub issue JSON object."""
    return {str(lbl["name"]).lower() for lbl in gh_issue.get("labels", [])}


def select_ready_issues(
    nodes: Dict[int, IssueNode],
    gh_issues: Dict[int, Dict[str, Any]],
) -> Tuple[List[IssueNode], List[Tuple[IssueNode, str]]]:
    """Partition open issues into ready-to-run vs blocked-with-reason."""
    ready: List[IssueNode] = []
    blocked: List[Tuple[IssueNode, str]] = []

    ordered = sorted(nodes.values(), key=lambda n: (n.phase, n.order, n.number))
    for node in ordered:
        gh = gh_issues.get(node.number)
        if not gh:
            blocked.append((node, "missing from GitHub"))
            continue
        if gh.get("state") != "OPEN":
            continue

        labels = issue_labels(gh)
        if node.later_phase or "later-phase" in labels:
            blocked.append((node, "later-phase"))
            continue
        if "needs-human" in labels:
            humans = f" ({', '.join(node.blocked_by_human)})" if node.blocked_by_human else ""
            blocked.append((node, f"needs-human{humans}"))
            continue
        if node.blocked_by_human:
            blocked.append((node, f"awaiting human decisions: {', '.join(node.blocked_by_human)}"))
            continue
        if "in-progress" in labels:
            blocked.append((node, "already in-progress"))
            continue

        open_deps: List[int] = []
        for dep in node.depends_on:
            dep_gh = gh_issues.get(dep)
            if not dep_gh or dep_gh.get("state") != "CLOSED":
                open_deps.append(dep)
        if open_deps:
            deps_str = ", ".join(f"#{d}" for d in open_deps)
            blocked.append((node, f"waiting on dependencies: {deps_str}"))
            continue

        ready.append(node)

    return ready, blocked


def git_info(root: Path = ROOT) -> Dict[str, Any]:
    """Inspect current branch, HEAD SHA, and cleanliness."""
    branch = run_cmd(["git", "rev-parse", "--abbrev-ref", "HEAD"], cwd=root, check=True).stdout.strip()
    head = run_cmd(["git", "rev-parse", "HEAD"], cwd=root, check=True).stdout.strip()
    porcelain = run_cmd(["git", "status", "--porcelain"], cwd=root, check=True).stdout.strip()
    return {"branch": branch, "head": head, "is_clean": len(porcelain) == 0, "porcelain": porcelain}


def changed_files_against(base_ref: str = "origin/main", root: Path = ROOT) -> List[Tuple[str, str]]:
    """Return list of (status, path) changed between base_ref...HEAD plus working tree."""
    results: List[Tuple[str, str]] = []
    proc = run_cmd(["git", "diff", "--name-status", f"{base_ref}...HEAD"], cwd=root)
    if proc.returncode == 0:
        for line in proc.stdout.splitlines():
            parts = line.split("\t")
            if len(parts) >= 2:
                results.append((parts[0], parts[-1]))
    wt = run_cmd(["git", "status", "--porcelain"], cwd=root)
    if wt.returncode == 0:
        for line in wt.stdout.splitlines():
            if len(line) >= 4:
                results.append((line[:2].strip(), line[3:].strip()))
    return results


def strip_cs_comments(text: str) -> str:
    """Remove // and /* */ comments from C# text before symbol scans."""
    no_block = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    return re.sub(r"//.*", "", no_block)


def scan_forbidden_patterns(root: Path = ROOT, check_repairs: bool = True) -> CheckResult:
    """Scan production & test sources for stubs, placeholders, float/double in Domain, and Repairs leftovers."""
    start = time.monotonic()
    violations: List[str] = []
    scan_roots = [root / "backend" / "src", root / "frontend" / "src", root / "tools", root / "android"]

    for base in scan_roots:
        if not base.exists():
            continue
        for dirpath, dirnames, filenames in os.walk(base):
            dirnames[:] = [d for d in dirnames if d not in SCAN_IGNORE_DIRS]
            rel_dir = Path(dirpath).relative_to(root)
            in_migrations = "Migrations" in rel_dir.parts
            in_domain = rel_dir.parts[:3] == ("backend", "src", "Muhaasib.Domain")

            for fn in filenames:
                if fn in SCAN_IGNORE_FILES:
                    continue
                fpath = Path(dirpath) / fn
                if fpath.suffix not in SCAN_EXTENSIONS:
                    continue
                content = fpath.read_text(encoding="utf-8", errors="replace")
                rel_file = fpath.relative_to(root)

                for label, pattern in FORBIDDEN_CODE_PATTERNS:
                    for lineno, line in enumerate(content.splitlines(), 1):
                        if pattern.search(line):
                            violations.append(f"{rel_file}:{lineno} forbidden pattern '{label}'")

                if in_domain:
                    cleaned = strip_cs_comments(content)
                    for lineno, line in enumerate(cleaned.splitlines(), 1):
                        if FLOAT_DOUBLE_PATTERN.search(line):
                            violations.append(f"{rel_file}:{lineno} banned float/double in Muhaasib.Domain")

                if check_repairs and not in_migrations:
                    for lineno, line in enumerate(content.splitlines(), 1):
                        if REPAIRS_PATTERN.search(line):
                            violations.append(f"{rel_file}:{lineno} leftover 'repairs' reference")

    duration = time.monotonic() - start
    if violations:
        excerpt = "\n".join(violations[:25])
        if len(violations) > 25:
            excerpt += f"\n... and {len(violations) - 25} more"
        return CheckResult(
            name="Guardrails & Forbidden Patterns",
            command="muhaasib_dev.py scan_forbidden_patterns",
            passed=False,
            duration_s=duration,
            summary=f"{len(violations)} violation(s)",
            output_excerpt=excerpt,
        )
    return CheckResult(
        name="Guardrails & Forbidden Patterns",
        command="muhaasib_dev.py scan_forbidden_patterns",
        passed=True,
        duration_s=duration,
        summary="0 violations (no TODO/FIXME/stubs, no float/double in Domain, no Repairs remnants)",
    )


def check_migration_immutability(root: Path = ROOT, base_ref: str = "origin/main") -> CheckResult:
    """Verify no previously applied EF Core migration files were modified or deleted."""
    start = time.monotonic()
    proc = run_cmd(
        ["git", "diff", "--name-status", f"{base_ref}...HEAD", "--", "backend/src/Muhaasib.Infrastructure/Migrations/"],
        cwd=root,
    )
    if proc.returncode != 0:
        return CheckResult(
            name="EF Core Migration Immutability",
            command=f"git diff --name-status {base_ref}...HEAD -- backend/src/Muhaasib.Infrastructure/Migrations/",
            passed=False,
            duration_s=time.monotonic() - start,
            summary=f"git diff failed (exit {proc.returncode})",
            output_excerpt=proc.stderr.strip(),
        )

    violations: List[str] = []
    for line in proc.stdout.splitlines():
        parts = line.split("\t")
        if len(parts) < 2:
            continue
        status, rel_path = parts[0], parts[-1]
        filename = Path(rel_path).name
        if filename == "MuhaasibDbContextModelSnapshot.cs":
            continue
        if not status.startswith("A"):
            violations.append(f"{status} {rel_path} (existing migrations must never be modified or deleted)")

    duration = time.monotonic() - start
    return CheckResult(
        name="EF Core Migration Immutability",
        command=f"git diff --name-status {base_ref}...HEAD -- backend/src/Muhaasib.Infrastructure/Migrations/",
        passed=len(violations) == 0,
        duration_s=duration,
        summary="0 existing migrations altered" if not violations else f"{len(violations)} migration violation(s)",
        output_excerpt="\n".join(violations),
    )


def check_application_layering(root: Path = ROOT) -> CheckResult:
    """Verify Muhaasib.Application does not reference Infrastructure or Api."""
    start = time.monotonic()
    csproj = root / "backend" / "src" / "Muhaasib.Application" / "Muhaasib.Application.csproj"
    text = csproj.read_text(encoding="utf-8")
    bad = [
        ref
        for ref in ("Muhaasib.Infrastructure", "Muhaasib.Api")
        if ref in text
    ]
    return CheckResult(
        name="Clean Architecture Layering",
        command="inspect Muhaasib.Application.csproj references",
        passed=len(bad) == 0,
        duration_s=time.monotonic() - start,
        summary="Application references Domain only" if not bad else f"Forbidden references: {', '.join(bad)}",
    )


def check_port_open(port: int, host: str = "127.0.0.1", timeout: float = 0.5) -> bool:
    """Return True if a TCP port is accepting connections."""
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as sock:
        sock.settimeout(timeout)
        return sock.connect_ex((host, port)) == 0


def find_running_pg_container(runtime: str) -> Optional[str]:
    """Return the first matching Muhaasib/StoreOS PostgreSQL container name."""
    proc = run_cmd([runtime, "ps", "--format", "{{.Names}}"])
    if proc.returncode != 0:
        return None
    names = [line.strip() for line in proc.stdout.splitlines() if line.strip()]
    for candidate in ("muhaasib-test-postgres", "storeos-postgres"):
        if candidate in names:
            return candidate
    for name in names:
        if "postgres" in name.lower():
            return name
    return None


def wait_for_port(port: int, host: str = "127.0.0.1", timeout_s: float = 30.0) -> bool:
    """Poll until a TCP port accepts connections."""
    deadline = time.monotonic() + timeout_s
    while time.monotonic() < deadline:
        if check_port_open(port, host=host):
            return True
        time.sleep(0.5)
    return False


def ensure_podman_container(runtime: str, names: Sequence[str], run_args: Sequence[str]) -> Tuple[bool, str]:
    """Start an existing container from names or create one using run_args."""
    existing = run_cmd([runtime, "ps", "-a", "--format", "{{.Names}}"])
    all_names = {line.strip() for line in existing.stdout.splitlines() if line.strip()}
    for name in names:
        if name in all_names:
            st = run_cmd([runtime, "start", name])
            return st.returncode == 0, (st.stdout + "\n" + st.stderr).strip()
    cr = run_cmd([runtime, "run", *run_args])
    return cr.returncode == 0, (cr.stdout + "\n" + cr.stderr).strip()


def ensure_local_backing_services(root: Path = ROOT) -> CheckResult:
    """Verify PostgreSQL (5432) and MinIO (9000) are reachable; boot via Docker or Podman if needed."""
    start = time.monotonic()
    pg_up = check_port_open(5432)
    minio_up = check_port_open(9000)
    path = build_env().get("PATH")
    docker_bin = shutil.which("docker", path=path)
    podman_bin = shutil.which("podman", path=path)

    if (not pg_up or not minio_up) and docker_bin:
        up = run_cmd(
            ["docker", "compose", "-f", "deploy/docker-compose.yml", "up", "-d", "--wait", "postgres", "minio"],
            cwd=root,
        )
        pg_up = check_port_open(5432)
        minio_up = check_port_open(9000)
        if not pg_up or not minio_up:
            return CheckResult(
                name="PostgreSQL & MinIO Preflight",
                command="docker compose -f deploy/docker-compose.yml up -d --wait postgres minio",
                passed=False,
                duration_s=time.monotonic() - start,
                summary=f"postgres:5432={'up' if pg_up else 'down'}, minio:9000={'up' if minio_up else 'down'}",
                output_excerpt=(up.stdout + "\n" + up.stderr).strip()[:1000],
            )
    elif (not pg_up or not minio_up) and podman_bin:
        podman_socket_uri()
        if not pg_up:
            ok_pg, err_pg = ensure_podman_container(
                podman_bin,
                ("muhaasib-test-postgres", "storeos-postgres"),
                [
                    "-d",
                    "--name",
                    "muhaasib-test-postgres",
                    "-e",
                    "POSTGRES_USER=storeos",
                    "-e",
                    "POSTGRES_PASSWORD=storeos_dev_password",
                    "-e",
                    "POSTGRES_DB=storeos",
                    "-e",
                    "STOREOS_APP_PASSWORD=storeos_app_dev_password",
                    "-p",
                    "5432:5432",
                    "-v",
                    "storeos_pg_data:/var/lib/postgresql/data",
                    "-v",
                    f"{root / 'deploy' / 'db' / 'init'}:/docker-entrypoint-initdb.d:ro,Z",
                    "docker.io/library/postgres:16-alpine",
                ],
            )
            if not ok_pg:
                return CheckResult(
                    name="PostgreSQL & MinIO Preflight",
                    command="podman start/run postgres",
                    passed=False,
                    duration_s=time.monotonic() - start,
                    summary="Failed to start Postgres via Podman",
                    output_excerpt=err_pg[:1000],
                )
        if not minio_up:
            ok_m, err_m = ensure_podman_container(
                podman_bin,
                ("muhaasib-test-minio", "storeos-minio"),
                [
                    "-d",
                    "--name",
                    "muhaasib-test-minio",
                    "-e",
                    "MINIO_ROOT_USER=storeos_minio",
                    "-e",
                    "MINIO_ROOT_PASSWORD=storeos_minio_password",
                    "-p",
                    "9000:9000",
                    "-p",
                    "9001:9001",
                    "-v",
                    "storeos_minio_data:/data",
                    "docker.io/elestio/minio:latest",
                    "server",
                    "/data",
                    "--console-address",
                    ":9001",
                ],
            )
            if not ok_m:
                return CheckResult(
                    name="PostgreSQL & MinIO Preflight",
                    command="podman start/run minio",
                    passed=False,
                    duration_s=time.monotonic() - start,
                    summary="Failed to start MinIO via Podman",
                    output_excerpt=err_m[:1000],
                )
        pg_up = wait_for_port(5432, timeout_s=25.0)
        minio_up = wait_for_port(9000, timeout_s=25.0)

    if not pg_up or not minio_up:
        missing = []
        if not pg_up:
            missing.append("PostgreSQL on 127.0.0.1:5432")
        if not minio_up:
            missing.append("MinIO on 127.0.0.1:9000")
        hint = (
            f"Missing local backing service(s): {', '.join(missing)}. "
            "Start Docker (`docker compose -f deploy/docker-compose.yml up -d --wait postgres minio`) "
            "or Podman containers (`muhaasib-test-postgres`, `muhaasib-test-minio`)."
        )
        return CheckResult(
            name="PostgreSQL & MinIO Preflight",
            command="tcp preflight 127.0.0.1:5432 & 127.0.0.1:9000",
            passed=False,
            duration_s=time.monotonic() - start,
            summary=f"Unavailable: {', '.join(missing)}",
            output_excerpt=hint,
        )

    return CheckResult(
        name="PostgreSQL & MinIO Preflight",
        command="tcp preflight 127.0.0.1:5432 & 127.0.0.1:9000",
        passed=True,
        duration_s=time.monotonic() - start,
        summary="PostgreSQL:5432 and MinIO:9000 reachable",
    )


def parse_trx_or_dotnet_summary(output: str) -> str:
    """Extract real pass/fail/skip counts from `dotnet test` output without guessing."""
    m = re.findall(
        r"Passed!\s*-\s*Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+)",
        output,
    )
    if m:
        failed = sum(int(x[0]) for x in m)
        passed = sum(int(x[1]) for x in m)
        skipped = sum(int(x[2]) for x in m)
        total = sum(int(x[3]) for x in m)
        return f"passed={passed}, failed={failed}, skipped={skipped}, total={total}"

    f_match = re.search(
        r"Failed!\s*-\s*Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+)",
        output,
    )
    if f_match:
        return (
            f"passed={f_match.group(2)}, failed={f_match.group(1)}, "
            f"skipped={f_match.group(3)}, total={f_match.group(4)}"
        )
    return "completed"


def parse_vitest_summary(output: str) -> str:
    """Extract test counts from Vitest (`ng test`) output."""
    m = re.search(r"Tests\s+([^\n]+)", output)
    return m.group(1).strip() if m else "completed"


def parse_playwright_summary(output: str) -> str:
    """Extract scenario count from Playwright test output."""
    m = re.search(r"(\d+\s+(?:passed|failed)[^\n]*)", output)
    return m.group(1).strip() if m else "completed"


def parse_gradle_summary(output: str) -> str:
    """Extract exact pass/fail/skip/total counts from Gradle test output."""
    matches = re.findall(
        r"Gradle Test Summary:\s*passed=(\d+),\s*failed=(\d+),\s*skipped=(\d+),\s*total=(\d+)",
        output,
    )
    if matches:
        passed = sum(int(m[0]) for m in matches)
        failed = sum(int(m[1]) for m in matches)
        skipped = sum(int(m[2]) for m in matches)
        total = sum(int(m[3]) for m in matches)
        return f"passed={passed}, failed={failed}, skipped={skipped}, total={total}"
    return "completed"


@functools.lru_cache(maxsize=1)
def node_requires_webstorage_disable(node_bin: str) -> bool:
    """Return True if host Node.js enables WebStorage by default (Node 25+) needing opt-out for jsdom."""
    try:
        proc = subprocess.run(
            [node_bin, "-p", "process.versions.node.split('.')[0]"],
            capture_output=True,
            text=True,
            timeout=5,
            check=False,
        )
        return proc.returncode == 0 and int(proc.stdout.strip()) >= 25
    except (OSError, ValueError):
        return False


def vitest_extra_env() -> Optional[Dict[str, str]]:
    """Return NODE_OPTIONS override for Vitest when running on Node >= 25."""
    node_bin = shutil.which("node", path=build_env().get("PATH"))
    if not node_bin or not node_requires_webstorage_disable(node_bin):
        return None
    existing = os.environ.get("NODE_OPTIONS", "").strip()
    flag = "--no-experimental-webstorage"
    if flag in existing.split():
        return None
    return {"NODE_OPTIONS": f"{existing} {flag}".strip()}


def run_timed_check(
    name: str,
    cmd: Sequence[str],
    cwd: Optional[Path] = None,
    parser: Optional[Callable[[str], str]] = None,
    extra_check: Optional[Callable[[], Tuple[bool, str]]] = None,
    env: Optional[Dict[str, str]] = None,
) -> CheckResult:
    """Execute a subprocess check, parse its summary, and return CheckResult."""
    start = time.monotonic()
    proc = run_cmd(cmd, cwd=cwd, env=env)
    combined = (proc.stdout + "\n" + proc.stderr).strip()
    passed = proc.returncode == 0
    summary = parser(combined) if (passed and parser) else (
        f"exit 0" if passed else f"exit {proc.returncode}"
    )

    if passed and extra_check is not None:
        ok, extra_msg = extra_check()
        if not ok:
            passed = False
            summary = extra_msg

    # Ensure skipped tests fail strict verification when detected in dotnet output
    if passed and "skipped=" in summary:
        m_skip = re.search(r"skipped=(\d+)", summary)
        if m_skip and int(m_skip.group(1)) > 0:
            passed = False
            summary = f"Skipped assertions not allowed ({summary})"

    excerpt = "\n".join(combined.splitlines()[-25:]) if not passed else ""
    return CheckResult(
        name=name,
        command=" ".join(cmd),
        passed=passed,
        duration_s=time.monotonic() - start,
        summary=summary,
        output_excerpt=excerpt,
    )


def run_local_e2e(root: Path = ROOT) -> CheckResult:
    """Run local DB migrations, seed demo business, boot API as app role, and execute Playwright."""
    start = time.monotonic()
    owner_conn = os.environ.get(
        "STOREOS_MIGRATIONS_CONNECTION",
        "Host=localhost;Port=5432;Database=storeos;Username=storeos;Password=storeos_dev_password",
    )
    owner_uri = os.environ.get(
        "STOREOS_MIGRATIONS_CONNECTION_URI",
        "postgresql://storeos:storeos_dev_password@localhost:5432/storeos",
    )
    mig_env = {
        "STOREOS_MIGRATIONS_CONNECTION": owner_conn,
        "STOREOS_MIGRATIONS_CONNECTION_URI": owner_uri,
    }

    steps_cmds: List[Tuple[str, Sequence[str], Path, Optional[Dict[str, str]]]] = [
        ("dotnet tool restore", ["dotnet", "tool", "restore"], root, None),
        (
            "dotnet ef database update",
            [
                "dotnet",
                "ef",
                "database",
                "update",
                "--project",
                "backend/src/Muhaasib.Infrastructure",
                "--startup-project",
                "backend/src/Muhaasib.Api",
                "--context",
                "MuhaasibDbContext",
                "--connection",
                owner_conn,
            ],
            root,
            mig_env,
        ),
    ]

    for label, cmd, cwd, env in steps_cmds:
        proc = run_cmd(cmd, cwd=cwd, env=env)
        if proc.returncode != 0:
            return CheckResult(
                name="Playwright E2E Smoke",
                command="local migrate + seed + API + npx playwright test",
                passed=False,
                duration_s=time.monotonic() - start,
                summary=f"Failed at '{label}' (exit {proc.returncode})",
                output_excerpt=(proc.stdout + "\n" + proc.stderr).strip()[-1500:],
            )

    # Apply post-migrate.sql via host psql or container psql
    env_path = build_env().get("PATH")
    if shutil.which("psql", path=env_path):
        grants_proc = run_cmd(["sh", "deploy/db/apply-post-migrate.sh"], cwd=root, env=mig_env)
    else:
        sql_text = (root / "deploy" / "db" / "post-migrate.sql").read_text(encoding="utf-8")
        runtime = shutil.which("docker", path=env_path) or shutil.which("podman", path=env_path)
        pg_ctr = find_running_pg_container(runtime) if runtime else None
        if not runtime or not pg_ctr:
            return CheckResult(
                name="Playwright E2E Smoke",
                command="apply deploy/db/post-migrate.sql",
                passed=False,
                duration_s=time.monotonic() - start,
                summary="Failed at 'post-migrate grants': neither psql nor a running Postgres container found",
            )
        grants_proc = run_cmd(
            [runtime, "exec", "-i", pg_ctr, "psql", "-v", "ON_ERROR_STOP=1", "-U", "storeos", "-d", "storeos"],
            cwd=root,
            input_text=sql_text,
        )
    if grants_proc.returncode != 0:
        return CheckResult(
            name="Playwright E2E Smoke",
            command="apply deploy/db/post-migrate.sql",
            passed=False,
            duration_s=time.monotonic() - start,
            summary=f"Failed at 'post-migrate grants' (exit {grants_proc.returncode})",
            output_excerpt=(grants_proc.stdout + "\n" + grants_proc.stderr).strip()[-1500:],
        )

    seed_proc = run_cmd(
        ["dotnet", "run", "--project", "tools/seed", "--", "--tenant-name", "Apex Kitchen Demo", "--subdomain", "apex", "--force"],
        cwd=root,
        env=mig_env,
    )
    if seed_proc.returncode != 0:
        return CheckResult(
            name="Playwright E2E Smoke",
            command="local migrate + seed + API + npx playwright test",
            passed=False,
            duration_s=time.monotonic() - start,
            summary=f"Failed at 'seed demo business' (exit {seed_proc.returncode})",
            output_excerpt=(seed_proc.stdout + "\n" + seed_proc.stderr).strip()[-1500:],
        )

    api_proc: Optional[subprocess.Popen[Any]] = None
    api_log_file = None
    already_running = check_port_open(5000)
    try:
        if not already_running:
            # File-backed output prevents a 64KB OS pipe buffer deadlock while API logs SQL queries during E2E.
            api_log_file = tempfile.TemporaryFile(mode="w+", encoding="utf-8", errors="replace")
            api_proc = subprocess.Popen(
                ["dotnet", "run", "--no-build", "--project", "backend/src/Muhaasib.Api", "--urls", "http://localhost:5000"],
                cwd=str(root),
                env=build_env(),
                stdout=api_log_file,
                stderr=subprocess.STDOUT,
                text=True,
                encoding="utf-8",
                errors="replace",
            )
            deadline = time.monotonic() + 60.0
            ready = False
            while time.monotonic() < deadline:
                if api_proc.poll() is not None:
                    break
                curl = run_cmd(["curl", "-fsS", "http://localhost:5000/health/ready"])
                if curl.returncode == 0:
                    ready = True
                    break
                time.sleep(1.5)
            if not ready:
                api_log_file.flush()
                api_log_file.seek(0)
                out = api_log_file.read()
                return CheckResult(
                    name="Playwright E2E Smoke",
                    command="dotnet run --project backend/src/Muhaasib.Api + npx playwright test",
                    passed=False,
                    duration_s=time.monotonic() - start,
                    summary="API did not pass /health/ready on port 5000",
                    output_excerpt=out[-1500:],
                )

        pw = run_cmd(
            ["npx", "playwright", "test", "--reporter=list"],
            cwd=root / "frontend",
            env={"PLAYWRIGHT_HTML_OPEN": "never"},
        )
        combined = (pw.stdout + "\n" + pw.stderr).strip()
        passed = pw.returncode == 0
        return CheckResult(
            name="Playwright E2E Smoke",
            command="cd frontend && npx playwright test",
            passed=passed,
            duration_s=time.monotonic() - start,
            summary=parse_playwright_summary(combined) if passed else f"exit {pw.returncode}",
            output_excerpt="" if passed else "\n".join(combined.splitlines()[-30:]),
        )
    finally:
        if api_proc is not None and api_proc.poll() is None:
            api_proc.terminate()
            try:
                api_proc.wait(timeout=10)
            except subprocess.TimeoutExpired:
                api_proc.kill()
        if api_log_file is not None:
            api_log_file.close()


def determine_profiles(node: IssueNode, root: Path = ROOT, with_frontend: bool = False) -> set[str]:
    """Combine configured issue profiles with any stacks touched in git diff.

    Frontend checks are disabled by default during Phases 1-6 unless with_frontend=True.
    """
    profiles = set(node.profiles)
    for _, rel_path in changed_files_against("origin/main", root=root):
        if rel_path.startswith("backend/"):
            profiles.add("backend")
        elif rel_path.startswith("frontend/") and rel_path != "frontend/src/app/core/api/openapi.json":
            if with_frontend:
                profiles.add("frontend")
        elif rel_path.startswith("tools/"):
            profiles.add("tools")
        elif rel_path.startswith("android/"):
            profiles.add("android")
    if with_frontend:
        profiles.add("frontend")
    else:
        profiles.discard("frontend")
    return profiles


def format_proof_markdown(
    issue_num: int,
    issue_title: str,
    branch: str,
    commit_sha: str,
    results: Sequence[CheckResult],
    notes: str = "",
) -> str:
    """Format a deterministic Markdown Verification Proof report."""
    now_utc = dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%d %H:%M:%SZ")
    overall = all(r.passed for r in results)
    lines = [
        f"## Verification Proof — Issue #{issue_num}",
        "",
        f"- **Issue:** #{issue_num} — {issue_title}",
        f"- **Branch:** `{branch}`",
        f"- **Verified Commit:** `{commit_sha}`",
        f"- **Timestamp (UTC):** {now_utc}",
        f"- **Overall Result:** **{'PASS' if overall else 'FAIL'}**",
        "",
        "| Gate / Suite | Status | Duration | Result Summary | Command |",
        "|---|:---:|---:|---|---|",
    ]
    for r in results:
        status = "PASS" if r.passed else "FAIL"
        lines.append(
            f"| {r.name} | **{status}** | {r.duration_s:.1f}s | {r.summary} | `{r.command}` |"
        )
    if notes.strip():
        lines.extend(["", "### Implementation & Review Notes", notes.strip()])
    failures = [r for r in results if not r.passed and r.output_excerpt]
    if failures:
        lines.extend(["", "### Failure Excerpts"])
        for f in failures:
            lines.extend([f"#### {f.name}", "```text", f.output_excerpt, "```"])
    return "\n".join(lines) + "\n"


def save_proof(
    issue_num: int,
    branch: str,
    commit_sha: str,
    results: Sequence[CheckResult],
    md: str,
    with_frontend: bool = False,
) -> Path:
    """Persist structured JSON proof and Markdown proof under .muhaasib/proofs/."""
    PROOFS_DIR.mkdir(parents=True, exist_ok=True)
    payload = {
        "issue": issue_num,
        "branch": branch,
        "commit_sha": commit_sha,
        "passed": all(r.passed for r in results),
        "with_frontend": with_frontend,
        "timestamp_utc": dt.datetime.now(dt.timezone.utc).isoformat(),
        "results": [dataclasses.asdict(r) for r in results],
    }
    json_path = PROOFS_DIR / f"issue-{issue_num}.json"
    md_path = PROOFS_DIR / f"issue-{issue_num}.md"
    json_path.write_text(json.dumps(payload, indent=2), encoding="utf-8")
    md_path.write_text(md, encoding="utf-8")
    return md_path


def load_verified_proof(
    issue_num: int,
    expected_sha: str,
    require_frontend: bool = False,
) -> Tuple[bool, str, Optional[Path]]:
    """Verify a passing proof exists for issue_num matching expected_sha."""
    json_path = PROOFS_DIR / f"issue-{issue_num}.json"
    md_path = PROOFS_DIR / f"issue-{issue_num}.md"
    if not json_path.exists() or not md_path.exists():
        return False, f"No proof found for #{issue_num}. Run: python3 tools/muhaasib_dev.py verify {issue_num}", None
    data = json.loads(json_path.read_text(encoding="utf-8"))
    if not data.get("passed"):
        return False, f"Latest verification for #{issue_num} FAILED. Fix issues and re-run verify.", None
    if data.get("commit_sha") != expected_sha:
        return (
            False,
            f"Proof commit SHA ({data.get('commit_sha')}) does not match HEAD ({expected_sha}). Re-run verify.",
            None,
        )
    if require_frontend and not data.get("with_frontend"):
        return (
            False,
            f"Phase 7 frontend issue #{issue_num} requires frontend verification. Re-run: python3 tools/muhaasib_dev.py verify {issue_num} --with-frontend",
            None,
        )
    return True, "OK", md_path


def cmd_doctor() -> int:
    """Inspect local SDK, container runtime, Postgres, MinIO, and Playwright readiness."""
    env = build_env()
    print("=== Muhaasib Local Verification Doctor ===")
    for tool in ("dotnet", "node", "npm", "git", "gh", "python3", "docker", "podman", "psql", "curl"):
        found = shutil.which(tool, path=env["PATH"])
        status = found if found else "MISSING"
        print(f"  {tool:12s}: {status}")
    print(f"  DOCKER_HOST : {env.get('DOCKER_HOST', '(default)')}")
    print(f"  RYUK_DISAB  : {env.get('TESTCONTAINERS_RYUK_DISABLED', 'false')}")
    pg = check_port_open(5432)
    minio = check_port_open(9000)
    node_mods = (ROOT / "frontend" / "node_modules").is_dir()
    pw_cache = (Path.home() / ".cache" / "ms-playwright").is_dir()
    print(f"  postgres    : {'UP (127.0.0.1:5432)' if pg else 'DOWN (127.0.0.1:5432)'}")
    print(f"  minio       : {'UP (127.0.0.1:9000)' if minio else 'DOWN (127.0.0.1:9000)'}")
    print(f"  node_modules: {'PRESENT' if node_mods else 'MISSING (Phase 7 / --with-frontend only: npm ci --prefix frontend)'}")
    print(f"  playwright  : {'PRESENT' if pw_cache else 'MISSING (Phase 7 / --with-frontend only: npx --prefix frontend playwright install chromium)'}")
    return 0


def cmd_status() -> int:
    """Display GitHub issue tracker progress, active PRs, and next ready issues."""
    _, nodes = load_issue_graph()
    gh_issues = fetch_github_issues()
    prs = fetch_github_prs()
    g = git_info()

    total = len(nodes)
    closed = sum(1 for n in nodes if gh_issues.get(n, {}).get("state") == "CLOSED")
    ready, blocked = select_ready_issues(nodes, gh_issues)
    in_prog = [n for n, msg in blocked if msg == "already in-progress"]

    print("=================================================================")
    print("             Muhaasib Issue-Driven Orchestrator                  ")
    print("=================================================================")
    print(f"  Progress:     {closed}/{total} tracked issues closed")
    print(f"  Git Branch:   {g['branch']} ({'clean' if g['is_clean'] else 'DIRTY'})")
    print(f"  Open PRs:     {len(prs)}")
    if in_prog:
        print("  In Progress:  " + ", ".join(f"#{n.number}" for n in in_prog))
    if ready:
        top = ready[0]
        title = gh_issues[top.number]["title"]
        print(f"  Next Ready:   #{top.number} (Phase {top.phase}) — {title}")
    else:
        print("  Next Ready:   None (all remaining issues are blocked or deferred)")
    print("-----------------------------------------------------------------")
    print("  Blocked / Deferred:")
    for node, reason in blocked:
        print(f"    - #{node.number} (Phase {node.phase}): {reason}")
    print("=================================================================")
    return 0


def cmd_next(as_json: bool = False, show_all: bool = False) -> int:
    """Show the next unblocked issue(s) to implement."""
    _, nodes = load_issue_graph()
    gh_issues = fetch_github_issues()
    ready, _ = select_ready_issues(nodes, gh_issues)

    if not ready:
        print("No unblocked ready issues found." if not as_json else "[]")
        return 1

    items = ready if show_all else [ready[0]]
    if as_json:
        out = [
            {
                "number": n.number,
                "phase": n.phase,
                "slug": n.slug,
                "profiles": list(n.profiles),
                "depends_on": list(n.depends_on),
                "title": gh_issues[n.number]["title"],
                "url": gh_issues[n.number]["url"],
                "body": gh_issues[n.number]["body"],
            }
            for n in items
        ]
        print(json.dumps(out if show_all else out[0], indent=2))
        return 0

    for n in items:
        gh = gh_issues[n.number]
        print(f"#{n.number} [Phase {n.phase}] {gh['title']}")
        print(f"URL:      {gh['url']}")
        print(f"Branch:   feat/issue-{n.number}-{n.slug}")
        print(f"Profiles: {', '.join(n.profiles)}")
        print("-" * 65)
        if not show_all:
            print(gh["body"])
    return 0


def cmd_start(issue_num: int) -> int:
    """Gate-check and start a feature branch for issue_num."""
    _, nodes = load_issue_graph()
    if issue_num not in nodes:
        sys.stderr.write(f"Error: Issue #{issue_num} is not in tools/issue_graph.json.\n")
        return 1
    node = nodes[issue_num]
    gh_issues = fetch_github_issues()
    ready, blocked = select_ready_issues(nodes, gh_issues)
    ready_ids = {n.number for n in ready}

    if issue_num not in ready_ids:
        reason = dict(blocked).get(node, "issue is not open or not ready")
        sys.stderr.write(f"[GATE REJECTED] Cannot start #{issue_num}: {reason}\n")
        return 1

    g = git_info()
    if not g["is_clean"]:
        sys.stderr.write("[GATE REJECTED] Working tree has uncommitted changes. Commit or clean before starting.\n")
        return 1

    branch_name = f"feat/issue-{node.number}-{node.slug}"
    run_cmd(["git", "fetch", "origin"], check=True)
    run_cmd(["git", "checkout", "main"], check=True)
    run_cmd(["git", "pull", "--ff-only", "origin", "main"], check=True)

    exists = run_cmd(["git", "show-ref", "--verify", "--quiet", f"refs/heads/{branch_name}"]).returncode == 0
    if exists:
        run_cmd(["git", "checkout", branch_name], check=True)
    else:
        run_cmd(["git", "checkout", "-b", branch_name], check=True)

    run_cmd(["gh", "issue", "edit", str(issue_num), "--add-label", "in-progress"], check=True)
    print(f"[STARTED] #{issue_num} on branch '{branch_name}' (labeled in-progress).")
    return 0


def cmd_block(issue_num: int, reason: str) -> int:
    """Mark an issue with needs-human and post a conflict/logic-gap comment."""
    comment = (
        f"## Blocked — Conflict / Logic Gap Detected\n\n"
        f"**Reason:** {reason.strip()}\n\n"
        f"Paused awaiting human clarification. After resolving, run:\n"
        f"```bash\npython3 tools/muhaasib_dev.py unblock {issue_num}\n```\n"
    )
    run_cmd(["gh", "issue", "edit", str(issue_num), "--add-label", "needs-human", "--remove-label", "in-progress"])
    run_cmd(["gh", "issue", "comment", str(issue_num), "--body-file", "-"], input_text=comment, check=True)
    print(f"[BLOCKED] #{issue_num} labeled 'needs-human' with conflict details.")
    return 0


def cmd_unblock(issue_num: int, note: str = "") -> int:
    """Remove needs-human label from issue_num and optionally post resolution note."""
    run_cmd(["gh", "issue", "edit", str(issue_num), "--remove-label", "needs-human"], check=True)
    if note.strip():
        body = f"## Unblocked — Resolution Recorded\n\n{note.strip()}\n"
        run_cmd(["gh", "issue", "comment", str(issue_num), "--body-file", "-"], input_text=body, check=True)
    print(f"[UNBLOCKED] Removed 'needs-human' from #{issue_num}.")
    return 0


def cmd_verify(
    issue_num: int,
    skip_e2e: bool = False,
    with_frontend: bool = False,
    notes: str = "",
) -> int:
    """Run deterministic verification gates for issue_num and record commit-bound proof."""
    _, nodes = load_issue_graph()
    if issue_num not in nodes:
        sys.stderr.write(f"Error: Issue #{issue_num} is not in tools/issue_graph.json.\n")
        return 1
    node = nodes[issue_num]
    gh_issues = fetch_github_issues()
    gh = gh_issues.get(issue_num, {"title": node.slug})

    g = git_info()
    if not g["is_clean"]:
        sys.stderr.write(
            "[VERIFY WARNING] Working tree has uncommitted changes; commit changes before 'prove-and-pr'.\n"
        )

    profiles = determine_profiles(node, with_frontend=with_frontend)
    changed = [p for _, p in changed_files_against("origin/main")]
    api_or_app_changed = any(
        p.startswith("backend/src/Muhaasib.Api") or p.startswith("backend/src/Muhaasib.Application")
        for p in changed
    )
    results: List[CheckResult] = [
        scan_forbidden_patterns(ROOT, check_repairs=True),
        check_migration_immutability(ROOT),
        check_application_layering(ROOT),
    ]

    if "backend" in profiles or "tools" in profiles:
        results.append(
            run_timed_check(
                "Backend Release Build",
                ["dotnet", "build", "Muhaasib.sln", "-c", "Release"],
            )
        )
        results.append(
            run_timed_check(
                "Domain Unit Tests",
                ["dotnet", "test", "backend/tests/Muhaasib.Domain.Tests", "--no-build", "-c", "Release"],
                parser=parse_trx_or_dotnet_summary,
            )
        )
        preflight = ensure_local_backing_services(ROOT)
        results.append(preflight)
        if preflight.passed:
            results.append(
                run_timed_check(
                    "Backend Integration Tests (PostgreSQL + RLS)",
                    ["dotnet", "test", "backend/tests/Muhaasib.IntegrationTests", "--no-build", "-c", "Release"],
                    parser=parse_trx_or_dotnet_summary,
                )
            )
            results.append(
                run_timed_check(
                    "Backend Concurrency Tests",
                    ["dotnet", "test", "backend/tests/Muhaasib.ConcurrencyTests", "--no-build", "-c", "Release"],
                    parser=parse_trx_or_dotnet_summary,
                )
            )
            results.append(
                run_timed_check(
                    "Tooling Tests (pz-migrate & seed)",
                    ["dotnet", "test", "tools/pz-migrate.Tests", "--no-build", "-c", "Release"],
                    parser=parse_trx_or_dotnet_summary,
                )
            )
            results.append(
                run_timed_check(
                    "Seed Tool Tests",
                    ["dotnet", "test", "tools/seed.Tests", "--no-build", "-c", "Release"],
                    parser=parse_trx_or_dotnet_summary,
                )
            )

        if api_or_app_changed:
            def check_openapi_spec_clean() -> Tuple[bool, str]:
                tracked = run_cmd(
                    ["git", "ls-files", "--error-unmatch", "frontend/src/app/core/api/openapi.json"]
                )
                if tracked.returncode != 0:
                    return False, "frontend/src/app/core/api/openapi.json is not tracked in git"
                diff = run_cmd(
                    [
                        "git",
                        "diff",
                        "--exit-code",
                        "frontend/src/app/core/api/openapi.json",
                    ]
                )
                return (
                    diff.returncode == 0,
                    "OpenAPI spec (openapi.json) up to date"
                    if diff.returncode == 0
                    else "openapi.json has uncommitted drift (run ./backend/src/Muhaasib.Api/generate-client.sh)",
                )

            results.append(
                run_timed_check(
                    "OpenAPI Spec Drift Check",
                    [
                        "bash",
                        "backend/src/Muhaasib.Api/generate-client.sh",
                        "--no-build",
                        "--configuration",
                        "Release",
                    ],
                    extra_check=check_openapi_spec_clean,
                )
            )

    if "frontend" in profiles:
        if api_or_app_changed:
            def check_ts_client_clean() -> Tuple[bool, str]:
                tracked = run_cmd(
                    [
                        "git",
                        "ls-files",
                        "--error-unmatch",
                        "frontend/src/app/core/api/generated-client.ts",
                        "frontend/src/app/core/api/openapi.json",
                    ]
                )
                if tracked.returncode != 0:
                    return False, "generated-client.ts or openapi.json is not tracked in git"
                diff = run_cmd(
                    [
                        "git",
                        "diff",
                        "--exit-code",
                        "frontend/src/app/core/api/generated-client.ts",
                        "frontend/src/app/core/api/openapi.json",
                    ]
                )
                return (
                    diff.returncode == 0,
                    "NSwag TypeScript client & OpenAPI spec up to date"
                    if diff.returncode == 0
                    else "generated-client.ts or openapi.json has uncommitted drift",
                )

            results.append(
                run_timed_check(
                    "OpenAPI TypeScript Client Drift Check",
                    [
                        "bash",
                        "backend/src/Muhaasib.Api/generate-client.sh",
                        "--no-build",
                        "--configuration",
                        "Release",
                        "--with-frontend",
                    ],
                    extra_check=check_ts_client_clean,
                )
            )

        results.append(
            run_timed_check(
                "Frontend Production Build",
                ["npm", "run", "build", "--prefix", "frontend", "--", "--configuration", "production"],
            )
        )
        results.append(
            run_timed_check(
                "Frontend Unit Tests (Vitest)",
                ["npm", "test", "--prefix", "frontend", "--", "--watch=false"],
                parser=parse_vitest_summary,
                env=vitest_extra_env(),
            )
        )
        if not skip_e2e:
            preflight = ensure_local_backing_services(ROOT)
            if not any(r.name == preflight.name for r in results):
                results.append(preflight)
            if preflight.passed:
                results.append(run_local_e2e(ROOT))
    else:
        print(
            "[INFO] Frontend gates skipped (Angular build, Vitest, Playwright E2E, and generated-client.ts "
            "are deferred to Phase 7; pass --with-frontend to include them)."
        )

    if "android" in profiles and (ROOT / "android" / "gradlew").exists():
        results.append(
            run_timed_check(
                "Android Unit Tests & Lint",
                ["./gradlew", "testDebugUnitTest", "lint"],
                cwd=ROOT / "android",
                parser=parse_gradle_summary,
            )
        )

    md = format_proof_markdown(issue_num, gh["title"], g["branch"], g["head"], results, notes=notes)
    md_path = save_proof(issue_num, g["branch"], g["head"], results, md, with_frontend=with_frontend)
    print(md)
    print(f"Saved proof to: {md_path.relative_to(ROOT)}")
    return 0 if all(r.passed for r in results) else 1


def update_tracker_checkbox(tracker_num: int, closed_issue_num: int) -> None:
    """Check off '- [ ] #<N>' to '- [x] #<N>' in the parent tracker issue body."""
    proc = run_cmd(["gh", "issue", "view", str(tracker_num), "--json", "body", "--jq", ".body"], check=True)
    body = proc.stdout
    pattern = re.compile(rf"^(- \[) \]( #{closed_issue_num}\b)", re.M)
    updated, count = pattern.subn(r"\1x]\2", body)
    if count > 0:
        run_cmd(["gh", "issue", "edit", str(tracker_num), "--body-file", "-"], input_text=updated, check=True)


def cmd_prove_and_pr(issue_num: int, merge: bool = False, skip_ci_watch: bool = False) -> int:
    """Publish commit-bound verification proof to GitHub issue #N, open PR, and optionally merge."""
    tracker_num, nodes = load_issue_graph()
    if issue_num not in nodes:
        sys.stderr.write(f"Error: Issue #{issue_num} is not in tools/issue_graph.json.\n")
        return 1

    g = git_info()
    if not g["is_clean"]:
        sys.stderr.write("[REJECTED] Working tree must be clean before posting proof and opening a PR.\n")
        return 1
    if g["branch"] == "main":
        sys.stderr.write("[REJECTED] Cannot open PR from 'main'. Use a feature branch (`start <N>`).\n")
        return 1

    node = nodes[issue_num]
    require_frontend = node.phase >= 7 and "frontend" in node.profiles
    ok, msg, md_path = load_verified_proof(issue_num, g["head"], require_frontend=require_frontend)
    if not ok or md_path is None:
        sys.stderr.write(f"[REJECTED] {msg}\n")
        return 1

    proof_md = md_path.read_text(encoding="utf-8")
    gh_issues = fetch_github_issues()
    title = gh_issues[issue_num]["title"]

    run_cmd(["gh", "issue", "comment", str(issue_num), "--body-file", str(md_path)], check=True)
    run_cmd(["gh", "issue", "edit", str(issue_num), "--add-label", "verified"], check=True)
    run_cmd(["git", "push", "-u", "origin", g["branch"]], check=True)

    existing_pr = run_cmd(
        ["gh", "pr", "list", "--head", g["branch"], "--state", "open", "--json", "number,url"],
        check=True,
    )
    pr_list = json.loads(existing_pr.stdout)
    if pr_list:
        pr_url = pr_list[0]["url"]
        pr_num = str(pr_list[0]["number"])
    else:
        pr_body = (
            f"Closes #{issue_num}\n\n"
            f"## Summary\nImplements #{issue_num} ({title}) per `requirements.md` and `CODING_STANDARDS.md`.\n\n"
            f"{proof_md}"
        )
        pr_proc = run_cmd(
            [
                "gh",
                "pr",
                "create",
                "--base",
                "main",
                "--head",
                g["branch"],
                "--title",
                f"feat(issue-{issue_num}): {title}",
                "--body-file",
                "-",
            ],
            input_text=pr_body,
            check=True,
        )
        pr_url = pr_proc.stdout.strip().splitlines()[-1]
        pr_num = pr_url.rstrip("/").split("/")[-1]

    print(f"[PR READY] {pr_url}")

    if not skip_ci_watch:
        ci = run_cmd(["gh", "pr", "checks", pr_num, "--watch"])
        if ci.returncode != 0:
            sys.stderr.write(f"[CI FAILED] Checks did not pass for PR #{pr_num}:\n{ci.stdout}\n{ci.stderr}\n")
            return 1

    if merge:
        run_cmd(["gh", "pr", "merge", pr_num, "--squash", "--delete-branch"], check=True)
        run_cmd(["gh", "issue", "edit", str(issue_num), "--remove-label", "in-progress"], check=False)
        update_tracker_checkbox(tracker_num, issue_num)
        run_cmd(["git", "checkout", "main"], check=True)
        run_cmd(["git", "pull", "--ff-only", "origin", "main"], check=True)
        print(f"[MERGED & CLOSED] PR #{pr_num} merged; issue #{issue_num} closed and tracker #{tracker_num} updated.")

    return 0


def build_parser() -> argparse.ArgumentParser:
    """Create the CLI argument parser."""
    parser = argparse.ArgumentParser(
        description="Muhaasib Autonomous Issue-Driven Orchestrator & Verifier",
    )
    sub = parser.add_subparsers(dest="command")

    sub.add_parser("doctor", help="Check local SDK, Postgres, and MinIO readiness")
    sub.add_parser("status", help="Show tracker progress, PRs, and next ready issue")

    next_p = sub.add_parser("next", help="Inspect next unblocked issue(s)")
    next_p.add_argument("--json", action="store_true", help="Emit machine-readable JSON")
    next_p.add_argument("--all", action="store_true", help="Show all currently unblocked issues")

    start_p = sub.add_parser("start", help="Create feature branch and mark issue in-progress")
    start_p.add_argument("issue", type=int, help="GitHub issue number")

    blk_p = sub.add_parser("block", help="Pause issue on conflict/logic gap with needs-human label")
    blk_p.add_argument("issue", type=int, help="GitHub issue number")
    blk_p.add_argument("reason", help="Detailed conflict or logic-gap explanation")

    unblk_p = sub.add_parser("unblock", help="Clear needs-human label after resolution")
    unblk_p.add_argument("issue", type=int, help="GitHub issue number")
    unblk_p.add_argument("--note", default="", help="Optional resolution note to comment on issue")

    ver_p = sub.add_parser("verify", help="Run verification gates and save SHA-bound proof")
    ver_p.add_argument("issue", type=int, help="GitHub issue number")
    ver_p.add_argument(
        "--with-frontend",
        action="store_true",
        help="Include dormant Phase 7 frontend build, Vitest, Playwright E2E, and TS client drift checks",
    )
    ver_p.add_argument("--skip-e2e", action="store_true", help="Skip Playwright E2E step")
    ver_p.add_argument("--notes", default="", help="Optional review/implementation notes for proof")

    pr_p = sub.add_parser("prove-and-pr", help="Post proof to issue, open PR, optionally watch CI & merge")
    pr_p.add_argument("issue", type=int, help="GitHub issue number")
    pr_p.add_argument("--merge", action="store_true", help="Merge PR after CI passes and update #1")
    pr_p.add_argument("--skip-ci-watch", action="store_true", help="Do not block waiting on CI checks")

    return parser


def main(argv: Optional[Sequence[str]] = None) -> int:
    """CLI entrypoint."""
    parser = build_parser()
    args = parser.parse_args(argv)

    if not args.command or args.command == "status":
        return cmd_status()
    if args.command == "doctor":
        return cmd_doctor()
    if args.command == "next":
        return cmd_next(as_json=args.json, show_all=args.all)
    if args.command == "start":
        return cmd_start(args.issue)
    if args.command == "block":
        return cmd_block(args.issue, args.reason)
    if args.command == "unblock":
        return cmd_unblock(args.issue, note=args.note)
    if args.command == "verify":
        return cmd_verify(
            args.issue,
            skip_e2e=args.skip_e2e,
            with_frontend=args.with_frontend,
            notes=args.notes,
        )
    if args.command == "prove-and-pr":
        return cmd_prove_and_pr(args.issue, merge=args.merge, skip_ci_watch=args.skip_ci_watch)

    parser.print_help()
    return 1


if __name__ == "__main__":
    sys.exit(main())
