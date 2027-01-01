"""Official mcap==1.3.1 container writer, normalizer, comparator, and bidirectional adapter runner."""

from __future__ import annotations

import argparse
from decimal import Decimal
import json
import subprocess
import tempfile
from pathlib import Path
from typing import Any

SPEC_ROOT = Path(__file__).resolve().parents[1]
DEFAULT_VECTOR_FILE = SPEC_ROOT / "vectors" / "foxglove.mcap" / "container.json"


def _schema_tuple(schema: dict[str, Any] | None) -> tuple[str, str, str] | None:
    """Return a hashable tuple key for a schema object or None."""
    if schema is None:
        return None
    return (schema["name"], schema["encoding"], schema["dataHex"])


def _normalize_schema(name: str, encoding: str, data: bytes) -> dict[str, Any]:
    """Normalize a schema record into a deterministic dictionary."""
    return {"name": name, "encoding": encoding, "dataHex": data.hex()}


def _normalize_container(
    profile: str,
    schemas: list[dict[str, Any]],
    channels: list[dict[str, Any]],
    messages: list[dict[str, Any]],
    metadata: list[dict[str, Any]],
    attachments: list[dict[str, Any]],
) -> dict[str, Any]:
    """Canonicalize decoded MCAP records, ignoring layout, compression, library, and numeric IDs."""
    dedup_schemas = sorted(
        {_schema_tuple(s): s for s in schemas}.values(),
        key=lambda s: (s["name"], s["encoding"], s["dataHex"]),
    )
    dedup_channels = sorted(
        {
            (c["topic"], c["messageEncoding"], tuple(sorted(c["metadata"].items())), _schema_tuple(c["schema"])): {
                "topic": c["topic"],
                "messageEncoding": c["messageEncoding"],
                "metadata": dict(sorted(c["metadata"].items())),
                "schema": c["schema"],
            }
            for c in channels
        }.values(),
        key=lambda c: (c["topic"], c["messageEncoding"], tuple(sorted(c["metadata"].items()))),
    )
    sorted_messages = sorted(
        messages,
        key=lambda m: (int(m["logTimeNs"], 10), int(m["sequence"]), m["topic"]),
    )
    sorted_metadata = sorted(
        [{"name": m["name"], "metadata": dict(sorted(m["metadata"].items()))} for m in metadata],
        key=lambda m: (m["name"], tuple(sorted(m["metadata"].items()))),
    )
    sorted_attachments = sorted(
        attachments,
        key=lambda a: (int(a["logTimeNs"], 10), int(a["createTimeNs"], 10), a["name"], a["mediaType"]),
    )
    return {
        "profile": profile,
        "schemas": dedup_schemas,
        "channels": dedup_channels,
        "messages": sorted_messages,
        "metadata": sorted_metadata,
        "attachments": sorted_attachments,
    }


def _load_json_exact(text: str) -> Any:
    """Decode JSON while preserving exact decimal precision via Decimal."""
    return json.loads(text, parse_float=Decimal)


def _json_equal(actual: Any, expected: Any) -> bool:
    """Compare decoded JSON values strictly for numbers (exact equality, -0 == 0) and recursively."""
    if type(actual) is bool or type(expected) is bool:
        return type(actual) is type(expected) and actual == expected
    if isinstance(actual, (int, float, Decimal)) and isinstance(expected, (int, float, Decimal)):
        return actual == expected
    if type(actual) is not type(expected):
        return False
    if isinstance(actual, list):
        return len(actual) == len(expected) and all(_json_equal(a, e) for a, e in zip(actual, expected))
    if isinstance(actual, dict):
        return set(actual.keys()) == set(expected.keys()) and all(_json_equal(actual[k], expected[k]) for k in actual)
    return actual == expected


