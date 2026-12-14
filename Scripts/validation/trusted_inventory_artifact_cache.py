#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
# Purpose: Write and fail-closed restore trusted-base source-text inventory artifacts from main push runs.
# Usage: python3 -I -B Scripts/validation/trusted_inventory_artifact_cache.py restore ...
# Inputs: GitHub Actions API run/job/artifact metadata, GITHUB_TOKEN env var, and inventory reports.
# Outputs: Validated source_text_inventory.csv + SUMMARY.md in --output, or cache_manifest.json.
"""Trusted-base artifact cache helper for the live source-text inventory gate."""

from __future__ import annotations

import argparse
import csv
from datetime import datetime, timezone
import hashlib
import io
import json
import os
from pathlib import Path
import re
import shutil
import sys
import tempfile
import time
from typing import Any, Callable
import urllib.error
import urllib.parse
import urllib.request
import zipfile

API_BASE_URL = "https://api.github.com"
API_HOST = "api.github.com"
MANIFEST_SCHEMA_VERSION = 1
MANIFEST_FILENAME = "cache_manifest.json"
CSV_FILENAME = "source_text_inventory.csv"
SUMMARY_FILENAME = "SUMMARY.md"
ARTIFACT_PREFIX = "source-text-inventory/"
MAX_REDIRECTS = 5
REQUEST_TIMEOUT_SECONDS = 30
DEFAULT_RESTORE_BUDGET_SECONDS = 75.0
MAX_JSON_BYTES = 10 * 1024 * 1024
MAX_ARTIFACT_ZIP_BYTES = 64 * 1024 * 1024
MAX_CSV_BYTES = 128 * 1024 * 1024
MAX_TEXT_MEMBER_BYTES = 2 * 1024 * 1024
MAX_API_PAGES = 5

_REPO_RE = re.compile(r"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")
_SHA40_RE = re.compile(r"^[0-9a-f]{40}$")
_SHA64_RE = re.compile(r"^[0-9a-f]{64}$")

EXPECTED_CSV_FIELDS = (
    "file",
    "line",
    "label",
    "validation_flag",
    "dispatch",
    "parser_version",
    "class",
    "target",
    "unresolved_reason",
    "xunit_coverage",
    "token",
    "assertion_signature",
    "reader_signature",
    "checked_expression",
    "assertion_context",
    "assertion_literal",
    "assertion_polarity",
    "harness_signature",
    "legacy_harness_signature",
    "comment_only",
    "reachability",
    "call_path",
    "call_binding",
)


class CacheMissError(RuntimeError):
    """Raised when no valid trusted-base inventory artifact can be restored."""


def _sha256_bytes(data: bytes) -> str:
    """Return the lowercase hex SHA-256 digest for bytes."""
    return hashlib.sha256(data).hexdigest()


def _parse_iso_utc(raw: Any) -> datetime:
    """Parse an ISO-8601 UTC timestamp string into an aware datetime."""
    if not isinstance(raw, str) or not raw.strip():
        raise CacheMissError("missing_timestamp")
    text = raw.strip()
    if text.endswith("Z"):
        text = text[:-1] + "+00:00"
    try:
        parsed = datetime.fromisoformat(text)
    except ValueError as exc:
        raise CacheMissError("invalid_timestamp") from exc
    if parsed.tzinfo is None:
        raise CacheMissError("naive_timestamp")
    return parsed.astimezone(timezone.utc)


