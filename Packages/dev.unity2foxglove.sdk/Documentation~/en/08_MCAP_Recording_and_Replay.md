## 1. Purpose

Use this page to save Unity/Foxglove data to `.mcap` files and replay recorded files inside Unity.

## 2. Workflow

You will enable recording, choose an output location, open the result in Foxglove, replay an MCAP file in Unity, and verify playback.

## 3. Record from Unity

1. Select the GameObject with **FoxgloveManager**.
2. Enable **MCAP Recording > Enable Recording**.
3. Choose a **Recording Prefix** such as `foxglove`.
4. Leave **Recording Directory** empty for the default `Recordings/` folder next to the Unity project, or set a custom folder.
5. Choose compression:
   - `None` for easiest debugging
   - `Lz4` for fast compression
   - `Zstd` for smaller files
6. Press **Play**.
7. Move the scene or interact with the demo.
8. Stop Play Mode to close the MCAP file.

The generated file name uses:

`<prefix>_<yyyyMMdd_HHmmss_fffffffZ>.mcap`

## 4. Recorded Data

Depending on which features are active, recording can include:

- Published topics such as `/tf`, `/scene`, `/unity/camera`, and `/debug/...`
- Channel metadata such as coordinate mode
- Parameter snapshots and changes
- Service completion or failure metadata
- Client-published messages when client publish support is used

## 5. Open MCAP in Foxglove

1. Open Foxglove Desktop.
2. Choose **Open local file**.
3. Select the `.mcap` file.
4. Use the timeline controls to inspect messages.
5. Add panels for topics such as `/tf`, `/scene`, and `/unity/camera`.

If the file opens but topics are missing, verify recording was enabled before Play Mode started and that publishers were active.

## 6. Replay MCAP in Unity

1. Select the GameObject with **FoxgloveManager**.
2. Enable **MCAP Replay > Enable Replay**.
3. Set **Replay File Path** to the `.mcap` file.
4. Use **Replay Preflight > Use Latest Recording** when you want Unity to select the newest file from the recording directory and write it into **Replay File Path**.
5. Use **Compare With Current** before Play Mode to compare the recorded Terun hash from the recording's `.schema` sidecar with the current generated Terun hash.
6. Enable **Replay Auto Play** if you want playback to start automatically.
7. Enable **Disable Live Publishers** only when you need replay-only tests with no live publisher output.
8. Press **Play**.

Unity should replay recorded messages and update replay adapters or forwarded Foxglove topics.

Paused seeking and scrubbing use two related paths:

- Unity scene objects receive a latest-at snapshot immediately, so replay adapters can follow the requested timeline even while playback is paused.
- Foxglove panels receive bounded chronological history after a short debounce window, so active dragging does not flood the WebSocket client with stale panel data.

This is scene reproduction and bounded panel history, not deterministic simulation replay.

## 7. Verify Replay

Use this checklist:

- Unity enters Play Mode without file errors.
- The replayed object follows the recorded motion.
- Foxglove can connect while replay is active.
- Recorded coordinate mode matches the active Unity coordinate mode, or Unity logs a clear warning.
- Seeking or pausing works if playback control is enabled.
- During paused scrubbing, the Unity scene updates promptly and Foxglove does not receive stale queued replay frames after seek reset.

## 8. Recording and Replay Should Not Run Together

Unity2Foxglove treats recording and replay as separate modes. If both are enabled on the same Manager, replay is disabled to avoid mixing live output and file playback.

## 9. Terun Schema Metadata

If generated Terun runtime schema info is present, MCAP recording writes a metadata record named `terun.schema`. Its `value` is compact JSON containing `globalManifestHash`, the Terun section `manifestHash`, manifest/generator versions, counts, and per-contract diagnostic hashes.

Unity replay reads this metadata after the MCAP file is loaded and before playback starts. A differing `globalManifestHash` is first classified by the Terun compatibility analyzer as `Exact`, `PolicyOnlyChange`, `BindingOnlyChange`, `BackwardCompatible`, `ForwardCompatible`, `Breaking`, or `Unknown`. The configured schema identity mode then decides whether that classification proceeds, warns, or blocks replay. Files without recorded Terun metadata remain playable, including in Strict mode. Malformed recorded Terun metadata blocks Strict replay and produces a warning in Warn mode. When the runtime lacks current schema information, the analyzer returns Unknown for a valid recording. A schema metadata record that only another SDK version can read also counts as `Unknown`: Strict and Compatible block the replay, and Warn reports it. Replay such a file with the version that recorded it, or record the data again.

Terun metadata version 4 records the boundaries of nested fields in its type-shape digest. Replay compares a version 3 recording with the original version 3 algorithm. That format cannot distinguish some moves of a field between nested objects. New v4 recordings also store the declaring type of each contract in `declaringType`. When global hashes differ, replay uses this field to match contracts that share a topic, schema name, encoding and flow. Older recordings without declaring types use the original identity. If that identity is ambiguous, or declaring types are only partially recorded, the classification is `Unknown` and Compatible mode blocks replay.

The SDK schema manifest aggregate under `Assets/Generated/Unity2Foxglove/` is separate release evidence. It records the core Terun summary, protobuf registry, and typed publisher catalog, but Unity replay does not use its aggregate or protobuf hash as a replay guard key. Optional transport Providers own their additional schema evidence. Replay compatibility is governed by the Terun metadata and analyzer classification; the `globalManifestHash` remains the fast exact-match signal, while field-level metadata explains compatible changes.

## 10. Schema Evidence Identity Modes

