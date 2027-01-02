"""Official rerun-sdk==0.31.4 container writer, normalizer, comparator, and bidirectional runner."""

from __future__ import annotations

import argparse
import json
import math
import struct
import subprocess
import tempfile
from pathlib import Path
from typing import Any

SPEC_ROOT = Path(__file__).resolve().parents[1]
DEFAULT_VECTOR_FILE = SPEC_ROOT / "vectors" / "rerun.rrd" / "container.json"
IGNORED_TIMELINES = frozenset({"log_time", "log_tick"})
SUPPORTED_VALUE_TYPES = frozenset({"float64", "float32", "uint8", "uint32", "int64", "int32", "bool", "string"})
SUPPORTED_TIMELINE_KINDS = frozenset({"sequence", "duration_ns", "timestamp_ns"})


def _normalize_entity_path(path: str) -> str:
    """Ensure every Rerun entity path starts with a single leading slash."""
    return "/" + path.lstrip("/")


def _rgba_u32_to_list(rgba: int) -> list[int]:
    """Unpack a big-endian 0xRRGGBBAA integer into [r, g, b, a] bytes."""
    return [(rgba >> 24) & 0xFF, (rgba >> 16) & 0xFF, (rgba >> 8) & 0xFF, rgba & 0xFF]


def _arrow_leaf_type(arrow_type: Any) -> str:
    """Resolve the leaf scalar type name beneath nested Arrow list/fixed-size-list wrappers."""
    import pyarrow as pa

    cur = arrow_type
    while pa.types.is_list(cur) or pa.types.is_large_list(cur) or pa.types.is_fixed_size_list(cur):
        cur = cur.value_type
    if pa.types.is_float64(cur):
        return "float64"
    if pa.types.is_float32(cur):
        return "float32"
    if pa.types.is_uint8(cur):
        return "uint8"
    if pa.types.is_uint32(cur):
        return "uint32"
    if pa.types.is_int64(cur):
        return "int64"
    if pa.types.is_int32(cur):
        return "int32"
    if pa.types.is_boolean(cur):
        return "bool"
    if pa.types.is_string(cur) or pa.types.is_large_string(cur):
        return "string"
    raise ValueError(f"Unsupported Arrow leaf type: {cur}")


def _timeline_kind_from_arrow(arrow_type: Any) -> str:
    """Map an Arrow timeline column type to its canonical spec timeline kind."""
    import pyarrow as pa

    if pa.types.is_timestamp(arrow_type):
        return "timestamp_ns"
    if pa.types.is_duration(arrow_type):
        return "duration_ns"
    if pa.types.is_int64(arrow_type):
        return "sequence"
    raise ValueError(f"Unsupported Arrow timeline type: {arrow_type}")


def _coerce_typed_value(value: Any, value_type: str) -> Any:
    """Canonicalize a decoded component value according to its declared Arrow leaf type."""
    if value is None:
        return None
    if isinstance(value, bytes):
        return [_coerce_typed_value(b, value_type) for b in value]
    if isinstance(value, list):
        return [_coerce_typed_value(item, value_type) for item in value]
    if value_type == "bool":
        if type(value) is not bool:
            raise ValueError(f"Expected bool value, got {type(value).__name__}: {value!r}")
        return value
    if value_type in {"uint8", "uint32", "int64", "int32"}:
        if type(value) is bool or not isinstance(value, int):
            raise ValueError(f"Expected {value_type} integer, got {type(value).__name__}: {value!r}")
        return value
    if value_type == "string":
        if not isinstance(value, str):
            raise ValueError(f"Expected string value, got {type(value).__name__}: {value!r}")
        return value
    if value_type == "float32":
        if type(value) is bool or not isinstance(value, (int, float)):
            raise ValueError(f"Expected float32 numeric, got {type(value).__name__}: {value!r}")
        fval = float(value)
        if not math.isfinite(fval):
            raise ValueError(f"Non-finite float32 value not supported in decoded container: {value!r}")
        packed = struct.unpack("<f", struct.pack("<f", fval))[0]
        return 0.0 if packed == 0.0 else packed
    if value_type == "float64":
        if type(value) is bool or not isinstance(value, (int, float)):
            raise ValueError(f"Expected float64 numeric, got {type(value).__name__}: {value!r}")
        fval = float(value)
        if not math.isfinite(fval):
            raise ValueError(f"Non-finite float64 value not supported in decoded container: {value!r}")
        return 0.0 if fval == 0.0 else fval
    raise ValueError(f"Unsupported value type: {value_type!r}")