def _validate_csv_bytes(csv_bytes: bytes) -> int:
    """Validate the serialized inventory CSV schema and return its row count."""
    if not csv_bytes or len(csv_bytes) > MAX_CSV_BYTES:
        raise CacheMissError("invalid_csv_size")
    try:
        text = csv_bytes.decode("utf-8")
    except UnicodeDecodeError as exc:
        raise CacheMissError("invalid_csv_utf8") from exc
    try:
        reader = csv.reader(io.StringIO(text, newline=""))
        try:
            header = next(reader)
        except StopIteration as exc:
            raise CacheMissError("empty_csv") from exc
        if tuple(header) != EXPECTED_CSV_FIELDS:
            raise CacheMissError("unexpected_csv_header")
        expected_len = len(EXPECTED_CSV_FIELDS)
        row_count = 0
        for row in reader:
            if len(row) != expected_len:
                raise CacheMissError("malformed_csv_row")
            try:
                line_number = int(row[1])
            except ValueError as exc:
                raise CacheMissError("invalid_csv_line_number") from exc
            if line_number <= 0:
                raise CacheMissError("non_positive_csv_line_number")
            row_count += 1
    except csv.Error as exc:
        raise CacheMissError("malformed_csv") from exc
    if row_count <= 0:
        raise CacheMissError("zero_csv_rows")
    return row_count


def _read_regular_file_bytes(path: Path, max_bytes: int) -> bytes:
    """Read a non-symlink regular file up to max_bytes."""
    if path.is_symlink() or not path.is_file():
        raise ValueError(f"Expected regular file: {path}")
    size = path.stat().st_size
    if size <= 0 or size > max_bytes:
        raise ValueError(f"Unexpected file size ({size} bytes): {path}")
    return path.read_bytes()


def write_cache_manifest(
    inventory_dir: Path,
    revision: str,
    checker_sha256: str,
) -> dict[str, Any]:
    """Write cache_manifest.json binding inventory files to revision and checker SHA-256."""
    if not _SHA40_RE.fullmatch(revision):
        raise ValueError(f"Expected 40-char lowercase hex revision, got {revision!r}")
    if not _SHA64_RE.fullmatch(checker_sha256):
        raise ValueError(f"Expected 64-char lowercase hex checker SHA-256, got {checker_sha256!r}")
    csv_bytes = _read_regular_file_bytes(inventory_dir / CSV_FILENAME, MAX_CSV_BYTES)
    summary_bytes = _read_regular_file_bytes(inventory_dir / SUMMARY_FILENAME, MAX_TEXT_MEMBER_BYTES)
    row_count = _validate_csv_bytes(csv_bytes)
    manifest: dict[str, Any] = {
        "schema_version": MANIFEST_SCHEMA_VERSION,
        "revision": revision,
        "checker_sha256": checker_sha256,
        "row_count": row_count,
        "files": {
            CSV_FILENAME: _sha256_bytes(csv_bytes),
            SUMMARY_FILENAME: _sha256_bytes(summary_bytes),
        },
    }
    manifest_path = inventory_dir / MANIFEST_FILENAME
    encoded = (json.dumps(manifest, indent=2, sort_keys=True) + "\n").encode("utf-8")
    temp_fd, temp_name = tempfile.mkstemp(prefix=".cache_manifest.", dir=str(inventory_dir))
    try:
        with os.fdopen(temp_fd, "wb") as handle:
            handle.write(encoded)
        os.replace(temp_name, manifest_path)
    except Exception:
        Path(temp_name).unlink(missing_ok=True)
        raise
    return manifest


class _SafeHttpsRedirectHandler(urllib.request.HTTPRedirectHandler):
    """HTTPS-only redirect handler that strips credentials when leaving the API host."""

    max_redirections = MAX_REDIRECTS

    def __init__(self, api_host: str = API_HOST):
        """Bind the handler to the authenticated API hostname."""
        super().__init__()
        self._api_host = api_host.lower()

    def redirect_request(
        self,
        req: urllib.request.Request,
        fp: Any,
        code: int,
        msg: str,
        headers: Any,
        newurl: str,
    ) -> urllib.request.Request | None:
        """Build a redirected request over HTTPS, dropping auth headers off the API host."""
        parsed = urllib.parse.urlparse(newurl)
        if parsed.scheme != "https" or not parsed.hostname:
            raise CacheMissError("unsafe_redirect_url")
        redirected = super().redirect_request(req, fp, code, msg, headers, newurl)
        if redirected is None:
            return None
        if parsed.hostname.lower() != self._api_host:
            for hdr_dict in (redirected.headers, redirected.unredirected_hdrs):
                for key in list(hdr_dict.keys()):
                    if key.lower() in {"authorization", "proxy-authorization", "cookie"}:
                        hdr_dict.pop(key, None)
        return redirected


