"""Reader-specific source-text ratchet checks."""

from __future__ import annotations

import hashlib
import re
import subprocess
from collections import Counter
from collections.abc import Collection
from pathlib import Path

try:
    from . import source_text_inventory_flow as _flow_module
    from . import source_text_inventory_readers as _readers_module
    from .source_text_inventory_retirement import RETIREMENT_REGISTRY
    from .source_text_inventory_ratchet_helpers import (
        _discovered_readers,
        _apply_harness_replacements,
        _load_ratchet_replacements,
        _ratchet_key,
        _ratchet_path,
    )
except ImportError:
    import source_text_inventory_flow as _flow_module
    import source_text_inventory_readers as _readers_module
    from source_text_inventory_retirement import RETIREMENT_REGISTRY
    from source_text_inventory_ratchet_helpers import (
        _discovered_readers,
        _apply_harness_replacements,
        _load_ratchet_replacements,
        _ratchet_key,
        _ratchet_path,
    )

_MISSING_READER_SIGNATURE = hashlib.sha256(b"").hexdigest()
_LEXICAL_TOKEN = re.compile(
    r"""(?P<skip>//[^\n]*|/\*.*?\*/|'(?:\\[^\n']+|\\'|[^'\\\n])')|(?P<prefix>[$@]*)(?P<quotes>"+)""", re.DOTALL
)
_DECLARATION_NAME = re.compile(r"\b(?P<name>[^\W\d]\w*)\s*(?:<[\w\s,.\[\]]*>\s*)?\(")
_DECLARATION_BODY = re.compile(r"\s*(?:where\b[^;{}]*?)?(?:\{|=>)")
_CONSTRUCTOR_CALL = re.compile(r"\s*:\s*(?:base|this)\s*\(")
_NOT_DECLARED = frozenset(
    "abstract and as async await base bool break byte case catch char checked class const continue decimal default delegate do "
    "double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is "
    "lock long nameof namespace new not null object operator or out override params private protected public readonly ref return "
    "sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe "
    "ushort using virtual void volatile when while with yield".split()
)


def _reader_helper_failures(
    root: Path,
    revision: str,
    base_helpers: dict[tuple[str, str], str],
    head_helpers: dict[tuple[str, str], str],
    reader_names: frozenset[str],
    retired_paths: set[str],
) -> list[str]:
    """Fail seed or discovered reader changes in base files unless the trusted base approves the exact digests."""
    _, names = _discovered_readers(root)
    names = names | reader_names
    listed = subprocess.run(
        ["git", "ls-tree", "-r", "--name-only", revision], cwd=root, check=False, capture_output=True, text=True
    )
    base_files = set(listed.stdout.splitlines())
    approved = {
        (_ratchet_path(entry["file"]), str(entry["validation_flag"]).strip(), entry["base_signature"], entry["head_signature"])
        for entry in _load_ratchet_replacements(root, revision)[0]
        if entry["class"] == "READER"
    }
    failures: list[str] = []
    for relative, helper in sorted(set(base_helpers) | set(head_helpers)):
        name = helper.split(":", 1)[0]
        base_digest = base_helpers.get((relative, helper), _MISSING_READER_SIGNATURE)
        head_digest = head_helpers.get((relative, helper), _MISSING_READER_SIGNATURE)
        if base_digest == head_digest or relative not in base_files:
            continue
        if relative in retired_paths and (relative, helper) not in head_helpers:
            continue
        if not (_readers_module._text_module.SEED_READER_NAME.fullmatch(name) or name in names):
            continue
        verdict = "APPROVED" if (_ratchet_path(relative), helper, base_digest, head_digest) in approved else "CHANGED"
        message = f"SOURCE_TEXT_RATCHET_READER_{verdict} file={relative} helper={helper} base={base_digest} head={head_digest}"
        if verdict == "APPROVED":
            print(message)
        else:
            failures.append(message)
    return failures

def _approved_reader_replacement_helpers(
    root: Path,
    revision: str,
    base_helpers: dict[tuple[str, str], str],
    head_helpers: dict[tuple[str, str], str],
) -> set[tuple[str, str]]:
    """Return helper identities with an exact trusted reader replacement approval."""
    replacements, _ = _load_ratchet_replacements(root, revision)
    approved: set[tuple[str, str]] = set()
    for entry in replacements:
        if entry["class"] != "READER":
            continue
        path = _ratchet_path(entry["file"])
        helper = str(entry["validation_flag"]).strip()
        base_digest = next(
            (digest for (candidate_path, candidate_helper), digest in base_helpers.items()
             if _ratchet_path(candidate_path) == path and candidate_helper == helper),
            None,
        )
        head_digest = next(
            (digest for (candidate_path, candidate_helper), digest in head_helpers.items()
             if _ratchet_path(candidate_path) == path and candidate_helper == helper),
            _MISSING_READER_SIGNATURE,
        )
        if base_digest == entry["base_signature"] and head_digest == entry["head_signature"]:
            approved.add((path, helper))
    return approved

