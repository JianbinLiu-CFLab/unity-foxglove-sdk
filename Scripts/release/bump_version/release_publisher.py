# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Local release verification and post-merge tag / GitHub Release publishing."""

from __future__ import annotations

from .rerun_version_bump import *

_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "bump_version.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE


def run_release_verification(root: Path, package: str) -> int:
    """Run fast local release validation checks for the selected package."""
    if package == "rerun":
        commands = (
            [sys.executable, "-B", "Scripts/package/validate_rerun_package.py"],
            [sys.executable, "-B", "-m", "unittest", "Scripts.release.regression_checks.test_bump_rerun_version"],
        )
    else:
        commands = (
            [sys.executable, "-B", "Scripts/package/validate_unity_package.py"],
            [sys.executable, "-B", "Scripts/package/validate_phase186_package_matrix.py"],
            [
                sys.executable,
                "-B",
                "-m",
                "unittest",
                "Scripts.release.regression_checks.test_release_tooling.VersionBumpTests",
                "Scripts.release.regression_checks.test_release_tooling.VersionBumpContractTests",
                "Scripts.release.regression_checks.test_release_tooling.VersionBumpSingleEntryTests",
                "Scripts.release.regression_checks.test_bump_rerun_version",
            ],
        )

    for command in commands:
        print(f"[verify] running: {' '.join(command)}")
        result = subprocess.run(command, cwd=str(root), check=False)
        if result.returncode != 0:
            raise ValueError(f"Release verification failed (exit {result.returncode}): {' '.join(command)}")
    print("[verify] all local release checks passed.")
    return EXIT_SUCCESS


