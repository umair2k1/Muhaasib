#!/usr/bin/env python3
"""Unit tests for tools/muhaasib_dev.py and tools/issue_graph.json."""

from __future__ import annotations

import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))
import muhaasib_dev as dev  # noqa: E402


class IssueGraphTests(unittest.TestCase):
    """Validate the checked-in issue dependency DAG and ready-selection logic."""

    def test_checked_in_issue_graph_is_valid_and_acyclic(self) -> None:
        tracker, nodes = dev.load_issue_graph()
        self.assertEqual(tracker, 1)
        self.assertIn(2, nodes)
        self.assertIn(36, nodes)
        self.assertIn(42, nodes)
        self.assertTrue(nodes[7].blocked_by_human)
        self.assertTrue(nodes[18].blocked_by_human)
        self.assertTrue(nodes[35].later_phase)

    def test_validate_issue_graph_rejects_cycles(self) -> None:
        cyclic = {
            10: dev.IssueNode(10, 1, 1, "a", (11,), (), False, ("backend",)),
            11: dev.IssueNode(11, 1, 2, "b", (10,), (), False, ("backend",)),
        }
        with self.assertRaises(ValueError):
            dev.validate_issue_graph(cyclic)

    def test_select_ready_issues_respects_dependencies_and_blockers(self) -> None:
        nodes = {
            2: dev.IssueNode(2, 0, 1, "cleanup", (), (), False, ("frontend",)),
            37: dev.IssueNode(37, 0, 2, "domain", (2,), (), False, ("backend",)),
            7: dev.IssueNode(7, 3, 20, "gst", (), ("O-01",), False, ("backend",)),
            35: dev.IssueNode(35, 7, 40, "ocr", (), (), True, ("android",)),
        }
        gh = {
            2: {"number": 2, "state": "OPEN", "labels": []},
            37: {"number": 37, "state": "OPEN", "labels": []},
            7: {"number": 7, "state": "OPEN", "labels": [{"name": "needs-human"}]},
            35: {"number": 35, "state": "OPEN", "labels": [{"name": "later-phase"}]},
        }
        ready, blocked = dev.select_ready_issues(nodes, gh)
        self.assertEqual([n.number for n in ready], [2])
        blocked_map = {n.number: reason for n, reason in blocked}
        self.assertIn("waiting on dependencies: #2", blocked_map[37])
        self.assertIn("needs-human", blocked_map[7])
        self.assertEqual(blocked_map[35], "later-phase")

        # Closing #2 unblocks #37
        gh[2]["state"] = "CLOSED"
        ready_after, _ = dev.select_ready_issues(nodes, gh)
        self.assertEqual([n.number for n in ready_after], [37])


