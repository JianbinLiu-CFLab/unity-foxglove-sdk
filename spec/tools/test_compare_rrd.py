"""Unit tests for the official rerun-sdk==0.31.4 container comparator."""

from __future__ import annotations

import copy
import json
import struct
import tempfile
import unittest
from pathlib import Path

from spec.tools.compare_rrd import (
    DEFAULT_VECTOR_FILE,
    compare_rrd_dict,
    compare_rrd_file,
    read_rrd_via_official,
    write_official_rrd,
)


def _load_vector() -> dict:
    """Load the checked-in rerun.rrd container vector."""
    doc = json.loads(DEFAULT_VECTOR_FILE.read_text(encoding="utf-8"))
    return doc["vectors"][0]


def _count_rrd_arrow_messages(path: Path) -> int:
    """Count on-disk RRF2 ArrowMsg chunk records in an .rrd file."""
    data = path.read_bytes()
    if data[:4] != b"RRF2":
        raise AssertionError(f"Expected RRF2 header, got {data[:4]!r}")
    offset = 12
    count = 0
    while offset + 16 <= len(data):
        kind, length = struct.unpack_from("<QQ", data, offset)
        offset += 16 + length
        if kind == 2:
            count += 1
        elif kind == 0:
            break
    return count


class CompareRrdTests(unittest.TestCase):
    """Verify chunking invariance and strict detection of value, entity, timeline, and type changes."""

    def test_official_sample_matches_expected(self) -> None:
        """The checked-in official_sample.rrd must match the vector expected rows."""
        vector = _load_vector()
        official = DEFAULT_VECTOR_FILE.parent / vector["input"]["officialFile"]
        self.assertEqual([], compare_rrd_file(official, vector))

    def test_chunking_and_recording_id_changes_pass(self) -> None:
        """Different on-disk chunk splitting and recording IDs must compare equal."""
        vector = _load_vector()
        with tempfile.TemporaryDirectory() as tmp:
            batched = Path(tmp) / "batched.rrd"
            split = Path(tmp) / "split.rrd"
            write_official_rrd(vector, batched, flush_each_row=False, recording_id="rec-a")
            write_official_rrd(vector, split, flush_each_row=True, recording_id="rec-b")
            self.assertGreater(_count_rrd_arrow_messages(split), _count_rrd_arrow_messages(batched))
            self.assertEqual([], compare_rrd_file(batched, vector))
            self.assertEqual([], compare_rrd_file(split, vector))

    def test_numeric_delta_1e_9_fails(self) -> None:
        """A 1e-9 delta in a float64 Scalars value must fail comparison."""
        vector = copy.deepcopy(_load_vector())
        for entry in vector["input"]["entries"]:
            if entry["archetype"] == "Scalars":
                entry["data"]["value"] += 1e-9
                break
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "delta.rrd"
            write_official_rrd(vector, path)
            errors = compare_rrd_file(path, _load_vector())
            self.assertTrue(any("components mismatch" in err for err in errors), errors)

    def test_changed_entity_path_fails(self) -> None:
        """Renaming an entity path (topic) must fail comparison."""
        vector = copy.deepcopy(_load_vector())
        for entry in vector["input"]["entries"]:
            if entry["entityPath"] == "/telemetry/value":
                entry["entityPath"] = "/telemetry/renamed"
                break
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "entity.rrd"
            write_official_rrd(vector, path)
            errors = compare_rrd_file(path, _load_vector())
            self.assertTrue(any("entityPath mismatch" in err for err in errors), errors)

    def test_extra_timeline_fails(self) -> None:
        """Adding an extra user-defined timeline (including names like extraRowId or row_id) must fail comparison."""
        for timeline_name in ("extra_seq", "extraRowId", "row_id"):
            with self.subTest(timeline=timeline_name):
                vector = copy.deepcopy(_load_vector())
                for entry in vector["input"]["entries"]:
                    if not entry["static"]:
                        entry["timelines"].append({"name": timeline_name, "kind": "sequence", "valueInt64": "99"})
                        break
                with tempfile.TemporaryDirectory() as tmp:
                    path = Path(tmp) / f"{timeline_name}.rrd"
                    write_official_rrd(vector, path)
                    errors = compare_rrd_file(path, _load_vector())
                    self.assertTrue(any("timelines mismatch" in err for err in errors), errors)

    def test_changed_timeline_kind_fails(self) -> None:
        """Changing a timeline kind from duration_ns to sequence must fail comparison."""
        vector = copy.deepcopy(_load_vector())
        for entry in vector["input"]["entries"]:
            for tl in entry["timelines"]:
                if tl["name"] == "elapsed":
                    tl["kind"] = "sequence"
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "tl_kind.rrd"
            write_official_rrd(vector, path)
            errors = compare_rrd_file(path, _load_vector())
            self.assertTrue(any("timelines mismatch" in err for err in errors), errors)

    def test_extra_duplicate_row_fails(self) -> None:
        """Appending an extra duplicate row must fail row-count comparison."""
        vector = copy.deepcopy(_load_vector())
        for entry in vector["input"]["entries"]:
            if entry["archetype"] == "Scalars":
                vector["input"]["entries"].append(copy.deepcopy(entry))
                break
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "dup.rrd"
            write_official_rrd(vector, path, flush_each_row=True)
            errors = compare_rrd_file(path, _load_vector())
            self.assertTrue(any("row count mismatch" in err for err in errors), errors)

    def test_float32_vs_float64_precision_semantics(self) -> None:
        """0.33333334 and 0.333333343 match as float32 but differ as float64."""
        base_row = {
            "entityPath": "/test",
            "static": True,
            "timelines": {},
            "components": {"c": {"type": "float32", "values": [0.33333334]}},
        }
        alt_f32 = copy.deepcopy(base_row)
        alt_f32["components"]["c"]["values"] = [0.333333343]
        self.assertEqual([], compare_rrd_dict({"rows": [alt_f32]}, {"rows": [base_row]}))

        base_f64 = copy.deepcopy(base_row)
        base_f64["components"]["c"] = {"type": "float64", "values": [0.33333334]}
        alt_f64 = copy.deepcopy(base_row)
        alt_f64["components"]["c"] = {"type": "float64", "values": [0.333333343]}
        errors = compare_rrd_dict({"rows": [alt_f64]}, {"rows": [base_f64]})
        self.assertTrue(any("components mismatch" in err for err in errors), errors)

    def test_unexpected_data_on_properties_entity_raises(self) -> None:
        """Non-RecordingInfo data logged to /__properties must not be silently ignored."""
        import rerun as rr

        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "bad_props.rrd"
            rec = rr.RecordingStream("bad_props", recording_id="bad-props-1")
            rec.save(path)
            rec.log("__properties", rr.TextLog("smuggled", level="INFO"), static=True)
            rec.flush()
            rec.disconnect()
            with self.assertRaisesRegex(ValueError, "Unexpected data component"):
                read_rrd_via_official(path)


if __name__ == "__main__":
    unittest.main()