def compare_mcap_dict(actual: dict[str, Any], expected: dict[str, Any], *, include_aux: bool = True) -> list[str]:
    """Compare two normalized MCAP container dictionaries and return human-readable mismatches."""
    errors: list[str] = []
    if actual["profile"] != expected["profile"]:
        errors.append(f"profile mismatch: expected {expected['profile']!r}, got {actual['profile']!r}")
    if actual["schemas"] != expected["schemas"]:
        errors.append(f"schemas mismatch: expected {expected['schemas']!r}, got {actual['schemas']!r}")
    if actual["channels"] != expected["channels"]:
        errors.append(f"channels mismatch: expected {expected['channels']!r}, got {actual['channels']!r}")

    if len(actual["messages"]) != len(expected["messages"]):
        errors.append(f"message count mismatch: expected {len(expected['messages'])}, got {len(actual['messages'])}")
    else:
        for idx, (act_m, exp_m) in enumerate(zip(actual["messages"], expected["messages"])):
            for key in ("topic", "messageEncoding", "schema", "sequence", "logTimeNs", "publishTimeNs"):
                if act_m[key] != exp_m[key]:
                    errors.append(f"message[{idx}].{key} mismatch: expected {exp_m[key]!r}, got {act_m[key]!r}")
            if "json" in exp_m:
                if act_m["messageEncoding"] != "json":
                    errors.append(f"message[{idx}]: expected json encoding")
                else:
                    act_json = _load_json_exact(bytes.fromhex(act_m["dataHex"]).decode("utf-8"))
                    if not _json_equal(act_json, exp_m["json"]):
                        errors.append(f"message[{idx}].json mismatch: expected {exp_m['json']!r}, got {act_json!r}")
            elif act_m["dataHex"] != exp_m["dataHex"]:
                errors.append(f"message[{idx}].dataHex mismatch: expected {exp_m['dataHex']!r}, got {act_m['dataHex']!r}")

    if include_aux:
        if actual["metadata"] != expected["metadata"]:
            errors.append(f"metadata mismatch: expected {expected['metadata']!r}, got {actual['metadata']!r}")
        if actual["attachments"] != expected["attachments"]:
            errors.append(f"attachments mismatch: expected {expected['attachments']!r}, got {actual['attachments']!r}")
    return errors


def write_official_mcap(
    vector: dict[str, Any],
    out_path: Path,
    *,
    use_chunking: bool = True,
    library: str = "mcap-py-1.3.1",
) -> None:
    """Write a scene vector into an MCAP file using the official mcap library."""
    from mcap.writer import CompressionType, IndexType, Writer

    inp = vector["input"]
    out_path.parent.mkdir(parents=True, exist_ok=True)
    with out_path.open("wb") as stream:
        writer = Writer(
            stream,
            compression=CompressionType.NONE,
            index_types=IndexType.ALL if use_chunking else IndexType.NONE,
            use_chunking=use_chunking,
            repeat_channels=True,
            repeat_schemas=True,
            use_statistics=True,
            use_summary_offsets=True,
            enable_crcs=True,
            enable_data_crcs=True,
        )
        writer.start(profile=inp["profile"], library=library)
        schema_ids: dict[str, int] = {}
        for schema in inp["schemas"]:
            schema_ids[schema["key"]] = writer.register_schema(
                name=schema["name"],
                encoding=schema["encoding"],
                data=bytes.fromhex(schema["dataHex"]),
            )
        channel_ids: dict[str, int] = {}
        for channel in inp["channels"]:
            schema_id = 0 if channel["schemaKey"] is None else schema_ids[channel["schemaKey"]]
            channel_ids[channel["key"]] = writer.register_channel(
                topic=channel["topic"],
                message_encoding=channel["messageEncoding"],
                schema_id=schema_id,
                metadata=channel["metadata"],
            )
        for msg in inp["messages"]:
            writer.add_message(
                channel_id=channel_ids[msg["channelKey"]],
                log_time=int(msg["logTimeNs"], 10),
                publish_time=int(msg["publishTimeNs"], 10),
                sequence=int(msg["sequence"]),
                data=bytes.fromhex(msg["dataHex"]),
            )
        for meta in inp["metadata"]:
            writer.add_metadata(name=meta["name"], data=meta["metadata"])
        for att in inp["attachments"]:
            writer.add_attachment(
                log_time=int(att["logTimeNs"], 10),
                create_time=int(att["createTimeNs"], 10),
                name=att["name"],
                media_type=att["mediaType"],
                data=bytes.fromhex(att["dataHex"]),
            )
        writer.finish()