def _reader_replacement_context(
    root: Path, revision: str
) -> tuple[set[str], frozenset[str]]:
    """Return trusted reader replacement paths and helper names."""
    replacements, _ = _load_ratchet_replacements(root, revision)
    readers = [entry for entry in replacements if entry["class"] == "READER"]
    paths = {
        str(entry["file"]).strip().replace("\\", "/")
        for entry in readers
    }
    names = frozenset(str(entry["validation_flag"]).strip() for entry in readers)
    return paths, names

def _changed_source_paths(root: Path, revision: str) -> set[str]:
    """Return tracked C# paths changed since one trusted revision."""
    completed = subprocess.run(
        ["git", "diff", "--name-only", revision, "--", "*.cs"],
        cwd=root,
        check=True,
        capture_output=True,
        text=True,
    )
    return {_ratchet_path(path) for path in completed.stdout.splitlines() if path.strip()}

def _canonical_path_collisions(paths: list[str]) -> set[str]:
    """Return case-folded paths that refer to more than one raw source path."""
    raw_paths: dict[str, set[str]] = {}
    for path in paths:
        raw_paths.setdefault(_ratchet_path(path), set()).add(path)
    return {
        normalized
        for normalized, candidates in raw_paths.items()
        if len(candidates) > 1
    }

def _approved_reader_change_isolated(
    root: Path,
    revision: str,
    approved_reader_helpers: set[tuple[str, str]],
    base_helpers: dict[tuple[str, str], str],
    head_helpers: dict[tuple[str, str], str],
    changed_source_paths: set[str],
) -> bool:
    """Return whether approved reader edits leave every other source byte unchanged."""
    helper_paths = [path for path, _ in set(base_helpers) | set(head_helpers)]
    if _canonical_path_collisions(helper_paths):
        return False
    path_lookup = {_ratchet_path(path): path for path in helper_paths}
    helpers_by_path: dict[str, set[str]] = {}
    for path, helper in approved_reader_helpers:
        helpers_by_path.setdefault(path, set()).add(helper.split(":", 1)[0])
    for normalized_path in changed_source_paths:
        original_path = path_lookup.get(normalized_path)
        names = helpers_by_path.get(normalized_path)
        if original_path is None or not names:
            return False
        base_file = subprocess.run(
            ["git", "show", f"{revision}:{original_path}"],
            cwd=root,
            check=False,
            capture_output=True,
        )
        head_path = root / original_path
        if base_file.returncode != 0 or not head_path.is_file():
            return False
        base_text = base_file.stdout.decode("utf-8", errors="replace")
        head_text = head_path.read_text(encoding="utf-8", errors="replace")
        normalized = []
        for text in (base_text, head_text):
            masked = _flow_module._strip_csharp_comments_and_strings(text)
            spans = [
                (method.body_start, method.body_end)
                for method in [
                    *_flow_module._method_infos(text, masked),
                    *_readers_module._generic_method_infos(masked),
                ]
                if method.name in names
            ]
            if len(spans) != len(names):
                return False
            for start, end in sorted(spans, reverse=True):
                text = text[:start] + "<approved-reader-body>" + text[end + 1 :]
            normalized.append(text)
        if normalized[0] != normalized[1]:
            return False
    return True

def _string_literal_end(text: str, token: re.Match[str]) -> int:
    """Return the offset after one C# string literal, including literals nested in its interpolation holes."""
    verbatim, dollars, quotes = "@" in token["prefix"], token["prefix"].count("$"), len(token["quotes"])
    raw = quotes >= 3 and not verbatim
    if quotes == 2 and not verbatim:
        return token.end()
    index = token.end() if raw else token.start("quotes") + 1
    while index < len(text):
        char = text[index]
        if raw and text.startswith('"' * quotes, index):
            return index + quotes
        if not raw and char == '"':
            if not (verbatim and text.startswith('""', index)):
                return index + 1
            index += 2
        elif not raw and not verbatim and char == "\\":
            index += 2
        elif dollars and char == "{":
            run = len(text[index:]) - len(text[index:].lstrip("{"))
            index += run
            depth = int(run >= dollars if raw else run % 2)
            while depth and index < len(text):
                nested = _LEXICAL_TOKEN.match(text, index)
                if nested:
                    index = nested.end() if nested["skip"] else _string_literal_end(text, nested)
                    continue
                depth += {"{": 1, "}": -1}.get(text[index], 0)
                index += 1
        else:
            index += 1
    return len(text)

