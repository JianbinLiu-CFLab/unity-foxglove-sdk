# Replaying Recorded Scene State in Unity from the Foxglove Timeline

Originally reviewed on 2026-07-20. Implementation checked on 2026-12-05. [Repository revision `ccf779441`](https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/tree/ccf7794417f7dd139b727c27214aefaa6d7dbb4d)

## Abstract

Foxglove owns interactive replay time. Its Desktop app opens the recorded MCAP through Unity's HTTP file endpoint, so the Timeline, Plot and other panels can read the original recording. The `Unity Replay Sync` panel sends the playhead time to Unity. Unity reads the same file and applies recorded values to the scene objects that its replay adapter can resolve.

Determinism here refers to which recorded samples Unity selects and which channel may write a mapped object's pose. The resulting pose can still change when a Unity script or physics step runs. In the default workflow, `Follow Unity replay` is off and Foxglove's native player controls the pace.

## 1. Who Controls Replay Time

Foxglove controls replay as the owner of replay time in the default workflow. Unity remains a scene reproduction follower. Unity follows the Foxglove timeline when selecting the recorded scene state to apply.

```text
Foxglove Remote files player
        -> currentTime / didSeek
Unity Replay Sync panel
        -> loopback cursor POST
Unity replay controller
        -> MCAP range advance or latest-at snapshot
Unity scene adapter
        -> main-thread writes to mapped objects
```

Each component handles a different part of that workflow.

| Owner | Responsibility |
| --- | --- |
| Foxglove | Loads the MCAP, displays the full navigable time range, renders Plot curves and other panels, and owns play/pause/seek. |
| Unity Replay Sync | Observes Foxglove render state, preserves timestamp precision, and forwards a bounded stream of cursor updates. |
| Unity cursor endpoint | Validates the HTTP request and passes it to the runtime. The runtime clamps the target to its playback range and keeps the latest pending cursor. |
| Unity replay runtime | Selects recorded messages over a forward interval or takes a snapshot for a seek using the latest sample at or before the requested time on each eligible channel. It queues the selected batch for scene listeners. |
| Scene adapter | Decodes payloads, resolves targets, arbitrates competing pose sources, and mutates Unity objects on the main thread. |

The Manager Inspector calls the file workflow `Foxglove Timeline Replay`. The similarly named `Follow Unity replay` switch belongs to the panel's experimental pacing mode (Section 5.2).

## 2. Driving Unity from Plot and the Timeline