def read_mcap_via_official(mcap_path: Path) -> dict[str, Any]:
    """Read all MCAP records via StreamReader (CRC-validated, single-pass) and normalize them."""
    import io
    from mcap.exceptions import McapError
    from mcap.records import Attachment, Channel, Header, Message, Metadata, Schema
    from mcap.stream_reader import StreamReader

    raw = mcap_path.read_bytes()
    profile: str | None = None
    schemas_by_id: dict[int, dict[str, Any]] = {}
    channels_by_id: dict[int, dict[str, Any]] = {}
    messages: list[dict[str, Any]] = []
    metadata: list[dict[str, Any]] = []
    attachments: list[dict[str, Any]] = []

    for record in StreamReader(io.BytesIO(raw), validate_crcs=True).records:
        if profile is None:
            if not isinstance(record, Header):
                raise McapError(f"expected header at beginning of MCAP file, found {type(record)}")
            profile = record.profile
        elif isinstance(record, Schema):
            schemas_by_id[record.id] = _normalize_schema(record.name, record.encoding, record.data)
        elif isinstance(record, Channel):
            if record.schema_id != 0 and record.schema_id not in schemas_by_id:
                raise McapError(f"no schema record found with id {record.schema_id}")
            norm_schema = None if record.schema_id == 0 else schemas_by_id[record.schema_id]
            channels_by_id[record.id] = {
                "topic": record.topic,
                "messageEncoding": record.message_encoding,
                "metadata": dict(record.metadata),
                "schema": norm_schema,
            }
        elif isinstance(record, Message):
            if record.channel_id not in channels_by_id:
                raise McapError(f"no channel record found with id {record.channel_id}")
            ch = channels_by_id[record.channel_id]
            messages.append({
                "topic": ch["topic"],
                "messageEncoding": ch["messageEncoding"],
                "schema": ch["schema"],
                "sequence": record.sequence,
                "logTimeNs": str(record.log_time),
                "publishTimeNs": str(record.publish_time),
                "dataHex": record.data.hex(),
            })
        elif isinstance(record, Metadata):
            metadata.append({"name": record.name, "metadata": dict(record.metadata)})
        elif isinstance(record, Attachment):
            attachments.append({
                "logTimeNs": str(record.log_time),
                "createTimeNs": str(record.create_time),
                "name": record.name,
                "mediaType": record.media_type,
                "dataHex": record.data.hex(),
            })

    if profile is None:
        raise McapError("expected header at beginning of MCAP file")

    return _normalize_container(
        profile,
        list(schemas_by_id.values()),
        list(channels_by_id.values()),
        messages,
        metadata,
        attachments,
    )


def compare_mcap_file(mcap_path: Path, vector: dict[str, Any]) -> list[str]:
    """Read mcap_path with official mcap==1.3.1 and compare against vector expected."""
    return compare_mcap_dict(read_mcap_via_official(mcap_path), vector["expected"])


