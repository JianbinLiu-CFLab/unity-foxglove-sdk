from __future__ import annotations
from .source_discovery import *
from .foundation import __decomposed_authority_paths

__ALLOWED_DECOMPOSED_SOURCE_PART_PATHS = frozenset(
    {
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolAuthorityTests/U2R2ProtocolAuthorityTests.Admission.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolAuthorityTests/U2R2ProtocolAuthorityTests.Cleanup.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolAuthorityTests/U2R2ProtocolAuthorityTests.Concurrency.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolAuthorityTests/U2R2ProtocolAuthorityTests.Replay.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolAuthorityTests/U2R2ProtocolAuthorityTests.Identity.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolAuthorityTests/U2R2ProtocolAuthorityTests.Lifecycle.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolAuthorityTests/U2R2ProtocolAuthorityTests.Limits.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolAuthorityTests/U2R2ProtocolAuthorityTests.Scenarios.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolAuthorityTests/U2R2ProtocolAuthorityTests.Helpers.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ResourceAccounting.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2SessionState.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2OutboundFrame.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2OutboundLeases.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2BoundedOutboundScheduler.QueueState.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2RequestReplayAuthority.Claims.cs",
    }
)

__KNOWN_DECOMPOSED_PROTOCOL_SOURCE_PATHS = __ALLOWED_DECOMPOSED_SOURCE_PART_PATHS | frozenset(
    {
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ContractAuthority/U2R2ContractAuthority.Lifecycle.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ContractAuthority/U2R2ContractAuthority.Registration.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ContractAuthority/U2R2ContractAuthority.Removal.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ContractAuthority/U2R2ContractAuthority.State.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ContractAuthority/U2R2ContractAdmissions.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ResourceAccounting.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ProtocolCodec.Frames.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ProtocolCodec.HeaderValidation.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ProtocolCodec.JsonParser.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2LegacyV1Codec.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Runtime/Protocol/U2R2ProtocolCodec.MessageParsing.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolV2Tests/U2R2ProtocolV2Tests.Decoder.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolV2Tests/U2R2ProtocolV2Tests.Envelope.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolV2Tests/U2R2ProtocolV2Tests.Fixtures.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolV2Tests/U2R2ProtocolV2Tests.NegativeVectors.cs",
        "Packages/ros2/dev.terun.ros2.bridge/Tests/Unit/Protocol/U2R2ProtocolV2Tests/U2R2ProtocolV2Tests.Responses.cs",
    }
)
_PHASE192_FACADE_FILE = __import__("pathlib").Path(__file__).resolve().parents[1] / "ros2_bridge_provenance.py"
__file__ = str(_PHASE192_FACADE_FILE)
del _PHASE192_FACADE_FILE


