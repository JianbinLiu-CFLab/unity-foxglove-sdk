"""Unit tests for the Terun spec validator, including negative counterexamples."""

from __future__ import annotations

import json
import shutil
import tempfile
import unittest
from pathlib import Path

from spec.tools.validate_spec import SPEC_ROOT, validate_spec


def _copy_spec(destination: Path) -> Path:
    """Copy the repository spec directory into a temporary location for mutation tests."""
    target = destination / "spec"
    shutil.copytree(SPEC_ROOT, target, ignore=shutil.ignore_patterns("__pycache__"))
    return target


class ValidateSpecTests(unittest.TestCase):
    """Exercise format, isolation, anchor, integer, NaN, and recomputation checks."""

    def test_repository_spec_passes(self) -> None:
        """The checked-in spec tree must pass all validation rules."""
        self.assertEqual([], validate_spec(SPEC_ROOT))

    def test_missing_required_field_fails(self) -> None:
        """A vector missing a required field must be rejected."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "frames.foxglove" / "position.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            del doc["vectors"][0]["source"]
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("missing required keys" in err for err in errors), errors)

    def test_invalid_level_and_source_fail(self) -> None:
        """Unknown level or source values must fail validation."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "frames.foxglove" / "position.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["vectors"][0]["level"] = "fuzzy"
            doc["vectors"][0]["source"] = "guess"
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("invalid level" in err for err in errors), errors)
            self.assertTrue(any("invalid source" in err for err in errors), errors)

    def test_duplicate_id_fails(self) -> None:
        """Reusing an existing vector id must be rejected."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "frames.foxglove" / "position.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["vectors"].append(dict(doc["vectors"][0]))
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("duplicate vector id" in err for err in errors), errors)

    def test_missing_chapter_anchor_fails(self) -> None:
        """A vector referencing a nonexistent heading anchor must fail."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "frames.foxglove" / "position.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["vectors"][0]["chapter"] = "frames.md#no-such-anchor"
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("missing chapter anchor" in err for err in errors), errors)

    def test_integer_u64_field_fails(self) -> None:
        """A 64-bit integer serialized as a JSON number instead of a string must fail."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "foxglove.ws" / "server-frames.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["vectors"][1]["input"]["timestampNs"] = 12345
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("base-10 string" in err for err in errors), errors)

    def test_nan_in_bytes_vector_fails(self) -> None:
        """Both bare NaN and string 'NaN' must be rejected in bytes vectors."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "foxglove.ws" / "server-frames.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["vectors"][5]["input"]["playbackSpeed"] = "NaN"
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("NaN marker" in err for err in errors), errors)

            path.write_text(path.read_text(encoding="utf-8").replace('"NaN"', "NaN"), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("bare JSON constant NaN" in err for err in errors), errors)

    def test_repo_path_and_type_name_leaks_fail(self) -> None:
        """References to other repo paths or Unity/C# type names must fail isolation checks."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            chapter = spec_dir / "chapters" / "frames.md"
            chapter.write_text(
                chapter.read_text(encoding="utf-8") + "\nSee " + "Packages" + "/example/" + "Vector" + "3.cs\n",
                encoding="utf-8",
            )
            errors = validate_spec(spec_dir)
            self.assertTrue(any("forbidden repository path" in err for err in errors), errors)
            self.assertTrue(any("forbidden engine/C# type name" in err for err in errors), errors)

    def test_corrupted_coordinate_vector_fails_recomputation(self) -> None:
        """Changing an expected coordinate component must fail independent recomputation."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "frames.foxglove" / "position.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["vectors"][0]["expected"]["position"][1] = 1.0
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("position mismatch" in err for err in errors), errors)

    def test_corrupted_ws_frame_bytes_fails_recomputation(self) -> None:
        """Changing a single byte in expected WS frame hex must fail recomputation."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "foxglove.ws" / "server-frames.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            hex_value = doc["vectors"][0]["expected"]["hex"]
            doc["vectors"][0]["expected"]["hex"] = hex_value[:-2] + "ff"
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("bytes mismatch" in err for err in errors), errors)

    def test_quaternion_rotation_error_uses_factor_of_four(self) -> None:
        """A 1.5e-6 rad 3D rotation error must fail when tolerance is 1e-6 rad."""
        import math

        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "frames.foxglove" / "rotation.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            half_err = 1.5e-6 / 2.0
            doc["vectors"][0]["expected"]["quaternionXyzw"] = [0.0, 0.0, math.sin(half_err), math.cos(half_err)]
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("quaternion mismatch" in err for err in errors), errors)

    def test_unspecified_divergences_cannot_be_reject_vectors(self) -> None:
        """Trailing bytes, unknown commands, and >256-byte requestIds must fail reject validation."""
        import struct

        cases = (
            ("trailing", struct.pack("<BBfBQI", 3, 0, 1.0, 0, 0, 2) + b"okX"),
            ("command", struct.pack("<BBfBQI", 3, 2, 1.0, 0, 0, 2) + b"ok"),
            ("long-id", struct.pack("<BBfBQI", 3, 0, 1.0, 0, 0, 257) + b"a" * 257),
        )
        for name, frame in cases:
            with self.subTest(case=name), tempfile.TemporaryDirectory() as temp:
                spec_dir = _copy_spec(Path(temp))
                path = spec_dir / "vectors" / "foxglove.ws" / "reject-frames.json"
                doc = json.loads(path.read_text(encoding="utf-8"))
                doc["vectors"].append(
                    {
                        "id": f"foxglove.ws.reject.playback-control-request.{name}",
                        "chapter": "foxglove-ws.md#shared-rejection-rules",
                        "capability": "foxglove.ws",
                        "level": "reject",
                        "source": "spec",
                        "input": {"frameType": "client.playback-control-request", "hex": frame.hex()},
                        "expected": {"rejected": True},
                    }
                )
                path.write_text(json.dumps(doc), encoding="utf-8")
                errors = validate_spec(spec_dir)
                self.assertTrue(any("unspecified divergence" in err for err in errors), errors)

    def test_nested_vector_directory_fails(self) -> None:
        """Nested JSON files under vectors/<capability>/ must be rejected so runners stay aligned."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            nested = spec_dir / "vectors" / "frames.foxglove" / "extra" / "position.json"
            nested.parent.mkdir(parents=True)
            src = spec_dir / "vectors" / "frames.foxglove" / "position.json"
            doc = json.loads(src.read_text(encoding="utf-8"))
            doc["vectors"][0]["id"] = "frames.foxglove.position.nested-extra"
            doc["vectors"] = [doc["vectors"][0]]
            nested.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("must sit directly under" in err for err in errors), errors)

    def test_unknown_capability_without_verifier_fails(self) -> None:
        """Capabilities lacking a registered recomputation verifier must be rejected."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            unknown = spec_dir / "vectors" / "frames.unknown" / "position.json"
            unknown.parent.mkdir(parents=True)
            unknown.write_text(
                json.dumps(
                    {
                        "schemaVersion": "0.1.0",
                        "capability": "frames.unknown",
                        "vectors": [
                            {
                                "id": "frames.unknown.position.sample",
                                "chapter": "frames.md#foxglove-position",
                                "capability": "frames.unknown",
                                "level": "numeric",
                                "source": "spec",
                                "tolerance": 1e-6,
                                "input": {"physicalFruMeters": [1.0, 2.0, 3.0]},
                                "expected": {"position": [99.0, 99.0, 99.0]},
                            }
                        ],
                    }
                ),
                encoding="utf-8",
            )
            errors = validate_spec(spec_dir)
            self.assertTrue(any("no recomputation verifier" in err for err in errors), errors)

    def test_directory_name_must_match_capability(self) -> None:
        """A vector file whose parent directory differs from its capability must fail."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "frames.rerun" / "position.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["capability"] = "frames.foxglove"
            for entry in doc["vectors"]:
                entry["capability"] = "frames.foxglove"
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("does not match capability" in err for err in errors), errors)

    def test_int64_key_regex_avoids_false_positives_on_lowercase_ns(self) -> None:
        """Field names like positions and columns must not be flagged as 64-bit integer keys."""
        from spec.tools.validate_spec import _check_json_values

        self.assertEqual(
            [],
            _check_json_values({"positions": [1, 2, 3], "columns": 4}, "sample", is_bytes=False),
        )
        errors = _check_json_values({"timestampNs": 123}, "sample", is_bytes=False)
        self.assertTrue(any("base-10 string" in err for err in errors), errors)

    def test_inf_string_allowed_in_bytes_vector_while_bare_infinity_fails(self) -> None:
        """String '+inf'/'-inf' markers are allowed in bytes vectors, whereas bare JSON Infinity fails."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "payload.msgpack" / "primitives.json"
            self.assertEqual([], validate_spec(spec_dir))
            raw = path.read_text(encoding="utf-8")
            path.write_text(raw.replace('"+inf"', "Infinity", 1), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("bare JSON constant Infinity" in err for err in errors), errors)

    def test_corrupted_msgpack_bytes_fails_recomputation(self) -> None:
        """Appending extra trailing bytes to a MessagePack vector must fail recomputation."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "payload.msgpack" / "topics.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["vectors"][5]["expected"]["hex"] += "c3a9"
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("msgpack bytes mismatch" in err for err in errors), errors)

    def test_corrupted_protobuf_field_number_fails_recomputation(self) -> None:
        """Changing an expected FNV-1a Protobuf field number must fail recomputation."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "payload.protobuf" / "wire.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            for vector in doc["vectors"]:
                if vector["id"] == "payload.protobuf.auto-field-numbers":
                    vector["expected"]["numbers"][1] = 19780
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("field numbers mismatch" in err for err in errors), errors)

    def test_corrupted_json_float_precision_fails_recomputation(self) -> None:
        """A float32 JSON candidate that loses binary32 precision must fail recomputation."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "payload.json" / "values.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["vectors"][0]["input"]["wireCandidates"][0] = '{"value":0.333333}'
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("does not decode to expected float32" in err for err in errors), errors)

    def test_msgpack_utf8_order_rejected_for_supplementary_unicode(self) -> None:
        """Ordering U+E000 before U+1F600 (UTF-8 order instead of UTF-16 order) must fail."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "payload.msgpack" / "primitives.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            for vector in doc["vectors"]:
                if vector["id"] == "payload.msgpack.key-utf16-order":
                    vector["expected"]["hex"] = "82a3ee808002a4f09f988001"
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("msgpack bytes mismatch" in err for err in errors), errors)

    def test_protobuf_wire_type_mismatch_fails_recomputation(self) -> None:
        """Changing a Protobuf field's wire type from varint to fixed32 must fail verification."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "payload.protobuf" / "wire.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            for vector in doc["vectors"]:
                if vector["id"] == "payload.protobuf.non-canonical-decode":
                    vector["input"]["hex"] = "102a0d010000001800"
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("raw-decode mismatch for field 1" in err for err in errors), errors)

    def test_json_int64_missing_expected_entry_fails_recomputation(self) -> None:
        """Dropping maxUInt64 from expected.entries while keeping input.entries must fail."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "payload.json" / "values.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            for vector in doc["vectors"]:
                if vector["id"] == "payload.json.int64-uint64-exact":
                    vector["expected"]["entries"] = [
                        entry for entry in vector["expected"]["entries"] if entry["key"] != "maxUInt64"
                    ]
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("entry count mismatch" in err for err in errors), errors)

    def test_corrupted_cdr_bytes_and_header_fail_recomputation(self) -> None:
        """Flipping the XCDR1 header or dropping the trailing unaligned byte must fail verification."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "payload.cdr" / "primitives.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            original_hex = doc["vectors"][0]["expected"]["hex"]
            doc["vectors"][0]["expected"]["hex"] = "00000000" + original_hex[8:]
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("cdr bytes mismatch" in err for err in errors), errors)

            doc["vectors"][0]["expected"]["hex"] = original_hex[:-2]
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("cdr bytes mismatch" in err for err in errors), errors)

    def test_rrd_missing_official_sample_and_row_count_mismatch_fail(self) -> None:
        """A missing official_sample.rrd or mismatched expected row count must fail stdlib validation."""
        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            sample = spec_dir / "vectors" / "rerun.rrd" / "files" / "official_sample.rrd"
            sample.unlink()
            errors = validate_spec(spec_dir)
            self.assertTrue(any("missing official rerun.rrd sample file" in err for err in errors), errors)

        with tempfile.TemporaryDirectory() as temp:
            spec_dir = _copy_spec(Path(temp))
            path = spec_dir / "vectors" / "rerun.rrd" / "container.json"
            doc = json.loads(path.read_text(encoding="utf-8"))
            doc["vectors"][0]["expected"]["rows"].pop()
            path.write_text(json.dumps(doc), encoding="utf-8")
            errors = validate_spec(spec_dir)
            self.assertTrue(any("expected row count mismatch" in err for err in errors), errors)


if __name__ == "__main__":
    unittest.main()
