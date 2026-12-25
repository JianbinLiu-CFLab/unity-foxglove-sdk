"""Fail-closed Windows ROS2 Native scoping for SDK unit .cs and .cs.meta changes."""

from __future__ import annotations

from collections import deque
import importlib.util
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET

SDK_UNIT_PREFIX = "Packages/dev.unity2foxglove.sdk/Tests/Unit/"
UNIT_CSPROJ_PATH = f"{SDK_UNIT_PREFIX}FoxgloveSdk.UnitTests.csproj"
_PREPROC_COND_RE = re.compile(r"(?m)^\s*#\s*(?:if|elif|define|undef)\b")
_NATIVE_CODE_MARKER_RE = re.compile(
    r"\b(?:OSPlatform\.Windows|IsWindows|DllImport|RuntimeInformation|"
    r"UNITY_EDITOR_WIN|UNITY2FOXGLOVE_ROS2_FOR_UNITY|IncludeRos2ForUnityNative|"
    r"Generated\w*(?:Fact|Theory)|Windows\w*(?:Fact|Theory))\b"
)
_ASSEMBLY_OR_MODULE_ATTR_RE = re.compile(r"\[\s*(?:assembly|module)\s*:")
_EXTENSION_METHOD_RE = re.compile(
    r"[(,]\s*(?:\[[^\]]*\]\s*)*(?:(?:scoped|ref|in|readonly)\s+)*this\s+[A-Za-z_(]"
)
_ATTRIBUTE_BASE_RE = re.compile(r":[^;{]*\b(?:System\.)?Attribute\b")
_IMPLICIT_COUPLING_RE = re.compile(
    r"\b(?:operator|implicit|explicit|delegate|dynamic|extern\s+alias|global\s+using)\b|"
    r"\b(?:Deconstruct|GetEnumerator|GetAwaiter)\s*\("
)
_IDENT_RE = re.compile(r"\b[A-Za-z_]\w*\b")
_SYNTAX_TOKEN_RE = re.compile(
    r"[{}();,:]|\b(?:namespace|class|struct|interface|enum|record|delegate|where)\b|"
    r"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*"
)
_TYPE_KEYWORDS = frozenset({"class", "struct", "interface", "enum", "record"})
_NON_TYPE_NAMES = frozenset({"where", "new", "notnull", "unmanaged", "class", "struct", "default"})
_MAX_BATCH_BYTES = 32 * 1024 * 1024


class _InterpFrame:
    """State for one active C# interpolation hole inside an interpolated string."""

    __slots__ = ("verbatim", "brace_depth", "paren_depth", "bracket_depth", "ternary_depth", "in_format")

    def __init__(self, verbatim: bool) -> None:
        self.verbatim = verbatim
        self.brace_depth = 0
        self.paren_depth = 0
        self.bracket_depth = 0
        self.ternary_depth = 0
        self.in_format = False


def is_sdk_unit_cs_or_meta(path: str) -> bool:
    """Return True when path is a C# source or paired .cs.meta under SDK Tests/Unit."""
    return path.startswith(SDK_UNIT_PREFIX) and (path.endswith(".cs") or path.endswith(".cs.meta"))


def _emit_spacing(out: list[str], segment: str) -> None:
    """Replace a stripped lexical segment while preserving line breaks and token boundaries."""
    newlines = segment.count("\n")
    if newlines:
        out.append("\n" * newlines)
    else:
        out.append(" ")