def __validate_decomposed_source_files(
    repository: pathlib.Path,
    payload: Mapping[str, object],
    discovered_sources: set[str],
    introduced_sources: Mapping[str, str],
) -> tuple[set[str], set[str], list[str]]:
    """Validate source-map parts and return their paths and canonical originals."""

    errors: list[str] = []
    part_paths: set[str] = set()
    original_paths: set[str] = set()
    records = payload.get("decomposedSources", [])
    if not isinstance(records, list):
        return part_paths, original_paths, errors

    for index, record in enumerate(records):
        if not isinstance(record, Mapping):
            continue
        original = record.get("originalPath")
        revision = record.get("sourceRevision")
        original_digest = record.get("originalSha256")
        parts = record.get("parts")
        if not isinstance(original, str) or not isinstance(revision, str):
            continue
        try:
            original = _canonical_relative_path(
                original,
                label=f"decomposedSources[{index}].originalPath",
            )
        except ValueError as exc:
            errors.append(str(exc))
            continue
        original_paths.add(original)
        if original not in discovered_sources:
            errors.append(
                f"decomposed source original is not present in the working tree: {original}"
            )
        if original not in introduced_sources:
            errors.append(
                f"decomposed source original is outside the fixed Phase186B source set: {original}"
            )
        try:
            if _subprocess_lines(["git", "cat-file", "-t", revision], repository)[0] != "commit":
                errors.append(f"decomposed source revision is not a commit: {revision}")
            ancestor = subprocess.run(
                ["git", "merge-base", "--is-ancestor", revision, "HEAD"],
                cwd=repository,
                check=False,
                capture_output=True,
            )
            if ancestor.returncode != 0:
                errors.append(f"decomposed source revision is not an ancestor of HEAD: {revision}")
            try:
                original_bytes = _git_blob(repository, revision, original)
            except RuntimeError:
                original_bytes = _git_blob(repository, revision, original.replace(_BRIDGE_ROOT, _FORMER_BRIDGE_ROOT, 1))
            if _sha256_bytes(_canonical_source_bytes(original_bytes)) != original_digest:
                errors.append(
                    f"{original}: decomposed source originalSha256 does not match "
                    f"{revision}:{original}"
                )
            line_count = len(original_bytes.decode("utf-8", errors="strict").splitlines())
        except (IndexError, OSError, RuntimeError, UnicodeDecodeError, ValueError) as exc:
            errors.append(f"could not validate decomposed source baseline {original}: {exc}")
            line_count = 0
        if not isinstance(parts, list):
            continue
        for part_index, part in enumerate(parts):
            if not isinstance(part, Mapping):
                continue
            path = part.get("path")
            digest = part.get("sha256")
            moved_range = part.get("movedRange")
            if not isinstance(path, str):
                continue
            try:
                path = _canonical_relative_path(
                    path,
                    label=f"decomposedSources[{index}].parts[{part_index}].path",
                )
            except ValueError as exc:
                errors.append(str(exc))
                continue
            if path not in discovered_sources:
                errors.append(
                    "decomposed source part is not a discovered protocol source: "
                    + path
                )
                continue
            part_paths.add(path)
            try:
                raw = _resolve_regular_file_contained(
                    repository,
                    path,
                    label="decomposed source part",
                ).read_bytes()
                if _sha256_bytes(_canonical_source_bytes(raw)) != digest:
                    errors.append(f"{path}: decomposed source sha256 mismatch")
            except (OSError, ValueError) as exc:
                errors.append(str(exc))
            if isinstance(moved_range, Mapping):
                start = moved_range.get("startLine")
                end = moved_range.get("endLine")
                if (
                    type(start) is int
                    and type(end) is int
                    and (start < 1 or end < start or end > line_count)
                ):
                    errors.append(f"{path}: decomposed source movedRange is outside the baseline")

    unmapped = discovered_sources - part_paths - original_paths
    unexpected = sorted(unmapped - set(introduced_sources))
    if unexpected:
        errors.append(
            "protocol source files are outside the fixed Phase186B introduced set: "
            + ", ".join(unexpected)
        )
    return part_paths, original_paths, errors


def __discover_decomposed_source_part_paths(
    repository: pathlib.Path,
) -> set[str]:
    """Return the reviewed tracked protocol decomposition parts."""

    try:
        tracked_paths = _subprocess_nul_paths(["git", "ls-files", "-z"], repository)
    except (OSError, RuntimeError):
        return set()

    paths: set[str] = set()
    for path in sorted(__ALLOWED_DECOMPOSED_SOURCE_PART_PATHS):
        if path not in tracked_paths:
            continue
        try:
            _resolve_regular_file_contained(
                repository,
                path,
                label="decomposed source part",
            )
        except (OSError, ValueError):
            continue
        paths.add(path)
    return paths


def __is_decomposed_protocol_source_path(path: str) -> bool:
    """Return whether a tracked path is a protocol decomposition source."""

    pure = pathlib.PurePosixPath(path)
    for root, pattern in _PROTOCOL_SOURCE_ROOTS[:2]:
        root_parts = pathlib.PurePosixPath(root).parts
        if pure.parts[: len(root_parts)] != root_parts:
            continue
        if not fnmatch.fnmatchcase(pure.name.casefold(), pattern.casefold()):
            continue
        if any(part.casefold() == "decomposed" for part in pure.parts[len(root_parts) :]):
            return True
    return False


