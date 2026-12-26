"""Support functions for the source-text count ratchet."""

from __future__ import annotations

import hashlib
import json
import re
import subprocess
import tarfile
import tempfile
from collections import Counter
from pathlib import Path

try:
    from . import source_text_inventory_behavior as _behavior
    from . import source_text_inventory_flow as _flow_module
    from . import source_text_inventory_readers as _readers_module
except ImportError:
    import source_text_inventory_behavior as _behavior
    import source_text_inventory_flow as _flow_module
    import source_text_inventory_readers as _readers_module

RATCHET_APPROVALS_PATH = Path("Scripts/validation/source_text_ratchet_approvals.json")
RATCHET_CLASSES = frozenset({"A", "B", "C", "UNKNOWN", "UNRESOLVED"})
RATCHET_APPROVAL_FIELDS = frozenset(
    {"file", "validation_flag", "class", "base_count", "head_count", "reason", "replacement"}
)
RATCHET_REPLACEMENTS_PATH = _behavior.REPLACEMENTS
RATCHET_REPLACEMENT_FIELDS = frozenset(
    {"file", "validation_flag", "class", "base_signature", "head_signature", "reason", "replacement"}
)
EMPTY_HARNESS_SOURCES = frozenset({
    "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Phase94Validation/ReadExact.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/NativeCompileStubs/Ros2ForUnityNativeCompileStubs.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/R2fuOwnershipReviewTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/ImuInboundTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/Mcap/McapReplayPerformanceMetricsTests/IndexedHistoryFallsBackForDuplicateLogTimesAtSelectionBoundary.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Replay/CursorProgress/ExternalReplayCursorProgressTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Replay/CursorProgress/ReplayCursorProgressEndpointTests.cs",
    "Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/Ros2BridgeRuntimeValidation/Decomposed/Ros2BridgeConnectionTests/ConnectionRequestOrderingTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/ComponentMessagePack/ComponentPublisherSerializationBoundaryTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/FoxRun/FoxRunCompatibilityAnalyzerTests/VersionTwoRecordsUseLegacyFieldProjectionWhenMetadataGainsFields.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/FoxRun/FoxRunTransportProviderTests/GeneratedCoreEmitsStableDirectProviderMemberAccess.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/FoxRun/FoxRunTransportProviderTests/ObservedStatusRejectsOverflowedContractCounts.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/FoxRun/FoxRunTransportProviderTests/OrdinaryFanoutClassifiesInvalidProviderResultAsFailure.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/FoxRun/FoxRunTransportProviderTests/ProbeTransportProvider.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxRun/FoxRunChangePolicyTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxRun/FoxRunCompatibilityAnalyzerTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxRun/FoxgloveLogHubProviderSessionTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxRun/FoxgloveLogHubSchedulingTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxRun/FoxrunAssemblyScannerTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxRun/Phase190ConformanceVectorTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxRun/WebSocketProtocolBehaviorTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Ros2ForUnity/FoxRunAnalyzerCompositionContractTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Ros2ForUnity/FoxRunRos2InboundDiagnosticTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Ros2ForUnity/FoxRunRos2InterfacePackagePreflightTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Ros2ForUnity/FoxRunRos2InterfacePackageWriterTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Routing/SinkChannelFilterTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Transport/CertificateDistributorLifecycleTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Core/Session/SessionClientPublishEncodingTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/Harness/GenerationEditorOptimizationTests/Ros2ForUnityAdapterOptimizationTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/Harness/Phase173087ReviewTests/FoxRunNodeReleaseRetainsOwnershipWhenDriverRejectsRemoval.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Decomposed/Harness/Phase173087ReviewTests/RuntimeNodeDisposalCommitsOnlyAfterNativeRemoval.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxRun/FoxRunTransportProviderTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/BdIntegrityReviewTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/EditorSafetyReviewTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/G03ImuBuilderTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/G03ImuLifecycleTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/G03LaserScanReplayTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/OpenH264ProbeTimestampTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/PointCloudAsyncHandoffTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Sensors/VideoTimestampIntegrityTests.cs",
    "Packages/dev.unity2foxglove.ros2bridge/Tests/Unit/FoxRun/LongUptimeScanTimerTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/EditorSchemaAndSampleReviewTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/McapReplayEngineReviewTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/Phase173100ReviewTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/Phase173101ReviewTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Harness/Phase173108ReviewTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Manager/ManagerProductionBoundaryRegressionTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Ros2ForUnity/Ros2ForUnityScanIntervalGateTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/Schemas/Proto/CameraJpegWorkerPayloadTests.cs",
    "Packages/dev.unity2foxglove.sdk/Tests/Unit/SdkRosBoundaryValidation/RosFreeCoreProductionBoundaryTests.cs",
})
DELEGATE_VARIANTS = frozenset(
    {"runtime", "runtime-adapter", "runtime-native", "unit", "unit-adapter", "unit-native", "unit-manager", "bridge-unit"}
)
DELEGATE_REPLACEMENT_FLAG = re.compile(
    r"(runtime|runtime-adapter|runtime-native|unit|unit-adapter|unit-native|unit-manager|bridge-unit)\|[A-Z]:\S+"
)
_DYNAMIC_ZERO_ROW_TEST_PATH = re.compile(
    r"Packages/[^/]+/Tests/(?:Runtime|Unit)/(?:[^/]+/)*[^/]+\.cs"
)
_RETIRE_RUNTIME_TEST_PATH = re.compile(
    r"Packages/[^/]+/Tests/Runtime/(?:[^/]+/)*[^/]+\.cs"
)
_RETIRE_FLAG_PATTERN = re.compile(r"--[A-Za-z0-9-]+")
_EMPTY_HARNESS_SIGNATURE = hashlib.sha256(b'{"harness":[]}').hexdigest()

