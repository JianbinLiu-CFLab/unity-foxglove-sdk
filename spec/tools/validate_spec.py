"""Validate Terun spec formatting, isolation rules, anchors, and recomputed vectors."""

from __future__ import annotations

import json
import math
import re
import sys
from pathlib import Path
from typing import Any

SPEC_ROOT = Path(__file__).resolve().parents[1]
if str(SPEC_ROOT.parent) not in sys.path:
    sys.path.insert(0, str(SPEC_ROOT.parent))

from spec.tools.recompute_cdr import verify_cdr_payload_vector  # noqa: E402
from spec.tools.recompute_frames import verify_foxglove_frame_vector, verify_rerun_frame_vector  # noqa: E402
from spec.tools.recompute_payloads import (  # noqa: E402
    verify_json_payload_vector,
    verify_msgpack_payload_vector,
    verify_protobuf_payload_vector,
)
from spec.tools.recompute_ws import verify_foxglove_ws_vector  # noqa: E402

def verify_mcap_vector_metadata(vector: dict[str, Any]) -> list[str]:
    """Validate foxglove.mcap vector metadata using only the Python standard library."""
    vid = vector["id"]
    if vector["level"] != "decoded":
        return [f"{vid}: foxglove.mcap only supports level 'decoded', got {vector['level']!r}"]
    inp = vector["input"]
    exp = vector["expected"]
    if inp.get("kind") != "container-scene":
        return [f"{vid}: unsupported foxglove.mcap input kind {inp.get('kind')!r}"]
    if not isinstance(inp.get("officialFile"), str) or not inp["officialFile"]:
        return [f"{vid}: missing officialFile reference"]
    schema_keys = {s["key"] for s in inp["schemas"]}
    channel_keys = {c["key"] for c in inp["channels"]}
    for ch in inp["channels"]:
        if ch["schemaKey"] is not None and ch["schemaKey"] not in schema_keys:
            return [f"{vid}: channel {ch['key']!r} references unknown schemaKey {ch['schemaKey']!r}"]
    for msg in inp["messages"]:
        if msg["channelKey"] not in channel_keys:
            return [f"{vid}: message references unknown channelKey {msg['channelKey']!r}"]
        bytes.fromhex(msg["dataHex"])
    if len(exp.get("messages", [])) != len(inp["messages"]):
        return [f"{vid}: expected message count mismatch"]
    return []


def verify_rrd_vector_metadata(vector: dict[str, Any]) -> list[str]:
    """Validate rerun.rrd vector metadata using only the Python standard library."""
    vid = vector["id"]
    if vector["level"] != "decoded":
        return [f"{vid}: rerun.rrd only supports level 'decoded', got {vector['level']!r}"]
    inp = vector["input"]
    exp = vector["expected"]
    if inp.get("kind") != "rrd-scene":
        return [f"{vid}: unsupported rerun.rrd input kind {inp.get('kind')!r}"]
    if not isinstance(inp.get("officialFile"), str) or not inp["officialFile"]:
        return [f"{vid}: missing officialFile reference"]
    entries = inp.get("entries")
    if not isinstance(entries, list) or not entries:
        return [f"{vid}: entries must be a non-empty list"]
    allowed_archetypes = {
        "ViewCoordinates",
        "Boxes3D",
        "Scalars",
        "TextLog",
        "Transform3D",
        "Points3D",
        "LineStrips3D",
        "EncodedImage",
        "Clear",
    }
    allowed_kinds = {"sequence", "duration_ns", "timestamp_ns"}
    for entry in entries:
        if entry.get("archetype") not in allowed_archetypes:
            return [f"{vid}: unsupported archetype {entry.get('archetype')!r}"]
        if not isinstance(entry.get("entityPath"), str) or not entry["entityPath"].startswith("/"):
            return [f"{vid}: entityPath must start with '/'"]
        if entry["archetype"] == "EncodedImage":
            bytes.fromhex(entry["data"]["blobHex"])
        timelines = entry.get("timelines", [])
        if bool(entry.get("static")) != (len(timelines) == 0):
            return [f"{vid}: static flag must match whether timelines list is empty"]
        for tl in timelines:
            if tl.get("kind") not in allowed_kinds:
                return [f"{vid}: unsupported timeline kind {tl.get('kind')!r}"]
    if len(exp.get("rows", [])) != len(entries):
        return [f"{vid}: expected row count mismatch"]
    return []


