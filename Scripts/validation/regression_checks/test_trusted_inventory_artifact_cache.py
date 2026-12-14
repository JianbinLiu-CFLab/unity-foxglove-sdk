"""Behavioral and adversarial tests for trusted-base inventory artifact caching."""

from __future__ import annotations

import hashlib
import io
import json
from pathlib import Path
import subprocess
import sys
import tarfile
import tempfile
import unittest
from unittest import mock
import urllib.request
import zipfile

from Scripts.validation import source_text_inventory as scanner
from Scripts.validation import source_text_inventory_ratchet as ratchet
from Scripts.validation import source_text_inventory_report as report
from Scripts.validation import trusted_inventory_artifact_cache as cache
from .test_source_text_inventory_semantics import _FixtureSupport

REPO_ROOT = Path(__file__).resolve().parents[3]
REPO_NAME = "JianbinLiu-CFLab/unity-foxglove-sdk"
WORKFLOW_PATH = ".github/workflows/dotnet-tests.yml"
JOB_NAME = "Linux: source-text inventory"
REVISION = "e2f6939049bd3fbec99a98c16ab75ccdbdc4ad7c"
CHECKER_SHA = "a" * 64


def _sample_rows() -> list[dict[str, object]]:
    """Build deterministic sample inventory rows matching write_report's schema."""
    return [
        {
            "file": "Packages/dev.unity2foxglove.sdk/Tests/Runtime/SampleValidation.cs",
            "line": 42,
            "label": "sample check",
            "validation_flag": "--sample",
            "dispatch": "Ci|true|Validate",
            "parser_version": "2",
            "class": "C",
            "target": "Packages/dev.unity2foxglove.sdk/Runtime/Sample.cs",
            "unresolved_reason": "",
            "xunit_coverage": "",
            "token": 'Check(source.Contains("Sample"));',
            "assertion_signature": 'Check(source.Contains("Sample"))',
            "reader_signature": "ReadRequiredRepoText",
            "checked_expression": 'source.Contains("Sample")',
            "assertion_context": "checked",
            "assertion_literal": "Sample",
            "assertion_polarity": "Check",
            "harness_signature": "h1",
            "legacy_harness_signature": "lh1",
            "comment_only": False,
            "reachability": "always",
            "call_path": "Validate",
            "call_binding": "exact",
        }
    ]


def _build_valid_zip(
    revision: str = REVISION,
    checker_sha: str = CHECKER_SHA,
    *,
    include_manifest: bool = True,
    manifest_override: dict[str, object] | None = None,
    csv_override: bytes | None = None,
    summary_override: bytes | None = None,
    extra_entries: list[tuple[zipfile.ZipInfo | str, bytes]] | None = None,
) -> bytes:
    """Create an in-memory artifact ZIP matching upload-artifact's directory structure."""
    with tempfile.TemporaryDirectory() as directory:
        inv_dir = Path(directory) / "source-text-inventory"
        report.write_report(_sample_rows(), inv_dir)
        manifest = cache.write_cache_manifest(inv_dir, revision, checker_sha)
        csv_bytes = csv_override if csv_override is not None else (inv_dir / cache.CSV_FILENAME).read_bytes()
        summary_bytes = (
            summary_override if summary_override is not None else (inv_dir / cache.SUMMARY_FILENAME).read_bytes()
        )
        if manifest_override is not None:
            manifest = {**manifest, **manifest_override}
        manifest_bytes = (json.dumps(manifest, indent=2, sort_keys=True) + "\n").encode("utf-8")

    buf = io.BytesIO()
    with zipfile.ZipFile(buf, mode="w", compression=zipfile.ZIP_DEFLATED) as archive:
        archive.writestr(cache.ARTIFACT_PREFIX + cache.CSV_FILENAME, csv_bytes)
        archive.writestr(cache.ARTIFACT_PREFIX + cache.SUMMARY_FILENAME, summary_bytes)
        if include_manifest:
            archive.writestr(cache.ARTIFACT_PREFIX + cache.MANIFEST_FILENAME, manifest_bytes)
        for name_or_info, data in extra_entries or ():
            archive.writestr(name_or_info, data)
    return buf.getvalue()