def _ratchet_path(value: object) -> str:
    """Normalize one inventory path for count-ratchet keys."""
    path = str(value).strip().replace("\\", "/")
    while path.startswith("./"):
        path = path[2:]
    return path.casefold()

def _ratchet_key(row: dict[str, object]) -> tuple[str, str, str]:
    """Return the normalized count-ratchet key for one inventory row."""
    return (
        _ratchet_path(row.get("file", "")),
        str(row.get("validation_flag", "")).strip(),
        str(row.get("class", "")).strip(),
    )

def _ratchet_harness_key(row: dict[str, object]) -> tuple[str, str]:
    """Return the normalized file and validation flag for one harness group."""
    return (_ratchet_path(row.get("file", "")), str(row.get("validation_flag", "")).strip())

def _validate_ratchet_rows(rows: list[dict[str, object]], source: str) -> list[str]:
    """Validate the trusted or reviewed inventory shape before counting it."""
    errors: list[str] = []
    required_fields = {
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
    }
    for index, row in enumerate(rows):
        if not isinstance(row, dict):
            errors.append(f"{source} row {index} is not an object")
            continue
        missing_fields = sorted(required_fields - row.keys())
        if missing_fields:
            errors.append(f"{source} row {index} missing fields {','.join(missing_fields)}")
            continue
        row_class = row.get("class")
        if row_class not in RATCHET_CLASSES:
            errors.append(f"{source} row {index} has invalid class {row_class!r}")
        file_name = _ratchet_path(row.get("file", ""))
        if not file_name or file_name.startswith("/") or ".." in file_name.split("/"):
            errors.append(f"{source} row {index} has invalid file path")
    return errors

def _ratchet_counts(rows: list[dict[str, object]]) -> Counter[tuple[str, str, str]]:
    """Count inventory rows by file, validation flag, and class."""
    return Counter(_ratchet_key(row) for row in rows)

def _load_ratchet_approvals(
    root: Path, revision: str | None = None
) -> tuple[list[dict[str, object]], list[str]]:
    """Load exact A/B count approvals from the trusted revision only."""
    if revision is not None:
        completed = subprocess.run(
            ["git", "show", f"{revision}:{RATCHET_APPROVALS_PATH.as_posix()}"],
            cwd=root,
            check=False,
            capture_output=True,
        )
        if completed.returncode != 0:
            return [], []
        raw = completed.stdout.decode("utf-8")
    else:
        path = root / RATCHET_APPROVALS_PATH
        if not path.is_file():
            return [], []
        raw = path.read_text(encoding="utf-8")
    try:
        payload = json.loads(raw)
    except json.JSONDecodeError:
        return [], ["ratchet approvals must contain valid JSON"]
    if not isinstance(payload, dict) or set(payload) != {"approvals"}:
        return [], ["ratchet approvals must contain only the approvals field"]
    entries = payload["approvals"]
    if not isinstance(entries, list):
        return [], ["ratchet approvals must be a list"]
    errors: list[str] = []
    approvals: list[dict[str, object]] = []
    seen: set[tuple[str, str, str]] = set()
    for index, entry in enumerate(entries):
        if not isinstance(entry, dict):
            errors.append(f"approval {index} is not an object")
            continue
        if set(entry) != RATCHET_APPROVAL_FIELDS:
            errors.append(f"approval {index} has unexpected fields")
            continue
        key = (
            _ratchet_path(entry["file"]),
            str(entry["validation_flag"]).strip(),
            str(entry["class"]).strip(),
        )
        entry_errors: list[str] = []
        if key in seen:
            entry_errors.append(f"approval {index} is duplicated")
        seen.add(key)
        if key[2] not in {"A", "B"}:
            entry_errors.append(f"approval {index} has invalid class")
        if (
            not isinstance(entry["base_count"], int)
            or not isinstance(entry["head_count"], int)
            or entry["base_count"] < 0
            or entry["head_count"] < 0
        ):
            entry_errors.append(f"approval {index} has invalid counts")
        if not isinstance(entry["reason"], str) or len(entry["reason"].strip()) < 20:
            entry_errors.append(f"approval {index} reason is too short")
        if not isinstance(entry["replacement"], str) or not entry["replacement"].strip():
            entry_errors.append(f"approval {index} replacement is empty")
        if entry_errors:
            errors.extend(entry_errors)
        else:
            approvals.append(entry)
    return approvals, errors

