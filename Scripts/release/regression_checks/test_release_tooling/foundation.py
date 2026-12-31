#!/usr/bin/env python3
# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0
#
# Purpose: Regression tests for release helper correctness and diagnostics.

from __future__ import annotations

import ast
import contextlib
import ctypes
import importlib.util
import inspect
import io
import json
import os
import re
import signal
import shutil
import shlex
import subprocess
import sys
import tempfile
import textwrap
import threading
import time
import types
import unittest
from pathlib import Path
from unittest import mock

from Scripts.validation.source_decomposition.source_layout import read_split_source


ROOT = Path(__file__).resolve().parents[4]
BUMP_VERSION_PATH = ROOT / "Scripts" / "release" / "bump_version.py"
RUN_CI_PATH = ROOT / "Scripts" / "release" / "run_ci.py"
MCAP_CONFORMANCE_PATH = ROOT / "Scripts" / "mcap" / "conformance" / "run_mcap_conformance.py"
UNITY_IL2CPP_PATH = ROOT / "Scripts" / "unity_build" / "unity_il2cpp.py"
UNITY_BATCH_COMPILE_PATH = ROOT / "Scripts" / "release" / "run_unity_batch_compile.py"
LOCAL_ENTRYPOINT_VALIDATOR_PATH = ROOT / "Scripts" / "package" / "validate_local_entrypoints.py"
PHASE186_WINDOWS_LIVE_WORKFLOW_PATH = (
    ROOT / ".github" / "workflows" / "ros2-bridge-windows-live.yml"
)
DOCS_WORKFLOW_PATH = ROOT / ".github" / "workflows" / "docs-check.yml"
DOTNET_WORKFLOW_PATH = ROOT / ".github" / "workflows" / "dotnet-tests.yml"
PACKAGE_WORKFLOW_PATH = ROOT / ".github" / "workflows" / "package-check.yml"
REPOSITORY_BOUNDARY_WORKFLOW_PATH = (
    ROOT / ".github" / "workflows" / "repository-boundary-check.yml"
)
UNITY_COMPILE_WORKFLOW_PATH = ROOT / ".github" / "workflows" / "unity-compile.yml"


def read_runtime_validation_source(path: Path) -> str:
    """Read a validation facade together with its decomposed companions."""
    sources = [path.read_text(encoding="utf-8")]
    companion_dir = path.parent / "Decomposed" / path.stem
    if companion_dir.is_dir():
        sources.extend(
            companion.read_text(encoding="utf-8")
            for companion in sorted(companion_dir.glob("*.cs"))
        )
    return "\n".join(sources)


def read_python_validation_source(path: Path) -> str:
    """Read a Python validation facade together with its exported package or manifest sections."""
    section_dir = path.with_suffix("")
    manifest_path = section_dir / "sections.manifest"
    if manifest_path.is_file() and not (section_dir / "__init__.py").is_file():
        names = [
            line.strip()
            for line in manifest_path.read_text(encoding="utf-8").splitlines()
            if line.strip() and not line.lstrip().startswith("#")
        ]
        parts = [path.read_text(encoding="utf-8")]
        parts.extend((section_dir / name).read_text(encoding="utf-8") for name in names)
        return "\n".join(parts)
    if section_dir.is_dir():
        return read_split_source(path)
    return path.read_text(encoding="utf-8")
WORKFLOW_PATHS = (
    DOCS_WORKFLOW_PATH,
    DOTNET_WORKFLOW_PATH,
    PACKAGE_WORKFLOW_PATH,
    PHASE186_WINDOWS_LIVE_WORKFLOW_PATH,
    REPOSITORY_BOUNDARY_WORKFLOW_PATH,
    UNITY_COMPILE_WORKFLOW_PATH,
)


from Scripts.release.regression_checks._test_loader import load_module, module_registry


def active_workflow_line_index(
    workflow: str,
    exact_line: str,
    start: int = 0,
) -> int:
    """Return the line index of one active exact YAML line."""
    lines = workflow.splitlines()
    for index in range(start, len(lines)):
        line = lines[index]
        if line.lstrip().startswith("#"):
            continue
        if line.strip() == exact_line:
            return index
    raise ValueError(f"active workflow line is missing: {exact_line}")