class GuardrailTests(unittest.TestCase):
    """Test forbidden pattern detection, migration immutability, and proof SHA binding."""

    def test_scan_forbidden_patterns_catches_stubs_floats_and_repairs(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            domain_dir = root / "backend" / "src" / "Muhaasib.Domain"
            api_dir = root / "backend" / "src" / "Muhaasib.Api"
            mig_dir = root / "backend" / "src" / "Muhaasib.Infrastructure" / "Migrations"
            fe_dir = root / "frontend" / "src" / "app"
            for d in (domain_dir, api_dir, mig_dir, fe_dir):
                d.mkdir(parents=True, exist_ok=True)

            # Allowed comment with double & historical migration with Repairs
            (domain_dir / "Money.cs").write_text("// avoid double\npublic decimal Amount { get; }\n", encoding="utf-8")
            (mig_dir / "001_Repairs.cs").write_text("public class RepairsMig {}\n", encoding="utf-8")
            clean_res = dev.scan_forbidden_patterns(root, check_repairs=True)
            self.assertTrue(clean_res.passed, clean_res.output_excerpt)

            # Violations: float in Domain, TODO in Api, repairs in frontend
            (domain_dir / "Bad.cs").write_text("public class Bad { public double Price { get; set; } }\n", encoding="utf-8")
            (api_dir / "BadCtrl.cs").write_text("// TODO fix later\n", encoding="utf-8")
            (fe_dir / "nav.ts").write_text("const link = '/repairs';\n", encoding="utf-8")
            bad_res = dev.scan_forbidden_patterns(root, check_repairs=True)
            self.assertFalse(bad_res.passed)
            self.assertIn("Bad.cs", bad_res.output_excerpt)
            self.assertIn("BadCtrl.cs", bad_res.output_excerpt)
            self.assertIn("nav.ts", bad_res.output_excerpt)

    def test_migration_immutability_rejects_edits_to_applied_migrations(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            mig_dir = root / "backend" / "src" / "Muhaasib.Infrastructure" / "Migrations"
            mig_dir.mkdir(parents=True)
            existing = mig_dir / "001_Init.cs"
            snapshot = mig_dir / "MuhaasibDbContextModelSnapshot.cs"
            existing.write_text("class Init {}\n", encoding="utf-8")
            snapshot.write_text("class Snap {}\n", encoding="utf-8")

            def git(*args: str) -> None:
                subprocess.run(["git", *args], cwd=root, check=True, capture_output=True, text=True)

            git("init", "-b", "main")
            git("config", "user.email", "test@muhaasib.local")
            git("config", "user.name", "Tester")
            git("add", ".")
            git("commit", "-m", "init")
            git("branch", "base-ref")
            git("checkout", "-b", "feat/issue-99")

            # Adding a new migration + updating snapshot is allowed
            (mig_dir / "002_New.cs").write_text("class NewMig {}\n", encoding="utf-8")
            snapshot.write_text("class Snap { /* updated */ }\n", encoding="utf-8")
            git("add", ".")
            git("commit", "-m", "add new migration")
            res_ok = dev.check_migration_immutability(root, base_ref="base-ref")
            self.assertTrue(res_ok.passed, res_ok.output_excerpt)

            # Modifying an existing applied migration fails
            existing.write_text("class Init { /* edited */ }\n", encoding="utf-8")
            git("add", ".")
            git("commit", "-m", "bad edit")
            res_bad = dev.check_migration_immutability(root, base_ref="base-ref")
            self.assertFalse(res_bad.passed)
            self.assertIn("001_Init.cs", res_bad.output_excerpt)

    def test_proof_validation_rejects_stale_sha(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            orig_dir = dev.PROOFS_DIR
            try:
                dev.PROOFS_DIR = Path(tmp)
                results = [dev.CheckResult("Build", "dotnet build", True, 1.2, "exit 0")]
                md = dev.format_proof_markdown(36, "Test issue", "feat/issue-36", "abc123", results)
                dev.save_proof(36, "feat/issue-36", "abc123", results, md)

                ok, _, _ = dev.load_verified_proof(36, "abc123")
                self.assertTrue(ok)

                stale, msg, _ = dev.load_verified_proof(36, "def456")
                self.assertFalse(stale)
                self.assertIn("does not match HEAD", msg)
            finally:
                dev.PROOFS_DIR = orig_dir

    def test_parsers_extract_dotnet_vitest_and_playwright_counts(self) -> None:
        dotnet_out = "Passed!  - Failed:     0, Passed:   210, Skipped:     0, Total:   210, Duration: 2 s"
        self.assertEqual(dev.parse_trx_or_dotnet_summary(dotnet_out), "passed=210, failed=0, skipped=0, total=210")
        vitest_out = " Test Files  61 passed (61)\n      Tests  197 passed (197)"
        self.assertEqual(dev.parse_vitest_summary(vitest_out), "197 passed (197)")
        pw_out = "  14 passed (28.4s)"
        self.assertEqual(dev.parse_playwright_summary(pw_out), "14 passed (28.4s)")


class PodmanRuntimeHelpersTests(unittest.TestCase):
    """Test Podman socket fallback, environment wiring, and Postgres container lookup."""

    def test_build_env_sets_podman_docker_host_and_disables_ryuk_when_docker_absent(self) -> None:
        base_env = {"PATH": "/usr/bin"}
        with (
            mock.patch.dict(os.environ, base_env, clear=True),
            mock.patch.object(dev.shutil, "which", return_value=None),
            mock.patch.object(dev, "podman_socket_uri", return_value="unix:///run/user/1000/podman/podman.sock"),
        ):
            env = dev.build_env()
            self.assertEqual(env["DOCKER_HOST"], "unix:///run/user/1000/podman/podman.sock")
            self.assertEqual(env["TESTCONTAINERS_RYUK_DISABLED"], "true")

    def test_build_env_preserves_explicit_docker_host(self) -> None:
        base_env = {"PATH": "/usr/bin", "DOCKER_HOST": "tcp://127.0.0.1:2375"}
        with (
            mock.patch.dict(os.environ, base_env, clear=True),
            mock.patch.object(dev.shutil, "which", return_value=None),
            mock.patch.object(dev, "podman_socket_uri") as mock_sock,
        ):
            env = dev.build_env()
            self.assertEqual(env["DOCKER_HOST"], "tcp://127.0.0.1:2375")
            self.assertNotIn("TESTCONTAINERS_RYUK_DISABLED", env)
            mock_sock.assert_not_called()

    def test_podman_socket_uri_detects_or_starts_user_socket(self) -> None:
        with (
            mock.patch.object(dev.sys, "platform", "linux"),
            mock.patch.object(dev.os, "getuid", return_value=1234, create=True),
            mock.patch.object(Path, "exists", side_effect=[False, True]),
            mock.patch.object(dev.shutil, "which", side_effect=lambda name: f"/usr/bin/{name}"),
            mock.patch.object(dev.subprocess, "run") as mock_run,
        ):
            uri = dev.podman_socket_uri()
            self.assertEqual(uri, "unix:///run/user/1234/podman/podman.sock")
            mock_run.assert_called_once()

    def test_find_running_pg_container_prefers_known_names_then_fallback(self) -> None:
        proc_pref = subprocess.CompletedProcess(
            ["podman", "ps"], 0, stdout="other-postgres\nmuhaasib-test-postgres\n", stderr=""
        )
        with mock.patch.object(dev, "run_cmd", return_value=proc_pref):
            self.assertEqual(dev.find_running_pg_container("podman"), "muhaasib-test-postgres")

        proc_fallback = subprocess.CompletedProcess(["podman", "ps"], 0, stdout="minio\nlocal-postgres-db\n", stderr="")
        with mock.patch.object(dev, "run_cmd", return_value=proc_fallback):
            self.assertEqual(dev.find_running_pg_container("podman"), "local-postgres-db")

        proc_fail = subprocess.CompletedProcess(["podman", "ps"], 1, stdout="", stderr="err")
        with mock.patch.object(dev, "run_cmd", return_value=proc_fail):
            self.assertIsNone(dev.find_running_pg_container("podman"))

    def test_vitest_extra_env_appends_webstorage_opt_out_on_node_25_plus(self) -> None:
        dev.node_requires_webstorage_disable.cache_clear()
        with (
            mock.patch.dict(os.environ, {"PATH": "/usr/bin", "NODE_OPTIONS": "--max-old-space-size=4096"}, clear=True),
            mock.patch.object(dev.shutil, "which", return_value="/usr/bin/node"),
            mock.patch.object(dev, "node_requires_webstorage_disable", return_value=True),
        ):
            self.assertEqual(
                dev.vitest_extra_env(),
                {"NODE_OPTIONS": "--max-old-space-size=4096 --no-experimental-webstorage"},
            )


if __name__ == "__main__":
    unittest.main()