1. Install the `Unity Replay Sync` extension in Foxglove Desktop. [Panel installation instructions](../Tools/foxglove-extensions/unity-cursor-bridge/README.md#install-the-panel)
2. Select the `FoxgloveManager` in Unity. Under `MCAP Record & Replay`, enable replay and choose the recording in `Replay File Path`.
3. For pose replay, check that an enabled `FoxgloveReplayObjectAdapter` can resolve the recorded frame or entity IDs to the intended Unity objects.
4. Under `Foxglove Timeline Replay`, enable `Foxglove as Replay Timeline` and enter Play Mode. This disables Unity's Replay Auto Play.
5. Choose `Open in Foxglove`, or paste the address from `Copy Foxglove URL` into Desktop's `Remote files` connection.
6. Add `Unity Replay Sync` to the active Foxglove layout. Use the cursor endpoint address printed by Unity. If Unity has a cursor bearer token configured, enter the same token in the panel. Enable sync and leave `Follow Unity replay` off for native playback.
7. Add a Plot of a recorded numeric field such as `/tf.translation.x`. Play the recording or seek from the playback bar or Plot. When Foxglove changes the global playhead, the panel forwards the cursor and Unity consumes the latest pending update on a replay tick.

Plot uses the same global cursor as the playback bar. The panel observes the resulting time change, so a Plot interaction that only pans or zooms the view supplies no new seek by itself.

## 3. Why the MCAP and Cursor Use Separate Channels

The file and the playhead reach their consumers by different routes.

```mermaid
flowchart LR
  Mcap["Unity local MCAP"]
  Files["/v1/files/*.mcap<br/>HTTP byte ranges"]
  Foxglove["Foxglove native file player"]
  Panels["Timeline · Plot · 3D · Camera"]
  Sync["Unity Replay Sync"]
  Cursor["Loopback cursor endpoint"]
  Replay["Unity replay controller"]
  Scene["Unity scene"]

  Mcap --> Files --> Foxglove --> Panels
  Foxglove -->|"currentTime / didSeek"| Sync
  Sync -->|"sec + nsec cursor"| Cursor --> Replay
  Mcap --> Replay --> Scene
```

Foxglove reads byte ranges from the MCAP over HTTP. Plot and other panels can load samples from elsewhere in the recording while Unity reads the same file from disk.

A cursor POST contains a source name, a client sequence, the seek/advance mode, a `didSeek` flag and a split `sec`/`nsec` timestamp. The panel also includes start and end times when available. Unity clamps the target against its own playback range.

Do not infer Unity cursor state from `/v1/data`. Foxglove may fetch a file range to fill a Plot or its playback buffer while the playhead stays still. In the default workflow, the panel sends the time it observes on the playhead. In experimental Follow mode it can also send time from its own clock (Section 5.2).

## 4. Serving the Recording over HTTP

The Manager exposes the selected recording at a direct URL such as `/v1/files/local-mcap.mcap`. Foxglove Desktop opens that URL with its stock `Remote files` connection. The file route accepts GET and HEAD and serves byte ranges, allowing Foxglove to read parts of an MCAP as needed. The same server exposes `/v1/manifest` for metadata and `/v1/data` for data queries. When a bearer token is configured for file access, the file server checks it separately from the cursor endpoint's token. [Foxglove HTTP remote files](https://docs.foxglove.dev/docs/visualization/connecting/cloud-data#http-remote-files)

Foxglove's Remote files connection requires a URL ending in a filename with an extension.

Publish a recording by replacing the configured path with a complete MCAP. Keep published recording contents immutable. A request with a source or recording ID verifies that ID against the opened file. A stale ID or missing file returns HTTP 404. A file that is temporarily unreadable returns HTTP 503. Manifest and data clients can read the `x-foxglove-error-message` response header, including across allowed origins. Static-file clients can use the HTTP status.

An untagged direct-file request opens the recording currently at the configured path. Separate range requests can read different recording generations if publication occurs between them. Unity scene replay keeps the recording it opened until replay stops or the user loads another file.

The Desktop check in Section 10 exercised the direct file URL and showed continuous transform curves across the recording. A separate check established delivery of the playhead to Unity.

## 5. Forwarding the Foxglove Cursor to Unity

The panel starts with sync enabled and sends cursor updates to the loopback endpoint by default.

The extension watches Foxglove's panel render state. [Foxglove render-state API](https://docs.foxglove.dev/docs/extensions/extension-api/type-aliases/RenderState)

```ts
context.watch("currentTime");
context.watch("startTime");
context.watch("endTime");
context.watch("didSeek");

context.onRender = (renderState, done) => {
  const time = renderState.currentTime;
  // Validate, coalesce, and forward the cursor to loopback Unity.
  done();
};
```

The panel builds the cursor from `currentTime` and `didSeek`. The optional `startTime` and `endTime` fields describe the file range and help the experimental Follow mode stop at the end.

### 5.1 Precision and Backpressure

JavaScript numbers cannot safely represent arbitrary nanosecond epoch timestamps as one integer. The panel therefore sends seconds and nanoseconds separately. Unity recombines them after validation.

In normal playback the panel uses a configurable rate of 60 Hz by default for ordinary time changes. An explicit seek can bypass the normal interval check. The panel keeps one POST in flight and can replace an unsent update with a newer one. A two-second request timeout releases the sender when Unity does not respond.

POST and GET use the same loopback endpoint, `/v1/replay-cursor`. It checks the bearer token when one is configured. HTTP 202 acknowledges mailbox admission. A newer request can replace it before Unity's main thread reads it. GET adds `sceneProgress` to the replay clock and range. [Unity cursor endpoint implementation](../Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs)

### 5.2 Experimental Follow Mode

`Follow Unity replay` is optional and off by default. When the host exposes `seekPlayback`, the panel paces its own clock from successful POST responses for mailbox admission. Each step uses the elapsed time between acknowledgements, capped at 150 ms of recording time. Sustained response intervals over 150 ms slow the panel clock below real time. During the Follow loop, ordinary programmatic UI seeks are spaced at least 100 ms apart. [Foxglove panel API](https://docs.foxglove.dev/docs/extensions/extension-api/type-aliases/PanelExtensionContext#seekplayback)

Use Follow with native playback paused so the two clocks do not drive the same playhead. Section 10 reports the observed playback speed and point-cloud flicker. Follow pacing under heavier scene workloads remains unmeasured.

### 5.3 Checking Dispatch After a Paused Seek

Use the cursor URL from the Unity Console. Load the same MCAP in Unity Play Mode and Foxglove Desktop. Keep Follow off, pause Foxglove and let Unity keep ticking. Use one `Unity Replay Sync` panel as the sole writer. Read GET before the drag, drag once, and capture the POST's sequence, split timestamp and HTTP 202 in Foxglove Desktop's network tools. Read GET again without posting another cursor. Set the environment variable used below to the configured bearer token. For a listener without a token, omit the headers argument.

```powershell
$cursorUri = 'http://127.0.0.1:8892/v1/replay-cursor'
$cursorHeaders = @{ Authorization = "Bearer $env:UNITY_REPLAY_CURSOR_TOKEN" }
Invoke-RestMethod -Uri $cursorUri -Headers $cursorHeaders | ConvertTo-Json -Depth 8
```

The progress portion of a response can already show a newer admission while a previous dispatch is the most recent completion.

```json
{
  "sceneProgress": {
    "scope": "r7-e2",
    "latestAccepted": { "id": "18", "sequence": "43", "targetTime": { "sec": 100, "nsec": 500000000 } },
    "lastDispatched": { "id": "17", "sequence": "42", "targetTime": { "sec": 100, "nsec": 200000000 }, "path": "range", "messageCount": 3, "dispatchLatencyMs": 763.42 },
    "issue": null,
    "pendingAgeMs": 650
  }
}
```

Use the sequence and clamped target time to find the new `latestAccepted.id`. The scope identifies the replay session and listener lifetime. Compare IDs within that scope. A match on `lastDispatched.id` confirms the scene dispatch returned through its batch handlers. The value can already match on the first GET after the drag. A valid empty selection completes with `messageCount: 0`. A failed request instead exposes its own `issue.id` and code, such as `queryFailed`, while preserving the previous dispatch.

`pendingAgeMs` is the monotonic age of the latest outstanding request. A reader can label it “still waiting” after 500 ms and keep reading for a later completion. `dispatchLatencyMs` measures admission through returned dispatch, including mailbox and callback-queue time. It stays fixed across subsequent GETs. Measure HTTP round-trip time separately. During forward playback, compare the two target times to see lag in recording time. Read them individually across seeks.

A live scope starts with empty receipts. Reloading replay changes the scope even before the listener receives its first cursor. Restarting the listener also starts a fresh scope. If the playback clock is unavailable or the scope changes during the read, GET can return `sceneProgress: null`. The four-method experiment in Section 12.1 uses separate Unity frame observations to assess pose agreement.

## 6. Unity Cursor Admission and Scheduling

After the HTTP endpoint validates the payload, `ExternalReplayCursorController` clamps the requested time and retains at most one pending cursor. A newer accepted request replaces the previous pending request. An explicit seek to the same clamped time is accepted. An advance matching the last accepted time in the same replay session and listener lifetime is a duplicate. Replay replacement or listener restart retires queued work from the expired scope. The first cursor applied by the replacement listener requests a snapshot and establishes the baseline for later range advances. The server assigns an admission ID and echoes the client sequence in GET as a string.

On the main thread, `TickCoordinator` classifies the cursor it drains.

| Cursor relationship | Unity action |
| --- | --- |
| First cursor | Latest-at scene snapshot. |
| Explicit `didSeek` | Latest-at scene snapshot. |
| Time moved backwards | Latest-at scene snapshot. |
| Forward jump greater than 500 ms | Latest-at scene snapshot. |
| Forward movement up to and including 500 ms | Select the due messages over the forward interval for scene dispatch. |

The 500 ms comparison uses the distance between cursor timestamps in the recording. A drag marked as an explicit seek takes the snapshot path when Unity next drains that cursor, even when the distance is zero. A snapshot establishes the range baseline after selection and scene-queue admission, including a valid empty selection. A failed selection or rejected snapshot leaves the next cursor on the snapshot path. External cursor operations pause Unity and preserve its configured playback speed for local resume. The default workflow has no fixed wait after a drag.

For a forward advance, `ReplayController.ApplyTickToScene` temporarily lifts the engine's per-tick message-count limit, selects the due messages in log-time order and restores the limit. It offers the scene batch to the bounded callback queue (Section 8). This path has no WebSocket replay-data send. For a seek, `ApplySnapshotToScene` selects the latest available message at or before the target for each relevant channel. A channel with no prior sample supplies no pose.

## 7. Decoding Recorded Messages and Selecting Pose Sources

Several recorded sources can affect the same scene object during replay.

- Transform and scene topics may both address the same `Transform`.
- Data may be sparse, high-rate, duplicated or out of order across channels.
- JSON and Protobuf payloads can coexist.
- Some frame or entity IDs have no matching object in the current Unity scene.
- A seek may deliver several candidate poses in one replay batch.

The adapter classifies each input, resolves a scene target and decides which source may write its pose.

### 7.1 Behavior Classification and Decoding

The replay adapter uses the channel classification produced when the MCAP is loaded. If that classification is unavailable or ambiguous, it can inspect a JSON object's shape or use schema, encoding and topic information. It caches resolved pose classifications. A JSON object payload is checked against a 4 MiB limit before UTF-8 decoding and parsing. For recognized binary pose channels the adapter invokes the Protobuf parser for the corresponding message type.

`ReplayPropertyCache` caches reflected accessors used to read fields from decoded Protobuf objects. The SDK's separate Terun live-data path uses generated bindings.

### 7.2 Target and Warning Caches

Frame and scene-entity IDs resolve to Unity objects through explicit mappings or name lookup. The adapter remembers successful matches and misses. Once it has a target, its Unity instance ID keys the deferred-pose and renderer maps.

A replay-session change resets pose ownership, deferred targets, cached renderer state, channel classifications, remembered misses and warning keys. The frame and entity name caches retain live object mappings. A destroyed target is removed when it is looked up again.

### 7.3 Pose Ownership Arbitration

`ReplayPoseOwnershipArbiter` identifies the channel allowed to write a target's local position and rotation by its numeric MCAP channel ID and its decoded message type.

1. Repeated poses from the current owner apply normally.
2. A frame-transform channel can take ownership immediately. It can displace a pending scene pose in the initial batch or an established scene/unclassified owner in a later batch.
3. At replay initialization, scene and unclassified poses are deferred until the current replay batch completes.
4. Among competing deferred channels, the earliest first log time wins. A tie goes to the lower channel ID.
5. A later pose from the winning deferred channel updates that candidate before the flush.
6. If no frame-transform source wins, batch completion installs and applies the selected deferred scene pose.
7. Once a frame-transform channel owns a target, a different channel's competing pose is skipped. The adapter de-duplicates contention diagnostics.

Deferral ends when the first matching replay batch completes. If a frame transform wins during that batch, the adapter never writes the provisional scene pose. It applies the winning position and rotation to the target's local transform. Scale and color updates can still apply independently. [Pose ownership implementation](../Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/ReplayPoseOwnershipArbiter.cs)

## 8. Bounded Queues and History

The scene callback queue admits up to 8,192 messages and 64 MiB of payload. A batch of ten messages uses ten slots. The queue admits or rejects the entire batch. Queue overflow produces a rate-limited warning. On drain, the controller releases the queue lock before calling listeners and logs listener failures. Acceptance of a cursor POST therefore gives no guarantee that its scene batch was delivered.

Foxglove can obtain panel history in two ways.

- **Remote files.** The native file player reads the recording and supplies historical samples to Plot. Plot can request data across the recording's available range.
- **WebSocket replay.** After a scrub settles, subscribers can receive bounded server-push history for up to the preceding 30 seconds. The server retains at most 5,000 messages per request and sends up to 256 per Unity tick, subject to transport headroom.

These bounds describe the implementation. Cursor-to-scene latency under heavy load is one of the open measurements in Section 12.

## 9. Replay Isolation and Safety

In explicit replay mode, the SDK applies the external cursor's selected values through scene callbacks. The built-in scene adapter writes local object state. The WebSocket history service described in Section 8 is a separate transport path.

`Disable Live Publishers` suppresses the SDK's live publishers while replay is active. The option defaults to off. An application with its own publishers or scene listeners must account for their effects separately. With strict schema identity checking, an incompatible recording can be rejected before scene application.

The `Warn` schema identity mode reports ordinary recording mismatches and continues replay. A conflicting generated Terun schema authority blocks guarded replay because the runtime has no authoritative schema identity. `Off` skips schema identity evaluation.

## 10. Observed Results and Their Scope

### 10.1 Foxglove Desktop and Unity

The June checks used separate runs. One exercised file navigation, another followed a seek into Unity's input queue, and the playback trials recorded what the operator could see.

| Check | Observation | What it establishes |
| --- | --- | --- |
| Remote file playback, 2026-06-06 | Desktop displayed camera, transforms, IMU and 3D point-cloud data from the HTTP-served MCAP. Plot showed continuous `/tf.translation.x` and `/tf.translation.y` curves, and scrubbing moved the playhead. | Foxglove could navigate this recording and plot its history. |
| Cursor delivery, 2026-06-06 | After a timeline seek in Foxglove Desktop 2.54.0, Unity's production endpoint logged the installed panel's source, sequence and target time and queued the cursor. | The seek reached Unity's input queue. The check measured admission only. |
| Native playback, 2026-06-14 | With Follow off, Unity followed Foxglove playback and the operator saw smooth motion. | A visual observation in the tested scene. The run did not measure per-object pose error. |
| Experimental Follow, 2026-06-14 | Unity and the panel clock advanced at approximately 1× on this setup. At the end, playback parked and the operator could scrub again. Limiting UI seeks reduced visible point-cloud flicker, but some flicker remained. | Playback speed and visual continuity were observed under this workload. |

The panel's automated tests exercise single-request pacing, timeout recovery and stopping at the end of the file. Separate SDK tests offer competing poses directly to the arbiter and inspect its ownership decisions. Neither type of test reads back a scene object's transform after a seek.

### 10.2 Windows MCAP Query Benchmark

On 2026-09-14 the Windows benchmark timed the selection of the latest sample at or before a target time, excluding fixture generation. The MCAP generator used seed `188042`. The quick and full fixtures had these SHA-256 digests.

| Fixture | SHA-256 |
| --- | --- |
| Quick | `7DEAD571CA45350440D81B6A44CE7A8CE5A546112D8E493FE3D485BB396953B9` |
| Full | `D54DD8938BC509850B9FAF1FE880851B469D4EB67C6746FF966F2496E277FCC8` |

On the quick fixture, three linear-scan runs produced p95 query times of 89.4408, 4.8338 and 6.1720 ms. The median of those three values was 6.1720 ms. The comparison used an upper bound of 10.1866 ms (median plus three median absolute deviations). The last indexed run had a p95 of 0.0678 ms. Both readers returned four messages with the same result digest. The indexed query decompressed one of two eligible chunks and scanned 30 headers. The linear scan decompressed 19 chunks and scanned 1,200 headers. [Recorded benchmark comparison](https://github.com/JianbinLiu-CFLab/unity-foxglove-sdk/commit/165097ba0b1981b5d5d7e35973887ba499a7d8b9)

These measurements cover MCAP reads and sample selection on Windows. They exclude decoding into Unity objects, callback dispatch and rendered frames. Query latency across the proposed 16–64 MiB and 256 MiB/1 GiB workloads remains unmeasured in this comparison.

### 10.3 Unity Editor and Standalone Player Checks

On 2026-09-14, a Unity 6000.3.14f1 Editor probe issued five in-process cursor operations, including forward steps, a backward seek and a late jump. The probe advanced its own sequence, recorded one snapshot digest per operation and disposed the replay session. A separate Windows IL2CPP player loaded the same fixture, checked the end-of-recording snapshot and exited with code 0. The two checks exercised the replay engine directly. Neither run measured Foxglove-to-scene delivery or sampled an object's final pose.

## 11. Related Work and Scope

Foxglove's native file player supplies synchronized panel time. Panels such as Plot can load a range of historical data, while lookback supplies the most recent message on a topic when seeking. The extension reads `currentTime` and `didSeek` from the resulting render state. [Foxglove playback](https://docs.foxglove.dev/docs/visualization/playback), [Foxglove render-state API](https://docs.foxglove.dev/docs/extensions/extension-api/type-aliases/RenderState)

MCAP specifies the recording and its optional indexes. Rerun also distinguishes a latest-at query, which retrieves state at a point in time, from a range query. ROS 2's rosbag2 and external MCAP players replay recorded messages. Unity2Foxglove connects a file player's interactive time to a Unity scene and resolves competing recorded sources for each mapped transform. [MCAP specification](https://mcap.dev/spec), [Rerun chunk store](https://docs.rs/rerun/latest/rerun/external/re_chunk_store/index.html), [rosbag2](https://github.com/ros2/rosbag2)

Applying recorded telemetry writes selected object properties. Physics, random seeds, external services and user scripts retain their own state, so deterministic sample selection alone cannot establish a deterministic simulation.

## 12. Future Work

1. Measure large-MCAP scrub latency by file size, channel count, storage medium, and snapshot density.
2. Add public visual evidence for final pose-arbitration conflicts, initial deferral, and source handoff.
3. Profile decoder/property-cache allocations on dense mixed JSON/Protobuf recordings.
4. Measure cursor-to-scene latency and dropped/coalesced cursor counts under heavy Unity frames.
5. Evaluate future Foxglove panel APIs without introducing two simultaneous time owners.

### 12.1 Verifying Scene Readiness After a Seek

For a paused seek, do all named objects have the local poses recorded at the target time when a candidate rule declares Unity ready? How often does each rule give a false confirmation, and how much time and processing does it cost?

Use one cursor writer and a fresh client sequence per POST. Start each trial with deliberately displaced objects and repeat the same seeks under light and heavy Unity workloads. Include a case where a script moves one child after dispatch. For each required child, a hand-authored table gives its binding and parent, the recording's SHA-256, the source channel and log time, and the expected Unity-local position and rotation for the latest sample at or before the clamped target. This reference is independent of the adapter's decoded values.

Time all four methods from POST submission on the driver's monotonic clock and use the same deadline. The dispatch receipt gives each accepted request a server-issued ID within the active replay session and endpoint lifetime. Capture that scope before sending. To claim a seek, match its fresh client sequence and clamped target time to a newly accepted ID in the same scope. A timestamp alone cannot distinguish two seeks to the same time.

| Method | When the driver records a ready declaration |
| --- | --- |
| M0 · Fixed delay | 500 ms after sending the POST. This is an experimental baseline. The 500 ms threshold in Section 6 measures forward distance on the recording timeline. |
| M1 · Admission | When the driver receives HTTP 202 for its POST. |
| M2 · Dispatch feedback | When a GET first shows the claimed ID as both the latest accepted and the last dispatched within that scope. Record the polling interval. |
| M3 · State-verified feedback (proposed) | Require M2 and a nonempty seek snapshot. Let `F` be the Unity frame in which the test consumes the matching GET. In `F+1` and `F+2`, read every required local pose after the fixture's `LateUpdate` writers. Declare ready only if all poses pass in both frames and a closing GET still identifies that seek as current. |

Use a separate observer to score all four methods. At the first fixture-controlled `LateUpdate` checkpoint after each declaration and again in the following frame, record the named children's local transforms after all fixture writers. Log the frame numbers and the delay to the first sample. Match those observations to the claimed request without moving the original declaration time, including for the fixed-delay and HTTP methods. Score the raw poses offline against the reference table. A changed scope, superseding request, missing binding or missed frame prevents a pose verdict for that seek.

- **False ready rate.** A scored declaration is false if any required pose exceeds either tolerance at either checkpoint. Report false declarations divided by all independently scored declarations, with both counts and `N/A` for an empty denominator. Against all sent seeks, also report the fraction declaring ready, timeouts, superseded seeks and unscorable declarations (missing identity, reference or frame).
- **Latency.** Report sample counts and p50, p95 and p99 for POST to declaration and, where both frames match, POST to the second independent sample. The two observations bound the claim to those frames. The server reports `dispatchLatencyMs` from admission through returned scene callback dispatch, or through completion of an eligible empty query, on its monotonic clock.
- **Pose accuracy and coverage.** Report position error in millimetres, the angular difference in degrees treating quaternions `q` and `−q` as the same rotation, and observed versus required object counts. The proposed Unity PlayMode fixture sets inclusive limits of 1 mm and 0.1° for every child at both checkpoints. The fixture controls the script order and excludes physics-driven bodies on the measured hierarchy. These checkpoints establish local pose agreement in the sampled frames only.
- **Overhead.** Compare Unity main-thread CPU time, GC allocation per frame and frame time or FPS under the same workload and observer instrumentation.

The opt-in readiness driver uses the seek fixture `seek.mcap.bytes` with SHA-256 `b3fbf6fd4b510e89b22a17ae6d005c450ac3afba73b8c11f806361adfc99e173` and its hand-authored `seek.expected.json` table. It repeats the sparse, exact-time and clamped seeks under four workloads. The light workload has only the fixture instrumentation. The heavy workload adds 12 ms of work in the fixture's main-thread writer each frame. The script-follow workload moves one child by 20 mm in the second verification frame after dispatch feedback. The held-POST control delays transmission for 1,250 ms in the client so the 500 ms declaration occurs while the request is pending.

Each trial sends one authenticated POST and evaluates all four declaration rules against that request. The GET polling target is 20 ms, and the raw exchanges record actual intervals and timestamps. The independent observer records every ordered checkpoint from before the POST through its scoring window. The offline scorer selects each method's first two consecutive samples after its declaration and applies the pose tolerances. It reports latency distributions and coverage with their sample counts, plus timeouts, superseded requests, and unscorable declarations. Main-thread and GC profiler counters, when available, describe the prior completed frame within each method's window with common observer instrumentation.

Run the modes separately from the repository root.

```powershell
python -B Scripts/smoke/replay/replay_pose_readiness.py --mode editor
python -B Scripts/smoke/replay/replay_pose_readiness.py --mode playmode
python -B Scripts/smoke/replay/replay_pose_readiness.py --mode il2cpp
```

The first command opens the Unity Editor and runs the experiment in its Play Mode. The second runs the same experiment in batch PlayMode. The third builds and runs a Windows x64 IL2CPP test player using Unity Test Framework and the headless Dedicated Server target. The driver accepts an explicit `--unity` executable and a `--repeats` count. Use `--prepare-only` to stage the inputs and write the exact command with status `NOT_RUN`. [Unity Dedicated Server build](https://docs.unity3d.com/6000.0/Documentation/Manual/dedicated-server-build.html)

Each run writes `command.json`, NUnit results, runtime metadata, raw POST and GET exchanges, ordered frame readings, and `summary.json` under `build/plan222/readiness/`. Re-score an existing run with `python -B Scripts/smoke/replay/replay_pose_readiness.py --summarize <run-directory>`. The replay IL2CPP snapshot smoke exercises the replay engine and serves as a Player preflight.

**Batch PlayMode, 2026-12-10.** The focused case passed in Unity 6000.3.14f1 on Windows with the Null graphics device. The run made 12 seeks, three per workload. Each workload reported the following false-ready counts over independently scored declarations.

| Workload | M0 | M1 | M2 | M3 |
| --- | ---: | ---: | ---: | ---: |
| Light | 0/3 | 0/3 | 0/3 | 0/3 |
| Heavy | 0/3 | 2/3 | 0/3 | 0/3 |
| Script follow | 2/3 | 0/3 | 0/3 | N/A (0 scored) |
| Held POST | 3/3 | 0/3 | 0/3 | 0/3 |

M3 withheld all three declarations in the script-follow workload. All 45 declarations had a complete pose verdict, with 180 of 180 required pose readings and no timeouts, superseded requests or unscorable declarations. The median M3 declaration was 50.97 ms under light load and 319.73 ms under heavy load. Full distributions and raw evidence are in `build/plan222/readiness/playmode-f2af35513a7f/`, including the candidate worktree recorded in `command.json`. The three seeks per workload describe this run.

**Interactive Unity Editor, 2026-12-10.** Unity 6000.3.14f1 on Windows used Direct3D11 and completed the same 12 seeks. M0 recorded six false-ready results out of 12, with three in script follow and three in held POST. M1 recorded one out of 12 under heavy load. M2 recorded zero out of 12. M3 recorded zero out of nine and withheld all three script-follow declarations. The run captured all 180 required pose readings. Raw exchanges, latency distributions, and the exact Git revision are in `build/plan222/readiness/editor-ef85878cb9cf/`.

The IL2CPP measurement remains `NOT_RUN`. The initial Windows Player build ended during shader compilation before reporting a test result. Its command and build log are in `build/plan222/readiness/il2cpp-c6815b7112a1/`. Follow pacing in Foxglove Desktop remains unmeasured.

## 13. Conclusion

Foxglove can navigate a recorded curve and send the playhead time to Unity. The Windows benchmark measures the cost of finding the corresponding recorded samples on one quick fixture. The Editor and batch PlayMode experiments connect each scored declaration to two sampled Unity frames and their reference poses. Their results cover the fixture and workloads in Section 12.1. The IL2CPP Player and timing with a live Foxglove Desktop panel remain open.

## References

[1] Foxglove Technologies. "Playback." https://docs.foxglove.dev/docs/visualization/playback

[2] Foxglove Technologies. "PanelExtensionContext." https://docs.foxglove.dev/docs/extensions/extension-api/type-aliases/PanelExtensionContext

[3] Foxglove Technologies. "RenderState." https://docs.foxglove.dev/docs/extensions/extension-api/type-aliases/RenderState

[4] Foxglove Technologies. "Cloud and HTTP Remote Files." https://docs.foxglove.dev/docs/visualization/connecting/cloud-data

[5] Foxglove Technologies. "WebSocket Server: Playback control." https://docs.foxglove.dev/docs/sdk/websocket-server

[6] MCAP Contributors. "MCAP." https://mcap.dev/

[7] MCAP Contributors. "MCAP Format Specification." https://mcap.dev/spec

[8] Rerun Contributors. "re_chunk_store." https://docs.rs/rerun/latest/rerun/external/re_chunk_store/index.html

[9] ROS 2 Contributors. "rosbag2." https://github.com/ros2/rosbag2

[10] Dexory / BotsAndUs. "foxglove_mcap_player." https://github.com/botsandus/foxglove_mcap_player
