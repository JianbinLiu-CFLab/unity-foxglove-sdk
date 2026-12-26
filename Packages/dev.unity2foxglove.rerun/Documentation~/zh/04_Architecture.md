# 架构说明

## 包结构

```
Runtime/
  Core/         IRerunBackend, RerunRuntime, RerunEntityPath, RerunTimeline,
                RerunOutputMode, RerunLiveState, RerunOutputSession,
                RerunTimelineClock, RerunRecordingPath
  Encoding/     ManagedRerunEncoder, RerunArrowIpcEncoder, RerunProtobufEncoding,
                RerunTuidGenerator, EncodedRerunMessage
  IO/Rrd/       RrdWriter, RrdRerunBackend
  Transport/    RerunViewerLauncher
  Transport/Grpc/  RerunGrpcClient, RerunGrpcEndpoint, RerunGrpcViewerProbe,
                RerunGrpcHttpHandler, Protos/
  Unity/        RerunManager, RerunCoordinateConverter,
                RerunPublisherBase, RerunTransformPublisher,
                RerunScalarPublisher, RerunTextLogPublisher
  Plugins/      Apache.Arrow.dll, Google.Protobuf.dll, Grpc.Net.Client.dll, ...
Editor/
  RerunManagerEditor, RerunPublisherBaseEditor, RerunScalarPublisherEditor
```

## 数据流

```
RerunManager (或 Publisher)
  ↓ LogText/LogScalar/LogTransform
RerunOutputSession
  ↓ ManagedRerunEncoder → EncodedRerunMessage
  ├── 文件队列 → 后台线程 → RrdRerunBackend → RrdWriter → .rrd 文件
  └── 实时队列 → RerunGrpcClient → Rerun Viewer (gRPC)
```

## 关键设计决策

- **纯 C# 编码** — 无原生插件或外部桥接进程
- **`.rrd` 优先** — 文件输出是最主要、最可靠的路径
- **共享 `EncodedRerunMessage`** — 文件和实时后端消费同一种消息类型
- **两路输出互不影响** — 各有自己的队列和线程，一路失败不会停止另一路
- **主线程不等待** — 打开文件、启动 Viewer 和建立连接都在后台进行
- **Publisher 组件** — 在 Manager API 之上提供的 Inspector 驱动、无需代码的录制方式
