"""Fail-closed Windows ROS2 Native scoping for SDK unit .cs and .cs.meta changes."""

from __future__ import annotations

import importlib.util
from pathlib import Path
import re
import subprocess
from typing import Iterable

SDK_UNIT_PREFIX = "Packages/dev.unity2foxglove.sdk/Tests/Unit/"
_TYPE_DECL_RE = re.compile(
    r"\b(?:class|struct|interface|enum|record)\s+(?P<name>[A-Za-z_]\w*)\s*(?:[:<{,(;\r\n]|$)"
)
_NATIVE_CODE_MARKER_RE = re.compile(
    r"\b(?:OSPlatform\.Windows|IsWindows|DllImport|RuntimeInformation|"
    r"UNITY_EDITOR_WIN|IncludeRos2ForUnityNative|GeneratedImuFact|"
    r"GeneratedPointCloud2Fact|WindowsFact|WindowsTheory)\b"
)
_CS_TOKEN_RE = re.compile(
    r"""//[^\n]*|/\*.*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'""",
    re.DOTALL,
)
_MAX_BATCH_BYTES = 16 * 1024 * 1024


def is_sdk_unit_cs_or_meta(path: str) -> bool:
    """Return True when path is a C# source or paired .cs.meta under SDK Tests/Unit."""
    return path.startswith(SDK_UNIT_PREFIX) and (path.endswith(".cs") or path.endswith(".cs.meta"))


def _strip_cs_comments_and_strings(source: str) -> str:
    """Blank comments and string/char literals while preserving newlines and directives."""
    return _CS_TOKEN_RE.sub(
        lambda m: "\n" * m.group(0).count("\n") if m.group(0).startswith(("/", "\"", "@\"", "'")) else m.group(0),
        source,
    )


def _run_git(repo: Path, arguments: list[str], *, input_bytes: bytes | None = None) -> bytes | None:
    """Run git and return stdout bytes, or None on any failure."""
    try:
        completed = subprocess.run(
            ["git", *arguments],
            cwd=repo,
            input=input_bytes,
            capture_output=True,
            check=False,
            timeout=60,
        )
    except (OSError, subprocess.SubprocessError):
        return None
    if completed.returncode != 0:
        return None
    return completed.stdout


def _batch_read_git_utf8(repo: Path, specs: list[str]) -> dict[str, str | None] | None:
    """Read multiple revision:path UTF-8 blobs via one git cat-file --batch call."""
    if not specs:
        return {}
    raw = _run_git(repo, ["cat-file", "--batch"], input_bytes=("\n".join(specs) + "\n").encode("utf-8"))
    if raw is None:
        return None
    results: dict[str, str | None] = {}
    offset = 0
    total_bytes = 0
    for spec in specs:
        newline = raw.find(b"\n", offset)
        if newline < 0:
            return None
        header = raw[offset:newline].decode("utf-8", errors="replace")
        offset = newline + 1
        if header.endswith(" missing"):
            results[spec] = None
            continue
        parts = header.split()
        if len(parts) < 3:
            return None
        size = int(parts[2])
        total_bytes += size
        if total_bytes > _MAX_BATCH_BYTES:
            return None
        payload = raw[offset : offset + size]
        offset += size + 1
        try:
            results[spec] = payload.decode("utf-8")
        except UnicodeDecodeError:
            return None
    return results


def _load_filter_module():
    """Load windows_ros2_native_filter without assuming Scripts/release is on sys.path."""
    filter_path = Path(__file__).resolve().parent / "windows_ros2_native_filter.py"
    spec = importlib.util.spec_from_file_location("_u2f_windows_ros2_native_filter", filter_path)
    if spec is None or spec.loader is None:
        return None
    module = importlib.util.module_from_spec(spec)
    try:
        spec.loader.exec_module(module)
    except Exception:
        return None
    return module


def _tokens_from_entries(entries: Iterable[str]) -> set[str]:
    """Extract class/group identifier tokens from filter groups or method FQNs."""
    tokens: set[str] = set()
    for raw in entries:
        stripped = raw.strip(".")
        if not stripped:
            continue
        parts = [part for part in stripped.split(".") if part]
        if not parts:
            continue
        if raw.startswith("."):
            tokens.add(parts[-1])
        elif len(parts) >= 2:
            tokens.add(parts[-2])
        else:
            tokens.add(parts[0])
    return tokens


