# Third-party notices

Copyright 2026 Jianbin Liu and Unity2Foxglove contributors. The adapter is distributed under the [Apache License, Version 2.0](LICENSE.md).

The host resolves [Unity2Rerun SDK 0.4.0](https://github.com/JianbinLiu-CFLab/unity-rerun-sdk/tree/24885ec0414a5c12588266a389cb53d55df0c406/Packages/dev.unity2rerun.sdk) separately. The adapter contains no copies of its runtime binaries. The tested revision and dependency versions are tracked in the repository's Rerun dependency lock. Retain the licenses and notices distributed with each installed package.

| Component | License | Use |
| --- | --- | --- |
| [Unity2Rerun SDK](https://github.com/JianbinLiu-CFLab/unity-rerun-sdk) | Apache-2.0 | RRD writer and gRPC sender |
| [Rerun](https://github.com/rerun-io/rerun) | Apache-2.0 or MIT | Recording and Viewer protocol |
| [Apache.Arrow](https://github.com/apache/arrow) | Apache-2.0 | Arrow IPC and array types |
| [Grpc.Core.Api](https://github.com/grpc/grpc) and [Grpc.Net.Client, Grpc.Net.Common](https://github.com/grpc/grpc-dotnet) | Apache-2.0 | Live transport |
| [Google.Protobuf](https://github.com/protocolbuffers/protobuf) | BSD-3-Clause | Message serialization |
| [K4os.Compression.LZ4 and K4os.Hash.xxHash](https://github.com/MiloszKrajewski/K4os.Compression.LZ4) | MIT | Compression and checksums |
| [Microsoft .NET support libraries](https://github.com/dotnet/runtime) | MIT | Async interfaces, logging, dependency injection, diagnostics and channels |
| [Cysharp YetAnotherHttpHandler](https://github.com/Cysharp/YetAnotherHttpHandler) | MIT | Optional Unity HTTP/2 support installed by the host |

Unity Editor and Player APIs are provided separately by Unity under its own terms.