def _ratchet_key_signature(
    tokens: Counter[str] | None, semantics: Counter[tuple[str, ...]] | None
) -> str:
    """Hash the exact assertion tokens and semantics recorded for one ratchet key."""
    payload = {
        "tokens": sorted((tokens or Counter()).items()),
        "semantics": sorted([list(signature), count] for signature, count in (semantics or Counter()).items()),
    }
    return hashlib.sha256(
        json.dumps(payload, sort_keys=True, separators=(",", ":")).encode("utf-8")
    ).hexdigest()

def _ratchet_harness_signature(rows: list[dict[str, object]], key: tuple[str, str]) -> str:
    """Hash the complete class-and-harness multiset for one validation file."""
    signatures = Counter(
        (str(row.get("class", "")), str(row.get("harness_signature", "")))
        for row in rows
        if _ratchet_harness_key(row) == key
    )
    payload = {"harness": sorted(([list(signature), count] for signature, count in signatures.items()))}
    return hashlib.sha256(
        json.dumps(payload, sort_keys=True, separators=(",", ":")).encode("utf-8")
    ).hexdigest()

def _valid_behavior_tests(tests: object) -> bool:
    """Validate the test identifiers and source digests recorded by a migration."""
    if not isinstance(tests, list) or not tests:
        return False
    for test in tests:
        if not isinstance(test, dict) or set(test) != {"file", "test", "sha256", "lane"}:
            return False
        if not isinstance(test["lane"], str) or test["lane"] not in _behavior.LANES:
            return False
        path, name, digest = test["file"], test["test"], test["sha256"]
        if not isinstance(path, str) or re.search(r"[\\:\x00]", path) or any(
            part in {"", ".", ".."} for part in path.split("/")
        ):
            return False
        if not isinstance(name, str) or not _behavior.METHOD.fullmatch(name):
            return False
        if not isinstance(digest, str) or not re.fullmatch(r"[0-9a-f]{64}", digest):
            return False
    return True


def _valid_retained_assertions(assertions: object) -> bool:
    """Require exact fingerprint pairs for retained source assertions."""
    return isinstance(assertions, list) and bool(assertions) and all(
        isinstance(assertion, dict)
        and set(assertion) == {"base_signature", "head_signature"}
        and all(
            isinstance(signature, str) and re.fullmatch(r"[0-9a-f]{64}", signature)
            for signature in assertion.values()
        )
        for assertion in assertions
    )


def _retained_assertion_signatures(rows: list[dict[str, object]]) -> dict[str, tuple[str, ...]]:
    """Bind reviewed rows to their original predicate, source and execution path."""
    signatures = {}
    identity_fields = (
        "target", "token", "assertion_context", "assertion_polarity", "reader_signature",
        "dispatch", "call_path", "reachability",
    )
    for row in rows:
        key = _ratchet_key(row)
        has_consumer_signature = "|consumer:" in str(row.get("assertion_signature", ""))
        if key[2] not in {"A", "B", "C"} or (row.get("assertion_context") != "checked" and not has_consumer_signature):
            continue
        identity = (*key, *(str(row.get(field, "")) for field in identity_fields))
        evidence = {field: value for field, value in row.items() if field not in {"line", "xunit_coverage"}}
        payload = json.dumps(evidence, sort_keys=True, ensure_ascii=False, separators=(",", ":"))
        signatures[hashlib.sha256(payload.encode("utf-8")).hexdigest()] = identity
    return signatures


def _matches_behavior_tests(root: Path, tests: list[dict[str, str]]) -> bool:
    """Verify the reviewed test sources with the same LF normalization as checker pins."""
    for test in tests:
        path = root.resolve() / test["file"]
        if path.resolve() != path or not path.is_file():
            return False
        if hashlib.sha256(path.read_bytes().replace(b"\r\n", b"\n")).hexdigest() != test["sha256"]:
            return False
    return True


def _valid_rename_evidence(evidence: object) -> bool:
    """Validate exact before/after Registry and project SHA-256 hashes for an explicit RENAME."""
    keys = {"registry_before_sha256", "registry_after_sha256", "project_before_sha256", "project_after_sha256"}
    if not isinstance(evidence, dict) or set(evidence) != keys:
        return False
    for pair in (("registry_before_sha256", "registry_after_sha256"), ("project_before_sha256", "project_after_sha256")):
        before, after = evidence[pair[0]], evidence[pair[1]]
        if not isinstance(before, str) or not isinstance(after, str):
            return False
        if (before == "") != (after == ""):
            return False
        if before and (re.fullmatch(r"[0-9a-f]{64}", before) is None or re.fullmatch(r"[0-9a-f]{64}", after) is None):
            return False
    return True