def normalize_row(row: dict[str, Any]) -> dict[str, Any]:
    """Canonicalize one decoded RRD row dictionary for deterministic multiset comparison."""
    timelines: dict[str, dict[str, str]] = {}
    for name, entry in sorted(row.get("timelines", {}).items()):
        if name in IGNORED_TIMELINES:
            continue
        kind = entry["kind"]
        if kind not in SUPPORTED_TIMELINE_KINDS:
            raise ValueError(f"Unsupported timeline kind {kind!r} on timeline {name!r}")
        timelines[name] = {"kind": kind, "valueInt64": str(int(str(entry["valueInt64"]), 10))}

    components: dict[str, dict[str, Any]] = {}
    for comp_name, comp in sorted(row.get("components", {}).items()):
        vtype = comp["type"]
        if vtype not in SUPPORTED_VALUE_TYPES:
            raise ValueError(f"Unsupported component type {vtype!r} on {comp_name!r}")
        components[comp_name] = {
            "type": vtype,
            "values": _coerce_typed_value(comp["values"], vtype),
        }

    return {
        "entityPath": _normalize_entity_path(row["entityPath"]),
        "static": bool(row["static"]),
        "timelines": timelines,
        "components": components,
    }


def _row_sort_key(row: dict[str, Any]) -> tuple[Any, ...]:
    """Produce a deterministic total ordering key for normalized RRD rows."""
    tl_key = tuple((k, v["kind"], int(v["valueInt64"], 10)) for k, v in sorted(row["timelines"].items()))
    comp_key = json.dumps(row["components"], sort_keys=True, separators=(",", ":"))
    return (row["entityPath"], row["static"], tl_key, comp_key)


def normalize_container(rows: list[dict[str, Any]]) -> dict[str, Any]:
    """Normalize and deterministically sort a list of decoded RRD rows."""
    normalized = [normalize_row(row) for row in rows]
    normalized.sort(key=_row_sort_key)
    return {"rows": normalized}


def compare_rrd_dict(actual: dict[str, Any], expected: dict[str, Any]) -> list[str]:
    """Compare two normalized RRD container dictionaries and return human-readable mismatches."""
    norm_actual = normalize_container(actual["rows"])
    norm_expected = normalize_container(expected["rows"])
    act_rows = norm_actual["rows"]
    exp_rows = norm_expected["rows"]
    errors: list[str] = []
    if len(act_rows) != len(exp_rows):
        errors.append(f"row count mismatch: expected {len(exp_rows)}, got {len(act_rows)}")
        return errors
    for idx, (act_r, exp_r) in enumerate(zip(act_rows, exp_rows)):
        if act_r["entityPath"] != exp_r["entityPath"]:
            errors.append(f"row[{idx}].entityPath mismatch: expected {exp_r['entityPath']!r}, got {act_r['entityPath']!r}")
        if act_r["static"] != exp_r["static"]:
            errors.append(f"row[{idx}].static mismatch: expected {exp_r['static']!r}, got {act_r['static']!r}")
        if act_r["timelines"] != exp_r["timelines"]:
            errors.append(f"row[{idx}].timelines mismatch: expected {exp_r['timelines']!r}, got {act_r['timelines']!r}")
        if act_r["components"] != exp_r["components"]:
            errors.append(f"row[{idx}].components mismatch: expected {exp_r['components']!r}, got {act_r['components']!r}")
    return errors