def run_unity_gate_step(repo: Path, job: str, **environment: str) -> subprocess.CompletedProcess[str]:
    """Execute the Bash step from the given Unity gate job."""
    workflow = UNITY_COMPILE_WORKFLOW_PATH.read_text(encoding="utf-8")
    job_body = re.split(r"\n  [\w-]+:\n", workflow.split(f"\n  {job}:\n", 1)[1], maxsplit=1)[0]
    script = textwrap.dedent(job_body.split("\n        run: |\n", 1)[1])
    defaults = dict.fromkeys(("DISTRO_INPUT", "RERUN_INPUT", "PUSH_COVERED", "VERIFIED_BASE", "BASE_SHA"), "")
    if job == "unity_required":
        defaults = {"PR_DRAFT": "false", "GRAPHICS_REQUIRED": "false"}
    if job == "unity_scope" and os.name == "nt":
        interpreter = shlex.quote(Path(sys.executable).as_posix())
        script = f'python3() {{ {interpreter} "$@"; }}\n{script}'
    return run_workflow_bash(repo, script, **(defaults | environment))


def run_workflow_bash(repo: Path, script: str, **environment: str) -> subprocess.CompletedProcess[str]:
    """Execute a workflow Bash step with the supplied environment."""
    bash = shutil.which("bash") or "bash"
    if os.name == "nt":
        git_bash = Path(shutil.which("git") or "git").parent.parent / "bin" / "bash.exe"
        if git_bash.is_file():
            bash = str(git_bash)
    return subprocess.run(
        [bash, "-c", script], cwd=repo, env={**os.environ, **environment},
        capture_output=True, encoding="utf-8", errors="replace", timeout=30, check=False,
    )


def commit_unity_scope_paths(repo: Path, changes: dict[str, str | None]) -> str:
    """Commit additions, modifications, and deletions in the Unity scope fixture."""
    for name, contents in changes.items():
        path = repo / name
        if contents is None:
            path.unlink()
        else:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(contents, encoding="utf-8")
    subprocess.run(["git", "-c", "core.autocrlf=false", "add", "-A"], cwd=repo, check=True)
    subprocess.run(
        ["git", "-c", "user.name=Unity Scope", "-c", "user.email=scope@example.invalid",
         "-c", "commit.gpgsign=false", "-c", "core.hooksPath=.git/hooks", "commit", "-qm", "Scope fixture"],
        cwd=repo, check=True,
    )
    return subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=repo, text=True).strip()


def unity_scope_fixture_files() -> dict[str, str]:
    """Install the checked-in isolated-mode classifier and catalog reader in a Git fixture."""
    return {name: (ROOT / name).read_text(encoding="utf-8") for name in (
        "Scripts/release/ci_scope.py", "Scripts/validation/verify_required_behavior_runs.py",
    )}


def _strip_yaml_scalar(raw: str) -> str:
    """Strip unquoted YAML comments and matching outer quotes from a scalar."""
    in_single = False
    in_double = False
    end = len(raw)
    for index, char in enumerate(raw):
        if char == "'" and not in_double:
            in_single = not in_single
        elif char == '"' and not in_single and (index == 0 or raw[index - 1] != "\\"):
            in_double = not in_double
        elif char == "#" and not in_single and not in_double:
            if index == 0 or raw[index - 1].isspace():
                end = index
                break
    value = raw[:end].strip()
    if len(value) >= 2 and value[0] == value[-1] and value[0] in {"'", '"'}:
        return value[1:-1]
    return value


def _parse_yaml_flow_list(raw: str) -> list[str]:
    """Parse one single-line YAML flow sequence such as [self-hosted, Windows]."""
    cleaned = _strip_yaml_scalar(raw)
    if not (cleaned.startswith("[") and cleaned.endswith("]")):
        return [cleaned] if cleaned else []
    items: list[str] = []
    current: list[str] = []
    in_single = False
    in_double = False
    for index, char in enumerate(cleaned[1:-1]):
        if char == "'" and not in_double:
            in_single = not in_single
            current.append(char)
        elif char == '"' and not in_single and (index == 0 or cleaned[index] != "\\"):
            in_double = not in_double
            current.append(char)
        elif char == "," and not in_single and not in_double:
            token = _strip_yaml_scalar("".join(current))
            if token:
                items.append(token)
            current = []
        else:
            current.append(char)
    token = _strip_yaml_scalar("".join(current))
    if token:
        items.append(token)
    return items