def _load_ratchet_replacements(
    root: Path, revision: str | None = None
) -> tuple[list[dict[str, object]], list[str]]:
    """Load exact Class C in-place replacement approvals from the trusted revision only."""
    replacements, _, errors = _load_ratchet_catalog(root, revision)
    return replacements, errors


def _load_ratchet_catalog(
    root: Path, revision: str | None = None
) -> tuple[list[dict[str, object]], set[tuple[str, str]], list[str]]:
    """Read the migration approvals and persistent registrations from one revision."""
    try:
        payload = _behavior.approval_document(root, revision)
        runs = _behavior.registered_runs(payload)
    except (FileNotFoundError, subprocess.CalledProcessError):
        return [], set(), []
    except ValueError as error:
        return [], set(), [str(error)]
    entries = payload["replacements"]
    if not isinstance(entries, list):
        return [], runs, ["ratchet replacements must be a list"]
    errors: list[str] = []
    replacements: list[dict[str, object]] = []
    seen: set[tuple[str, str, str]] = set()
    optional_fields = {"behavior_tests", "retained_assertions", "rename_evidence"}
    empty_harness_files = {
        _ratchet_path(item["file"])
        for item in entries
        if isinstance(item, dict)
        and item.get("class") == "HARNESS"
        and isinstance(item.get("file"), str)
        and item.get("head_signature") == _EMPTY_HARNESS_SIGNATURE
        and isinstance(item.get("base_signature"), str)
        and re.fullmatch(r"[0-9a-f]{64}", item["base_signature"]) is not None
        and item["base_signature"] != _EMPTY_HARNESS_SIGNATURE
    }
    behavior_migration_files = {
        _ratchet_path(item["file"])
        for item in entries
        if isinstance(item, dict)
        and item.get("class") in {"A", "B", "C"}
        and isinstance(item.get("file"), str)
        and _valid_behavior_tests(item.get("behavior_tests"))
    }
    dynamic_zero_row_files = empty_harness_files & behavior_migration_files
    for index, entry in enumerate(entries):
        if not isinstance(entry, dict) or set(entry) - optional_fields != RATCHET_REPLACEMENT_FIELDS:
            errors.append(f"replacement {index} has unexpected fields")
            continue
        key = (_ratchet_path(entry["file"]), str(entry["validation_flag"]).strip(), str(entry["class"]))
        entry_errors: list[str] = []
        if "behavior_tests" in entry and (
            entry["class"] not in {"A", "B", "C", "RETIRE"} or not _valid_behavior_tests(entry["behavior_tests"])
        ):
            entry_errors.append(f"replacement {index} has invalid behavior_tests")
        if entry["class"] == "RETIRE" and "behavior_tests" not in entry:
            entry_errors.append(f"replacement {index} RETIRE requires behavior_tests")
        if "retained_assertions" in entry and (
            entry["class"] != "C"
            or "behavior_tests" in entry
            or not _valid_retained_assertions(entry["retained_assertions"])
        ):
            entry_errors.append(f"replacement {index} has invalid retained_assertions")
        if "rename_evidence" in entry and (
            entry["class"] != "RENAME" or not _valid_rename_evidence(entry["rename_evidence"])
        ):
            entry_errors.append(f"replacement {index} has invalid rename_evidence")
        if entry["class"] == "RENAME" and "rename_evidence" not in entry:
            entry_errors.append(f"replacement {index} RENAME requires rename_evidence")
        if key in seen:
            entry_errors.append(f"replacement {index} is duplicated")
        seen.add(key)
        if entry["class"] not in {
            "A", "B", "C", "READER", "HARNESS", "HARNESS_BLOB", "DELEGATE", "HELPER", "RETIRE", "RENAME",
        }:
            entry_errors.append(f"replacement {index} has invalid class")
        if entry["class"] == "DELEGATE" and (
            not isinstance(entry["validation_flag"], str)
            or DELEGATE_REPLACEMENT_FLAG.fullmatch(entry["validation_flag"]) is None
        ):
            entry_errors.append(f"replacement {index} has invalid delegate validation_flag")
        blob_pair = entry["class"] == "HARNESS_BLOB"
        retire_entry = entry["class"] == "RETIRE"
        rename_entry = entry["class"] == "RENAME"
        if blob_pair:
            valid_static = isinstance(entry["file"], str) and entry["file"] in EMPTY_HARNESS_SOURCES
            valid_dynamic = (
                isinstance(entry["file"], str)
                and _DYNAMIC_ZERO_ROW_TEST_PATH.fullmatch(entry["file"]) is not None
                and _ratchet_path(entry["file"]) in dynamic_zero_row_files
            )
            if (not valid_static and not valid_dynamic) or entry["validation_flag"] != "":
                entry_errors.append(f"replacement {index} is not a reviewed zero-row source")
        if retire_entry and (
            not isinstance(entry["file"], str)
            or _RETIRE_RUNTIME_TEST_PATH.fullmatch(entry["file"]) is None
            or not isinstance(entry["validation_flag"], str)
            or (
                entry["validation_flag"] != ""
                and _RETIRE_FLAG_PATTERN.fullmatch(entry["validation_flag"]) is None
            )
            or entry["head_signature"] != "0" * 40
        ):
            entry_errors.append(f"replacement {index} is not a valid runtime retirement approval")
        if rename_entry and (
            not isinstance(entry["file"], str)
            or _RETIRE_RUNTIME_TEST_PATH.fullmatch(entry["file"]) is None
            or not isinstance(entry["replacement"], str)
            or _RETIRE_RUNTIME_TEST_PATH.fullmatch(entry["replacement"]) is None
            or entry["file"] == entry["replacement"]
            or not isinstance(entry["validation_flag"], str)
            or (
                entry["validation_flag"] != ""
                and _RETIRE_FLAG_PATTERN.fullmatch(entry["validation_flag"]) is None
            )
            or entry["base_signature"] == "0" * 40
            or entry["head_signature"] == "0" * 40
        ):
            entry_errors.append(f"replacement {index} is not a valid runtime rename approval")
        signature_pattern = r"[0-9a-f]{40}" if (blob_pair or retire_entry or rename_entry) else r"[0-9a-f]{64}"
        for field in ("base_signature", "head_signature"):
            value = entry[field]
            if not isinstance(value, str) or re.fullmatch(signature_pattern, value) is None:
                entry_errors.append(f"replacement {index} has invalid {field}")
        if not rename_entry and entry["base_signature"] == entry["head_signature"]:
            entry_errors.append(f"replacement {index} does not change the assertion")
        if not isinstance(entry["reason"], str) or len(entry["reason"].strip()) < 20:
            entry_errors.append(f"replacement {index} reason is too short")
        if not isinstance(entry["replacement"], str) or not entry["replacement"].strip():
            entry_errors.append(f"replacement {index} replacement is empty")
        if entry_errors:
            errors.extend(entry_errors)
        else:
            replacements.append(entry)
    return replacements, runs, errors

