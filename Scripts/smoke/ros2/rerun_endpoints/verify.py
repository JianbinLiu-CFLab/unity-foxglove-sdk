# Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
# SPDX-License-Identifier: Apache-2.0

"""Compare every captured JPEG with its ROS2, WebSocket, MCAP and Rerun copies."""

from collections import Counter
import hashlib
import io
from pathlib import Path

from google.protobuf import message_factory
from google.protobuf.descriptor_pb2 import FileDescriptorSet
from google.protobuf.descriptor_pool import DescriptorPool
from mcap.reader import make_reader
from PIL import Image
import pyarrow as pa
from rerun.recording import load_archive

from Scripts.release.rerun_integration.checks import verify_sensor_rrds


def verify_socket(
    folder: Path,
    topic: str,
    stamp: int,
    payload: bytes,
    count: int,
    allow_unobserved_first: bool = False,
) -> None:
    """Require exact Protobuf and stamp matches between the client and the MCAP."""
    assert (folder / "subscribed").read_text(encoding="utf-8") == topic
    file, = folder.glob("*.mcap")
    frames = {}
    proto_files = list(folder.glob("*.proto"))
    expected_proto_count = count - (1 if allow_unobserved_first else 0)
    assert len(proto_files) == expected_proto_count
    missing = 0
    with file.open("rb") as stream:
        reader = make_reader(stream, validate_crcs=True)
        for schema, channel, msg in reader.iter_messages(topics=[topic]):
            if not frames:
                pool = DescriptorPool()
                for descriptor in FileDescriptorSet.FromString(schema.data).file:
                    pool.Add(descriptor)
                image_type = message_factory.GetMessageClass(pool.FindMessageTypeByName(schema.name))
            image = image_type.FromString(msg.data)
            assert image.timestamp.ToNanoseconds() == msg.log_time and msg.log_time not in frames
            proto = folder / f"{msg.log_time}.proto"
            if proto.exists():
                assert proto.read_bytes() == msg.data
            else:
                assert allow_unobserved_first and missing == 0
                missing += 1
            frames[msg.log_time] = image.data
    assert len(frames) == count and missing == (count - expected_proto_count)
    assert frames[stamp] == payload


def read_images(recording) -> Counter:
    """Index compressed images without relying on chunk order or compaction."""
    rows = Counter()
    for chunk in recording.chunks():
        batch = chunk.to_record_batch()
        if "EncodedImage:blob" not in batch.schema.names:
            continue
        for i in range(batch.num_rows):
            assert batch.column("EncodedImage:media_type")[i].as_py() == ["image/jpeg"]
            image = batch.column("EncodedImage:blob")[i].values[0].values.to_numpy(zero_copy_only=False)
            stamp = batch.column("source_time").cast(pa.int64())[i].as_py()
            tick = batch.column("log_tick")[i].as_py()
            rows[str(chunk.entity_path), stamp, tick, hashlib.sha256(image).hexdigest()] += 1
    return rows


def verify_live(
    folder: Path,
    recording,
    expected: Counter,
    target_stamp: int,
    target_digest: str,
) -> dict:
    """Compare both receiver epochs to the local file and account for in-flight loss."""
    restart = folder.name == "disconnect"
    receivers = sorted(folder.glob("receiver*.rrd"))
    assert len(receivers) == (2 if restart else 1)
    counts = Counter()
    receiver_rows = {}
    for path in receivers:
        archive = load_archive(str(path))
        streamed, = archive.all_recordings()
        assert streamed.recording_id() == recording.recording_id()
        rows = read_images(streamed)
        assert rows
        receiver_rows[path.name] = rows
        counts.update(rows)
    diagnostics = (folder / "sinks.txt").read_text(encoding="utf-8-sig")
    stats = {k: int(v) for k, v in (pair.split("=") for pair in diagnostics.split())}
    assert stats["written"] == sum(expected.values()) + 1
    assert stats["live"] + stats["unsent"] == stats["written"]
    assert not (counts - expected)
    if restart:
        target_entities = {
            entity
            for entity, stamp, _, digest in expected
            if stamp == target_stamp and digest == target_digest
        }
        second_receiver = receiver_rows[receivers[-1].name]
        assert target_entities, "The local recording has no final target frame."
        assert target_entities <= {
            entity
            for entity, stamp, _, digest in second_receiver
            if stamp == target_stamp and digest == target_digest
        }, "The receiver after reconnect did not receive the final target frame."
    if restart:
        assert stats["stores"] >= 2 and stats["unsent"] > 0
    else:
        assert counts == expected and stats["unsent"] == 0
    return dict(stats, received_images=sum(counts.values()))


def verify_capture(folder: Path) -> dict:
    """Follow the final sample across the active endpoints after the injected event."""
    topic, time, sent, received = (folder / "result.txt").read_text(encoding="utf-8-sig").splitlines()
    stamp = int(time)
    payload = (folder / "target.jpg").read_bytes()
    assert 0 < int(received) <= int(sent) and stamp > 0
    with Image.open(io.BytesIO(payload)) as image:
        assert image.format == "JPEG" and image.size == (64, 48)
        image.verify()
    digest = hashlib.sha256(payload).hexdigest()
    case = folder.name
    result = dict(topic=topic, stamp=stamp, sent=int(sent), received=int(received), jpeg=digest)
    if case in ("ws", "all", "stop-rr", "invalid", "disconnect", "stalled"):
        verify_socket(folder, topic, stamp, payload, int(sent), case in ("disconnect", "stalled"))
        result["client_and_mcap"] = True
    elif case in ("stop-web", "lost"):
        assert (folder / "subscribed").read_text(encoding="utf-8") == topic
        assert len(list(folder.glob("*.proto"))) == int(sent) - 1
        assert not (folder / f"{stamp}.proto").exists()
    else:
        assert not list(folder.glob("*.proto")) and not list(folder.glob("*.mcap"))
    files = list(folder.glob("capture.*.rrd"))
    if case in ("native", "ws", "invalid"):
        assert not files
        return result
    file, = files
    verify_sensor_rrds(files)
    archive = load_archive(str(file))
    rec, = archive.all_recordings()
    rows = read_images(rec)
    assert rows and all(n == 1 for n in rows.values())
    suffix = topic.lstrip("/").replace("_", "_5F").replace("/", "_2F")
    outbound = "/frames/eye/optical/pinhole/image/" + suffix
    inbound = "/ros2" + topic + "/image/frame_eye"
    last = sorted((entity, value) for entity, t, _, value in rows if t == stamp)
    assert last == ([] if case == "stop-rr" else sorted([(outbound, digest), (inbound, digest)])), last
    previous = int(case == "stop-rr")
    assert Counter(key[0] for key in rows) == {outbound: int(sent) - previous, inbound: int(received) - previous}
    result["recorded_images"] = len(rows)
    if case in ("disconnect", "stalled"):
        result["live"] = verify_live(folder, rec, rows, stamp, digest)
    return result
