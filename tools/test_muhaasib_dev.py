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
        # O-01/O-02 unblocked with owner's interim defaults (see DECISIONS.md; CA review before filing).
        self.assertEqual(nodes[7].blocked_by_human, ())
        self.assertEqual(nodes[18].blocked_by_human, ())
        # #35 opened under explicit 2026-12-27 Go decision (on-device, human-confirmed, removable module).
        self.assertFalse(nodes[35].later_phase)

    def test_active_issues_exclude_frontend_profile(self) -> None:
        _, nodes = dev.load_issue_graph()
        for node in nodes.values():
            if node.number != 33 and 1 <= node.phase <= 7:
                self.assertNotIn(
                    "frontend",
                    node.profiles,
                    f"Phase {node.phase} issue #{node.number} must not include 'frontend' (deferred to post-pilot)",
                )
        # Android UI parity issues (#82-#94) are promoted to Phase 7 so Android finishes before post-pilot web.
        for android_num in range(82, 95):
            self.assertEqual(nodes[android_num].phase, 7)
            self.assertEqual(nodes[android_num].profiles, ("android",))
        # #14, #29, and #34 exclude frontend; #33 retains historical frontend profile (already closed).
        self.assertNotIn("frontend", nodes[14].profiles)
        self.assertNotIn("frontend", nodes[29].profiles)
        self.assertNotIn("frontend", nodes[34].profiles)
        self.assertIn("frontend", nodes[33].profiles)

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
        gradle_out = "Gradle Test Summary: passed=14, failed=0, skipped=0, total=14"
        self.assertEqual(dev.parse_gradle_summary(gradle_out), "passed=14, failed=0, skipped=0, total=14")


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