def _apply_ratchet_replacements(
    root: Path,
    revision: str | None,
    failures: list[str],
    base: tuple[dict[tuple[str, str, str], Counter[str]], dict[tuple[str, str, str], Counter[tuple[str, ...]]]],
    head: tuple[dict[tuple[str, str, str], Counter[str]], dict[tuple[str, str, str], Counter[tuple[str, ...]]]],
    base_rows: list[dict[str, object]],
    head_rows: list[dict[str, object]],
    *,
    behavior_migrated: set[tuple[str, str, str]] | None = None,
) -> list[str]:
    """Clear Class A, B, or C assertion changes whose exact signatures the trusted base approves."""
    replacements, trusted_runs, errors = _load_ratchet_catalog(root, revision)
    head_runs = set()
    if trusted_runs or any(entry.get("behavior_tests") for entry in replacements):
        try:
            head_runs = _behavior.registered_runs(_behavior.approval_document(root))
        except (OSError, ValueError, subprocess.CalledProcessError) as error:
            return [*errors, f"cannot read registered behavior tests: {error}"]
    missing_runs = trusted_runs - head_runs
    retained_signatures = None
    for entry in replacements:
        if entry["class"] not in {"A", "B", "C"}:
            continue
        key = (_ratchet_path(entry["file"]), str(entry["validation_flag"]).strip(), entry["class"])
        message = f"SOURCE_TEXT_RATCHET_ASSERTION_CHANGED file={key[0]} flag={key[1]} class={key[2]}"
        tests = entry.get("behavior_tests")
        retained = entry.get("retained_assertions")
        required_failure = message
        if tests or retained:
            base_count = sum(base[0].get(key, {}).values())
            head_count = sum(head[0].get(key, {}).values())
            required_failure = (
                f"SOURCE_TEXT_RATCHET_CLASS_{key[2]}_DECREASE file={key[0]} flag={key[1]} "
                f"base={base_count} head={head_count}"
            )
            if tests and required_failure in failures:
                approved_runs = {(test["lane"], test["test"]) for test in tests}
                if not approved_runs <= head_runs:
                    missing_runs.update(approved_runs - head_runs)
                    continue
        if required_failure not in failures:
            continue
        base_signature = _ratchet_key_signature(base[0].get(key), base[1].get(key))
        head_signature = _ratchet_key_signature(head[0].get(key), head[1].get(key))
        verdict = "MISMATCH"
        approved = (
            entry["base_signature"] == base_signature and entry["head_signature"] == head_signature
            and (not tests or _matches_behavior_tests(root, tests))
        )
        if approved and retained:
            if retained_signatures is None:
                retained_signatures = _retained_assertion_signatures(base_rows), _retained_assertion_signatures(head_rows)
            base_retained, head_retained = retained_signatures
            added_tokens = head[0].get(key, Counter()) - base[0].get(key, Counter())
            approved = bool(revision) and not added_tokens and all(
                assertion["base_signature"] in base_retained
                and base_retained[assertion["base_signature"]] == head_retained.get(assertion["head_signature"])
                for assertion in retained
            )
        if approved:
            if tests or retained:
                failures.remove(required_failure)
            if tests:
                if behavior_migrated is not None:
                    behavior_migrated.add(key)
                print(f"SOURCE_TEXT_RATCHET_BEHAVIOR_MIGRATION_APPROVED file={key[0]} flag={key[1]} "
                      f"base={base_count} head={head_count} tests={','.join(test['test'] for test in tests)}")
            if retained:
                print(f"SOURCE_TEXT_RATCHET_DEDUPLICATION_APPROVED file={key[0]} flag={key[1]} "
                      f"base={base_count} head={head_count} retained={len(retained)}")
            if message in failures:
                failures.remove(message)
            verdict = "APPROVED"
        print(
            f"SOURCE_TEXT_RATCHET_REPLACEMENT_{verdict} file={key[0]} flag={key[1]} "
            f"base={base_signature} head={head_signature}"
        )
    errors.extend(f"missing registered behavior test in {lane}: {name}" for lane, name in sorted(missing_runs))
    return errors