def _mask_literals(text: str) -> tuple[str, str]:
    """Blank comments and literals at their offsets, and return the source of every interpolated string."""
    masked: list[str] = []
    interpolated: list[str] = []
    end = 0
    while token := _LEXICAL_TOKEN.search(text, end):
        masked.append(text[end : token.start()])
        end = token.end() if token["skip"] else _string_literal_end(text, token)
        literal = text[token.start() : end]
        masked.append(re.sub(r"[^\n]", " ", literal))
        if "$" in (token["prefix"] or ""):
            interpolated.append(literal)
    return "".join([*masked, text[end:]]), "\n".join(interpolated)

def _brace_blocks(masked: str) -> list[tuple[int, int, int]]:
    """Return the header start, opening and closing offset of every brace block, outermost first."""
    blocks: list[tuple[int, int, int]] = []
    header_starts = [0]
    opened: list[tuple[int, int]] = []
    for match in re.finditer(r"[;()\[\]{}]", masked):
        offset = match.start()
        if match[0] in "([{":
            opened.append((header_starts[-1], offset))
            header_starts.append(offset + 1)
        elif match[0] == ";":
            header_starts[-1] = offset + 1
        elif opened:
            header_start, opening = opened.pop()
            header_starts.pop()
            if masked[opening] == "{":
                blocks.append((header_start, opening, offset))
                header_starts[-1] = offset + 1
    blocks.extend((start, opening, len(masked)) for start, opening in opened if masked[opening] == "{")
    return sorted(blocks, key=lambda block: block[1])

def _string_taking_methods(masked: str) -> list[tuple[str, int, int, int]]:
    """Return the name, declaration start, name offset and end of every method body whose parameters mention string."""
    methods: list[tuple[str, int, int, int]] = []
    for match in _DECLARATION_NAME.finditer(masked):
        close = _readers_module._text_module._balanced_call_end(masked, match.end() - 1)
        keyword = match["name"] in _NOT_DECLARED and masked[match.start() - 1 : match.start()] != "@"
        if close is None or keyword or not re.search(r"\b[Ss]tring\b", masked[match.end() : close]):
            continue
        chained = _CONSTRUCTOR_CALL.match(masked, close + 1)
        if chained:
            close = _readers_module._text_module._balanced_call_end(masked, chained.end() - 1) or close
        body = _DECLARATION_BODY.match(masked, close + 1)
        start = max(masked.rfind(boundary, 0, match.start()) for boundary in ";{}") + 1
        if not body or re.search(r"\bnew\s+(?:[\w:]+\s*\.\s*)*@?$", masked[start : match.start()]):
            continue
        block = body[0].endswith("{")
        end, depth = body.end() - block, 0
        while end < len(masked):
            depth += (masked[end] in "([{") - (masked[end] in ")]}")
            if depth < 0 or (depth == 0 and masked[end] == ("}" if block else ";")):
                break
            end += 1
        methods.append((match["name"], start, match.start(), end))
    return methods

def _unbound_text_helpers(text: str) -> tuple[dict[str, str], set[str]]:
    """Hash the string-taking methods the harness signature skips, and return every identifier the code mentions."""
    harness_mask = _flow_module._strip_csharp_comments_and_strings(text)
    bound = {
        re.compile(rf"\b{method.name}\s*\(").search(harness_mask, method.start).start()
        for method in _flow_module._method_infos(text, harness_mask)
        if _flow_module._is_harness_method(method, harness_mask)
    }
    masked, interpolated = _mask_literals(text)
    declarations: dict[str, list[str]] = {}
    blocks = _brace_blocks(masked)
    for name, start, name_start, end in _string_taking_methods(masked):
        if name_start not in bound:
            headers = [text[first : opening + 1] for first, opening, closing in blocks if opening < name_start < closing]
            declaration = (*headers, text[start:name_start], text[name_start : end + 1])
            declarations.setdefault(name, []).append(" ".join(map(_flow_module._normalize_csharp_expression, declaration)))
    digests = {
        name: hashlib.sha256("\n".join(bodies).encode("utf-8")).hexdigest()
        for name, bodies in declarations.items()
    }
    return digests, set(re.findall(r"[^\W\d]\w*", masked + "\n" + interpolated))

def _text_helper_changes(base_text: str, head_text: str) -> list[tuple[str, str, str]]:
    """Return the name and digests of every differing helper that keeps its name or may have been replaced by another one."""
    base_helpers, base_names = _unbound_text_helpers(base_text)
    head_helpers, head_names = _unbound_text_helpers(head_text)
    compared = base_names & head_names
    lost, gained = base_helpers.keys() - head_names, head_helpers.keys() - base_names
    if lost and gained:
        compared |= lost | gained
    digests = [
        (name, base_helpers.get(name, _MISSING_READER_SIGNATURE), head_helpers.get(name, _MISSING_READER_SIGNATURE))
        for name in sorted((base_helpers.keys() | head_helpers.keys()) & compared)
    ]
    return [change for change in digests if change[1] != change[2]]