def _strip_cs_comments_and_strings(source: str) -> str | None:
    """Strip C# comments/literals while keeping interpolation hole code; return None if unsupported."""
    if '"""' in source:
        return None

    out: list[str] = []
    interp_stack: list[_InterpFrame] = []
    i = 0
    n = len(source)
    at_line_start = True

    def scan_string(start: int, *, verbatim: bool, interpolated: bool) -> tuple[int, bool] | None:
        """Scan literal text until closing quote or unescaped '{'; return (next_index, opened_hole)."""
        j = start
        while j < n:
            ch = source[j]
            if interpolated and ch == "{":
                if j + 1 < n and source[j + 1] == "{":
                    j += 2
                    continue
                _emit_spacing(out, source[start:j])
                return j + 1, True
            if interpolated and ch == "}":
                if j + 1 < n and source[j + 1] == "}":
                    j += 2
                    continue
                return None
            if verbatim:
                if ch == '"':
                    if j + 1 < n and source[j + 1] == '"':
                        j += 2
                        continue
                    _emit_spacing(out, source[start : j + 1])
                    return j + 1, False
                j += 1
            else:
                if ch == "\\":
                    if j + 1 >= n:
                        return None
                    j += 2
                    continue
                if ch == '"':
                    _emit_spacing(out, source[start : j + 1])
                    return j + 1, False
                if ch == "\n":
                    return None
                j += 1
        return None

    def resume_interpolated(pos: int, verbatim: bool) -> int | None:
        """Continue scanning the string tail after closing an interpolation hole."""
        res = scan_string(pos, verbatim=verbatim, interpolated=True)
        if res is None:
            return None
        next_pos, opened_hole = res
        if opened_hole:
            interp_stack.append(_InterpFrame(verbatim=verbatim))
        return next_pos

    while i < n:
        ch = source[i]
        frame = interp_stack[-1] if interp_stack else None

        if frame is not None and frame.in_format:
            if ch == "{":
                return None
            if ch == "}":
                if i + 1 < n and source[i + 1] == "}":
                    i += 2
                    continue
                interp_stack.pop()
                out.append(" ")
                resumed = resume_interpolated(i + 1, frame.verbatim)
                if resumed is None:
                    return None
                i = resumed
                at_line_start = False
                continue
            if ch == "\n":
                out.append("\n")
            i += 1
            continue

        if at_line_start and ch == "#":
            end = source.find("\n", i)
            if end < 0:
                out.append(" ")
                i = n
            else:
                out.append("\n")
                i = end + 1
                at_line_start = True
            continue

        if source.startswith("//", i):
            end = source.find("\n", i + 2)
            if end < 0:
                out.append(" ")
                i = n
            else:
                out.append("\n")
                i = end + 1
                at_line_start = True
            continue

        if source.startswith("/*", i):
            end = source.find("*/", i + 2)
            if end < 0:
                return None
            _emit_spacing(out, source[i : end + 2])
            if "\n" in source[i : end + 2]:
                at_line_start = False
            i = end + 2
            continue

        if source.startswith('$@"', i) or source.startswith('@$"', i):
            res = scan_string(i + 3, verbatim=True, interpolated=True)
            if res is None:
                return None
            i, opened_hole = res
            if opened_hole:
                interp_stack.append(_InterpFrame(verbatim=True))
            at_line_start = False
            continue

        if source.startswith('$"', i):
            res = scan_string(i + 2, verbatim=False, interpolated=True)
            if res is None:
                return None
            i, opened_hole = res
            if opened_hole:
                interp_stack.append(_InterpFrame(verbatim=False))
            at_line_start = False
            continue

        if source.startswith('@"', i):
            res = scan_string(i + 2, verbatim=True, interpolated=False)
            if res is None:
                return None
            i, _ = res
            at_line_start = False
            continue

        if ch == '"':
            res = scan_string(i + 1, verbatim=False, interpolated=False)
            if res is None:
                return None
            i, _ = res
            at_line_start = False
            continue

        if ch == "'":
            j = i + 1
            while j < n:
                c = source[j]
                if c == "\\":
                    if j + 1 >= n:
                        return None
                    j += 2
                    continue
                if c == "'":
                    break
                if c == "\n":
                    return None
                j += 1
            if j >= n or source[j] != "'":
                return None
            out.append(" ")
            i = j + 1
            at_line_start = False
            continue

        if frame is not None:
            if ch == "{":
                frame.brace_depth += 1
            elif ch == "}":
                if frame.brace_depth > 0:
                    frame.brace_depth -= 1
                else:
                    if frame.paren_depth != 0 or frame.bracket_depth != 0:
                        return None
                    interp_stack.pop()
                    out.append(" ")
                    resumed = resume_interpolated(i + 1, frame.verbatim)
                    if resumed is None:
                        return None
                    i = resumed
                    at_line_start = False
                    continue
            elif ch == "(":
                frame.paren_depth += 1
            elif ch == ")":
                frame.paren_depth = max(0, frame.paren_depth - 1)
            elif ch == "[":
                frame.bracket_depth += 1
            elif ch == "]":
                frame.bracket_depth = max(0, frame.bracket_depth - 1)
            elif ch == "?" and frame.brace_depth == 0 and frame.paren_depth == 0 and frame.bracket_depth == 0:
                nxt = source[i + 1] if i + 1 < n else ""
                if nxt == "?":
                    out.append("??")
                    i += 2
                    at_line_start = False
                    continue
                if nxt not in {".", "["}:
                    frame.ternary_depth += 1
            elif ch == ":" and frame.brace_depth == 0 and frame.paren_depth == 0 and frame.bracket_depth == 0:
                if i + 1 < n and source[i + 1] == ":":
                    out.append("::")
                    i += 2
                    at_line_start = False
                    continue
                if frame.ternary_depth > 0:
                    frame.ternary_depth -= 1
                else:
                    frame.in_format = True
                    out.append(" ")
                    i += 1
                    at_line_start = False
                    continue

        out.append(ch)
        if ch == "\n":
            at_line_start = True
        elif ch not in {" ", "\t", "\r"}:
            at_line_start = False
        i += 1

    if interp_stack:
        return None
    return "".join(out)