def _matches_empty_harness_blob(root: Path, revision: str, entry: dict[str, object]) -> bool:
    """Match the trusted path and both committed regular-file blobs against the scanned checkout."""
    path = str(entry["file"])
    expected = f":100644 100644 {entry['base_signature']} {entry['head_signature']} M\0{path}\0".encode()
    diff = subprocess.run(
        ["git", "diff", "--raw", "--no-abbrev", "--no-renames", "-z", revision, "HEAD", "--", path],
        cwd=root, capture_output=True, check=True,
    )
    return diff.stdout == expected and subprocess.run(
        ["git", "diff", "--quiet", "HEAD", "--", path], cwd=root, check=False,
    ).returncode == 0


def _apply_harness_replacements(
    root: Path,
    revision: str | None,
    failures: list[str],
    base_rows: list[dict[str, object]],
    head_rows: list[dict[str, object]],
    changed_helpers: set[tuple[str, str]],
    retired_harness_paths: set[str],
) -> list[str]:
    """Clear exact harness transitions when every changed existing test source has a harness approval."""
    replacements, errors = _load_ratchet_replacements(root, revision)
    row_paths = {_ratchet_path(row["file"]) for rows in (base_rows, head_rows) for row in rows}
    harness_paths = {
        _ratchet_path(item["file"])
        for item in replacements
        if item["class"] == "HARNESS" and _ratchet_path(item["file"]) in row_paths
    }
    existing = subprocess.run(
        ["git", "diff", "--no-renames", "--name-only", "-z", "--diff-filter=a", revision, "--", "*.cs"],
        cwd=root,
        check=True,
        capture_output=True,
        text=True,
    ).stdout if harness_paths else ""
    changed_paths = set(existing.split("\0")) - {""}
    verified_empty_paths = {
        str(entry["file"]) for entry in replacements
        if revision and entry["class"] == "HARNESS_BLOB"
        and entry["file"] in EMPTY_HARNESS_SOURCES
        and entry["file"] in changed_paths
        and _ratchet_path(entry["file"]) not in row_paths and _matches_empty_harness_blob(root, revision, entry)
    }
    scoped_paths = {
        path
        for path in map(_ratchet_path, changed_paths - verified_empty_paths - retired_harness_paths)
        if path.startswith("packages/") and path.split("/")[2:3] == ["tests"]
    }
    for entry in replacements:
        if entry["class"] != "HARNESS":
            continue
        key = (_ratchet_path(entry["file"]), str(entry["validation_flag"]).strip())
        messages = {
            failure
            for failure in failures
            if failure.startswith(
                f"SOURCE_TEXT_RATCHET_HARNESS_CHANGED file={key[0]} flag={key[1]} class="
            )
        }
        if not messages:
            continue
        if not scoped_paths <= harness_paths:
            print(
                f"SOURCE_TEXT_RATCHET_HARNESS_SCOPE_CHANGED file={key[0]} "
                f"flag={key[1]} expected={','.join(sorted(harness_paths))} "
                f"actual={','.join(sorted(scoped_paths))}"
            )
            continue
        if changed_helpers:
            continue
        base_signature = _ratchet_harness_signature(base_rows, key)
        head_signature = _ratchet_harness_signature(head_rows, key)
        verdict = "MISMATCH"
        if entry["base_signature"] == base_signature and entry["head_signature"] == head_signature:
            failures[:] = [failure for failure in failures if failure not in messages]
            verdict = "APPROVED"
        print(
            f"SOURCE_TEXT_RATCHET_HARNESS_REPLACEMENT_{verdict} "
            f"file={key[0]} flag={key[1]} base={base_signature} head={head_signature}"
        )
    return errors