The **Schema Evidence** controls in `FoxgloveManager > MCAP Record & Replay` decide how strongly Unity uses the current evidence snapshot:

- `Off`: skip schema identity checks. This is the lightest default for demos and early debugging.
- `Warn`: report mismatches, but continue recording or replay. If live publishers stay enabled during replay, Foxglove may show mixed replay/live data.
- `Compatible`: proceed only for `Exact`, `PolicyOnlyChange`, and `BackwardCompatible`; block `BindingOnlyChange`, `ForwardCompatible`, `Breaking`, and `Unknown` classifications.
- `Strict`: require complete evidence for recording sidecars and block replay for every non-`Exact` classification.

The current evidence root defaults to `Assets/Generated`. It contains `Terun/` and `Unity2Foxglove/` groups. When recording is enabled and identity mode is `Warn`, `Compatible`, or `Strict`, Unity writes a sidecar next to the MCAP:

```text
Recordings/session_20260521_135001_1234567Z.mcap
Recordings/session_20260521_135001_1234567Z.schema/
  schema-evidence.json
  Terun/
  Unity2Foxglove/
```

The **Replay Preflight** block can inspect a selected `.mcap` before Play Mode. It shows the recorded Terun hash, the current Terun hash, and a `Match`, `Mismatch`, or `Missing Evidence` status. **Open Recording Evidence** reveals the paired `.schema` directory, and **Copy Identity Summary** copies the comparison text for bug reports or acceptance notes.

Use the timestamp and folder name to keep the `.mcap` and `.schema` evidence bundle paired.

## 11. Local MCAP DataLoader v1

`McapDataLoader` is a local file-backed API for code that needs to inspect a Unity-created `.mcap` without starting replay. It wraps the indexed MCAP reader and exposes:

- `Initialize()` for channels, schemas, time range, metadata indexes, attachment indexes, message count, and diagnostics.
- `CreateIterator(query)` for raw message iteration filtered by topic, channel ID, and log-time range.
- `GetBackfill(query)` for the latest raw message per selected channel at or before a requested log time.

Messages remain raw serialized payload bytes. The DataLoader surfaces Terun schema metadata as diagnostics, including missing, malformed, matching, and mismatching metadata, but it does not replace the Phase 114 replay blocker. A confirmed Terun mismatch remains diagnostic-only for local DataLoader reads while strict replay may still block.

Phase 118 adds repeatable quick/full performance evidence for DataLoader initialize, raw iteration, topic/time-window filters, and backfill. The performance harness writes generated fixtures under `build/performance/fixtures/` and records DataLoader fixture/query fields in the JSON output under `build/performance/`. Treat those numbers as machine-local release evidence, not cross-machine guarantees.

Phase 120 records the current MCAP compatibility verdict as `PASS WITH NOTED LIMITATIONS`: local readers, local DataLoader workflows, selected Unity-authored fixtures, selected official Python-authored fixtures, and the remote data-source boundary are covered by automated evidence, while Foxglove Desktop manual visual confirmation remains a release-review step before promoting a public `PASS` claim.

This is not the official Foxglove data-loader host ABI. It does not add WASM bindings, remote data loading, HTTP range serving, Remote Access Gateway support, multi-file timeline merge, or decoded typed payload views.

## 12. Strict Validation and Interoperability Gates

Normal replay and DataLoader readers remain forward-compatible: they accept additive trailing fields on known records. Use `McapStrictValidator` only at an explicit conformance, release, or file-ingest boundary that must reject reserved opcodes, invalid record placement, unresolved schema/channel references, duplicate structural records, or current-version trailing fields.

```csharp
using var stream = File.OpenRead(path);
var summary = McapStrictValidator.Validate(stream);
```

Set `McapStrictValidationOptions.RequireCurrentVersionRecordLengths = false` when strict structural checks are required but additive fields from a future MCAP version must remain readable. CRC validation is enabled by default.

Advanced writer options have two distinct entry points:

- `McapWriterOptions.Normalize(...)` returns a defensive, interoperable configuration and repairs dependent settings.
- `McapWriterOptions.ValidateStrict()` rejects values that normalization would repair or discard. Use it before writing when silently changing the requested configuration is unacceptable.

Repository CI also runs a release-blocking differential against the pinned official `foxglove/mcap` implementation:

```text
python Scripts/mcap/conformance/run_phase121_conformance.py --release-blocking
```

The command bootstraps the exact pinned upstream commit under `build/mcap-conformance/`, compares valid reader fixtures, indexed reads, and chunked writer bytes, and writes a JSON report. The external checkout is validation tooling only; it is not shipped as an SDK dependency.

## 13. Common Mistakes

| Symptom | Likely cause | Fix |
|---|---|---|
| No `.mcap` file appears | Recording was not enabled before Play Mode. | Enable recording, then start Play Mode again. |
| File exists but is tiny | No publishers were active. | Verify `/tf`, `/scene`, or `/unity/camera` exists in Foxglove while recording. |
| Replay looks mirrored | Coordinate mode mismatch. | Match `FoxgloveManager > Coordinate Mode` to the recording. |
| Replay and live data both move the object | Live publishers were not disabled. | Enable **Disable Live Publishers** during replay. |
| Foxglove cannot open the file | File was not closed cleanly. | Stop Play Mode normally and try a new recording. |
| Replay is blocked by a Terun schema mismatch | The MCAP was recorded with a different generated Terun contract. | Regenerate the current Terun manifest/schema info or replay with the matching project revision. |