def _read_yaml_block_scalar(
    lines: list[str],
    start_index: int,
    parent_indent: int,
    indicator: str,
) -> tuple[str, int]:
    """Read a YAML literal or folded block scalar and return (value, next_index)."""
    block_lines: list[str] = []
    index = start_index
    while index < len(lines):
        line = lines[index]
        if line.strip() == "":
            block_lines.append("")
            index += 1
            continue
        indent = len(line) - len(line.lstrip(" "))
        if indent <= parent_indent:
            break
        block_lines.append(line)
        index += 1
    non_empty_indents = [
        len(line) - len(line.lstrip(" "))
        for line in block_lines
        if line.strip() != ""
    ]
    trim = min(non_empty_indents) if non_empty_indents else parent_indent + 1
    dedented = [line[trim:] if len(line) >= trim else "" for line in block_lines]
    while dedented and dedented[-1] == "":
        dedented.pop()
    if indicator.startswith(">"):
        paragraphs: list[str] = []
        current: list[str] = []
        for line in dedented:
            if line == "":
                if current:
                    paragraphs.append(" ".join(current))
                    current = []
            else:
                current.append(line)
        if current:
            paragraphs.append(" ".join(current))
        return "\n".join(paragraphs), index
    return "\n".join(dedented), index


def _parse_runs_on_field(
    lines: list[str],
    index: int,
    raw_value: str,
    field_indent: int,
) -> tuple[list[str], int]:
    """Parse a workflow job runs-on field across scalar, flow, sequence, and mapping forms."""
    value = _strip_yaml_scalar(raw_value)
    if value:
        if value.startswith("["):
            return _parse_yaml_flow_list(raw_value), index + 1
        if value.startswith("{"):
            match = re.search(r"labels\s*:\s*(\[[^\]]*\]|[^,}]+)", value)
            if not match:
                return [], index + 1
            return _parse_yaml_flow_list(match.group(1)), index + 1
        return [value], index + 1
    labels: list[str] = []
    cursor = index + 1
    while cursor < len(lines):
        line = lines[cursor]
        stripped = line.strip()
        if not stripped or stripped.startswith("#"):
            cursor += 1
            continue
        indent = len(line) - len(line.lstrip(" "))
        if indent <= field_indent:
            break
        if stripped.startswith("- "):
            item = _strip_yaml_scalar(stripped[2:])
            if item:
                labels.append(item)
            cursor += 1
            continue
        if stripped.startswith("labels:"):
            inline = stripped.split(":", 1)[1].strip()
            nested_labels, cursor = _parse_runs_on_field(lines, cursor, inline, indent)
            labels.extend(nested_labels)
            continue
        cursor += 1
    return labels, cursor


def _read_step_kv(
    lines: list[str],
    cursor: int,
    text: str,
    key_indent: int,
    step: dict[str, object],
) -> int:
    """Parse one step key-value line and return the next line index."""
    key_match = re.match(r"^([A-Za-z0-9_-]+):(.*)$", text)
    if not key_match:
        return cursor + 1
    key, raw_value = key_match.group(1), key_match.group(2).strip()
    if raw_value in {"|", "|-", "|+", ">", ">-", ">+"}:
        step[key], next_cursor = _read_yaml_block_scalar(lines, cursor + 1, key_indent, raw_value)
        return next_cursor
    if raw_value:
        step[key] = _strip_yaml_scalar(raw_value)
        return cursor + 1
    next_cursor = cursor + 1
    while next_cursor < len(lines):
        nested = lines[next_cursor]
        if nested.strip() and (len(nested) - len(nested.lstrip(" "))) <= key_indent:
            break
        next_cursor += 1
    return next_cursor