def _ratchet_change_tokens(rows: list[dict[str, object]]) -> dict[tuple[str, str, str], Counter[str]]:
    """Collect token multisets for non-blocking changed-key diagnostics."""
    tokens: dict[tuple[str, str, str], Counter[str]] = {}
    for row in rows:
        key = _ratchet_key(row)
        tokens.setdefault(key, Counter())[str(row.get("token", ""))] += 1
    return tokens

def _ratchet_assertion_semantics(
    rows: list[dict[str, object]],
) -> dict[tuple[str, str, str], Counter[tuple[str, ...]]]:
    """Collect assertion context values whose changes must fail closed."""
    fields = (
        "assertion_context",
        "assertion_literal",
        "assertion_polarity",
        "checked_expression",
        "reachability",
        "assertion_signature",
        "dispatch",
        "call_path",
    )
    semantics: dict[tuple[str, str, str], Counter[tuple[str, ...]]] = {}
    for row in rows:
        key = _ratchet_key(row)
        signature = tuple(str(row.get(field, "")) for field in fields)
        semantics.setdefault(key, Counter())[signature] += 1
    return semantics

def _helper_signature_records(text: str, readers: frozenset[str] = frozenset()) -> dict[str, str]:
    """Return hashes for recognized assertion/read/source helpers and discovered readers."""
    if not readers and not re.search(
        r"\b(?:Check|Assert\w*|Read\w*|Source\w*|Validate\w*|Action|Func|Predicate)\b",
        text,
    ):
        return {}
    masked = _flow_module._strip_csharp_comments_and_strings(text)
    methods = _flow_module._method_infos(text, masked)
    generic = [method for method in _readers_module._generic_method_infos(masked) if method.name in readers]
    records: dict[str, str] = {}
    for method in [*methods, *generic]:
        delegate_parameter = any(
            _flow_module._normalize_type(parameter).removeprefix("System.").startswith(
                ("Action", "Func", "Predicate")
            )
            for parameter in method.parameter_types
        )
        if not (
            method.name == "Check"
            or method.name.startswith(("Assert", "Read", "Source", "Validate"))
            or delegate_parameter
            or method.name in readers
        ):
            continue
        if method.name == "Validate":
            continue
        helper_name = method.name
        if helper_name in records:
            helper_name += ":" + hashlib.sha256(method.signature.encode("utf-8")).hexdigest()[:12]
        records[helper_name] = hashlib.sha256(
            text[method.body_start : method.body_end + 1].encode("utf-8")
        ).hexdigest()
    return records

def _archive_revision(root: Path, revision: str, destination: Path) -> None:
    """Extract one Git revision with safe tarfile filtering when available."""
    process = subprocess.Popen(["git", "archive", revision], cwd=root, stdout=subprocess.PIPE)
    assert process.stdout is not None
    with tarfile.open(fileobj=process.stdout, mode="r|") as archive:
        try:
            archive.extractall(destination, filter="data")
        except TypeError:
            archive.extractall(destination)
        process.stdout.read()
    process.stdout.close()
    if process.wait() != 0:
        raise RuntimeError(f"git archive failed for {revision}")

def _discovered_readers(root: Path) -> tuple[dict[str, frozenset[str]], frozenset[str]]:
    """Return the head discovery's reader declarations per file and every discovered reader name."""
    discovered = _readers_module.DISCOVERED_READER_DECLARATIONS.get(str(root.resolve()), {})
    return discovered, frozenset().union(*discovered.values())

def _helper_signatures_at_revision(
    root: Path, revision: str, files: set[str], reader_names: frozenset[str] = frozenset()
) -> dict[tuple[str, str], str]:
    """Hash recognized helper bodies from one committed revision, including test files the head deletes."""
    signatures: dict[tuple[str, str], str] = {}
    discovered, names = _discovered_readers(root)
    names = names | reader_names
    build_review = root / "build" / "review"
    build_review.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="source-text-helper-base-", dir=build_review) as directory:
        tree = Path(directory)
        _archive_revision(root, revision, tree)
        deleted = {
            path.relative_to(tree).as_posix()
            for pattern in ("Packages/*/Tests/Runtime/**/*.cs", "Packages/*/Tests/Unit/**/*.cs")
            for path in tree.glob(pattern)
            if not (root / path.relative_to(tree)).is_file()
        }
        for relative in sorted(files | set(discovered) | deleted):
            path = tree / relative
            if not path.is_file():
                continue
            text = path.read_text(encoding="utf-8", errors="replace")
            for helper, digest in _helper_signature_records(text, names).items():
                signatures[(relative, helper)] = digest
    return signatures

def _helper_signatures_at_head(
    root: Path, files: set[str], reader_names: frozenset[str] = frozenset()
) -> dict[tuple[str, str], str]:
    """Hash recognized helper bodies from the reviewed working tree."""
    signatures: dict[tuple[str, str], str] = {}
    discovered, names = _discovered_readers(root)
    names = names | reader_names
    for relative in sorted(files | set(discovered)):
        path = root / relative
        if not path.is_file():
            continue
        text = path.read_text(encoding="utf-8", errors="replace")
        for helper, digest in _helper_signature_records(text, names).items():
            signatures[(relative, helper)] = digest
    return signatures