def _read_bounded_stream(
    stream: Any,
    max_bytes: int,
    error_code: str,
    deadline: float | None = None,
) -> bytes:
    """Read up to max_bytes from a stream within deadline, raising CacheMissError if exceeded."""
    chunks: list[bytes] = []
    total = 0
    while True:
        if deadline is not None and time.monotonic() >= deadline:
            raise CacheMissError("restore_budget_exceeded")
        chunk = stream.read(65536)
        if not chunk:
            break
        if deadline is not None and time.monotonic() >= deadline:
            raise CacheMissError("restore_budget_exceeded")
        total += len(chunk)
        if total > max_bytes:
            raise CacheMissError(error_code)
        chunks.append(chunk)
    return b"".join(chunks)


class GitHubArtifactApiClient:
    """Minimal read-only HTTPS client for GitHub Actions runs, jobs, and artifacts."""

    def __init__(self, token: str, api_base: str = API_BASE_URL, timeout: int = REQUEST_TIMEOUT_SECONDS):
        """Initialize the HTTPS client with a GitHub bearer token."""
        if not token or not token.strip():
            raise CacheMissError("missing_github_token")
        parsed = urllib.parse.urlparse(api_base)
        if parsed.scheme != "https" or not parsed.hostname:
            raise ValueError(f"api_base must be HTTPS: {api_base!r}")
        self._token = token.strip()
        self._api_base = api_base.rstrip("/")
        self._api_host = parsed.hostname.lower()
        self._timeout = timeout
        self._deadline: float | None = None
        self._opener = urllib.request.build_opener(_SafeHttpsRedirectHandler(self._api_host))

    def set_deadline(self, deadline: float | None) -> None:
        """Bind or clear a monotonic wall-clock deadline across subsequent HTTP requests."""
        self._deadline = deadline

    def _effective_timeout(self) -> float:
        """Return the remaining request timeout bounded by the overall restore deadline."""
        if self._deadline is None:
            return float(self._timeout)
        remaining = self._deadline - time.monotonic()
        if remaining <= 0:
            raise CacheMissError("restore_budget_exceeded")
        return min(float(self._timeout), remaining)

    def get_json(self, path_and_query: str) -> dict[str, Any]:
        """Execute an authenticated HTTPS GET returning a JSON object."""
        if not path_and_query.startswith("/"):
            raise ValueError(f"Expected leading slash in API path: {path_and_query!r}")
        self._effective_timeout()
        url = self._api_base + path_and_query
        raw = self._fetch_bytes(url, max_bytes=MAX_JSON_BYTES, accept="application/vnd.github+json")
        try:
            payload = json.loads(raw.decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError) as exc:
            raise CacheMissError("invalid_api_json") from exc
        if not isinstance(payload, dict):
            raise CacheMissError("unexpected_api_payload")
        return payload

    def download_artifact_zip(self, download_url: str, repository: str) -> bytes:
        """Download an artifact ZIP from an API URL pinned to repository."""
        expected_prefix = f"{self._api_base}/repos/{repository}/actions/artifacts/"
        if not download_url.startswith(expected_prefix):
            raise CacheMissError("unexpected_artifact_download_url")
        return self._fetch_bytes(
            download_url,
            max_bytes=MAX_ARTIFACT_ZIP_BYTES,
            accept="application/vnd.github+json",
        )

    def _fetch_bytes(self, url: str, max_bytes: int, accept: str) -> bytes:
        """Perform one bounded HTTPS GET request."""
        parsed = urllib.parse.urlparse(url)
        if parsed.scheme != "https" or (parsed.hostname or "").lower() != self._api_host:
            raise CacheMissError("unexpected_request_host")
        request = urllib.request.Request(
            url,
            headers={
                "Accept": accept,
                "Authorization": f"Bearer {self._token}",
                "User-Agent": "unity-foxglove-sdk-trusted-inventory-cache",
                "X-GitHub-Api-Version": "2022-11-28",
            },
            method="GET",
        )
        try:
            with self._opener.open(request, timeout=self._effective_timeout()) as response:
                return _read_bounded_stream(
                    response,
                    max_bytes=max_bytes,
                    error_code="response_too_large",
                    deadline=self._deadline,
                )
        except CacheMissError:
            raise
        except urllib.error.HTTPError as exc:
            raise CacheMissError(f"http_{exc.code}") from exc
        except (urllib.error.URLError, TimeoutError, OSError) as exc:
            raise CacheMissError("network_error") from exc