def _extract_type_fqns(code: str) -> tuple[set[str], list[tuple[str, str]]] | None:
    """Parse nested block/file-scoped namespaces and nested types into (names, [(ns, type_path)])."""
    tokens = _SYNTAX_TOKEN_RE.findall(code)
    file_ns: list[str] = []
    scope_stack: list[tuple[str, str]] = []
    pending_scope: tuple[str, str] | None = None
    in_where_clause = False
    declared_names: set[str] = set()
    type_fqns: list[tuple[str, str]] = []
    prev_tok = ""
    i = 0
    total = len(tokens)

    while i < total:
        tok = tokens[i]
        if tok == "namespace":
            if i + 1 < total and re.fullmatch(r"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*", tokens[i + 1]):
                ns_name = tokens[i + 1]
                nxt = tokens[i + 2] if i + 2 < total else ""
                if nxt == ";":
                    file_ns.extend(ns_name.split("."))
                    prev_tok = ";"
                    i += 3
                    continue
                if nxt == "{":
                    pending_scope = ("ns", ns_name)
                    in_where_clause = False
                    prev_tok = ns_name
                    i += 2
                    continue
        elif tok == "where":
            in_where_clause = True
        elif tok in _TYPE_KEYWORDS:
            if tok == "record" and i + 1 < total and tokens[i + 1] in {"class", "struct"}:
                prev_tok = tok
                i += 1
                continue
            if (
                not in_where_clause
                and prev_tok not in {":", ","}
                and i + 1 < total
                and re.fullmatch(r"[A-Za-z_]\w*", tokens[i + 1])
                and tokens[i + 1] not in _NON_TYPE_NAMES
            ):
                type_name = tokens[i + 1]
                ns_parts = list(file_ns) + [name for kind, name in scope_stack if kind == "ns"]
                enclosing_types = [name for kind, name in scope_stack if kind == "type"]
                full_ns = ".".join(ns_parts)
                type_path = "+".join(enclosing_types + [type_name])
                declared_names.add(type_name)
                type_fqns.append((full_ns, type_path))
                pending_scope = ("type", type_name)
                prev_tok = type_name
                i += 2
                continue
        elif tok == "{":
            scope_stack.append(pending_scope if pending_scope is not None else ("block", ""))
            pending_scope = None
            in_where_clause = False
        elif tok == "}":
            if not scope_stack:
                return None
            scope_stack.pop()
            pending_scope = None
            in_where_clause = False
        elif tok == ";":
            pending_scope = None
            in_where_clause = False
        prev_tok = tok
        i += 1

    if scope_stack:
        return None
    return declared_names, type_fqns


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
    if any("\n" in spec or "\r" in spec for spec in specs):
        return None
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
    type_fqns: list[tuple[str, str]],
    group_lowers: tuple[str, ...],
    exact_type_fqns: tuple[str, ...],
) -> bool:
    """Mirror windows_ros2_native_filter FullyQualifiedName substring/exact matching."""
    full_names: list[str] = []
    for ns, type_path in type_fqns:
        short_name = type_path.split("+")[-1]
        dotted_path = type_path.replace("+", ".")
        if ns:
            for variant in (f"{ns}.{type_path}", f"{ns}.{dotted_path}", f"{ns}.{short_name}"):
                low = variant.lower()
                full_names.append(f"{low}.")
                full_names.append(low)
        else:
            for variant in (type_path, dotted_path, short_name):
                low = variant.lower()
                full_names.append(f".{low}.")
                full_names.append(low)

    for fqn in full_names:
        for group in group_lowers:
            if group in fqn or group.lstrip(".") in fqn:
                return True
        if fqn.rstrip(".") in exact_type_fqns:
            return True
    return False


def _list_cs_paths(repo: Path, rev: str) -> list[str] | None:
    """List UTF-8 SDK unit .cs paths at rev using NUL-delimited git ls-tree."""
    listing = _run_git(repo, ["ls-tree", "-r", "-z", "--name-only", rev, "--", SDK_UNIT_PREFIX])
    if listing is None:
        return None
    paths: list[str] = []
    for raw_entry in listing.split(b"\x00"):
        if not raw_entry:
            continue
        try:
            path = raw_entry.decode("utf-8", errors="strict")
        except UnicodeDecodeError:
            return None
        if "\n" in path or "\r" in path:
            return None
        if path.endswith(".cs"):
            paths.append(path)
    return sorted(paths)