def build_conformance_testcase(vector: dict[str, Any], *, features: list[str]) -> dict[str, Any]:
    """Translate a spec container-scene vector into the MCAP conformance writer JSON format."""
    inp = vector["input"]
    records: list[dict[str, Any]] = [
        {"type": "Header", "fields": [["library", "terun-spec-adapter"], ["profile", inp["profile"]]]}
    ]
    schema_ids: dict[str, int] = {}
    for idx, schema in enumerate(inp["schemas"], start=1):
        schema_ids[schema["key"]] = idx
        records.append({
            "type": "Schema",
            "fields": [
                ["data", [str(b) for b in bytes.fromhex(schema["dataHex"])]],
                ["encoding", schema["encoding"]],
                ["id", str(idx)],
                ["name", schema["name"]],
            ],
        })
    channel_ids: dict[str, int] = {}
    for idx, channel in enumerate(inp["channels"], start=1):
        channel_ids[channel["key"]] = idx
        sid = 0 if channel["schemaKey"] is None else schema_ids[channel["schemaKey"]]
        records.append({
            "type": "Channel",
            "fields": [
                ["id", str(idx)],
                ["message_encoding", channel["messageEncoding"]],
                ["metadata", channel["metadata"]],
                ["schema_id", str(sid)],
                ["topic", channel["topic"]],
            ],
        })
    for msg in inp["messages"]:
        records.append({
            "type": "Message",
            "fields": [
                ["channel_id", str(channel_ids[msg["channelKey"]])],
                ["data", [str(b) for b in bytes.fromhex(msg["dataHex"])]],
                ["log_time", msg["logTimeNs"]],
                ["publish_time", msg["publishTimeNs"]],
                ["sequence", str(msg["sequence"])],
            ],
        })
    for meta in inp["metadata"]:
        records.append({
            "type": "Metadata",
            "fields": [["metadata", meta["metadata"]], ["name", meta["name"]]],
        })
    for att in inp["attachments"]:
        records.append({
            "type": "Attachment",
            "fields": [
                ["create_time", att["createTimeNs"]],
                ["data", [str(b) for b in bytes.fromhex(att["dataHex"])]],
                ["log_time", att["logTimeNs"]],
                ["media_type", att["mediaType"]],
                ["name", att["name"]],
            ],
        })
    records.append({"type": "DataEnd", "fields": [["data_section_crc", "0"]]})
    return {"records": records, "meta": {"variant": {"features": features}}}


def _fields_dict(record: dict[str, Any]) -> dict[str, Any]:
    """Convert a conformance record's [key, value] field list into a dictionary."""
    return {pair[0]: pair[1] for pair in record.get("fields", [])}


def _byte_list_hex(values: list[str]) -> str:
    """Convert a conformance stringified byte list into lowercase hex."""
    return bytes(int(v, 10) for v in values).hex()


def normalize_adapter_output(doc: dict[str, Any], *, indexed: bool) -> dict[str, Any]:
    """Normalize JSON output from the MCAP conformance CLI adapter."""
    if indexed:
        raw_records = (
            list(doc.get("schemas", []))
            + list(doc.get("channels", []))
            + list(doc.get("messages", []))
        )
        profile = "terun"
    else:
        raw_records = list(doc.get("records", []))
        profile = ""

    schemas_by_id: dict[str, dict[str, Any]] = {}
    channels_by_id: dict[str, dict[str, Any]] = {}
    messages: list[dict[str, Any]] = []
    metadata: list[dict[str, Any]] = []
    attachments: list[dict[str, Any]] = []

    for rec in raw_records:
        rtype = rec["type"]
        fields = _fields_dict(rec)
        if rtype == "Header":
            profile = fields["profile"]
        elif rtype == "Schema":
            schemas_by_id[fields["id"]] = {
                "name": fields["name"],
                "encoding": fields["encoding"],
                "dataHex": _byte_list_hex(fields["data"]),
            }
        elif rtype == "Channel":
            sid = fields["schema_id"]
            schema = None if sid == "0" else schemas_by_id[sid]
            channels_by_id[fields["id"]] = {
                "topic": fields["topic"],
                "messageEncoding": fields["message_encoding"],
                "metadata": dict(fields["metadata"]),
                "schema": schema,
            }
        elif rtype == "Message":
            ch = channels_by_id[fields["channel_id"]]
            messages.append({
                "topic": ch["topic"],
                "messageEncoding": ch["messageEncoding"],
                "schema": ch["schema"],
                "sequence": int(fields["sequence"], 10),
                "logTimeNs": str(fields["log_time"]),
                "publishTimeNs": str(fields["publish_time"]),
                "dataHex": _byte_list_hex(fields["data"]),
            })
        elif rtype == "Metadata":
            metadata.append({"name": fields["name"], "metadata": dict(fields["metadata"])})
        elif rtype == "Attachment":
            attachments.append({
                "logTimeNs": str(fields["log_time"]),
                "createTimeNs": str(fields["create_time"]),
                "name": fields["name"],
                "mediaType": fields["media_type"],
                "dataHex": _byte_list_hex(fields["data"]),
            })

    return _normalize_container(
        profile,
        list(schemas_by_id.values()),
        list(channels_by_id.values()),
        messages,
        metadata,
        attachments,
    )