def write_official_rrd(
    vector: dict[str, Any],
    out_path: Path,
    *,
    flush_each_row: bool = False,
    recording_id: str = "terun-spec-official",
) -> None:
    """Write a scene vector into an .rrd file using official rerun-sdk==0.31.4."""
    import numpy as np
    import rerun as rr

    inp = vector["input"]
    out_path.parent.mkdir(parents=True, exist_ok=True)
    rec = rr.RecordingStream(inp["applicationId"], recording_id=recording_id)
    rec.save(out_path)

    for entry in inp["entries"]:
        entity = entry["entityPath"].lstrip("/")
        is_static = bool(entry["static"])
        if not is_static:
            rec.reset_time()
            for tl in entry["timelines"]:
                name = tl["name"]
                kind = tl["kind"]
                val = int(str(tl["valueInt64"]), 10)
                if kind == "sequence":
                    rec.set_time(name, sequence=val)
                elif kind == "duration_ns":
                    rec.set_time(name, duration=np.timedelta64(val, "ns"))
                elif kind == "timestamp_ns":
                    rec.set_time(name, timestamp=np.datetime64(val, "ns"))
                else:
                    raise ValueError(f"Unsupported timeline kind: {kind!r}")

        archetype = entry["archetype"]
        data = entry["data"]
        if archetype == "ViewCoordinates":
            xyz = data["xyz"]
            if xyz == [3, 1, 6]:
                obj = rr.ViewCoordinates.RIGHT_HAND_Y_UP
            else:
                obj = rr.ViewCoordinates(xyz)
        elif archetype == "Boxes3D":
            boxes = data["boxes"]
            obj = rr.Boxes3D(
                half_sizes=[b["halfSize"] for b in boxes],
                centers=[b["center"] for b in boxes],
                quaternions=[rr.Quaternion(xyzw=b["rotationXyzw"]) for b in boxes],
                colors=[_rgba_u32_to_list(b["colorRgba"]) for b in boxes],
            )
        elif archetype == "Scalars":
            obj = rr.Scalars(data["value"])
        elif archetype == "TextLog":
            obj = rr.TextLog(data["text"], level=data["level"])
        elif archetype == "Transform3D":
            obj = rr.Transform3D(
                translation=data["translation"],
                quaternion=rr.Quaternion(xyzw=data["rotationXyzw"]),
            )
        elif archetype == "Points3D":
            pts = data["points"]
            obj = rr.Points3D(
                [p["position"] for p in pts],
                colors=[_rgba_u32_to_list(p["colorRgba"]) for p in pts],
                radii=[p["radius"] for p in pts],
            )
        elif archetype == "LineStrips3D":
            strips = data["strips"]
            obj = rr.LineStrips3D(
                [s["points"] for s in strips],
                colors=[_rgba_u32_to_list(s["colorRgba"]) for s in strips],
            )
        elif archetype == "EncodedImage":
            obj = rr.EncodedImage(
                contents=bytes.fromhex(data["blobHex"]),
                media_type=data["mediaType"],
            )
        elif archetype == "Clear":
            obj = rr.Clear(recursive=bool(data["recursive"]))
        else:
            raise ValueError(f"Unsupported archetype: {archetype!r}")

        rec.log(entity, obj, static=is_static)
        if flush_each_row:
            rec.flush()

    rec.flush()
    rec.disconnect()


def read_rrd_via_official(rrd_path: Path) -> dict[str, Any]:
    """Read an .rrd file via official rerun-sdk==0.31.4 and return normalized rows."""
    import pyarrow as pa
    import rerun as rr

    rows: list[dict[str, Any]] = []
    for chunk in rr.recording.load_recording(rrd_path).chunks():
        batch = chunk.to_record_batch()
        entity = _normalize_entity_path(chunk.entity_path)
        if entity == "/__properties":
            if not chunk.is_static:
                raise ValueError("Unexpected non-static chunk on /__properties")
            for field in batch.schema:
                meta = field.metadata or {}
                if meta.get(b"rerun:kind") == b"data":
                    comp_name = meta.get(b"rerun:component", field.name.encode("utf-8")).decode("utf-8")
                    if not comp_name.startswith("RecordingInfo:"):
                        raise ValueError(f"Unexpected data component {comp_name!r} on /__properties")
            continue

        if batch.num_rows == 0:
            raise ValueError(f"Unexpected 0-row chunk on entity {entity!r}")

        timeline_cols: list[tuple[str, str, list[Any]]] = []
        data_cols: list[tuple[str, str, list[Any]]] = []

        for field in batch.schema:
            meta = field.metadata or {}
            kind_bytes = meta.get(b"rerun:kind", b"")
            col = batch.column(field.name)
            if kind_bytes == b"control" or field.name.endswith("RowId") or field.name == "row_id":
                continue
            if kind_bytes == b"index":
                tl_name = meta.get(b"rerun:index_name", field.name.encode("utf-8")).decode("utf-8")
                if tl_name in IGNORED_TIMELINES:
                    continue
                tl_kind = _timeline_kind_from_arrow(field.type)
                if pa.types.is_timestamp(field.type) or pa.types.is_duration(field.type):
                    col = col.cast(pa.int64())
                timeline_cols.append((tl_name, tl_kind, col.to_pylist()))
            elif kind_bytes == b"data":
                comp_name = meta.get(b"rerun:component", field.name.encode("utf-8")).decode("utf-8")
                leaf_type = _arrow_leaf_type(field.type)
                data_cols.append((comp_name, leaf_type, col.to_pylist()))
            else:
                raise ValueError(f"Unclassified column {field.name!r} (rerun:kind={kind_bytes!r}) on {entity!r}")

        for row_idx in range(batch.num_rows):
            timelines: dict[str, dict[str, str]] = {}
            for tl_name, tl_kind, vals in timeline_cols:
                val = vals[row_idx]
                if val is None:
                    raise ValueError(f"Null timeline value on {entity!r}.{tl_name}")
                timelines[tl_name] = {"kind": tl_kind, "valueInt64": str(int(val))}

            components: dict[str, dict[str, Any]] = {}
            for comp_name, leaf_type, vals in data_cols:
                cell = vals[row_idx]
                if cell is not None:
                    components[comp_name] = {
                        "type": leaf_type,
                        "values": _coerce_typed_value(cell, leaf_type),
                    }

            rows.append({
                "entityPath": entity,
                "static": bool(chunk.is_static),
                "timelines": timelines,
                "components": components,
            })

    return normalize_container(rows)


