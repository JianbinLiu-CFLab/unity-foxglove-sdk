# Architecture

## Package Structure

```
Runtime/
  Core/         IRerunBackend, RerunRuntime, RerunEntityPath, RerunTimeline,
                RerunOutputMode, RerunLiveState, RerunOutputSession,
                RerunTimelineClock, RerunRecordingPath
  Encoding/     ManagedRerunEncoder, RerunArrowIpcEncoder, RerunProtobufEncoding,
                RerunTuidGenerator, EncodedRerunMessage
  IO/Rrd/       RrdWriter, RrdRerunBackend
    Reading/    RrdStreamingReader, RrdIndexedReader
    Query/      RrdDataLoader: contents, latest values, time ranges
    Replay/     RrdReplayPlayer: clock and values of a replay
  Transport/    RerunViewerLauncher
  Transport/Grpc/  RerunGrpcClient, RerunGrpcEndpoint, RerunGrpcViewerProbe,
                RerunGrpcHttpHandler, Protos/
  Components/   RerunManager, RerunCoordinateConverter,
                RerunPublisherBase, RerunTransformPublisher,
                RerunScalarPublisher, RerunTextLogPublisher
    Replay/     RerunReplayTargets, RerunReplayScene, RerunReplayBoxes
  Utilities/    Utility helpers shared by runtime components
  Plugins/      Apache.Arrow.dll, Google.Protobuf.dll, Grpc.Net.Client.dll, ...
Editor/
  RerunManagerEditor, RerunPublisherBaseEditor, RerunScalarPublisherEditor
```

## Data Flow

```
RerunManager (or Publisher)
  -> LogText/LogScalar/LogTransform
RerunOutputSession
  -> ManagedRerunEncoder -> EncodedRerunMessage
  +-- file queue -> background thread -> RrdRerunBackend -> RrdWriter -> .rrd file
  +-- live queue -> RerunGrpcClient -> Rerun Viewer (gRPC)

.rrd file
  -> RrdDataLoader, in the background
RrdReplayPlayer
  -> RerunManager.LateUpdate -> RerunReplayScene -> objects of the scene
```

## Key Design Decisions

- **Pure C# encoding** - no native plugins or external bridge processes
- **`.rrd` first** - file output is the primary and most reliable path
- **Shared `EncodedRerunMessage`** - both file and live backends consume the same message type
- **Independent outputs** - each output has its own queue and thread; a failure of one never stops the other
- **No waiting on the main thread** - files, Viewers and connections are opened in the background
- **Replay without a session** - a `RerunManager` records or replays, never both, so replayed motion is not recorded again
- **Publisher components** - Inspector-driven, no-code recording on top of Manager API

## Rerun Type Coverage

Unity2Rerun intentionally implements a curated Rerun-native runtime subset instead of mirroring every official Rerun schema at once. The current encoder surface covers text logs, scalars, transforms, coordinate conventions, encoded camera images, pinhole camera metadata, 3D boxes, 3D line strips, and 3D points.