def _file_has_source_assertion(path: Path) -> bool:
    """Return whether a live validation file still contains a scannable assertion."""
    if not path.is_file():
        return False
    text = path.read_text(encoding="utf-8", errors="replace")
    return re.search(r"\.(?:Contains|IndexOf|DoesNotContain)\s*\(|\bAssert\.", text) is not None


def _has_exact_zero_row_harness_approvals(
    base_rows: list[dict[str, object]],
    path: str,
    harness_approvals: dict[tuple[str, str], dict[str, object]],
) -> bool:
    """Require an exact base-to-empty HARNESS approval for every flag on a retired file."""
    flags = {
        str(row.get("validation_flag", "")).strip()
        for row in base_rows
        if _ratchet_path(row.get("file", "")) == path
    }
    if not flags:
        return False
    for flag in flags:
        key = (path, flag)
        entry = harness_approvals.get(key)
        if entry is None:
            return False
        if (
            entry["base_signature"] != _ratchet_harness_signature(base_rows, key)
            or entry["head_signature"] != _ratchet_harness_signature([], key)
        ):
            return False
    return True

def _first_missing_live_assertion(
    root: Path,
    base_rows: list[dict[str, object]],
    head_files: set[str],
    revision: str | None = None,
) -> str | None:
    """Find a live source assertion in a base file with no current inventory row."""
    base_file_paths: dict[str, str] = {}
    base_keys_by_file: dict[str, set[tuple[str, str, str]]] = {}
    for row in base_rows:
        key = _ratchet_key(row)
        original = str(row.get("file", "")).strip().replace("\\", "/")
        base_file_paths.setdefault(key[0], original)
        base_keys_by_file.setdefault(key[0], set()).add(key)
    approved_blobs: dict[str, dict[str, object]] | None = None
    harness_approvals: dict[tuple[str, str], dict[str, object]] = {}
    behavior_keys: set[tuple[str, str, str]] = set()
    for path in sorted(base_file_paths.keys() - head_files):
        original = base_file_paths[path]
        if not _file_has_source_assertion(root / original):
            continue
        if revision is not None:
            if approved_blobs is None:
                replacements, errors = _load_ratchet_replacements(root, revision)
                if errors:
                    approved_blobs = {}
                else:
                    approved_blobs = {
                        str(entry["file"]): entry
                        for entry in replacements
                        if entry["class"] == "HARNESS_BLOB"
                    }
                    harness_approvals = {
                        (_ratchet_path(entry["file"]), str(entry["validation_flag"]).strip()): entry
                        for entry in replacements
                        if entry["class"] == "HARNESS"
                    }
                    behavior_keys = {
                        (_ratchet_path(entry["file"]), str(entry["validation_flag"]).strip(), str(entry["class"]))
                        for entry in replacements
                        if entry["class"] in {"A", "B", "C"} and entry.get("behavior_tests")
                    }
            entry = approved_blobs.get(original)
            file_keys = base_keys_by_file.get(path, set())
            dynamic_ready = (
                original in EMPTY_HARNESS_SOURCES
                or (
                    _DYNAMIC_ZERO_ROW_TEST_PATH.fullmatch(original) is not None
                    and bool(file_keys)
                    and all(key[2] in {"A", "B", "C"} and key in behavior_keys for key in file_keys)
                )
            )
            if (
                entry is not None
                and dynamic_ready
                and _matches_empty_harness_blob(root, revision, entry)
                and _has_exact_zero_row_harness_approvals(base_rows, path, harness_approvals)
            ):
                continue
        return path
    return None


def _dynamic_zero_row_failures(
    root: Path,
    base_rows: list[dict[str, object]],
    head_files: set[str],
    behavior_migrated: set[tuple[str, str, str]],
) -> list[str]:
    """Require every base A/B/C class of a dynamic zero-row file to clear via behavior_tests."""
    base_file_paths: dict[str, str] = {}
    base_keys_by_file: dict[str, set[tuple[str, str, str]]] = {}
    for row in base_rows:
        key = _ratchet_key(row)
        original = str(row.get("file", "")).strip().replace("\\", "/")
        base_file_paths.setdefault(key[0], original)
        base_keys_by_file.setdefault(key[0], set()).add(key)
    failures: list[str] = []
    for path in sorted(base_file_paths.keys() - head_files):
        original = base_file_paths[path]
        if original in EMPTY_HARNESS_SOURCES or not _file_has_source_assertion(root / original):
            continue
        file_keys = base_keys_by_file.get(path, set())
        if not file_keys or not all(key[2] in {"A", "B", "C"} and key in behavior_migrated for key in file_keys):
            failures.append(
                f"SOURCE_TEXT_RATCHET_INVENTORY_INCOMPLETE file={path} dynamic_zero_row_requires_behavior_migration"
            )
    return failures