class _FakeGitHubClient(cache.GitHubArtifactApiClient):
    """In-memory GitHub API fake that preserves URL allowlist checks without network calls."""

    def __init__(
        self,
        responses: dict[str, dict[str, object]],
        zips: dict[str, bytes],
    ):
        """Initialize the fake with route payloads and artifact ZIP blobs."""
        super().__init__(token="fake-token")
        self._responses = responses
        self._zips = zips

    def get_json(self, path_and_query: str) -> dict[str, object]:
        """Return the canned JSON payload for path_and_query."""
        if path_and_query not in self._responses:
            raise cache.CacheMissError(f"unexpected_path:{path_and_query}")
        return self._responses[path_and_query]

    def _fetch_bytes(self, url: str, max_bytes: int, accept: str) -> bytes:
        """Return canned ZIP bytes after verifying URL bounds."""
        if url not in self._zips:
            raise cache.CacheMissError("http_404")
        data = self._zips[url]
        if len(data) > max_bytes:
            raise cache.CacheMissError("response_too_large")
        return data


def _make_run(
    run_id: int = 101,
    *,
    event: str = "push",
    head_branch: str = "main",
    head_sha: str = REVISION,
    path: str = WORKFLOW_PATH,
    repo: str = REPO_NAME,
    head_repo: str = REPO_NAME,
    created_at: str = "2026-12-14T08:00:00Z",
) -> dict[str, object]:
    """Build a GitHub Actions workflow run dictionary."""
    return {
        "id": run_id,
        "event": event,
        "head_branch": head_branch,
        "head_sha": head_sha,
        "path": path,
        "created_at": created_at,
        "repository": {"full_name": repo},
        "head_repository": {"full_name": head_repo},
    }


def _make_job(
    *,
    name: str = JOB_NAME,
    status: str = "completed",
    conclusion: str = "success",
    head_sha: str = REVISION,
    started_at: str = "2026-12-14T08:01:00Z",
    completed_at: str = "2026-12-14T08:06:00Z",
) -> dict[str, object]:
    """Build a GitHub Actions job dictionary."""
    return {
        "name": name,
        "status": status,
        "conclusion": conclusion,
        "head_sha": head_sha,
        "started_at": started_at,
        "completed_at": completed_at,
    }


def _make_artifact(
    run_id: int = 101,
    artifact_id: int = 555,
    *,
    name: str | None = None,
    expired: bool = False,
    size_in_bytes: int = 1024,
    head_sha: str = REVISION,
    head_branch: str = "main",
    created_at: str = "2026-12-14T08:05:50Z",
    download_url: str | None = None,
) -> dict[str, object]:
    """Build a GitHub Actions artifact dictionary."""
    return {
        "id": artifact_id,
        "name": name if name is not None else f"source-text-inventory-{run_id}",
        "expired": expired,
        "size_in_bytes": size_in_bytes,
        "created_at": created_at,
        "archive_download_url": (
            download_url
            if download_url is not None
            else f"https://api.github.com/repos/{REPO_NAME}/actions/artifacts/{artifact_id}/zip"
        ),
        "workflow_run": {
            "id": run_id,
            "head_sha": head_sha,
            "head_branch": head_branch,
        },
    }


def _runs_route() -> str:
    """Return the exact workflow runs query path used by restore_trusted_base_inventory."""
    return (
        f"/repos/{REPO_NAME}/actions/workflows/dotnet-tests.yml/runs"
        f"?event=push&branch=main&head_sha={REVISION}&per_page=20"
    )