def _extract_verified_artifact_members(
    zip_bytes: bytes,
    expected_revision: str,
    expected_checker_sha256: str,
    deadline: float | None = None,
) -> tuple[bytes, bytes, dict[str, Any]]:
    """Extract and cryptographically verify inventory files from an artifact ZIP."""
    try:
        archive = zipfile.ZipFile(io.BytesIO(zip_bytes), mode="r")
    except zipfile.BadZipFile as exc:
        raise CacheMissError("invalid_zip") from exc
    with archive:
        seen_names: set[str] = set()
        target_infos: dict[str, zipfile.ZipInfo] = {}
        required_targets = {
            ARTIFACT_PREFIX + CSV_FILENAME,
            ARTIFACT_PREFIX + SUMMARY_FILENAME,
            ARTIFACT_PREFIX + MANIFEST_FILENAME,
        }
        for info in archive.infolist():
            normalized = info.filename.replace("\\", "/")
            if normalized.startswith("/") or ".." in normalized.split("/"):
                raise CacheMissError("unsafe_zip_member_path")
            if normalized in seen_names:
                raise CacheMissError("duplicate_zip_member")
            seen_names.add(normalized)
            if normalized in required_targets:
                if info.is_dir():
                    raise CacheMissError("unexpected_zip_directory")
                if ((info.external_attr >> 16) & 0o170000) == 0o120000:
                    raise CacheMissError("zip_symlink_rejected")
                target_infos[normalized] = info
        missing = required_targets - set(target_infos)
        if missing:
            raise CacheMissError("missing_manifest_or_report")

        manifest_bytes = _read_zip_member(
            archive,
            target_infos[ARTIFACT_PREFIX + MANIFEST_FILENAME],
            MAX_TEXT_MEMBER_BYTES,
            deadline=deadline,
        )
        summary_bytes = _read_zip_member(
            archive,
            target_infos[ARTIFACT_PREFIX + SUMMARY_FILENAME],
            MAX_TEXT_MEMBER_BYTES,
            deadline=deadline,
        )
        csv_bytes = _read_zip_member(
            archive,
            target_infos[ARTIFACT_PREFIX + CSV_FILENAME],
            MAX_CSV_BYTES,
            deadline=deadline,
        )

    try:
        manifest = json.loads(manifest_bytes.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise CacheMissError("invalid_manifest_json") from exc
    if not isinstance(manifest, dict):
        raise CacheMissError("invalid_manifest_object")
    if manifest.get("schema_version") != MANIFEST_SCHEMA_VERSION:
        raise CacheMissError("unsupported_manifest_schema")
    if manifest.get("revision") != expected_revision:
        raise CacheMissError("manifest_revision_mismatch")
    if manifest.get("checker_sha256") != expected_checker_sha256:
        raise CacheMissError("manifest_checker_mismatch")
    files = manifest.get("files")
    if not isinstance(files, dict) or set(files.keys()) != {CSV_FILENAME, SUMMARY_FILENAME}:
        raise CacheMissError("invalid_manifest_files")
    if files.get(CSV_FILENAME) != _sha256_bytes(csv_bytes):
        raise CacheMissError("csv_sha256_mismatch")
    if files.get(SUMMARY_FILENAME) != _sha256_bytes(summary_bytes):
        raise CacheMissError("summary_sha256_mismatch")
    if not summary_bytes.strip():
        raise CacheMissError("empty_summary")
    row_count = _validate_csv_bytes(csv_bytes)
    if manifest.get("row_count") != row_count:
        raise CacheMissError("manifest_row_count_mismatch")
    return csv_bytes, summary_bytes, manifest


def _read_zip_member(
    archive: zipfile.ZipFile,
    info: zipfile.ZipInfo,
    max_bytes: int,
    deadline: float | None = None,
) -> bytes:
    """Read one ZIP member with strict decompressed byte and wall-clock bounds."""
    if info.file_size <= 0 or info.file_size > max_bytes:
        raise CacheMissError("zip_member_size_out_of_bounds")
    with archive.open(info, mode="r") as handle:
        return _read_bounded_stream(
            handle,
            max_bytes=max_bytes,
            error_code="zip_member_decompressed_limit",
            deadline=deadline,
        )


def _list_paginated(
    get_json: Callable[[str], dict[str, Any]],
    base_path: str,
    collection_key: str,
) -> list[dict[str, Any]]:
    """Fetch up to MAX_API_PAGES pages from a GitHub REST collection endpoint."""
    items: list[dict[str, Any]] = []
    separator = "&" if "?" in base_path else "?"
    for page in range(1, MAX_API_PAGES + 1):
        payload = get_json(f"{base_path}{separator}per_page=100&page={page}")
        batch = payload.get(collection_key)
        if not isinstance(batch, list):
            raise CacheMissError(f"missing_{collection_key}")
        items.extend(entry for entry in batch if isinstance(entry, dict))
        if len(batch) < 100:
            break
    return items


def _matching_push_runs(
    runs: list[dict[str, Any]],
    repository: str,
    workflow_path: str,
    branch: str,
    revision: str,
) -> list[dict[str, Any]]:
    """Filter workflow runs strictly to same-repo push runs on branch at revision."""
    matched: list[tuple[datetime, dict[str, Any]]] = []
    for run in runs:
        run_id = run.get("id")
        if not isinstance(run_id, int) or run_id <= 0:
            continue
        if run.get("event") != "push":
            continue
        if run.get("head_branch") != branch:
            continue
        if run.get("head_sha") != revision:
            continue
        if run.get("path") != workflow_path:
            continue
        repo_full = (run.get("repository") or {}).get("full_name")
        head_repo_full = (run.get("head_repository") or {}).get("full_name")
        if repo_full != repository or head_repo_full != repository:
            continue
        try:
            created_at = _parse_iso_utc(run.get("created_at"))
        except CacheMissError:
            continue
        matched.append((created_at, run))
    matched.sort(key=lambda item: item[0], reverse=True)
    return [item[1] for item in matched]


def _find_successful_job_started_at(
    jobs: list[dict[str, Any]],
    job_name: str,
    revision: str,
) -> datetime | None:
    """Return started_at for the matching completed successful job at revision, or None."""
    for job in jobs:
        if job.get("name") != job_name:
            continue
        if job.get("status") != "completed" or job.get("conclusion") != "success":
            continue
        if job.get("head_sha") != revision:
            continue
        try:
            started_at = _parse_iso_utc(job.get("started_at"))
            _parse_iso_utc(job.get("completed_at"))
        except CacheMissError:
            continue
        return started_at
    return None


def _find_matching_artifact(
    artifacts: list[dict[str, Any]],
    run_id: int,
    branch: str,
    revision: str,
    job_started_at: datetime,
) -> dict[str, Any] | None:
    """Return the newest non-expired artifact bound to run_id, revision, and job_started_at."""
    expected_name = f"source-text-inventory-{run_id}"
    candidates: list[tuple[datetime, dict[str, Any]]] = []
    for artifact in artifacts:
        if artifact.get("name") != expected_name:
            continue
        if artifact.get("expired") is not False:
            continue
        size = artifact.get("size_in_bytes")
        if not isinstance(size, int) or size <= 0 or size > MAX_ARTIFACT_ZIP_BYTES:
            continue
        wf_run = artifact.get("workflow_run")
        if not isinstance(wf_run, dict):
            continue
        if (
            wf_run.get("id") != run_id
            or wf_run.get("head_sha") != revision
            or wf_run.get("head_branch") != branch
        ):
            continue
        try:
            created_at = _parse_iso_utc(artifact.get("created_at"))
        except CacheMissError:
            continue
        if created_at < job_started_at:
            continue
        if not isinstance(artifact.get("archive_download_url"), str):
            continue
        candidates.append((created_at, artifact))
    if not candidates:
        return None
    candidates.sort(key=lambda item: item[0], reverse=True)
    return candidates[0][1]


def _atomic_write_inventory_dir(output: Path, csv_bytes: bytes, summary_bytes: bytes) -> None:
    """Atomically write validated source_text_inventory.csv and SUMMARY.md into output."""
    output.parent.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix=".trusted-inventory-stage.", dir=str(output.parent)))
    try:
        (staging / CSV_FILENAME).write_bytes(csv_bytes)
        (staging / SUMMARY_FILENAME).write_bytes(summary_bytes)
        if output.exists() or output.is_symlink():
            if output.is_dir() and not output.is_symlink():
                shutil.rmtree(output)
            else:
                output.unlink()
        staging.rename(output)
    except Exception:
        shutil.rmtree(staging, ignore_errors=True)
        raise


