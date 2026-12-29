# 前置条件

## Unity

- Unity 6000.0 LTSC 或更高版本（开发环境为 6000.3.14f1 LTSC；兼容 6000.0.74f1 LTSC）
- Windows，包括 Editor 和 Player

| 平台 | 状态 |
| --- | --- |
| Windows Editor | 每次改动都测试 |
| Windows IL2CPP Player | 运行时有改动时测试 |
| Linux、macOS | 没有在 Unity 中测试。不依赖 Unity 的部分（编码、文件、连接）在 Linux 上测试 |
| WebGL | 不支持，因为没有线程，也不能访问文件 |

## Rerun Viewer

- [Rerun 0.31.4+](https://rerun.io)
- 通过 `pip install rerun-sdk` 安装，或从 [GitHub Releases](https://github.com/rerun-io/rerun/releases) 下载
- 确保 `rerun`（或 `rerun.exe`）在 PATH 中

## 实时传输 (gRPC)

实时传输需要 Unity 中的 HTTP/2 gRPC 支持。安装 **Cysharp YetAnotherHttpHandler** 及其 native dependency package。

在 `Packages/manifest.json` 中添加：

```json
{
  "scopedRegistries": [
    {
      "name": "Unity NuGet",
      "url": "https://unitynuget-registry.openupm.com",
      "scopes": ["org.nuget"]
    }
  ],
  "dependencies": {
    "com.cysharp.yetanotherhttphandler.dependencies": "https://github.com/Cysharp/YetAnotherHttpHandler.git?path=src/YetAnotherHttpHandler.Dependencies#1.11.5",
    "com.cysharp.yetanotherhttphandler": "https://github.com/Cysharp/YetAnotherHttpHandler.git?path=src/YetAnotherHttpHandler#1.11.5"
  }
}
```

之后 Unity 会提示新增了 scoped registry，关闭即可。

## 已知限制

- `LiveOnly` 模式需要 Viewer 正在运行；建议使用自动启动
- Rerun 包和 Foxglove SDK 不能装在同一个工程里，见[选哪个包](09_Choosing_a_Package.md)