CAPABILITY_VERIFIERS = {
    "frames.foxglove": verify_foxglove_frame_vector,
    "frames.rerun": verify_rerun_frame_vector,
    "foxglove.ws": verify_foxglove_ws_vector,
    "foxglove.mcap": verify_mcap_vector_metadata,
    "rerun.rrd": verify_rrd_vector_metadata,
    "payload.msgpack": verify_msgpack_payload_vector,
    "payload.json": verify_json_payload_vector,
    "payload.protobuf": verify_protobuf_payload_vector,
    "payload.cdr": verify_cdr_payload_vector,
}

ALLOWED_LEVELS = frozenset({"bytes", "decoded", "numeric", "trace", "reject"})
ALLOWED_SOURCES = frozenset({"spec", "official", "captured"})
REQUIRED_FILE_KEYS = frozenset({"schemaVersion", "capability", "vectors"})
REQUIRED_VECTOR_KEYS = frozenset({"id", "chapter", "capability", "level", "source", "input", "expected"})
OPTIONAL_VECTOR_KEYS = frozenset({"derivation", "retired", "tolerance"})
VECTOR_ID_RE = re.compile(r"^[a-z0-9]+(\.[a-z0-9-]+)+$")
CHAPTER_REF_RE = re.compile(r"^([a-z0-9-]+\.md)#([a-z0-9-]+)$")
SEMVER_RE = re.compile(r"^[0-9]+\.[0-9]+\.[0-9]+$")
INT64_KEY_RE = re.compile(r"(Ns|Int64|UInt64|u64|i64)$")
FORBIDDEN_REPO_PATHS = (
    "Packages/",
    "Scripts/",
    "Tools/",
    "Unity2Foxglove/",
    "third-party/",
)
FORBIDDEN_TYPE_RE = re.compile(
    r"\b(?:Vector2|Vector3|Vector4|Quaternion|Matrix4x4|CoordinateConverter|RerunCoordinateConverter|"
    r"BinaryEncoding|ServerOpcode|ClientOpcode|FoxgloveManager|RerunManager|IntPtr|UInt32|UInt64)\b"
)


def _heading_slug(text: str) -> str:
    """Convert a Markdown heading title into a lowercase hyphenated anchor slug."""
    cleaned = re.sub(r"[`*_]", "", text.strip()).lower()
    cleaned = re.sub(r"[^a-z0-9\s-]", "", cleaned)
    cleaned = re.sub(r"\s+", "-", cleaned)
    return cleaned.strip("-")


def _extract_anchors(chapter_path: Path) -> set[str]:
    """Extract all Markdown heading anchors from a chapter file."""
    anchors: set[str] = set()
    for line in chapter_path.read_text(encoding="utf-8").splitlines():
        match = re.match(r"^#{1,6}\s+(.+?)\s*$", line)
        if match:
            anchors.add(_heading_slug(match.group(1)))
    return anchors


def _check_json_values(obj: object, path_label: str, *, is_bytes: bool) -> list[str]:
    """Check 64-bit integer string encoding and forbid NaN in bytes vectors."""
    errors: list[str] = []
    if isinstance(obj, dict):
        for key, value in obj.items():
            child_label = f"{path_label}.{key}"
            if INT64_KEY_RE.search(key) and value is not None:
                if not isinstance(value, str) or not re.fullmatch(r"-?[0-9]+", value):
                    errors.append(f"{child_label}: 64-bit integer must be a base-10 string")
            errors.extend(_check_json_values(value, child_label, is_bytes=is_bytes))
    elif isinstance(obj, list):
        for index, item in enumerate(obj):
            errors.extend(_check_json_values(item, f"{path_label}[{index}]", is_bytes=is_bytes))
    elif isinstance(obj, float) and is_bytes and not math.isfinite(obj):
        errors.append(f"{path_label}: non-finite float forbidden in bytes vector")
    elif isinstance(obj, str) and is_bytes and obj.lower() in {"nan", "+nan", "-nan"}:
        errors.append(f"{path_label}: NaN marker {obj!r} forbidden in bytes vector")
    return errors