def restore_trusted_base_inventory(
    *,
    repository: str,
    workflow_path: str,
    branch: str,
    job_name: str,
    revision: str,
    checker_sha256: str,
    output: Path,
    client: GitHubArtifactApiClient,
    budget_seconds: float = DEFAULT_RESTORE_BUDGET_SECONDS,
) -> dict[str, Any]:
    """Restore a cryptographically verified trusted-base inventory from a main push artifact."""
    if not _REPO_RE.fullmatch(repository):
        raise CacheMissError("invalid_repository")
    if not workflow_path.startswith(".github/workflows/") or "/" in workflow_path[len(".github/workflows/") :]:
        raise CacheMissError("invalid_workflow_path")
    if not branch or not job_name:
        raise CacheMissError("invalid_branch_or_job")
    if not _SHA40_RE.fullmatch(revision):
        raise CacheMissError("invalid_revision")
    if not _SHA64_RE.fullmatch(checker_sha256):
        raise CacheMissError("invalid_checker_sha256")
    if budget_seconds <= 0:
        raise CacheMissError("restore_budget_exceeded")

    deadline = time.monotonic() + budget_seconds
    client.set_deadline(deadline)
    try:
        workflow_file = workflow_path.rsplit("/", 1)[-1]
        query = urllib.parse.urlencode(
            {
                "event": "push",
                "branch": branch,
                "head_sha": revision,
                "per_page": "20",
            }
        )
        runs_payload = client.get_json(f"/repos/{repository}/actions/workflows/{workflow_file}/runs?{query}")
        runs = runs_payload.get("workflow_runs")
        if not isinstance(runs, list):
            raise CacheMissError("missing_workflow_runs")
        candidates = _matching_push_runs(runs, repository, workflow_path, branch, revision)
        if not candidates:
            raise CacheMissError("no_matching_main_push_run")

        last_reason = "no_verified_artifact"
        for run in candidates:
            if time.monotonic() >= deadline:
                raise CacheMissError("restore_budget_exceeded")
            run_id = int(run["id"])
            jobs = _list_paginated(client.get_json, f"/repos/{repository}/actions/runs/{run_id}/jobs", "jobs")
            job_started_at = _find_successful_job_started_at(jobs, job_name, revision)
            if job_started_at is None:
                last_reason = "job_not_successful"
                continue
            artifacts = _list_paginated(
                client.get_json,
                f"/repos/{repository}/actions/runs/{run_id}/artifacts",
                "artifacts",
            )
            artifact = _find_matching_artifact(artifacts, run_id, branch, revision, job_started_at)
            if artifact is None:
                last_reason = "artifact_not_found"
                continue
            try:
                zip_bytes = client.download_artifact_zip(artifact["archive_download_url"], repository)
                csv_bytes, summary_bytes, manifest = _extract_verified_artifact_members(
                    zip_bytes,
                    expected_revision=revision,
                    expected_checker_sha256=checker_sha256,
                    deadline=deadline,
                )
            except CacheMissError as exc:
                if str(exc) == "restore_budget_exceeded":
                    raise
                last_reason = str(exc)
                continue
            if time.monotonic() >= deadline:
                raise CacheMissError("restore_budget_exceeded")
            _atomic_write_inventory_dir(output, csv_bytes, summary_bytes)
            return {
                "run_id": run_id,
                "artifact_id": artifact.get("id"),
                "revision": revision,
                "row_count": manifest["row_count"],
                "csv_sha256": manifest["files"][CSV_FILENAME],
            }
        raise CacheMissError(last_reason)
    finally:
        client.set_deadline(None)


