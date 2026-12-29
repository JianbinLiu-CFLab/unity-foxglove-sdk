# Output Modes & Live Troubleshooting

## Output Modes

| Mode | `.rrd` file | Live Viewer | Behavior |
|------|------------|-------------|----------|
| FileOnly | Yes | No | Default. Saves to disk only. |
| LiveOnly | No | Required | Live stream only. Keeps trying until a Viewer answers. |
| FileAndLive | Yes | Optional | Both file and live. Live failure does not affect file output. |

## Live Transport Setup

1. Install `YetAnotherHttpHandler` (see Prerequisites).
2. Set `Output Mode` to `File And Live`.
3. Enable `Auto Launch Viewer` or start `rerun` manually.
4. Enter Play Mode. `Live` in the Status Summary of the `RerunManager` Inspector changes to `Connected`. If it does not, the reason is shown there.

Starting never waits for the file or the Viewer: both are opened in the background, and rows logged in the meantime are queued. Stopping waits until the file is complete, at most 3 seconds. With OpenGL and Metal it also waits until the graphics card has returned the last camera images, and that part has no limit. The file is still complete within the 3 seconds; images that come later are missing, and the Console says so.

Small rows usually wait about 0.2 seconds, so that the file stores several rows of one entity together. This makes recordings of poses, scalars and logs much smaller. Live output does not wait. If Unity crashes, everything that was not on the disk yet is missing from the file. That can be more than these 0.2 seconds, for example when the disk is slow.

## The Local Viewer

With `Auto Launch Viewer` on, the first start opens one Rerun Viewer on a free port of this computer. It stays open after recording stops, and the next start uses it again. Close its window when you no longer need it; the next start then opens a new one on the same port. Unity finds this Viewer only until Unity itself is closed: after a restart, the first start opens another one, and the old window stays open until you close it.

**Open Rerun Viewer** in the `RerunManager` Inspector opens the same Viewer without recording, for example before entering Play Mode.

- `Allow Attach To Existing Viewer`: first look for a Viewer that you started yourself at `Live Endpoint`. Without one, a Viewer is opened on the port of that endpoint. Turn it on if `Viewer Executable Path` is a script that ends while the Viewer keeps running: otherwise every start opens another Viewer.
- `Auto Launch Viewer` off, or an endpoint on another computer: no program is started. The connection is tried again every `Reconnect Delay Ms` until the Viewer answers.
- `Reconnect` off: the first failed or lost connection ends live output for this recording.

## Diagnostics

During Play Mode, the **Diagnostics** section of the `RerunManager` Inspector shows both outputs:

- RRD File: `Queued Messages`, `Queued Bytes`, `Written`, `Dropped`, `Last Error`
- Live Connection: `Live State`, `Queued Messages`, `Queued Bytes`, `Sent`, `Dropped`, `Reconnects`, `Write Timeouts`, `Last Error`

The same data is available from `RerunManager.GetRecordingDiagnostics()` and `RerunManager.GetTransportStatsSnapshot()` (`WriteTimeoutCount` is tracked separately from pre-admission `DroppedCount` because timed-out writes have uncertain server delivery). These counters are diagnostic only; they do not change the file-first behavior of `FileAndLive`.

## Live Transport Security & Backpressure

- **Viewer readiness**: Readiness checks verify the HTTP/2 connection preface and `SETTINGS` frame (and the optional TLS certificate SHA-256 pin). The `rerun` command has no application authentication, so the check confirms the protocol, not which program answers. The Viewer that this package opens listens on the loopback address only. Use `Allow Attach To Existing Viewer` only for a Viewer you trust.
- **Remote TLS & runtime credentials**: Non-loopback endpoints require `rerun+https://` by default (plaintext `rerun+http://` to remote hosts is rejected unless `Allow Insecure Remote Endpoint` is explicitly enabled). Optional Bearer credentials are runtime-only via `RerunManager.SetLiveAuthToken(...)` or the `UNITY2RERUN_LIVE_AUTH_TOKEN` environment variable (never serialized into `.unity` scenes or prefabs), alongside optional `Live Expected Server Cert Sha256` pinning.
- **Independent outputs and limited memory**: In `FileAndLive` mode a live problem never stops the `.rrd` file, and a file problem never stops live output. The live queue is limited by message count (`Max Live Queue Messages`) and by size (`Max Live Queue Bytes`, `Max Live Single Message Bytes`); a stalled write is cancelled after `Live Write Timeout Ms` and counted in `WriteTimeoutCount`. The file queue holds 8,192 messages and 128 MiB. Rows that do not fit are dropped and counted, and the Console reports it once.

## RRD Verification

`.rrd` files written by the SDK include RRD footer/manifests by default. For release checks or bug reports, run:

```powershell
rerun rrd verify path/to/file.rrd
rerun rrd stats path/to/file.rrd
```

`verify` should exit successfully. `stats` should list the expected entity paths and components.

## Common Errors

### Bad gRPC response. Response protocol downgraded to HTTP/1.1.

**Cause:** Unity's built-in HTTP stack does not support HTTP/2.

**Fix:** Install `YetAnotherHttpHandler` in `Packages/manifest.json`.

### Cancelled / No grpc-status found (on shutdown)

**Cause:** gRPC stream closed during Unity shutdown or stop. Expected behavior.

**Action:** No action needed. This is not an error.

### rerun rrd verify fails

**Cause:** The file may be incomplete or still being written.

**Action:** Stop recording cleanly, then rerun `rerun rrd verify <file>`. Rerun Viewer opens incomplete files too.

## Player (IL2CPP) Troubleshooting

### DLL load error at Player startup

**Cause:** Missing assembly references in `link.xml` or incompatible plugin platform settings.

**Fix:** Check that all DLLs in `Runtime/Plugins` are there and that their `.meta` files are unchanged. See [IL2CPP build guide](05_IL2CPP_Build_Guide.md).

### Protobuf / Arrow missing method in Player

**Cause:** IL2CPP stripping removed reflection-dependent types.

**Fix:** The package keeps these types with `Runtime/link.xml`. Check that the file is there. If types of your own project are missing, add them to a `link.xml` in your `Assets` folder.

### Live HTTP/2 handler not found in Player

**Cause:** `YetAnotherHttpHandler` is a project-level Git dependency, not bundled in the SDK.

**Fix:** Install `YetAnotherHttpHandler` in the consuming project's `Packages/manifest.json`, then build the Player again. See Prerequisites.