def compare_rrd_file(rrd_path: Path, vector: dict[str, Any]) -> list[str]:
    """Read rrd_path with official rerun-sdk==0.31.4 and compare against vector expected."""
    return compare_rrd_dict(read_rrd_via_official(rrd_path), vector["expected"])


def run_bidirectional(vector_file: Path, adapter_cmd: list[str]) -> list[str]:
    """Run bidirectional RRD write (unmerged/merged/lz4) and read (streamed/indexed) checks."""
    doc = json.loads(vector_file.read_text(encoding="utf-8"))
    errors: list[str] = []
    with tempfile.TemporaryDirectory() as tmp:
        tmp_dir = Path(tmp)
        for vector in doc["vectors"]:
            vid = vector["id"]
            scene_path = tmp_dir / f"{vid}.scene.json"
            scene_path.write_text(json.dumps(vector["input"]), encoding="utf-8")

            for mode in ("unmerged-none", "merged-none", "merged-lz4"):
                out_rrd = tmp_dir / f"{vid}.{mode}.rrd"
                proc = subprocess.run(
                    [*adapter_cmd, "write", str(scene_path), mode, str(out_rrd)],
                    capture_output=True,
                    check=False,
                    timeout=60,
                )
                if proc.returncode != 0:
                    errors.append(f"{vid} write ({mode}) failed: {proc.stderr.decode('utf-8', errors='replace')}")
                    continue
                try:
                    for err in compare_rrd_file(out_rrd, vector):
                        errors.append(f"{vid} write ({mode}): {err}")
                except (KeyError, TypeError, ValueError) as exc:
                    errors.append(f"{vid} write ({mode}): reader error ({exc})")

            official_rrd = vector_file.parent / vector["input"]["officialFile"]
            for read_mode in ("read-streamed", "read-indexed"):
                proc = subprocess.run(
                    [*adapter_cmd, read_mode, str(official_rrd)],
                    capture_output=True,
                    check=False,
                    timeout=60,
                )
                if proc.returncode != 0:
                    errors.append(f"{vid} {read_mode} failed: {proc.stderr.decode('utf-8', errors='replace')}")
                    continue
                try:
                    parsed = json.loads(proc.stdout.decode("utf-8"))
                    for err in compare_rrd_dict(parsed, vector["expected"]):
                        errors.append(f"{vid} {read_mode}: {err}")
                except (KeyError, TypeError, ValueError) as exc:
                    errors.append(f"{vid} {read_mode}: comparison error ({exc})")
    return errors


def main(argv: list[str] | None = None) -> int:
    """CLI entrypoint for generating the official sample or running bidirectional checks."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vector-file", type=Path, default=DEFAULT_VECTOR_FILE)
    parser.add_argument("--generate-official", action="store_true")
    parser.add_argument("--adapter-cmd", nargs="+", default=[])
    args = parser.parse_args(argv)

    if args.generate_official:
        doc = json.loads(args.vector_file.read_text(encoding="utf-8"))
        for vector in doc["vectors"]:
            out = args.vector_file.parent / vector["input"]["officialFile"]
            write_official_rrd(vector, out, flush_each_row=False)
            errors = compare_rrd_file(out, vector)
            if errors:
                print("\n".join(errors))
                return 1
            print(f"GENERATED {out} ({out.stat().st_size} bytes)")
        return 0

    if not args.adapter_cmd:
        parser.error("--adapter-cmd is required unless --generate-official is set")
    errors = run_bidirectional(args.vector_file, args.adapter_cmd)
    if errors:
        print("\n".join(errors))
        return 1
    print("TERUN_RRD_SPEC_OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
