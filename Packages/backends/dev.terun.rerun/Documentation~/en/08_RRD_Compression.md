# RRD Compression

Unity2Rerun can optionally compress `.rrd` file Arrow payloads with Rerun-compatible raw LZ4 block compression.

Unity2Rerun `.rrd` recording supports `None` and `Lz4` only. Unity2Foxglove's `Zstd` support is MCAP chunk compression and is not a Unity2Rerun RRD ArrowMsg mode.

## Scope

The compression setting affects file recording only. Live gRPC output remains uncompressed so existing Viewer streaming behavior and diagnostics stay unchanged.

`SetStoreInfo` messages are not compressed. Only Arrow message payloads written into the `.rrd` stream use the selected recording compression.

## Inspector

On `RerunManager`, open the **RRD Record & Replay** section and set **Recording Compression**:

| Value | Behavior |
| --- | --- |
| None | Writes raw Arrow IPC payloads. This is the default. |
| Lz4 | Writes raw LZ4 block-compressed Arrow IPC payloads in `.rrd` files. |

If you change the value while recording is already active, the new value applies to the next recording session.

## Script

```csharp
var manager = GetComponent<RerunManager>();
manager.RecordingCompression = RerunRecordingCompression.Lz4;
manager.StartRecording();
```

## Validation

From a repository checkout, run the test that writes the same data with `None` and `Lz4` and compares both files:

```powershell
dotnet test Packages/dev.unity2foxglove.rerun/Tests/Runtime/Unity.RerunSDK.Core.Tests/Unity.RerunSDK.Core.Tests.csproj --filter "FullyQualifiedName~CompressionComparisonTests"
```

It checks the compression field of every ArrowMsg: all of them are uncompressed in the `None` file and LZ4-compressed in the `Lz4` file.

To check a recording of your own, run `rerun rrd verify <file>`.