def _reject_json_nan_constant(token: str) -> object:
    """Reject bare NaN/Infinity JSON constants during parsing."""
    raise ValueError(f"bare JSON constant {token} is forbidden")


def _check_isolation(spec_root: Path) -> list[str]:
    """Ensure spec docs, schema, and vectors do not reference repo paths or engine/C# type names."""
    errors: list[str] = []
    candidates: list[Path] = [spec_root / "README.md", spec_root / "vector.schema.json"]
    for subdir in ("chapters", "vectors"):
        folder = spec_root / subdir
        if folder.is_dir():
            candidates.extend(sorted(p for p in folder.rglob("*") if p.is_file()))

    for file_path in candidates:
        if file_path.suffix.lower() in {".mcap", ".rrd"}:
            continue
        rel = file_path.relative_to(spec_root).as_posix()
        text = file_path.read_text(encoding="utf-8")
        lines = text.splitlines()
        for line_no, line in enumerate(lines, start=1):
            stripped = line
            if rel == "README.md":
                stripped = re.sub(r"https://github\.com/[^\s)]+", "", line)
            for forbidden in FORBIDDEN_REPO_PATHS:
                if forbidden in stripped:
                    errors.append(f"{rel}:{line_no}: forbidden repository path reference {forbidden!r}")
            match = FORBIDDEN_TYPE_RE.search(stripped)
            if match:
                errors.append(f"{rel}:{line_no}: forbidden engine/C# type name {match.group(0)!r}")
    return errors