def __validate_decomposed_source_tree(repository: pathlib.Path) -> list[str]:
    """Reject unreviewed or unsafe tracked protocol decomposition sources."""

    try:
        tracked_paths = _subprocess_nul_paths(["git", "ls-files", "-z"], repository)
    except (OSError, RuntimeError) as exc:
        return [f"could not inspect tracked decomposed protocol sources: {exc}"]

    errors: list[str] = []
    for path in sorted(
        path for path in tracked_paths if __is_decomposed_protocol_source_path(path)
    ):
        if path not in __KNOWN_DECOMPOSED_PROTOCOL_SOURCE_PATHS:
            errors.append("unknown decomposed protocol source: " + path)
            continue
        try:
            _resolve_regular_file_contained(
                repository,
                path,
                label="decomposed protocol source",
            )
        except (OSError, ValueError) as exc:
            errors.append(str(exc))
    return errors


def validate_repository_provenance(
    repository: pathlib.Path,
    reference_root: pathlib.Path,
    ledger_path: pathlib.Path,
) -> list[str]:
    """Validate the checked-out official reference and every ledgered implementation."""

    repository = repository.resolve()
    reference_root = reference_root.resolve()
    requested_ledger = _absolute_lexical_path(ledger_path)
    canonical_ledger = repository.joinpath(
        *pathlib.PurePosixPath(_LEDGER_RELATIVE).parts
    )
    if os.path.normcase(str(requested_ledger)) != os.path.normcase(
        str(canonical_ledger)
    ):
        return [
            "ledger path must be the canonical release authority: "
            f"{_LEDGER_RELATIVE}"
        ]
    try:
        ledger_path = _resolve_regular_file_contained(
            repository,
            _LEDGER_RELATIVE,
            label="canonical ledger",
        )
    except (OSError, ValueError) as exc:
        return [f"could not read provenance ledger: {exc}"]
    errors: list[str] = []
    if not ledger_path.is_relative_to(repository):
        return ["provenance ledger resolves outside repository"]
    try:
        payload = _read_json(ledger_path)
    except (OSError, ValueError, json.JSONDecodeError) as exc:
        return [f"could not read provenance ledger: {exc}"]

    try:
        git_top_level = pathlib.Path(
            _subprocess_lines(
                ["git", "rev-parse", "--show-toplevel"],
                reference_root,
            )[0]
        ).resolve(strict=True)
        if os.path.normcase(str(git_top_level)) != os.path.normcase(
            str(reference_root)
        ):
            return ["reference_root must be the exact Git top-level"]
    except (IndexError, OSError, RuntimeError) as exc:
        return [f"could not resolve reference Git top-level: {exc}"]

    try:
        revision_lines = _subprocess_lines(
            ["git", "rev-parse", "HEAD"],
            reference_root,
        )
        actual_revision = revision_lines[0]
        status = _subprocess_lines(
            ["git", "status", "--porcelain=v1", "--untracked-files=all"],
            reference_root,
        )
        if any(not line.startswith("?? ") for line in status):
            errors.append("reference checkout has tracked modifications")
        if any(line.startswith("?? ") for line in status):
            errors.append("reference checkout has untracked files")
        remotes = _subprocess_lines(
            ["git", "remote", "get-url", "origin"],
            reference_root,
        )
        if not remotes or remotes[0] != _REFERENCE_REMOTE:
            errors.append("reference origin is not the official ROS-TCP-Connector URL")
        actual_tree = _subprocess_lines(
            ["git", "show", "-s", "--format=%T", actual_revision],
            reference_root,
        )[0]
        actual_date = _subprocess_lines(
            ["git", "show", "-s", "--format=%cI", actual_revision],
            reference_root,
        )[0]
        actual_subject = _subprocess_lines(
            ["git", "show", "-s", "--format=%s", actual_revision],
            reference_root,
        )[0]
        if actual_tree != _REFERENCE_TREE:
            errors.append(
                f"reference tree mismatch: expected {_REFERENCE_TREE}, "
                f"observed {actual_tree}"
            )
        if actual_date != _REFERENCE_DATE:
            errors.append(
                f"reference commitDate mismatch: expected {_REFERENCE_DATE!r}, "
                f"observed {actual_date!r}"
            )
        if actual_subject != _REFERENCE_SUBJECT:
            errors.append(
                f"reference subject mismatch: expected {_REFERENCE_SUBJECT!r}, "
                f"observed {actual_subject!r}"
            )
    except (OSError, RuntimeError, IndexError) as exc:
        return errors + [f"could not inspect reference checkout: {exc}"]

    try:
        license_bytes = _git_blob(reference_root, actual_revision, "LICENSE")
        license_digest = _sha256_bytes(license_bytes)
        if license_digest != _REFERENCE_LICENSE_SHA256:
            errors.append(
                "reference LICENSE blob SHA-256 mismatch: "
                f"expected {_REFERENCE_LICENSE_SHA256}, observed {license_digest}"
            )
    except (OSError, RuntimeError, ValueError) as exc:
        errors.append(f"could not read pinned reference LICENSE blob: {exc}")

    reference = payload.get("reference")
    inspected = reference.get("inspectedFiles", []) if isinstance(reference, Mapping) else []
    reference_sources: dict[str, str] = {}
    for relative in inspected if isinstance(inspected, list) else []:
        if not isinstance(relative, str):
            continue
        try:
            canonical = _canonical_relative_path(
                relative,
                label="inspected reference file",
            )
            reference_sources[canonical] = _git_blob(
                reference_root,
                actual_revision,
                canonical,
            ).decode("utf-8", errors="strict")
        except (OSError, RuntimeError, UnicodeDecodeError, ValueError) as exc:
            errors.append(
                f"could not read pinned inspected reference file {relative}: {exc}"
            )

    discovered_sources, discovery_errors = _discover_protocol_sources(repository)
    errors.extend(discovery_errors)
    introduced_sources, introduced_errors = _phase186b_introduced_sources(repository)
    errors.extend(introduced_errors)
    errors.extend(
        _validate_canonical_ledger_schema(payload, introduced_sources)
    )
    errors.extend(__validate_decomposed_source_tree(repository))
    known_decomposed_sources = set(__KNOWN_DECOMPOSED_PROTOCOL_SOURCE_PATHS)
    phase186b_discovered_sources = discovered_sources - known_decomposed_sources
    discovered_for_parts = (
        phase186b_discovered_sources
        | __discover_decomposed_source_part_paths(repository)
    )
    part_paths, mapped_originals, source_map_errors = __validate_decomposed_source_files(
        repository,
        payload,
        discovered_for_parts,
        introduced_sources,
    )
    errors.extend(source_map_errors)
    canonical_discovered_sources = (
        phase186b_discovered_sources - part_paths
    ) | mapped_originals
    if canonical_discovered_sources != set(introduced_sources):
        missing = sorted(set(introduced_sources) - canonical_discovered_sources)
        extra = sorted(canonical_discovered_sources - set(introduced_sources))
        if missing:
            errors.append(
                "fixed Phase186B protocol source files are missing: "
                + ", ".join(missing)
            )
        if extra:
            errors.append(
                "protocol source files are outside the fixed Phase186B introduced set: "
                + ", ".join(extra)
            )

    decomposed_authorities = __decomposed_authority_paths(repository)
    expected_implementation_paths = (
        canonical_discovered_sources
        | set(_REQUIRED_RECORDED_AUTHORITIES)
        | set(decomposed_authorities)
    )
    for relative in (
        *_REQUIRED_RECORDED_AUTHORITIES,
        *_REQUIRED_UNRECORDED_AUTHORITIES,
        *decomposed_authorities,
    ):
        try:
            _resolve_regular_file_contained(
                repository,
                relative,
                label="required Phase186B authority",
            )
        except (OSError, ValueError) as exc:
            errors.append(str(exc))

    implementation_sources: dict[str, str] = {}
    implementation_source_bytes: dict[str, bytes] = {}
    for relative in sorted(expected_implementation_paths):
        try:
            path = _resolve_regular_file_contained(
                repository,
                relative,
                label="implementation file",
            )
            raw = path.read_bytes()
            implementation_source_bytes[relative] = _canonical_source_bytes(raw)
            implementation_sources[relative] = raw.decode("utf-8", errors="strict")
        except (OSError, UnicodeDecodeError, ValueError) as exc:
            errors.append(f"could not read implementation file {relative}: {exc}")

    errors.extend(
        validate_ledger_payload(
            payload,
            actual_revision=actual_revision,
            implementation_sources=implementation_sources,
            reference_sources=reference_sources,
            implementation_bytes=implementation_source_bytes,
        )
    )
    records = payload.get("implementations")
    record_by_path = {
        str(record.get("path")): record
        for record in records
        if isinstance(record, Mapping) and isinstance(record.get("path"), str)
    } if isinstance(records, list) else {}
    for path, revision in introduced_sources.items():
        record = record_by_path.get(path)
        if record is not None and record.get("introducedIn") != revision:
            errors.append(
                f"{path}: introducedIn must be {revision} because diff-tree "
                "records it as added there"
            )
    for path, record in record_by_path.items():
        if path not in introduced_sources and "introducedIn" in record:
            errors.append(
                f"{path}: introducedIn is present but the fixed Phase186B "
                "diff-tree source set does not contain this path"
            )
    declared_commits = payload.get("introducedSourceCommits")
    expected_commits = [
        {
            "revision": revision,
            "subject": subject,
            "sourceCount": count,
        }
        for revision, subject, count in _PHASE186B_SOURCE_COMMITS
    ]
    if not _strict_json_equal(declared_commits, expected_commits):
        errors.append(
            "introducedSourceCommits must match the two fixed Phase186B Git commits"
        )
    if payload.get("ledgerPath") != _LEDGER_RELATIVE:
        errors.append(f"ledgerPath must be exactly {_LEDGER_RELATIVE!r}")
    errors.extend(
        _validate_v1_repository_authority(
            repository,
            payload,
            implementation_sources,
        )
    )
    return errors
