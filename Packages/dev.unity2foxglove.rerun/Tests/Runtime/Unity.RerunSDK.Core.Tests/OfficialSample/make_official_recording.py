# Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
# SPDX-License-Identifier: Apache-2.0

"""Write official_recording.rrd and the values that the official library reads back from it.

Needs rerun-sdk 0.31.4. Row IDs and log times differ after every run, so commit both files together.
"""
import json
import pathlib

import numpy as np
import pyarrow as pa
import rerun as rr

here = pathlib.Path(__file__).parent
out = here / 'official_recording.rrd'
rec = rr.RecordingStream('official_sample', recording_id='official-sample-1')
rec.save(out)
rec.log('world', rr.ViewCoordinates.RIGHT_HAND_Y_UP, static=True)
rec.log('world/fixed', rr.Boxes3D(centers=[[1, 2, 3]], half_sizes=[[0.5, 0.25, 0.125]], colors=[[255, 128, 0, 255]]), static=True)
for i in range(6):
    rec.set_time('frame', sequence=10 + i)
    rec.set_time('elapsed', duration=0.5 * i)
    rec.set_time('capture', timestamp=np.datetime64(1_700_000_000_000_000_000 + i * 1_000_003, 'ns'))
    rec.log('telemetry/value', rr.Scalars(i * 0.25))
    rec.log('world/arm', rr.Transform3D(translation=[i, 2, 3], quaternion=rr.Quaternion(xyzw=[0, 0, 0, 1])))
    if i % 2:
        rec.log('logs/app', rr.TextLog(f'message \u81c2 {i}', level='WARN'))
    rec.log('world/points', rr.Points3D([[k, i, 0] for k in range(i)], colors=[[k, 2, 3, 255] for k in range(i)], radii=[0.1] * i))
    if i == 4:
        rec.log('world/points', rr.Clear(recursive=True))
rec.log('world/cam', rr.EncodedImage(contents=bytes(range(16)), media_type='image/png'))

# Rows that change only one of two components.
sparse = {'rerun:kind': 'data', 'rerun:entity_path': '/world/sparse'}
text = {**sparse, 'rerun:archetype': 'rerun.archetypes.TextLog', 'rerun:component': 'TextLog:text', 'rerun:component_type': 'rerun.components.Text'}
level = {**text, 'rerun:component': 'TextLog:level', 'rerun:component_type': 'rerun.components.TextLogLevel'}
rec.send_record_batch(pa.record_batch(
    [pa.array([20, 21, 22, 23]), pa.array([['a'], None, ['c'], None]), pa.array([None, ['INFO'], None, None], pa.list_(pa.string()))],
    schema=pa.schema([
        pa.field('frame', pa.int64(), metadata={'rerun:kind': 'index', 'rerun:index_name': 'frame'}),
        pa.field('TextLog:text', pa.list_(pa.string()), metadata=text),
        pa.field('TextLog:level', pa.list_(pa.string()), metadata=level)])))
rec.flush()
rec.disconnect()


def plain(value):
    """Return the value in a form that JSON can store."""
    if isinstance(value, bytes):
        return value.hex()
    if isinstance(value, list):
        return [plain(v) for v in value]
    return value


chunks = []
for c in rr.recording.load_recording(out).chunks():
    b = c.to_record_batch()
    columns = {}
    for f in b.schema:
        a = b.column(f.name)
        name = 'RowId' if f.name.endswith('RowId') else f.name
        if pa.types.is_timestamp(f.type) or pa.types.is_duration(f.type):
            a = a.cast(pa.int64())
        columns[name] = plain(a.to_pylist())
    chunks.append({'path': c.entity_path, 'static': c.is_static, 'columns': columns})
(here / 'official_recording.json').write_text(json.dumps(chunks, indent=1, ensure_ascii=False) + '\n', encoding='utf-8', newline='\n')
print(len(chunks), 'chunks', out.stat().st_size, 'bytes')
