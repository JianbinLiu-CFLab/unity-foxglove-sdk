# 输出模式与实时传输故障排除

## 输出模式

| 模式 | `.rrd` 文件 | 实时 Viewer | 行为 |
|------|------------|------------|------|
| FileOnly | 是 | 否 | 默认模式，只保存到磁盘。 |
| LiveOnly | 否 | 必须 | 仅实时流。会一直重试，直到 Viewer 响应。 |
| FileAndLive | 是 | 可选 | 同时写文件和实时流。实时失败不影响文件输出。 |

## 实时传输设置

1. 安装 `YetAnotherHttpHandler`，见前置条件。
2. 将 `Output Mode` 设为 `File And Live`。
3. 启用 `Auto Launch Viewer`，或手动启动 `rerun`。
4. 进入 Play Mode，`RerunManager` Inspector 的 Status Summary 中，`Live` 变为 `Connected`。没有连上时，原因也显示在这里。

开始录制时不会等待文件或 Viewer：两者都在后台打开，期间写入的数据先进入队列。停止时会等文件写完，最多 3 秒。使用 OpenGL 或 Metal 时，还要等显卡返回最后几张相机图像，这一步没有时限。

小数据行最多等待 0.2 秒，这样文件会把同一实体的多行存在一起，位姿、标量和日志的录制文件会小很多。实时输出不等待。如果 Unity 崩溃，文件里会缺少最后这一刻的数据。

## 本机 Viewer

启用 `Auto Launch Viewer` 后，第一次开始录制会在本机空闲端口打开一个 Rerun Viewer。停止录制后它保持打开，下次开始时继续使用。不需要时直接关闭窗口，下次开始会在同一端口重新打开。重启 Unity 后，第一次开始录制会另开一个 Viewer；旧窗口保持打开，需要自己关闭。

`RerunManager` Inspector 中的 **Open Rerun Viewer** 按钮不用录制也能打开同一个 Viewer，例如在进入 Play Mode 之前。

- `Allow Attach To Existing Viewer`：先连接你自己在 `Live Endpoint` 上打开的 Viewer；没有时在该地址的端口上打开一个。如果 `Viewer Executable Path` 是脚本，而且脚本结束后 Viewer 仍在运行，请启用此项，否则每次开始录制都会另开一个 Viewer。
- 关闭 `Auto Launch Viewer`，或地址在另一台电脑上：不启动任何程序，每隔 `Reconnect Delay Ms` 重试一次，直到 Viewer 响应。
- 关闭 `Reconnect`：第一次连接失败或断开后，本次录制不再有实时输出。

## 诊断

Play Mode 中，`RerunManager` Inspector 的 **Diagnostics** 分区显示两个输出的数据：

- RRD File：`Queued Messages`、`Queued Bytes`、`Written`、`Dropped`、`Last Error`
- Live Connection：`Live State`、`Queued Messages`、`Queued Bytes`、`Sent`、`Dropped`、`Reconnects`、`Write Timeouts`、`Last Error`

同样的数据也可以通过 `RerunManager.GetRecordingDiagnostics()` 和 `RerunManager.GetTransportStatsSnapshot()` 读取。这些计数仅用于诊断，不改变 `FileAndLive` 的 file-first 行为。

## RRD 验证

当前 SDK 写出的 `.rrd` 默认包含 RRD footer / manifest。发布检查或问题报告时可以运行：

```powershell
rerun rrd verify path/to/file.rrd
rerun rrd stats path/to/file.rrd
```

`verify` 应成功退出；`stats` 应列出预期的 entity path 和 component。

## 常见错误

### Bad gRPC response. Response protocol downgraded to HTTP/1.1.

**原因：** Unity 内置 HTTP 栈不支持 HTTP/2。

**修复：** 在 `Packages/manifest.json` 中安装 `YetAnotherHttpHandler`。

### Cancelled / No grpc-status found（关闭时出现）

**原因：** gRPC 流在 Unity 关闭或停止录制时中断。这是预期行为。

**操作：** 不需要处理。这不是错误。

### rerun rrd verify 失败

**原因：** 文件可能未完整关闭、仍在写入，或由 `dev.unity2rerun.sdk` 0.2 及更早版本写出，那些版本不写 footer。

**操作：** 先停止录制，再运行 `rerun rrd verify <file>`。旧 no-footer 文件可直接在 Rerun Viewer 中打开，或用当前 SDK 重新生成。

## Player (IL2CPP) 故障排除

### Player 启动时 DLL 加载错误

**原因：** `link.xml` 缺少 assembly 引用，或 plugin 平台设置不兼容。

**修复：** 确认 `Runtime/Plugins` 下的 DLL 都在，并且 `.meta` 文件没有改动。见 [IL2CPP 构建指南](05_IL2CPP构建指南.md)。

### Player 中 Protobuf / Arrow 缺少方法

**原因：** IL2CPP stripping 移除了运行时需要的类型。

**修复：** 包内的 `Runtime/link.xml` 会保留这些类型，请确认该文件存在。如果缺少的是你自己工程里的类型，把它们写进 `Assets` 下的 `link.xml`。

### Player 中找不到 live HTTP/2 handler

**原因：** `YetAnotherHttpHandler` 是项目级 Git 依赖，不随 SDK 捆绑。

**修复：** 在消费项目的 `Packages/manifest.json` 中安装 `YetAnotherHttpHandler`。见前置条件。