class TrustedInventoryArtifactCacheTests(_FixtureSupport, unittest.TestCase):
    """Exercise trusted-base inventory cache roundtrips and adversarial rejection cases."""

    def test_expected_csv_header_matches_real_inventory_report_writer(self) -> None:
        """Keep EXPECTED_CSV_FIELDS synchronized with source_text_inventory_report.write_report."""
        with tempfile.TemporaryDirectory() as directory:
            out = Path(directory)
            report.write_report(_sample_rows(), out)
            first_line = (out / cache.CSV_FILENAME).read_text(encoding="utf-8").splitlines()[0]
            self.assertEqual(cache.EXPECTED_CSV_FIELDS, tuple(first_line.split(",")))

    def test_roundtrip_restore_loads_cleanly_with_ratchet_reader(self) -> None:
        """A verified main push artifact restores byte-identical files readable by _load_inventory_report."""
        zip_bytes = _build_valid_zip()
        artifact = _make_artifact()
        client = _FakeGitHubClient(
            responses={
                _runs_route(): {"workflow_runs": [_make_run()]},
                f"/repos/{REPO_NAME}/actions/runs/101/jobs?per_page=100&page=1": {"jobs": [_make_job()]},
                f"/repos/{REPO_NAME}/actions/runs/101/artifacts?per_page=100&page=1": {
                    "artifacts": [artifact]
                },
            },
            zips={str(artifact["archive_download_url"]): zip_bytes},
        )
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory) / "trusted"
            hit = cache.restore_trusted_base_inventory(
                repository=REPO_NAME,
                workflow_path=WORKFLOW_PATH,
                branch="main",
                job_name=JOB_NAME,
                revision=REVISION,
                checker_sha256=CHECKER_SHA,
                output=output,
                client=client,
            )
            self.assertEqual(101, hit["run_id"])
            self.assertEqual(1, hit["row_count"])
            self.assertEqual(
                {cache.CSV_FILENAME, cache.SUMMARY_FILENAME},
                {item.name for item in output.iterdir()},
            )
            restored_rows = ratchet._load_inventory_report(output)
            self.assertEqual(1, len(restored_rows))
            self.assertEqual(42, restored_rows[0]["line"])
            self.assertIs(False, restored_rows[0]["comment_only"])

    def test_hostile_run_provenance_variants_are_rejected(self) -> None:
        """Reject PR runs, non-main branches, forks, wrong workflows, and mismatched SHAs."""
        cases = (
            ("pull_request_event", _make_run(event="pull_request")),
            ("workflow_dispatch_event", _make_run(event="workflow_dispatch")),
            ("feature_branch", _make_run(head_branch="feature/evil")),
            ("wrong_workflow_path", _make_run(path=".github/workflows/other.yml")),
            ("fork_head_repo", _make_run(head_repo="attacker/unity-foxglove-sdk")),
            ("mismatched_sha", _make_run(head_sha="b" * 40)),
        )
        for label, bad_run in cases:
            with self.subTest(case=label), tempfile.TemporaryDirectory() as directory:
                client = _FakeGitHubClient(responses={_runs_route(): {"workflow_runs": [bad_run]}}, zips={})
                with self.assertRaises(cache.CacheMissError) as ctx:
                    cache.restore_trusted_base_inventory(
                        repository=REPO_NAME,
                        workflow_path=WORKFLOW_PATH,
                        branch="main",
                        job_name=JOB_NAME,
                        revision=REVISION,
                        checker_sha256=CHECKER_SHA,
                        output=Path(directory) / "trusted",
                        client=client,
                    )
                self.assertEqual("no_matching_main_push_run", str(ctx.exception))

    def test_failed_job_and_stale_or_untrusted_artifacts_are_rejected(self) -> None:
        """Reject failed jobs, stale pre-attempt artifacts, expired artifacts, and off-repo URLs."""
        valid_zip = _build_valid_zip()
        cases = (
            ("failed_job", _make_job(conclusion="failure"), _make_artifact(), "job_not_successful"),
            ("incomplete_job", _make_job(status="in_progress", conclusion=None), _make_artifact(), "job_not_successful"),
            ("stale_artifact_before_job_start", _make_job(), _make_artifact(created_at="2026-12-14T08:00:30Z"), "artifact_not_found"),
            ("expired_artifact", _make_job(), _make_artifact(expired=True), "artifact_not_found"),
            ("wrong_artifact_run_id", _make_job(), {**_make_artifact(), "workflow_run": {"id": 999, "head_sha": REVISION, "head_branch": "main"}}, "artifact_not_found"),
            (
                "off_repo_download_url",
                _make_job(),
                _make_artifact(download_url="https://evil.example/artifacts/555/zip"),
                "unexpected_artifact_download_url",
            ),
        )
        for label, job, artifact, expected_reason in cases:
            with self.subTest(case=label), tempfile.TemporaryDirectory() as directory:
                output = Path(directory) / "trusted"
                client = _FakeGitHubClient(
                    responses={
                        _runs_route(): {"workflow_runs": [_make_run()]},
                        f"/repos/{REPO_NAME}/actions/runs/101/jobs?per_page=100&page=1": {"jobs": [job]},
                        f"/repos/{REPO_NAME}/actions/runs/101/artifacts?per_page=100&page=1": {
                            "artifacts": [artifact]
                        },
                    },
                    zips={str(artifact["archive_download_url"]): valid_zip},
                )
                with self.assertRaises(cache.CacheMissError) as ctx:
                    cache.restore_trusted_base_inventory(
                        repository=REPO_NAME,
                        workflow_path=WORKFLOW_PATH,
                        branch="main",
                        job_name=JOB_NAME,
                        revision=REVISION,
                        checker_sha256=CHECKER_SHA,
                        output=output,
                        client=client,
                    )
                self.assertEqual(expected_reason, str(ctx.exception))
                self.assertFalse(output.exists())

    def test_hostile_manifest_and_zip_payloads_are_rejected(self) -> None:
        """Reject unsigned zips, SHA mismatches, revision/checker drift, path traversal, duplicates, and symlinks."""
        symlink_info = zipfile.ZipInfo(cache.ARTIFACT_PREFIX + cache.CSV_FILENAME)
        symlink_info.external_attr = 0o120777 << 16

        buf_dup = io.BytesIO()
        with zipfile.ZipFile(buf_dup, mode="w") as zf:
            zf.writestr(cache.ARTIFACT_PREFIX + cache.CSV_FILENAME, b"first")
            zf.writestr(cache.ARTIFACT_PREFIX + cache.CSV_FILENAME, b"second")

        buf_symlink = io.BytesIO()
        with zipfile.ZipFile(buf_symlink, mode="w") as zf:
            zf.writestr(symlink_info, b"/etc/passwd")
            zf.writestr(cache.ARTIFACT_PREFIX + cache.SUMMARY_FILENAME, b"# Summary\n")
            zf.writestr(cache.ARTIFACT_PREFIX + cache.MANIFEST_FILENAME, b"{}")

        cases = (
            ("missing_manifest", _build_valid_zip(include_manifest=False), "missing_manifest_or_report"),
            ("revision_mismatch", _build_valid_zip(manifest_override={"revision": "c" * 40}), "manifest_revision_mismatch"),
            ("checker_mismatch", _build_valid_zip(manifest_override={"checker_sha256": "d" * 64}), "manifest_checker_mismatch"),
            ("csv_tampered", _build_valid_zip(csv_override=b"tampered\n"), "csv_sha256_mismatch"),
            ("summary_tampered", _build_valid_zip(summary_override=b"tampered\n"), "summary_sha256_mismatch"),
            ("row_count_mismatch", _build_valid_zip(manifest_override={"row_count": 999}), "manifest_row_count_mismatch"),
            ("schema_version_mismatch", _build_valid_zip(manifest_override={"schema_version": 2}), "unsupported_manifest_schema"),
            ("path_traversal", _build_valid_zip(extra_entries=[("source-text-inventory/../../evil.py", b"x")]), "unsafe_zip_member_path"),
            ("duplicate_member", buf_dup.getvalue(), "duplicate_zip_member"),
            ("symlink_member", buf_symlink.getvalue(), "zip_symlink_rejected"),
        )
        for label, bad_zip, expected_reason in cases:
            with self.subTest(case=label):
                with self.assertRaises(cache.CacheMissError) as ctx:
                    cache._extract_verified_artifact_members(bad_zip, REVISION, CHECKER_SHA)
                self.assertEqual(expected_reason, str(ctx.exception))

    def test_redirect_handler_strips_credentials_off_api_host_and_blocks_http(self) -> None:
        """Never forward Authorization/Cookie to Azure blob redirects and reject HTTP downgrades."""
        handler = cache._SafeHttpsRedirectHandler("api.github.com")
        original = urllib.request.Request(
            f"https://api.github.com/repos/{REPO_NAME}/actions/artifacts/555/zip",
            headers={
                "Authorization": "Bearer secret-token",
                "Proxy-Authorization": "Basic abc",
                "Cookie": "session=xyz",
                "Accept": "application/vnd.github+json",
            },
        )
        redirected = handler.redirect_request(
            original,
            None,
            302,
            "Found",
            {},
            "https://productionresultssa0.blob.core.windows.net/blob?sig=abc",
        )
        self.assertIsNotNone(redirected)
        assert redirected is not None
        all_header_keys = {
            key.lower()
            for mapping in (redirected.headers, redirected.unredirected_hdrs)
            for key in mapping
        }
        self.assertNotIn("authorization", all_header_keys)
        self.assertNotIn("proxy-authorization", all_header_keys)
        self.assertNotIn("cookie", all_header_keys)

        with self.assertRaises(cache.CacheMissError) as ctx:
            handler.redirect_request(
                original,
                None,
                302,
                "Found",
                {},
                "http://productionresultssa0.blob.core.windows.net/blob?sig=abc",
            )
        self.assertEqual("unsafe_redirect_url", str(ctx.exception))

    def test_restore_skips_newer_failed_run_and_uses_valid_older_main_push_run(self) -> None:
        """Fall through from a newer failed main run to a verified earlier run at the same SHA."""
        valid_zip = _build_valid_zip()
        artifact = _make_artifact(run_id=100, artifact_id=500)
        client = _FakeGitHubClient(
            responses={
                _runs_route(): {
                    "workflow_runs": [
                        _make_run(run_id=102, created_at="2026-12-14T09:00:00Z"),
                        _make_run(run_id=100, created_at="2026-12-14T08:00:00Z"),
                    ]
                },
                f"/repos/{REPO_NAME}/actions/runs/102/jobs?per_page=100&page=1": {
                    "jobs": [_make_job(conclusion="failure")]
                },
                f"/repos/{REPO_NAME}/actions/runs/100/jobs?per_page=100&page=1": {
                    "jobs": [_make_job(conclusion="success")]
                },
                f"/repos/{REPO_NAME}/actions/runs/100/artifacts?per_page=100&page=1": {
                    "artifacts": [artifact]
                },
            },
            zips={str(artifact["archive_download_url"]): valid_zip},
        )
        with tempfile.TemporaryDirectory() as directory:
            hit = cache.restore_trusted_base_inventory(
                repository=REPO_NAME,
                workflow_path=WORKFLOW_PATH,
                branch="main",
                job_name=JOB_NAME,
                revision=REVISION,
                checker_sha256=CHECKER_SHA,
                output=Path(directory) / "trusted",
                client=client,
            )
            self.assertEqual(100, hit["run_id"])

    def test_workflow_isolates_trusted_cache_helper_and_preserves_checker_glob(self) -> None:
        """Workflow must run restore only from trusted base, scrub GITHUB_TOKEN, and keep checker glob untouched."""
        helper_path = REPO_ROOT / "Scripts/validation/trusted_inventory_artifact_cache.py"
        checker_matches = {path.name for path in (REPO_ROOT / "Scripts/validation").glob("source_text_inventory*.py")}
        self.assertNotIn(helper_path.name, checker_matches)

        workflow = (REPO_ROOT / WORKFLOW_PATH).read_text(encoding="utf-8")
        job = workflow.split("\n  linux-source-text-inventory:\n", 1)[1].split(
            "\n  linux-conformance-panels:\n", 1
        )[0]
        self.assertIn("actions: read", job)
        self.assertIn("contents: read", job)
        self.assertIn(
            'git archive "$trusted_revision" -- Scripts/validation/trusted_inventory_artifact_cache.py | tar -x -C "$trusted_root"',
            job,
        )
        self.assertIn(
            'GITHUB_TOKEN="$cache_token" timeout --kill-after=10s 90s python3 -I -B "$trusted_root/Scripts/validation/trusted_inventory_artifact_cache.py" restore',
            job,
        )
        self.assertIn("unset GITHUB_TOKEN", job)
        self.assertIn("unset cache_token", job)
        self.assertLess(
            job.index("unset cache_token"),
            job.index('"$reviewed_checker_root/source_text_inventory.py"'),
        )
        self.assertIn(
            'if [ "${SOURCE_TEXT_INVENTORY_EVENT_NAME:-}" = "push" ] && [ "${SOURCE_TEXT_INVENTORY_REF:-}" = "refs/heads/main" ]; then',
            job,
        )
        self.assertIn("--budget-seconds 75", job)
        self.assertIn("::warning::Trusted-base inventory cache manifest generation failed", job)
        self.assertIn("rm -f build/review/source-text-inventory/cache_manifest.json", job)
        self.assertIn("overwrite: true", job)

    def test_restore_enforces_total_budget_and_fails_closed(self) -> None:
        """Exhausting budget upfront, mid-restore, or during stream reads aborts without touching output."""
        client = _FakeGitHubClient(responses={_runs_route(): {"workflow_runs": [_make_run()]}}, zips={})
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory) / "trusted"
            with self.assertRaises(cache.CacheMissError) as ctx:
                cache.restore_trusted_base_inventory(
                    repository=REPO_NAME,
                    workflow_path=WORKFLOW_PATH,
                    branch="main",
                    job_name=JOB_NAME,
                    revision=REVISION,
                    checker_sha256=CHECKER_SHA,
                    output=output,
                    client=client,
                    budget_seconds=0.0,
                )
            self.assertEqual("restore_budget_exceeded", str(ctx.exception))
            self.assertFalse(output.exists())

            now = [100.0]

            class _SlowMidflightClient(_FakeGitHubClient):
                """Client that advances the simulated monotonic clock past the deadline after runs query."""

                def get_json(self, path_and_query: str) -> dict[str, object]:
                    """Advance clock past deadline once workflow_runs completes."""
                    result = super().get_json(path_and_query)
                    if "/runs?" in path_and_query:
                        now[0] = 200.0
                    return result

            midflight_client = _SlowMidflightClient(
                responses={_runs_route(): {"workflow_runs": [_make_run()]}},
                zips={},
            )
            with mock.patch.object(cache.time, "monotonic", side_effect=lambda: now[0]):
                with self.assertRaises(cache.CacheMissError) as mid_ctx:
                    cache.restore_trusted_base_inventory(
                        repository=REPO_NAME,
                        workflow_path=WORKFLOW_PATH,
                        branch="main",
                        job_name=JOB_NAME,
                        revision=REVISION,
                        checker_sha256=CHECKER_SHA,
                        output=output,
                        client=midflight_client,
                        budget_seconds=10.0,
                    )
            self.assertEqual("restore_budget_exceeded", str(mid_ctx.exception))
            self.assertFalse(output.exists())

            stream_now = [10.0]

            class _TrickleStream:
                """Stream that yields one chunk while advancing clock past the read deadline."""

                def read(self, _size: int) -> bytes:
                    """Advance simulated clock past deadline on the first chunk read."""
                    stream_now[0] = 25.0
                    return b"chunk"

            with mock.patch.object(cache.time, "monotonic", side_effect=lambda: stream_now[0]):
                with self.assertRaises(cache.CacheMissError) as stream_ctx:
                    cache._read_bounded_stream(_TrickleStream(), 1024, "too_large", deadline=20.0)
            self.assertEqual("restore_budget_exceeded", str(stream_ctx.exception))

    def test_restored_cache_matches_full_archive_scan_and_ratchet_verdict(self) -> None:
        """Checkout-cached base inventory must be byte-identical to git-archive scan and yield identical ratchet verdicts."""
        with tempfile.TemporaryDirectory() as directory:
            root = self._git_fixture(directory)
            base_sha = subprocess.check_output(
                ["git", "-C", str(root), "rev-parse", "HEAD"], text=True
            ).strip()
            checker_sha = ratchet._checker_digest(root)

            checkout_dir = Path(directory) / "checkout-scan"
            report.write_report(scanner.inventory(root), checkout_dir)
            cache.write_cache_manifest(checkout_dir, base_sha, checker_sha)

            zip_buf = io.BytesIO()
            with zipfile.ZipFile(zip_buf, mode="w", compression=zipfile.ZIP_DEFLATED) as archive:
                for filename in (cache.CSV_FILENAME, cache.SUMMARY_FILENAME, cache.MANIFEST_FILENAME):
                    archive.write(checkout_dir / filename, arcname=cache.ARTIFACT_PREFIX + filename)
            artifact = _make_artifact(head_sha=base_sha)
            runs_route = (
                f"/repos/{REPO_NAME}/actions/workflows/dotnet-tests.yml/runs"
                f"?event=push&branch=main&head_sha={base_sha}&per_page=20"
            )
            client = _FakeGitHubClient(
                responses={
                    runs_route: {"workflow_runs": [_make_run(head_sha=base_sha)]},
                    f"/repos/{REPO_NAME}/actions/runs/101/jobs?per_page=100&page=1": {
                        "jobs": [_make_job(head_sha=base_sha)]
                    },
                    f"/repos/{REPO_NAME}/actions/runs/101/artifacts?per_page=100&page=1": {
                        "artifacts": [artifact]
                    },
                },
                zips={str(artifact["archive_download_url"]): zip_buf.getvalue()},
            )
            cached_base = Path(directory) / "base-from-cache"
            cache.restore_trusted_base_inventory(
                repository=REPO_NAME,
                workflow_path=WORKFLOW_PATH,
                branch="main",
                job_name=JOB_NAME,
                revision=base_sha,
                checker_sha256=checker_sha,
                output=cached_base,
                client=client,
            )

            archive_tree = Path(directory) / "archive-tree"
            archive_tree.mkdir()
            archived = subprocess.check_output(["git", "-C", str(root), "archive", base_sha])
            with tarfile.open(fileobj=io.BytesIO(archived)) as tar:
                tar.extractall(archive_tree, filter="data")
            full_base = Path(directory) / "base-from-archive"
            report.write_report(scanner.inventory(archive_tree), full_base)

            self.assertEqual(
                hashlib.sha256((cached_base / cache.CSV_FILENAME).read_bytes()).hexdigest(),
                hashlib.sha256((full_base / cache.CSV_FILENAME).read_bytes()).hexdigest(),
            )
            self.assertEqual(
                hashlib.sha256((cached_base / cache.SUMMARY_FILENAME).read_bytes()).hexdigest(),
                hashlib.sha256((full_base / cache.SUMMARY_FILENAME).read_bytes()).hexdigest(),
            )

            checker_cli = root / "Scripts/validation/source_text_inventory.py"

            def run_ratchet(base_dir: Path, out_dir: Path) -> subprocess.CompletedProcess[str]:
                """Execute the real inventory CLI against a base report directory."""
                return subprocess.run(
                    [
                        sys.executable,
                        "-I",
                        "-B",
                        str(checker_cli),
                        "--root",
                        str(root),
                        "--base-ref",
                        base_sha,
                        "--trusted-base-inventory",
                        str(base_dir),
                        "--output",
                        str(out_dir),
                    ],
                    capture_output=True,
                    text=True,
                    check=False,
                )

            pass_cache = run_ratchet(cached_base, Path(directory) / "out-pass-cache")
            pass_full = run_ratchet(full_base, Path(directory) / "out-pass-full")
            self.assertEqual(0, pass_cache.returncode, pass_cache.stdout + pass_cache.stderr)
            self.assertEqual(pass_full.returncode, pass_cache.returncode)
            self.assertEqual(pass_full.stdout, pass_cache.stdout)

            validation_file = root / "Packages/fixture/Tests/Runtime/FixtureValidation.cs"
            validation_file.write_text(
                validation_file.read_text(encoding="utf-8").replace(
                    'Check(source.Contains("Product"));',
                    'Check(source.Contains("Product"));\n        Check(source.Contains("Added"));',
                ),
                encoding="utf-8",
            )
            fail_cache = run_ratchet(cached_base, Path(directory) / "out-fail-cache")
            fail_full = run_ratchet(full_base, Path(directory) / "out-fail-full")
            self.assertEqual(1, fail_cache.returncode, fail_cache.stdout + fail_cache.stderr)
            self.assertEqual(fail_full.returncode, fail_cache.returncode)
            self.assertEqual(fail_full.stdout, fail_cache.stdout)


if __name__ == "__main__":
    unittest.main()