def validate_spec(spec_root: Path = SPEC_ROOT) -> list[str]:
    """Validate structure, isolation, provenance, anchors, and recomputed values of spec_root."""
    errors: list[str] = []
    version_path = spec_root / "VERSION"
    if not version_path.is_file():
        return ["VERSION file is missing"]
    version_text = version_path.read_text(encoding="utf-8").strip()
    if not SEMVER_RE.match(version_text):
        errors.append(f"VERSION must be semver, got {version_text!r}")

    for required in ("README.md", "vector.schema.json"):
        if not (spec_root / required).is_file():
            errors.append(f"{required} is missing")

    errors.extend(_check_isolation(spec_root))

    chapters_dir = spec_root / "chapters"
    chapter_anchors: dict[str, set[str]] = {}
    if chapters_dir.is_dir():
        for chapter_path in sorted(chapters_dir.glob("*.md")):
            chapter_anchors[chapter_path.name] = _extract_anchors(chapter_path)
    else:
        errors.append("chapters/ directory is missing")

    vectors_dir = spec_root / "vectors"
    if not vectors_dir.is_dir():
        errors.append("vectors/ directory is missing")
        return errors

    seen_ids: set[str] = set()
    vector_files = sorted(p for p in vectors_dir.rglob("*.json") if p.is_file())
    if not vector_files:
        errors.append("vectors/ contains no JSON vector files")
        return errors

    for vec_file in vector_files:
        rel = vec_file.relative_to(spec_root).as_posix()
        rel_parts = vec_file.relative_to(vectors_dir).parts
        if len(rel_parts) != 2:
            errors.append(f"{rel}: vector JSON files must sit directly under vectors/<capability>/")
            continue
        dir_capability = rel_parts[0]
        try:
            doc = json.loads(
                vec_file.read_text(encoding="utf-8"),
                parse_constant=_reject_json_nan_constant,
            )
        except (OSError, ValueError) as exc:
            errors.append(f"{rel}: invalid JSON ({exc})")
            continue
        if not isinstance(doc, dict):
            errors.append(f"{rel}: root must be a JSON object")
            continue
        if set(doc.keys()) != REQUIRED_FILE_KEYS:
            errors.append(f"{rel}: expected keys {sorted(REQUIRED_FILE_KEYS)}, got {sorted(doc.keys())}")
            continue
        if not SEMVER_RE.match(str(doc["schemaVersion"])):
            errors.append(f"{rel}: invalid schemaVersion {doc['schemaVersion']!r}")
        file_capability = doc["capability"]
        if file_capability != dir_capability:
            errors.append(f"{rel}: directory name {dir_capability!r} does not match capability {file_capability!r}")
        vectors = doc["vectors"]
        if not isinstance(vectors, list) or not vectors:
            errors.append(f"{rel}: vectors must be a non-empty array")
            continue

        for idx, vector in enumerate(vectors):
            label = f"{rel}[{idx}]"
            if not isinstance(vector, dict):
                errors.append(f"{label}: vector entry must be an object")
                continue
            keys = set(vector.keys())
            missing = REQUIRED_VECTOR_KEYS - keys
            unknown = keys - REQUIRED_VECTOR_KEYS - OPTIONAL_VECTOR_KEYS
            if missing:
                errors.append(f"{label}: missing required keys {sorted(missing)}")
                continue
            if unknown:
                errors.append(f"{label}: unknown keys {sorted(unknown)}")
            vid = vector["id"]
            if not isinstance(vid, str) or not VECTOR_ID_RE.match(vid):
                errors.append(f"{label}: invalid vector id {vid!r}")
                continue
            if vid in seen_ids:
                errors.append(f"{vid}: duplicate vector id")
            seen_ids.add(vid)

            if vector["capability"] != file_capability:
                errors.append(f"{vid}: capability mismatch ({vector['capability']!r} != {file_capability!r})")
            level = vector["level"]
            if level not in ALLOWED_LEVELS:
                errors.append(f"{vid}: invalid level {level!r}")
            source = vector["source"]
            if source not in ALLOWED_SOURCES:
                errors.append(f"{vid}: invalid source {source!r}")
            if level == "numeric" and ("tolerance" not in vector or not isinstance(vector["tolerance"], (int, float)) or vector["tolerance"] <= 0):
                errors.append(f"{vid}: numeric vector requires positive tolerance")
            if source == "captured" and "derivation" not in vector:
                errors.append(f"{vid}: captured vector requires derivation cross-check note")

            chapter_match = CHAPTER_REF_RE.match(str(vector["chapter"]))
            if not chapter_match:
                errors.append(f"{vid}: invalid chapter reference {vector['chapter']!r}")
            else:
                chapter_file, anchor = chapter_match.groups()
                if chapter_file not in chapter_anchors:
                    errors.append(f"{vid}: missing chapter file {chapter_file}")
                elif anchor not in chapter_anchors[chapter_file]:
                    errors.append(f"{vid}: missing chapter anchor #{anchor} in {chapter_file}")

            if not isinstance(vector["input"], dict) or not isinstance(vector["expected"], dict):
                errors.append(f"{vid}: input and expected must be JSON objects")
                continue

            value_errors = _check_json_values(vector["input"], f"{vid}.input", is_bytes=(level == "bytes"))
            value_errors.extend(_check_json_values(vector["expected"], f"{vid}.expected", is_bytes=(level == "bytes")))
            if value_errors:
                errors.extend(value_errors)
                continue

            if level in ALLOWED_LEVELS and not vector.get("retired", False):
                verifier = CAPABILITY_VERIFIERS.get(file_capability)
                if verifier is None:
                    errors.append(f"{vid}: no recomputation verifier registered for capability {file_capability!r}")
                    continue
                try:
                    errors.extend(verifier(vector))
                    if file_capability in {"foxglove.mcap", "rerun.rrd"} and "officialFile" in vector["input"]:
                        rel_sample = vector["input"]["officialFile"]
                        sample_path = (vec_file.parent / rel_sample).resolve()
                        if vec_file.parent.resolve() not in sample_path.parents or not sample_path.is_file():
                            errors.append(f"{vid}: missing official {file_capability} sample file {rel_sample!r}")
                except (KeyError, TypeError, ValueError) as exc:
                    errors.append(f"{vid}: recomputation failed ({exc})")
    return errors


def main() -> int:
    """Validate the repository spec directory and print results."""
    errors = validate_spec()
    if errors:
        print("\n".join(errors))
        return 1
    print("TERUN_SPEC_OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
