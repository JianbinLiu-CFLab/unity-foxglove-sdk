# Unity2Foxglove Rerun Adapter (`dev.unity2foxglove.rerun`)

Optional FileOnly Rerun telemetry output Provider (`unity2foxglove.rerun`) for `dev.unity2foxglove.sdk`.

## Host Project Installation (Route A)

Unity Package Manager only permits Git URL dependencies in the host project's `Packages/manifest.json` (never inside a package's own `package.json`). Add both `dev.unity2rerun.sdk` (pinned to the locked Route A commit with `?path=/Packages/dev.unity2rerun.sdk`) and `dev.unity2foxglove.rerun` in your Unity project's `Packages/manifest.json`:

```json
{
  "dependencies": {
    "dev.unity2foxglove.sdk": "1.9.7",
    "dev.unity2rerun.sdk": "https://github.com/JianbinLiu-CFLab/unity-rerun-sdk.git?path=/Packages/dev.unity2rerun.sdk#15b45af02d4a437dd620584dfa583db2fc5c0d17",
    "dev.unity2foxglove.rerun": "file:../../Packages/dev.unity2foxglove.rerun"
  }
}
```

When `dev.unity2foxglove.sdk` and `dev.unity2rerun.sdk` are installed in the same Unity project, add the following scripting define symbol in **Project Settings -> Player -> Scripting Define Symbols** for your target platform:

```text
UNITY2RERUN_USE_EXTERNAL_SHARED_DEPS
```

This disables the duplicate copies of `Google.Protobuf` (`3.29.3`), `K4os.Compression.LZ4` (`1.3.8`), and `K4os.Hash.xxHash` (`1.0.8`) bundled inside `dev.unity2rerun.sdk` so `dev.unity2foxglove.sdk` remains the sole active owner across Editor, Win64, and Linux64 targets.

## Scope and Lifecycle Contract (Phase 226B / P1)

- **Direction**: Publish-only (`FoxRunTransportCapabilities.Publish`). `Subscribe()` is explicitly rejected.
- **Payload**: Ordinary numeric scalar values mapped to Rerun `Scalars` chunks with immutable `source_time` (nanoseconds) and `log_tick` timelines.
- **Recording paths**: Every captured session generation writes to a unique non-overwriting file name (`<stem>.<yyyyMMdd-HHmmssfff>-g<generation>-<guid>.rrd`) so `Stop -> Start` restarts and separate Unity processes preserve prior `.rrd` recordings.
- **Bounded-queue backpressure**: Under slow or stalled disk I/O, bounded memory, non-blocking Unity capture, and zero data loss cannot hold simultaneously. `RerunOutputSession` enforces message-count and byte-size caps, drops excess writes without blocking the capture thread, and exposes loss and fault counters via diagnostics.
- **Shutdown cleanup**: Pinned to `unity-rerun-sdk@15b45af02d4a437dd620584dfa583db2fc5c0d17` (PR #24), which guarantees worker-owned deferred cleanup of `_runtime`, `_backend`, and `_fileStream` plus idempotent `Dispose()` even after a shutdown timeout.