class ReleasePublisher:
    """Validates a merged main commit, pushes the release tag, and publishes the GitHub Release."""

    def __init__(
        self,
        root: Path,
        version: str,
        package: str,
        dry_run: bool,
        repo: str | None = None,
    ) -> None:
        """Store publish target metadata."""
        self.root = root
        self.version = version
        self.package = package
        self.dry_run = dry_run
        self.repo = repo

    def _run_cmd(self, command: list[str], *, check: bool = True) -> subprocess.CompletedProcess[str]:
        """Execute a subprocess command in the repository root."""
        result = subprocess.run(
            command,
            cwd=str(self.root),
            check=False,
            capture_output=True,
            text=True,
            encoding="utf-8",
        )
        if check and result.returncode != 0:
            detail = (result.stderr or result.stdout).strip()
            raise ValueError(f"Command failed ({' '.join(command)}): {detail}")
        return result

    def _tag_and_title(self) -> tuple[str, str]:
        """Return the Git tag name and GitHub Release title for the selected package."""
        if self.package == "rerun":
            return f"rerun-v{self.version}", f"Unity2Rerun v{self.version}"
        return f"v{self.version}", f"Unity2Foxglove v{self.version}"

    def _verify_clean_synced_main(self) -> str:
        """Verify checkout is clean on main and equals origin/main, returning HEAD SHA."""
        branch = self._run_cmd(["git", "rev-parse", "--abbrev-ref", "HEAD"]).stdout.strip()
        if branch != "main":
            raise ValueError(f"Publishing requires branch 'main', currently on '{branch}'.")
        dirty = self._run_cmd(["git", "status", "--porcelain", "--untracked-files=no"]).stdout.strip()
        if dirty:
            raise ValueError("Working tree has uncommitted tracked changes; commit or clean before publishing.")
        self._run_cmd(["git", "fetch", "origin", "main", "--tags"])
        head_sha = self._run_cmd(["git", "rev-parse", "HEAD"]).stdout.strip()
        origin_sha = self._run_cmd(["git", "rev-parse", "origin/main"]).stdout.strip()
        if head_sha != origin_sha:
            raise ValueError(
                f"Local main ({head_sha[:9]}) does not match origin/main ({origin_sha[:9]}). Fast-forward first."
            )
        return head_sha

    def _verify_package_manifest_version(self) -> None:
        """Verify the target package manifest carries the exact release version."""
        manifest = (
            self.root / RERUN_PACKAGE / "package.json"
            if self.package == "rerun"
            else self.root / "Packages/dev.unity2foxglove.sdk/package.json"
        )
        data = json.loads(manifest.read_text(encoding="utf-8"))
        actual = data.get("version")
        if actual != self.version:
            raise ValueError(
                f"{manifest.relative_to(self.root).as_posix()} version is '{actual}', expected '{self.version}'."
            )

    def _resolve_release_notes(self) -> Path:
        """Validate and return the markdown file path containing final release notes."""
        if self.package == "rerun":
            changelog = self.root / RERUN_PACKAGE / "CHANGELOG.md"
            text = changelog.read_text(encoding="utf-8")
            match = re.search(
                rf"(?ms)^## {re.escape(self.version)} - [^\n]*\r?\n(?P<body>.*?)(?=^## \d+\.\d+\.\d+ - |\Z)",
                text,
            )
            if match is None or not match.group("body").strip():
                raise ValueError(f"Missing released changelog section for {self.version} in {changelog.name}.")
            notes_path = self.root / "build" / "tmp" / f"RELEASE_NOTES_rerun_v{self.version}.md"
            if not self.dry_run:
                notes_path.parent.mkdir(parents=True, exist_ok=True)
                notes_path.write_text(
                    f"# Unity2Rerun v{self.version}\n\n{match.group('body').strip()}\n",
                    encoding="utf-8",
                    newline="\n",
                )
            return notes_path

        notes_path = self.root / "docs/releases" / f"RELEASE_NOTES_v{self.version}.md"
        if not notes_path.is_file():
            raise ValueError(f"Missing release notes file: {notes_path.relative_to(self.root).as_posix()}")
        text = notes_path.read_text(encoding="utf-8")
        if not text.strip():
            raise ValueError(f"Release notes file is empty: {notes_path.relative_to(self.root).as_posix()}")
        for marker in RELEASE_NOTE_PLACEHOLDERS:
            pattern = rf"\b{re.escape(marker)}\b" if marker.isalpha() else re.escape(marker)
            if re.search(pattern, text):
                raise ValueError(
                    f"Release notes still contain placeholder text '{marker}' in "
                    f"{notes_path.relative_to(self.root).as_posix()}."
                )
        return notes_path

    def _resolve_repo(self) -> str:
        """Return validated OWNER/REPO from explicit argument or gh CLI."""
        repo = (
            self.repo
            if self.repo is not None
            else self._run_cmd(["gh", "repo", "view", "--json", "nameWithOwner", "-q", ".nameWithOwner"]).stdout.strip()
        )
        if not REPO_SLUG_RE.match(repo):
            raise ValueError(f"Invalid GitHub repository slug '{repo}'. Expected OWNER/REPO.")
        return repo

    def _verify_origin_matches_repo(self, repo: str) -> None:
        """Verify every fetch and push URL of git remote 'origin' matches the target repository."""
        for label, command in (
            ("fetch", ["git", "remote", "get-url", "--all", "origin"]),
            ("push", ["git", "remote", "get-url", "--push", "--all", "origin"]),
        ):
            urls = [line.strip() for line in self._run_cmd(command).stdout.splitlines() if line.strip()]
            if not urls:
                raise ValueError(f"Git remote 'origin' has no {label} URL configured.")
            for url in urls:
                origin_repo = parse_github_repo_from_remote_url(url)
                if origin_repo is None:
                    raise ValueError(
                        f"Cannot match git remote 'origin' {label} URL ({url}) to GitHub repository '{repo}'."
                    )
                if origin_repo.casefold() != repo.casefold():
                    raise ValueError(
                        f"Git remote 'origin' {label} URL points to '{origin_repo}', "
                        f"which does not match target repository '{repo}'."
                    )

    def _verify_required_ci_checks(self, repo: str, head_sha: str) -> None:
        """Ensure required main push workflow runs and jobs completed successfully on HEAD."""
        failures: list[str] = []
        for workflow, required_jobs in REQUIRED_RELEASE_WORKFLOWS:
            raw_runs = self._run_cmd(
                [
                    "gh",
                    "api",
                    f"repos/{repo}/actions/workflows/{workflow}/runs"
                    f"?branch=main&event=push&head_sha={head_sha}&per_page=20",
                ]
            ).stdout
            runs_payload = json.loads(raw_runs)
            matching_runs = [
                run
                for run in runs_payload.get("workflow_runs", [])
                if isinstance(run.get("id"), int)
                and run.get("event") == "push"
                and run.get("head_branch") == "main"
                and run.get("head_sha") == head_sha
                and (not isinstance(run.get("path"), str) or run["path"].endswith(f"/{workflow}"))
            ]
            if not matching_runs:
                failures.append(f"{workflow}=missing(push/main)")
                continue

            latest_run = max(matching_runs, key=lambda item: int(item["id"]))
            run_id = int(latest_run["id"])
            if latest_run.get("status") != "completed" or latest_run.get("conclusion") != "success":
                failures.append(
                    f"{workflow}#{run_id}={latest_run.get('status')}/{latest_run.get('conclusion')}"
                )
                continue

            raw_jobs = self._run_cmd(
                ["gh", "api", f"repos/{repo}/actions/runs/{run_id}/jobs?per_page=100"]
            ).stdout
            jobs_payload = json.loads(raw_jobs)
            latest_jobs: dict[str, tuple[int, dict[str, object]]] = {}
            for index, job in enumerate(jobs_payload.get("jobs", [])):
                name = job.get("name")
                if not isinstance(name, str):
                    continue
                raw_id = job.get("id")
                rank = raw_id if isinstance(raw_id, int) else index
                existing = latest_jobs.get(name)
                if existing is None or rank >= existing[0]:
                    latest_jobs[name] = (rank, job)

            for required in required_jobs:
                entry = latest_jobs.get(required)
                if entry is None:
                    failures.append(f"{workflow}:{required}=missing")
                    continue
                job = entry[1]
                if job.get("status") != "completed" or job.get("conclusion") != "success":
                    failures.append(
                        f"{workflow}:{required}={job.get('status')}/{job.get('conclusion')}"
                    )

        if failures:
            raise ValueError(
                f"Required CI check(s) not green on main push {head_sha[:9]}: " + ", ".join(failures)
            )

    def _inspect_tag_state(self, tag: str, head_sha: str) -> tuple[bool, bool]:
        """Verify existing local/remote tags match HEAD and return (has_local, has_remote)."""
        local_probe = self._run_cmd(["git", "rev-parse", "-q", "--verify", f"refs/tags/{tag}^{{commit}}"], check=False)
        has_local = local_probe.returncode == 0
        if has_local:
            local_sha = local_probe.stdout.strip()
            if local_sha != head_sha:
                raise ValueError(f"Local tag '{tag}' points to {local_sha[:9]}, expected {head_sha[:9]}.")

        remote_probe = self._run_cmd(
            ["git", "ls-remote", "--tags", "origin", f"refs/tags/{tag}", f"refs/tags/{tag}^{{}}"]
        )
        remote_lines = [line.split("\t") for line in remote_probe.stdout.splitlines() if "\t" in line]
        has_remote = bool(remote_lines)
        if has_remote:
            peeled = [sha for sha, ref in remote_lines if ref == f"refs/tags/{tag}^{{}}"]
            remote_sha = peeled[0] if peeled else remote_lines[0][0]
            if remote_sha != head_sha:
                raise ValueError(f"Remote tag '{tag}' points to {remote_sha[:9]}, expected {head_sha[:9]}.")
        return has_local, has_remote

    def run(self) -> int:
        """Run preflight checks and create/update the release tag and GitHub Release."""
        head_sha = self._verify_clean_synced_main()
        self._verify_package_manifest_version()
        notes_path = self._resolve_release_notes()
        repo = self._resolve_repo()
        self._verify_origin_matches_repo(repo)
        self._verify_required_ci_checks(repo, head_sha)
        tag, title = self._tag_and_title()
        has_local, has_remote = self._inspect_tag_state(tag, head_sha)
        release_exists = self._run_cmd(["gh", "release", "view", tag, "--repo", repo], check=False).returncode == 0

        if self.dry_run:
            print(f"[DRY-RUN] publish preflight passed on main ({head_sha[:9]}) for {repo}:")
            if not has_local:
                print(f"  - git tag -a {tag} -m \"{title}\" {head_sha}")
            if not has_remote:
                print(f"  - git push origin refs/tags/{tag}")
            action = "edit" if release_exists else "create"
            print(f"  - gh release {action} {tag} --repo {repo} --title \"{title}\" --notes-file {notes_path}")
            return EXIT_SUCCESS

        if not has_local:
            self._run_cmd(["git", "tag", "-a", tag, "-m", title, head_sha])
        if not has_remote:
            self._run_cmd(["git", "push", "origin", f"refs/tags/{tag}"])

        if release_exists:
            result = self._run_cmd(
                [
                    "gh",
                    "release",
                    "edit",
                    tag,
                    "--repo",
                    repo,
                    "--title",
                    title,
                    "--notes-file",
                    str(notes_path),
                ]
            )
            print(f"[publish] updated GitHub release {tag}: {result.stdout.strip() or f'https://github.com/{repo}/releases/tag/{tag}'}")
        else:
            cmd = [
                "gh",
                "release",
                "create",
                tag,
                "--repo",
                repo,
                "--title",
                title,
                "--notes-file",
                str(notes_path),
                "--verify-tag",
            ]
            if self.package == "rerun":
                cmd.append("--latest=false")
            result = self._run_cmd(cmd)
            print(f"[publish] created GitHub release {tag}: {result.stdout.strip()}")
        return EXIT_SUCCESS


__all__ = [name for name in globals() if not name.startswith("__")]