def _text_helper_failures(
    root: Path,
    revision: str,
    base_rows: list[dict[str, object]],
    head_rows: list[dict[str, object]],
    reader_hashed: Collection[tuple[str, str]] = (),
) -> list[str]:
    """Fail changed string-taking helpers of row-bearing files unless another rule hashes them or the trusted base approves the exact digests.

    This rule guards against weakening helpers in files that retain inventory rows; it is not a full C# semantic analyzer.
    Out of scope: helpers without `string` in their parameter list or wrappers, helpers in other files (including partial siblings),
    field or property values, indexers and operators, and files without inventory rows.
    """
    readers = _discovered_readers(root)[1] | _reader_replacement_context(root, revision)[1]
    base_files, head_files = (
        {_ratchet_path(row.get("file", "")): str(row.get("file", "")).replace("\\", "/") for row in rows}
        for rows in (base_rows, head_rows)
    )
    approved = {
        (_ratchet_path(entry["file"]), str(entry["validation_flag"]).strip(), entry["base_signature"], entry["head_signature"])
        for entry in _load_ratchet_replacements(root, revision)[0]
        if entry["class"] == "HELPER"
    }
    failures: list[str] = []
    for path in sorted(base_files.keys() & head_files.keys()):
        file = head_files[path]
        base = subprocess.run(["git", "show", f"{revision}:{base_files[path]}"], cwd=root, check=False, capture_output=True)
        if base.returncode != 0 or not (root / file).is_file():
            continue
        base_text = base.stdout.decode("utf-8", errors="replace").replace("\r\n", "\n")
        head_text = (root / file).read_text(encoding="utf-8", errors="replace")
        if base_text == head_text:
            continue
        for helper, base_digest, head_digest in _text_helper_changes(base_text, head_text):
            if helper in readers and (base_files[path], helper) in reader_hashed:
                continue
            verdict = "APPROVED" if (path, helper, base_digest, head_digest) in approved else "CHANGED"
            message = f"SOURCE_TEXT_RATCHET_TEXT_HELPER_{verdict} file={file} helper={helper} base={base_digest} head={head_digest}"
            if verdict == "APPROVED":
                print(message)
            else:
                failures.append(message)
    return failures

def _harness_change_failures(
    root: Path,
    revision: str,
    base_rows: list[dict[str, object]],
    head_rows: list[dict[str, object]],
    base_helpers: dict[tuple[str, str], str],
    head_helpers: dict[tuple[str, str], str],
    approved_reader_helpers: set[tuple[str, str]],
    reader_changes_isolated: bool,
    retired_paths: set[str],
) -> tuple[list[str], list[str]]:
    """Fail closed when a source assertion's harness signature changes unexpectedly."""
    base_harness: dict[tuple[str, str, str], Counter[str]] = {}
    head_harness: dict[tuple[str, str, str], Counter[str]] = {}
    for row in base_rows:
        base_harness.setdefault(_ratchet_key(row), Counter())[str(row.get("harness_signature", ""))] += 1
    for row in head_rows:
        head_harness.setdefault(_ratchet_key(row), Counter())[str(row.get("harness_signature", ""))] += 1
    changed_helpers = {
        (path, helper)
        for path, helper in set(base_helpers) | set(head_helpers)
        if base_helpers.get((path, helper)) != head_helpers.get((path, helper))
    }
    only_approved_reader_changes = (
        bool(changed_helpers)
        and {(_ratchet_path(path), helper) for path, helper in changed_helpers} <= approved_reader_helpers
        and reader_changes_isolated
    )
    failures: list[str] = []
    for key in sorted(set(base_harness) | set(head_harness)):
        if key not in base_harness or key not in head_harness:
            continue
        if base_harness.get(key, Counter()) == head_harness.get(key, Counter()):
            continue
        if not only_approved_reader_changes:
            failures.append(
                f"SOURCE_TEXT_RATCHET_HARNESS_CHANGED file={key[0]} "
                f"flag={key[1]} class={key[2]}"
            )
    approval_errors = _apply_harness_replacements(
        root,
        revision,
        failures,
        base_rows,
        head_rows,
        {
            key for key in changed_helpers
            if (key[0] not in retired_paths or key in head_helpers)
            and (_ratchet_path(key[0]), key[1]) not in approved_reader_helpers
        },
        retired_paths | {RETIREMENT_REGISTRY} if retired_paths else set(),
    )
    failures.extend(_text_helper_failures(root, revision, base_rows, head_rows, base_helpers))
    return failures, approval_errors