def _git_tree_paths(repository: pathlib.Path, revision: str) -> list[str]:
    """List canonical paths stored in one immutable Git tree."""

    output = _subprocess_bytes(
        ["git", "ls-tree", "-r", "--name-only", "-z", revision],
        repository,
    )
    return [
        raw.decode("utf-8", errors="strict")
        for raw in output.split(b"\0")
        if raw
    ]
def _scope_paths(all_paths: Sequence[str], scope: Mapping[str, object]) -> list[str]:
    """Select inventory paths using canonical prefixes, exact paths, and globs."""

    prefixes = scope.get("prefixes", [])
    exact_paths = scope.get("exactPaths", [])
    globs = scope.get("globs", [])
    if not all(isinstance(value, list) for value in (prefixes, exact_paths, globs)):
        raise ValueError("inventory selectors must be arrays")
    normalized_prefixes, prefix_errors = _canonical_path_list(
        prefixes,
        label="inventory prefixes",
    )
    normalized_exact_list, exact_errors = _canonical_path_list(
        exact_paths,
        label="inventory exactPaths",
    )
    normalized_globs, glob_errors = _canonical_path_list(
        globs,
        label="inventory globs",
    )
    selector_errors = prefix_errors + exact_errors + glob_errors
    portable_selectors: dict[str, str] = {}
    for selector in normalized_prefixes + normalized_exact_list + normalized_globs:
        identity = unicodedata.normalize("NFC", selector).casefold()
        previous = portable_selectors.get(identity)
        if previous is not None:
            selector_errors.append(
                "inventory selectors have a case-insensitive duplicate: "
                f"{previous!r} and {selector!r}"
            )
        portable_selectors[identity] = selector
    if selector_errors:
        raise ValueError("; ".join(selector_errors))
    prefix_identities = tuple(prefix + "/" for prefix in normalized_prefixes)
    normalized_exact = set(normalized_exact_list)
    return sorted(
        path
        for path in all_paths
        if path in normalized_exact
        or any(path.startswith(prefix) for prefix in prefix_identities)
        or any(fnmatch.fnmatchcase(path, pattern) for pattern in normalized_globs)
    )


__all__ = [name for name in globals() if not name.startswith("__")]