def run_bidirectional(vector_file: Path, adapter_cmd: list[str]) -> list[str]:
    """Run bidirectional MCAP write (chunked + unchunked) and read (streamed + indexed) checks."""
    doc = _load_json_exact(vector_file.read_text(encoding="utf-8"))
    errors: list[str] = []
    with tempfile.TemporaryDirectory() as tmp:
        tmp_dir = Path(tmp)
        for vector in doc["vectors"]:
            vid = vector["id"]
            for mode_name, features in (
                ("chunked", ["ch", "mx", "chx", "rsh", "rch", "st", "sum", "ax", "mdx"]),
                ("unchunked", ["st", "sum", "ax", "mdx"]),
            ):
                tc_path = tmp_dir / f"{vid}.{mode_name}.json"
                tc_path.write_text(json.dumps(build_conformance_testcase(vector, features=features)), encoding="utf-8")
                proc = subprocess.run(
                    [*adapter_cmd, "write", str(tc_path), ",".join(features)],
                    capture_output=True,
                    check=False,
                    timeout=60,
                )
                if proc.returncode != 0:
                    errors.append(f"{vid} write ({mode_name}) failed: {proc.stderr.decode('utf-8', errors='replace')}")
                    continue
                out_mcap = tmp_dir / f"{vid}.{mode_name}.mcap"
                out_mcap.write_bytes(proc.stdout)
                for err in compare_mcap_file(out_mcap, vector):
                    errors.append(f"{vid} write ({mode_name}): {err}")

            official_mcap = vector_file.parent / vector["input"]["officialFile"]
            for read_mode, indexed in (("read-streamed", False), ("read-indexed", True)):
                proc = subprocess.run(
                    [*adapter_cmd, read_mode, str(official_mcap)],
                    capture_output=True,
                    check=False,
                    timeout=60,
                )
                if proc.returncode != 0:
                    errors.append(f"{vid} {read_mode} failed: {proc.stderr.decode('utf-8', errors='replace')}")
                    continue
                parsed = json.loads(proc.stdout.decode("utf-8"))
                normalized = normalize_adapter_output(parsed, indexed=indexed)
                if indexed:
                    normalized["profile"] = vector["expected"]["profile"]
                for err in compare_mcap_dict(normalized, vector["expected"], include_aux=not indexed):
                    errors.append(f"{vid} {read_mode}: {err}")
    return errors


def main(argv: list[str] | None = None) -> int:
    """CLI entrypoint for generating the official sample or running bidirectional checks."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vector-file", type=Path, default=DEFAULT_VECTOR_FILE)
    parser.add_argument("--generate-official", action="store_true")
    parser.add_argument("--adapter-cmd", nargs="+", default=[])
    args = parser.parse_args(argv)

    if args.generate_official:
        doc = _load_json_exact(args.vector_file.read_text(encoding="utf-8"))
        for vector in doc["vectors"]:
            out = args.vector_file.parent / vector["input"]["officialFile"]
            write_official_mcap(vector, out, use_chunking=True)
            errors = compare_mcap_file(out, vector)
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
    print("TERUN_MCAP_SPEC_OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