class VerifyGatingTests(unittest.TestCase):
    """Test Phase 1-6 frontend gating and --with-frontend opt-in."""

    def test_determine_profiles_excludes_frontend_by_default(self) -> None:
        p1_node = dev.IssueNode(36, 1, 4, "locs", (), (), False, ("backend",))
        p7_node = dev.IssueNode(14, 7, 36, "i18n", (), (), False, ("frontend", "android"))
        changed = [
            ("M", "backend/src/Muhaasib.Api/Program.cs"),
            ("M", "frontend/src/app/core/api/openapi.json"),
            ("M", "frontend/src/app/app.ts"),
        ]
        with mock.patch.object(dev, "changed_files_against", return_value=changed):
            self.assertEqual(dev.determine_profiles(p1_node, with_frontend=False), {"backend"})
            self.assertEqual(dev.determine_profiles(p7_node, with_frontend=False), {"backend", "android"})
            self.assertEqual(dev.determine_profiles(p1_node, with_frontend=True), {"backend", "frontend"})
            self.assertEqual(dev.determine_profiles(p7_node, with_frontend=True), {"backend", "frontend", "android"})

    def test_determine_profiles_ignores_openapi_json_even_with_frontend(self) -> None:
        p1_node = dev.IssueNode(36, 1, 4, "locs", (), (), False, ("backend",))
        changed = [("M", "frontend/src/app/core/api/openapi.json")]
        with mock.patch.object(dev, "changed_files_against", return_value=changed):
            self.assertEqual(dev.determine_profiles(p1_node, with_frontend=False), {"backend"})

    def test_cmd_verify_skips_frontend_by_default_and_checks_openapi_spec(self) -> None:
        nodes = {36: dev.IssueNode(36, 1, 4, "locs", (), (), False, ("backend",))}
        gh = {36: {"title": "Test issue"}}
        changed = [("M", "backend/src/Muhaasib.Api/Controllers/SalesController.cs")]
        recorded: list[tuple[str, list[str]]] = []

        def fake_timed(name, cmd, cwd=None, parser=None, extra_check=None, env=None):
            recorded.append((name, list(cmd)))
            return dev.CheckResult(name, " ".join(cmd), True, 0.1, "ok")

        with (
            mock.patch.object(dev, "load_issue_graph", return_value=(1, nodes)),
            mock.patch.object(dev, "fetch_github_issues", return_value=gh),
            mock.patch.object(dev, "git_info", return_value={"branch": "feat/test", "head": "abc", "is_clean": True}),
            mock.patch.object(dev, "changed_files_against", return_value=changed),
            mock.patch.object(dev, "scan_forbidden_patterns", return_value=dev.CheckResult("Guardrails", "scan", True, 0.1, "ok")),
            mock.patch.object(dev, "check_migration_immutability", return_value=dev.CheckResult("Mig", "diff", True, 0.1, "ok")),
            mock.patch.object(dev, "check_application_layering", return_value=dev.CheckResult("Layer", "csproj", True, 0.1, "ok")),
            mock.patch.object(dev, "ensure_local_backing_services", return_value=dev.CheckResult("Preflight", "tcp", True, 0.1, "ok")),
            mock.patch.object(dev, "run_timed_check", side_effect=fake_timed),
            mock.patch.object(dev, "run_local_e2e", return_value=dev.CheckResult("Playwright E2E Smoke", "pw", True, 0.1, "ok")) as mock_e2e,
            mock.patch.object(dev, "save_proof", return_value=dev.ROOT / ".muhaasib/proofs/issue-36.md"),
        ):
            rc = dev.cmd_verify(36, with_frontend=False)
            self.assertEqual(rc, 0)
            recorded_map_no_fe = dict(recorded)
            self.assertIn("OpenAPI Spec Drift Check", recorded_map_no_fe)
            self.assertEqual(
                recorded_map_no_fe["OpenAPI Spec Drift Check"],
                [
                    "bash",
                    "backend/src/Muhaasib.Api/generate-client.sh",
                    "--no-build",
                    "--configuration",
                    "Release",
                ],
            )
            self.assertNotIn("Frontend Production Build", recorded_map_no_fe)
            self.assertNotIn("Frontend Unit Tests (Vitest)", recorded_map_no_fe)
            self.assertNotIn("OpenAPI TypeScript Client Drift Check", recorded_map_no_fe)
            mock_e2e.assert_not_called()

            recorded.clear()
            rc_fe = dev.cmd_verify(36, with_frontend=True)
            self.assertEqual(rc_fe, 0)
            recorded_map = dict(recorded)
            self.assertIn("OpenAPI Spec Drift Check", recorded_map)
            self.assertIn("OpenAPI TypeScript Client Drift Check", recorded_map)
            self.assertEqual(
                recorded_map["OpenAPI TypeScript Client Drift Check"],
                [
                    "bash",
                    "backend/src/Muhaasib.Api/generate-client.sh",
                    "--no-build",
                    "--configuration",
                    "Release",
                    "--with-frontend",
                ],
            )
            self.assertIn("Frontend Production Build", recorded_map)
            self.assertIn("Frontend Unit Tests (Vitest)", recorded_map)
            mock_e2e.assert_called_once()

    def test_load_verified_proof_requires_frontend_for_phase_7_frontend_issues(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            orig_dir = dev.PROOFS_DIR
            try:
                dev.PROOFS_DIR = Path(tmp)
                results = [dev.CheckResult("Build", "dotnet build", True, 1.2, "exit 0")]
                md = dev.format_proof_markdown(14, "Localization", "feat/issue-14", "abc123", results)
                dev.save_proof(14, "feat/issue-14", "abc123", results, md, with_frontend=False)

                ok_no_fe, msg, _ = dev.load_verified_proof(14, "abc123", require_frontend=True)
                self.assertFalse(ok_no_fe)
                self.assertIn("--with-frontend", msg)

                dev.save_proof(14, "feat/issue-14", "abc123", results, md, with_frontend=True)
                ok_fe, _, _ = dev.load_verified_proof(14, "abc123", require_frontend=True)
                self.assertTrue(ok_fe)
            finally:
                dev.PROOFS_DIR = orig_dir

    def test_build_env_detects_jdk_and_android_sdk_when_unset(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            fake_home = Path(tmp)
            javac_path = fake_home / ".jdks" / "jdk-21.0.5" / "bin" / "javac"
            javac_path.parent.mkdir(parents=True)
            javac_path.write_text("", encoding="utf-8")
            sdk_path = fake_home / "Android" / "Sdk"
            sdk_path.mkdir(parents=True)
            with (
                mock.patch.dict(os.environ, {"PATH": "/usr/bin"}, clear=True),
                mock.patch.object(Path, "home", return_value=fake_home),
                mock.patch.object(dev.shutil, "which", return_value="/usr/bin/docker"),
            ):
                env = dev.build_env()
                self.assertEqual(env["JAVA_HOME"], str(fake_home / ".jdks" / "jdk-21.0.5"))
                self.assertEqual(env["ANDROID_HOME"], str(sdk_path))

    def test_build_env_detects_vendor_named_jdk_directories(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            fake_home = Path(tmp)
            temurin = fake_home / ".jdks" / "temurin-21.0.5" / "bin" / "javac"
            corretto = fake_home / ".jdks" / "corretto-17.0.12" / "bin" / "javac"
            temurin.parent.mkdir(parents=True)
            corretto.parent.mkdir(parents=True)
            temurin.write_text("", encoding="utf-8")
            corretto.write_text("", encoding="utf-8")
            with (
                mock.patch.dict(os.environ, {"PATH": "/usr/bin"}, clear=True),
                mock.patch.object(Path, "home", return_value=fake_home),
                mock.patch.object(dev.shutil, "which", return_value="/usr/bin/docker"),
            ):
                env = dev.build_env()
                self.assertEqual(env["JAVA_HOME"], str(fake_home / ".jdks" / "temurin-21.0.5"))

    def test_build_env_skips_unsupported_jdk_versions(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            fake_home = Path(tmp)
            for name in ("jdk-11.0.2", "jdk-11.0.21", "temurin-24.0.1"):
                javac_unsupported = fake_home / ".jdks" / name / "bin" / "javac"
                javac_unsupported.parent.mkdir(parents=True)
                javac_unsupported.write_text("", encoding="utf-8")
            with (
                mock.patch.dict(os.environ, {"PATH": "/usr/bin"}, clear=True),
                mock.patch.object(Path, "home", return_value=fake_home),
                mock.patch.object(dev.shutil, "which", return_value="/usr/bin/docker"),
            ):
                env = dev.build_env()
                self.assertNotIn("JAVA_HOME", env)


if __name__ == "__main__":
    unittest.main()