def parse_workflow_jobs(workflow: str) -> dict[str, dict[str, object]]:
    """Parse repository GitHub Actions jobs, runs-on labels, and steps using stdlib only."""
    lines = workflow.splitlines()
    jobs_header = next(
        (
            (idx, len(line) - len(line.lstrip(" ")))
            for idx, line in enumerate(lines)
            if _strip_yaml_scalar(line) == "jobs:"
        ),
        None,
    )
    if jobs_header is None:
        return {}
    cursor, jobs_indent = jobs_header[0] + 1, jobs_header[1]
    anchors: dict[str, dict[str, object]] = {}
    jobs: dict[str, dict[str, object]] = {}
    job_indent: int | None = None
    while cursor < len(lines):
        line = lines[cursor]
        stripped = line.strip()
        if not stripped or stripped.startswith("#"):
            cursor += 1
            continue
        indent = len(line) - len(line.lstrip(" "))
        if indent <= jobs_indent:
            break
        if job_indent is None:
            job_indent = indent
        if indent != job_indent:
            cursor += 1
            continue
        job_match = re.match(r"^([A-Za-z0-9_-]+):\s*(?:#.*)?$", stripped)
        if not job_match:
            cursor += 1
            continue
        job_id = job_match.group(1)
        job_data: dict[str, object] = {"runs_on": [], "steps": []}
        jobs[job_id] = job_data
        cursor += 1
        prop_indent: int | None = None
        while cursor < len(lines):
            jline = lines[cursor]
            jstripped = jline.strip()
            if not jstripped or jstripped.startswith("#"):
                cursor += 1
                continue
            jindent = len(jline) - len(jline.lstrip(" "))
            if jindent <= job_indent:
                break
            if prop_indent is None:
                prop_indent = jindent
            if jindent != prop_indent:
                cursor += 1
                continue
            if jstripped.startswith(("name:", "if:", "uses:")):
                cursor = _read_step_kv(lines, cursor, jstripped, prop_indent, job_data)
                continue
            if jstripped.startswith("needs:"):
                raw_val = jstripped.split(":", 1)[1].strip()
                job_data["needs"], cursor = _parse_runs_on_field(lines, cursor, raw_val, prop_indent)
                continue
            if jstripped.startswith("runs-on:"):
                raw_val = jstripped.split(":", 1)[1].strip()
                job_data["runs_on"], cursor = _parse_runs_on_field(lines, cursor, raw_val, prop_indent)
                continue
            if jstripped.startswith("steps:"):
                steps: list[dict[str, object]] = []
                job_data["steps"] = steps
                cursor += 1
                step_indent: int | None = None
                while cursor < len(lines):
                    sline = lines[cursor]
                    sstripped = sline.strip()
                    if not sstripped or sstripped.startswith("#"):
                        cursor += 1
                        continue
                    sindent = len(sline) - len(sline.lstrip(" "))
                    if sindent < prop_indent or (sindent == prop_indent and not sstripped.startswith("- ")):
                        break
                    if step_indent is None:
                        if not sstripped.startswith("- "):
                            break
                        step_indent = sindent
                    if sindent != step_indent or not sstripped.startswith("- "):
                        cursor += 1
                        continue
                    after_dash = sline[step_indent + 1 :]
                    rest = after_dash.strip()
                    if rest.startswith("*"):
                        alias = rest[1:].split()[0]
                        steps.append({**anchors.get(alias, {}), "alias": alias})
                        cursor += 1
                        continue
                    step: dict[str, object] = {}
                    key_indent: int | None = None
                    if rest.startswith("&"):
                        step["anchor"] = rest[1:].split()[0]
                        cursor += 1
                    else:
                        key_indent = step_indent + 1 + (len(after_dash) - len(after_dash.lstrip(" ")))
                        cursor = _read_step_kv(lines, cursor, rest, key_indent, step)
                    while cursor < len(lines):
                        kline = lines[cursor]
                        kstripped = kline.strip()
                        if not kstripped or kstripped.startswith("#"):
                            cursor += 1
                            continue
                        kindent = len(kline) - len(kline.lstrip(" "))
                        if kindent <= step_indent:
                            break
                        if key_indent is None:
                            key_indent = kindent
                        if kindent < key_indent:
                            break
                        if kindent > key_indent:
                            cursor += 1
                            continue
                        cursor = _read_step_kv(lines, cursor, kstripped, key_indent, step)
                    if "anchor" in step:
                        anchor_name = str(step["anchor"])
                        anchors[anchor_name] = {k: v for k, v in step.items() if k != "anchor"}
                    steps.append(step)
                continue
            cursor += 1
    return jobs


def is_self_hosted_runs_on(runs_on: list[str]) -> bool:
    """Return True when a parsed runs-on label list targets a self-hosted runner."""
    return any(label.strip().lower() == "self-hosted" for label in runs_on)


def normalize_workflow_expression(value: object) -> str:
    """Normalize whitespace in a GitHub Actions step condition expression."""
    return " ".join(str(value or "").split())


def dotnet_gate_covers_consumer(
    sdk_if: str,
    consumer_if: str,
    *,
    require_exact: bool,
) -> bool:
    """Verify that a preinstalled .NET gate runs whenever its consumer step can run."""
    if require_exact:
        return sdk_if == consumer_if
    if re.search(r"\b(?:always|failure)\s*\(", consumer_if):
        return sdk_if == consumer_if
    return sdk_if == "" or sdk_if == consumer_if


