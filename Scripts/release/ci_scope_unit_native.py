"""Fail-closed Windows ROS2 Native scoping for SDK unit .cs and .cs.meta changes."""

from __future__ import annotations

from collections import deque
import importlib.util
from pathlib import Path
import re
import subprocess
from typing import Iterable

SDK_UNIT_PREFIX = "Packages/dev.unity2foxglove.sdk/Tests/Unit/"
_NAMESPACE_RE = re.compile(r"\bnamespace\s+([A-Za-z_][\w.]*)\s*(?:\{|;)")
_TYPE_DECL_RE = re.compile(
    r"\b(?:class|struct|interface|enum|record)\s+(?P<name>[A-Za-z_]\w*)\s*(?:[:<{,(;\r\n]|$)"
)
_IDENT_RE = re.compile(r"\b[A-Za-z_]\w*\b")
_PREPROC_COND_RE = re.compile(r"(?m)^\s*#\s*(?:if|elif)\b")
_NATIVE_CODE_MARKER_RE = re.compile(
    r"\b(?:OSPlatform\.Windows|IsWindows|DllImport|RuntimeInformation|"
    r"UNITY_EDITOR_WIN|UNITY2FOXGLOVE_ROS2_FOR_UNITY|IncludeRos2ForUnityNative|"
    r"GeneratedImuFact|GeneratedPointCloud2Fact|WindowsFact|WindowsTheory)\b"
)
_CS_TOKEN_RE = re.compile(
    r"""//[^\n]*|/\*.*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'""",
    re.DOTALL,
)
_MAX_BATCH_BYTES = 32 * 1024 * 1024


def is_sdk_unit_cs_or_meta(path: str) -> bool:
    """Return True when path is a C# source or paired .cs.meta under SDK Tests/Unit."""
    return path.startswith(SDK_UNIT_PREFIX) and (path.endswith(".cs") or path.endswith(".cs.meta"))


def _strip_cs_comments_and_strings(source: str) -> str:
    """Blank comments and string/char literals while preserving newlines and directives."""
    return _CS_TOKEN_RE.sub(
        lambda m: "\n" * m.group(0).count("\n"),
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


def _collect_filter_matchers(
    registered_runs: set[str] | None,
) -> tuple[tuple[str, ...], tuple[str, ...]] | None:
    """Return lowercase (substring_groups, exact_type_fqns) matching native filter semantics."""
    if registered_runs is None:
        return None
    filter_mod = _load_filter_module()
    if filter_mod is None:
        return None
    groups = getattr(filter_mod, "_NATIVE_TEST_GROUPS", ())
    methods = getattr(filter_mod, "_NATIVE_TEST_METHODS", ())
    if not groups and not methods:
        return None
    group_lowers = tuple(sorted({g.lower() for g in groups if g}))
    exact_fqns: set[str] = set()
    for method in list(methods) + list(registered_runs):
        if "." in method:
            exact_fqns.add(method.rsplit(".", 1)[0].lower())
    return group_lowers, tuple(sorted(exact_fqns))


def _matches_native_filter(
    namespaces: list[str],
    declared_types: set[str],
    group_lowers: tuple[str, ...],
    exact_type_fqns: tuple[str, ...],
) -> bool:
    """Mirror windows_ros2_native_filter FullyQualifiedName substring/exact matching."""
    full_names: list[str] = []
    if namespaces:
        for ns in namespaces:
            for name in declared_types:
                full_names.append(f"{ns}.{name}.".lower())
                full_names.append(f"{ns}.{name}".lower())
    else:
        for name in declared_types:
            full_names.append(f".{name}.".lower())
            full_names.append(name.lower())

    for fqn in full_names:
        for group in group_lowers:
            if group in fqn or group.lstrip(".") in fqn:
                return True
        stripped = fqn.rstrip(".")
        if stripped in exact_type_fqns:
            return True
    return False


def _build_revision_closure(
    repo: Path,
    rev: str,
    group_lowers: tuple[str, ...],
    exact_type_fqns: tuple[str, ...],
) -> tuple[set[str], dict[str, set[str]], dict[str, str]] | None:
    """Build transitive native closure over all SDK unit .cs files at rev."""
    listing = _run_git(repo, ["ls-tree", "-r", "--name-only", rev, "--", SDK_UNIT_PREFIX])
    if listing is None:
        return None
    cs_paths = sorted(
        line
        for line in listing.decode("utf-8", errors="replace").splitlines()
        if line.endswith(".cs")
    )
    specs = [f"{rev}:{path}" for path in cs_paths]
    blobs = _batch_read_git_utf8(repo, specs)
    if blobs is None:
        return None

    stripped_by_path: dict[str, str] = {}
    type_owners: dict[str, set[str]] = {}
    declared_by_path: dict[str, set[str]] = {}
    seeds: set[str] = set()

    for path in cs_paths:
        text = blobs.get(f"{rev}:{path}")
        if text is None:
            return None
        if '"""' in text or _PREPROC_COND_RE.search(text):
            seeds.add(path)
        code = _strip_cs_comments_and_strings(text)
        stripped_by_path[path] = code
        namespaces = _NAMESPACE_RE.findall(code)
        declared = {match.group("name") for match in _TYPE_DECL_RE.finditer(code)}
        declared_by_path[path] = declared
        for name in declared:
            type_owners.setdefault(name, set()).add(path)
        if (
            "/ros2forunity/" in path.lower()
            or _NATIVE_CODE_MARKER_RE.search(code)
            or path.endswith("/TestSources.cs")
            or _matches_native_filter(namespaces, declared, group_lowers, exact_type_fqns)
        ):
            seeds.add(path)

    closure: set[str] = set(seeds)
    queue: deque[str] = deque(seeds)
    while queue:
        current = queue.popleft()
        code = stripped_by_path[current]
        idents = set(_IDENT_RE.findall(code))
        for ident in idents:
            owners = type_owners.get(ident)
            if not owners:
                continue
            for owner in owners:
                if owner not in closure:
                    closure.add(owner)
                    queue.append(owner)
    return closure, declared_by_path, stripped_by_path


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
    matchers = _collect_filter_matchers(registered_runs)
    if matchers is None:
        return True
    group_lowers, exact_type_fqns = matchers

    graphs: dict[str, tuple[set[str], dict[str, set[str]], dict[str, str]]] = {}
    for rev in (diff_base, head):
        graph = _build_revision_closure(repo, rev, group_lowers, exact_type_fqns)
        if graph is None:
            return True
        graphs[rev] = graph

    for status, path in candidates:
        if not is_sdk_unit_cs_or_meta(path):
            return True
        cs_path = path[:-5] if path.endswith(".cs.meta") else path
        revs_checked = 0
        if status != "A":
            revs_checked += 1
            closure, declared_by_path, _ = graphs[diff_base]
            if cs_path not in declared_by_path or not declared_by_path[cs_path]:
                return True
            if cs_path in closure:
                return True
        if status != "D":
            revs_checked += 1
            closure, declared_by_path, _ = graphs[head]
            if cs_path not in declared_by_path or not declared_by_path[cs_path]:
                return True
            if cs_path in closure:
                return True
        if revs_checked == 0:
            return True
    return False