def _msbuild_glob_to_regex(pattern: str) -> re.Pattern[str]:
    """Convert an MSBuild relative glob pattern to a case-insensitive regex."""
    normalized = pattern.strip().replace("\\", "/")
    parts: list[str] = ["^"]
    idx = 0
    while idx < len(normalized):
        if normalized.startswith("**/", idx):
            parts.append("(?:.*/)?")
            idx += 3
        elif normalized.startswith("**", idx):
            parts.append(".*")
            idx += 2
        elif normalized[idx] == "*":
            parts.append("[^/]*")
            idx += 1
        elif normalized[idx] == "?":
            parts.append("[^/]")
            idx += 1
        else:
            parts.append(re.escape(normalized[idx]))
            idx += 1
    parts.append("$")
    return re.compile("".join(parts), re.IGNORECASE)


def _extract_native_only_globs(csproj_text: str) -> tuple[re.Pattern[str], ...] | None:
    """Extract Compile Remove globs excluded from the default build for adapter/native lanes."""
    try:
        root = ET.fromstring(csproj_text)
    except ET.ParseError:
        return None
    globs: list[re.Pattern[str]] = []
    for elem in root.iter():
        if elem.tag.rsplit("}", 1)[-1] != "Compile":
            continue
        remove_attr = elem.attrib.get("Remove", "")
        cond = elem.attrib.get("Condition", "")
        if not remove_attr or "!=" not in cond:
            continue
        if "IncludeRos2ForUnityAdapter" not in cond and "IncludeRos2ForUnityNative" not in cond:
            continue
        for item in remove_attr.split(";"):
            cleaned = item.strip()
            if cleaned:
                globs.append(_msbuild_glob_to_regex(cleaned))
    if not globs:
        return None
    return tuple(globs)


def _has_implicit_coupling(code: str, declared: set[str]) -> bool:
    """Return True for declarations whose callers need not spell the declaring type name."""
    return (
        any(name.endswith("Attribute") for name in declared)
        or _ASSEMBLY_OR_MODULE_ATTR_RE.search(code) is not None
        or _EXTENSION_METHOD_RE.search(code) is not None
        or _ATTRIBUTE_BASE_RE.search(code) is not None
        or _IMPLICIT_COUPLING_RE.search(code) is not None
    )


def _build_revision_closure(
    repo: Path,
    rev: str,
    group_lowers: tuple[str, ...],
    exact_type_fqns: tuple[str, ...],
) -> tuple[set[str], dict[str, set[str]], dict[str, str]] | None:
    """Build transitive native closure over all SDK unit .cs files at rev."""
    cs_paths = _list_cs_paths(repo, rev)
    if cs_paths is None:
        return None
    csproj_spec = f"{rev}:{UNIT_CSPROJ_PATH}"
    specs = [csproj_spec] + [f"{rev}:{path}" for path in cs_paths]
    blobs = _batch_read_git_utf8(repo, specs)
    if blobs is None:
        return None
    csproj_text = blobs.get(csproj_spec)
    if csproj_text is None:
        return None
    native_only_globs = _extract_native_only_globs(csproj_text)
    if native_only_globs is None:
        return None

    stripped_by_path: dict[str, str] = {}
    type_owners: dict[str, set[str]] = {}
    declared_by_path: dict[str, set[str]] = {}
    seeds: set[str] = set()

    for path in cs_paths:
        text = blobs.get(f"{rev}:{path}")
        if text is None:
            return None
        if _PREPROC_COND_RE.search(text):
            seeds.add(path)
        code = _strip_cs_comments_and_strings(text)
        if code is None:
            stripped_by_path[path] = text
            declared_by_path[path] = set()
            seeds.add(path)
            continue
        stripped_by_path[path] = code
        parsed = _extract_type_fqns(code)
        if parsed is None:
            declared_by_path[path] = set()
            seeds.add(path)
            continue
        declared, type_fqns = parsed
        declared_by_path[path] = declared
        for name in declared:
            type_owners.setdefault(name, set()).add(path)
        rel_path = path[len(SDK_UNIT_PREFIX) :]
        if (
            "/ros2forunity/" in path.lower()
            or path.endswith("/TestSources.cs")
            or any(pattern.match(rel_path) for pattern in native_only_globs)
            or _NATIVE_CODE_MARKER_RE.search(code)
            or _has_implicit_coupling(code, declared)
            or _matches_native_filter(type_fqns, group_lowers, exact_type_fqns)
        ):
            seeds.add(path)

    closure: set[str] = set(seeds)
    queue: deque[str] = deque(seeds)
    while queue:
        current = queue.popleft()
        idents = set(_IDENT_RE.findall(stripped_by_path[current]))
        for ident in idents:
            for lookup in (ident, f"{ident}Attribute"):
                owners = type_owners.get(lookup)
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