def write_fake_dotnet_shim(
    directory: Path,
    *,
    version_output: str = "10.0.405",
    version_exit: int = 0,
    sdks_output: str = "",
    sdks_exit: int = 0,
) -> Path:
    """Create a cross-platform fake dotnet executable for PowerShell gate behavior tests."""
    if os.name == "nt":
        shim = directory / "dotnet.cmd"
        lines = ["@echo off", 'if "%~1"=="--version" (']
        for entry in version_output.splitlines():
            lines.append(f"  echo {entry}")
        lines.extend([f"  exit /b {version_exit}", ")", 'if "%~1"=="--list-sdks" ('])
        for entry in sdks_output.splitlines():
            lines.append(f"  echo {entry}")
        lines.extend([f"  exit /b {sdks_exit}", ")", "exit /b 1", ""])
        shim.write_text("\r\n".join(lines), encoding="utf-8")
        return shim
    shim = directory / "dotnet"
    version_escaped = version_output.replace("'", "'\"'\"'")
    sdks_escaped = sdks_output.replace("'", "'\"'\"'")
    body = "\n".join([
        "#!/bin/sh",
        'if [ "$1" = "--version" ]; then',
        f"  printf '%s\\n' '{version_escaped}'" if version_output else "  :",
        f"  exit {version_exit}",
        "fi",
        'if [ "$1" = "--list-sdks" ]; then',
        f"  printf '%s\\n' '{sdks_escaped}'" if sdks_output else "  :",
        f"  exit {sdks_exit}",
        "fi",
        "exit 1",
        "",
    ])
    shim.write_text(body, encoding="utf-8")
    shim.chmod(0o755)
    return shim


def run_preinstalled_dotnet_gate(
    script: str,
    fake_dotnet_dir: Path | None,
) -> subprocess.CompletedProcess[str]:
    """Execute a workflow's preinstalled .NET pwsh gate against an isolated PATH."""
    pwsh = shutil.which("pwsh")
    if not pwsh:
        if os.name == "nt" or os.environ.get("CI") or os.environ.get("GITHUB_ACTIONS"):
            raise AssertionError("pwsh is required to verify preinstalled .NET workflow gates.")
        raise unittest.SkipTest("pwsh is not installed in this local environment.")
    env = dict(os.environ)
    with tempfile.TemporaryDirectory() as empty_path:
        if os.name == "nt":
            system32 = str(Path(os.environ.get("SystemRoot", r"C:\Windows")) / "System32")
            env["PATH"] = f"{fake_dotnet_dir}{os.pathsep}{system32}" if fake_dotnet_dir else system32
        else:
            env["PATH"] = (
                f"{fake_dotnet_dir}{os.pathsep}/usr/bin{os.pathsep}/bin"
                if fake_dotnet_dir
                else empty_path
            )
        return subprocess.run(
            [pwsh, "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script],
            env=env,
            capture_output=True,
            encoding="utf-8",
            errors="replace",
            timeout=30,
            check=False,
        )

__all__ = ['BUMP_VERSION_PATH', 'DOCS_WORKFLOW_PATH', 'DOTNET_WORKFLOW_PATH', 'LOCAL_ENTRYPOINT_VALIDATOR_PATH', 'MCAP_CONFORMANCE_PATH', 'PACKAGE_WORKFLOW_PATH', 'PHASE186_WINDOWS_LIVE_WORKFLOW_PATH', 'Path', 'REPOSITORY_BOUNDARY_WORKFLOW_PATH', 'ROOT', 'RUN_CI_PATH', 'UNITY_BATCH_COMPILE_PATH', 'UNITY_COMPILE_WORKFLOW_PATH', 'UNITY_IL2CPP_PATH', 'WORKFLOW_PATHS', 'active_workflow_line_index', 'annotations', 'ast', 'contextlib', 'ctypes', 'dotnet_gate_covers_consumer', 'importlib', 'inspect', 'io', 'is_self_hosted_runs_on', 'json', 'load_module', 'module_registry', 'mock', 'normalize_workflow_expression', 'os', 'parse_workflow_jobs', 're', 'read_python_validation_source', 'read_runtime_validation_source', 'read_split_source', 'run_preinstalled_dotnet_gate', 'shutil', 'signal', 'subprocess', 'sys', 'tempfile', 'textwrap', 'threading', 'time', 'types', 'unittest', 'write_fake_dotnet_shim']