def _collect_native_tokens(registered_runs: set[str] | None) -> set[str] | None:
    """Combine static filter groups/methods with registered windows-ros2-native runs."""
    if registered_runs is None:
        return None
    filter_mod = _load_filter_module()
    if filter_mod is None:
        return None
    groups = getattr(filter_mod, "_NATIVE_TEST_GROUPS", ())
    methods = getattr(filter_mod, "_NATIVE_TEST_METHODS", ())
    if not groups and not methods:
        return None
    tokens = _tokens_from_entries(groups)
    tokens.update(_tokens_from_entries(methods))
    tokens.update(_tokens_from_entries(registered_runs))
    tokens.add("Ros2ForUnity")
    return tokens


def _is_native_peer_path(path: str, token_lowers: tuple[str, ...]) -> bool:
    """Return True when a unit test path matches Ros2ForUnity or any native token."""
    lower = path.lower()
    return "/ros2forunity/" in lower or any(token in lower for token in token_lowers)


def _read_native_peer_texts(
    repo: Path,
    revisions: tuple[str, ...],
    token_lowers: tuple[str, ...],
) -> dict[str, str] | None:
    """Load stripped UTF-8 contents of all native SDK unit .cs files across revisions."""
    specs: list[str] = []
    seen: set[str] = set()
    for rev in revisions:
        listing = _run_git(repo, ["ls-tree", "-r", "--name-only", rev, "--", SDK_UNIT_PREFIX])
        if listing is None:
            return None
        for line in listing.decode("utf-8", errors="replace").splitlines():
            if line.endswith(".cs") and _is_native_peer_path(line, token_lowers):
                spec = f"{rev}:{line}"
                if spec not in seen:
                    seen.add(spec)
                    specs.append(spec)
    blobs = _batch_read_git_utf8(repo, specs)
    if blobs is None:
        return None
    results: dict[str, str] = {}
    for spec, text in blobs.items():
        if text is None:
            return None
        results[spec] = _strip_cs_comments_and_strings(text)
    return results


def _candidate_requires_native(
    repo: Path,
    diff_base: str,
    head: str,
    status: str,
    path: str,
    token_lowers: tuple[str, ...],
    peer_cache: dict[str, dict[str, str] | None],
) -> bool:
    """Return True unless a changed SDK unit .cs/.cs.meta is proven non-native."""
    if not is_sdk_unit_cs_or_meta(path):
        return True
    cs_path = path[:-5] if path.endswith(".cs.meta") else path
    if _is_native_peer_path(cs_path, token_lowers) or cs_path.endswith("/TestSources.cs"):
        return True

    revisions_to_read: list[str] = []
    if status != "A":
        revisions_to_read.append(diff_base)
    if status != "D":
        revisions_to_read.append(head)
    specs = [f"{rev}:{cs_path}" for rev in revisions_to_read]
    blobs = _batch_read_git_utf8(repo, specs)
    if blobs is None:
        return True

    declared_types: set[str] = set()
    for spec in specs:
        text = blobs.get(spec)
        if text is None:
            return True
        code = _strip_cs_comments_and_strings(text)
        if _NATIVE_CODE_MARKER_RE.search(code):
            return True
        for match in _TYPE_DECL_RE.finditer(code):
            declared_types.add(match.group("name"))

    if not specs or not declared_types:
        return True
    if any(name.lower() in token_lowers for name in declared_types):
        return True

    if "peers" not in peer_cache:
        peer_cache["peers"] = _read_native_peer_texts(repo, (diff_base, head), token_lowers)
    peers = peer_cache["peers"]
    if peers is None:
        return True
    for name in declared_types:
        pattern = re.compile(rf"\b{re.escape(name)}\b")
        for spec, text in peers.items():
            if spec.split(":", 1)[1] != cs_path and pattern.search(text):
                return True
    return False


def any_candidate_requires_native(
    repo: Path,
    diff_base: str,
    head: str,
    candidates: list[tuple[str, str]],
    registered_runs: set[str] | None,
) -> bool:
    """Return True if any changed SDK unit .cs/.cs.meta cannot be proven non-native."""
    if not candidates:
        return False
    native_tokens = _collect_native_tokens(registered_runs)
    if not native_tokens:
        return True
    token_lowers = tuple(sorted(token.lower() for token in native_tokens))
    peer_cache: dict[str, dict[str, str] | None] = {}
    for status, path in candidates:
        if _candidate_requires_native(repo, diff_base, head, status, path, token_lowers, peer_cache):
            return True
    return False