def main(argv: list[str] | None = None) -> int:
    """CLI entrypoint for writing and restoring trusted-base inventory cache artifacts."""
    parser = argparse.ArgumentParser(description="Trusted-base source-text inventory artifact cache")
    subparsers = parser.add_subparsers(dest="command", required=True)

    write_parser = subparsers.add_parser("write-manifest")
    write_parser.add_argument("--inventory-dir", type=Path, required=True)
    write_parser.add_argument("--revision", required=True)
    write_parser.add_argument("--checker-sha256", required=True)

    restore_parser = subparsers.add_parser("restore")
    restore_parser.add_argument("--repository", required=True)
    restore_parser.add_argument("--workflow-path", required=True)
    restore_parser.add_argument("--branch", required=True)
    restore_parser.add_argument("--job-name", required=True)
    restore_parser.add_argument("--revision", required=True)
    restore_parser.add_argument("--checker-sha256", required=True)
    restore_parser.add_argument("--output", type=Path, required=True)
    restore_parser.add_argument("--budget-seconds", type=float, default=DEFAULT_RESTORE_BUDGET_SECONDS)

    args = parser.parse_args(argv)
    if args.command == "write-manifest":
        manifest = write_cache_manifest(args.inventory_dir, args.revision, args.checker_sha256)
        print(
            "SOURCE_TEXT_INVENTORY_MANIFEST_OK "
            f"revision={manifest['revision']} rows={manifest['row_count']} "
            f"csv_sha256={manifest['files'][CSV_FILENAME]}"
        )
        return 0

    try:
        client = GitHubArtifactApiClient(os.environ.get("GITHUB_TOKEN", ""))
        hit = restore_trusted_base_inventory(
            repository=args.repository,
            workflow_path=args.workflow_path,
            branch=args.branch,
            job_name=args.job_name,
            revision=args.revision,
            checker_sha256=args.checker_sha256,
            output=args.output,
            client=client,
            budget_seconds=args.budget_seconds,
        )
    except CacheMissError as exc:
        print(f"SOURCE_TEXT_INVENTORY_CACHE_MISS reason={exc}")
        return 1
    print(
        "SOURCE_TEXT_INVENTORY_CACHE_HIT "
        f"run_id={hit['run_id']} artifact_id={hit['artifact_id']} "
        f"revision={hit['revision']} rows={hit['row_count']} csv_sha256={hit['csv_sha256']}"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
