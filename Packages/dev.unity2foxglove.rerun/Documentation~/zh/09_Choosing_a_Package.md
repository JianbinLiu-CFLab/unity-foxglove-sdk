# 选哪个包

本仓库有两个独立的产品，每个 Unity 工程只用其中一个。

| | Rerun 包 | Foxglove SDK |
| --- | --- | --- |
| 包名 | `dev.unity2foxglove.rerun` | `dev.unity2foxglove.sdk` |
| 查看工具 | Rerun Viewer | Foxglove |
| 录制格式 | `.rrd` | `.mcap` |
| 在 Unity 里回放 | 位姿和方块 | 位姿等，见它的手册 |
| 主组件 | `RerunManager` | `FoxgloveManager` |
| 发布类的字段 | `[RerunLog]` | `[FoxRun]` |
| 从查看工具控制 Unity | 不支持，只有用于演示的本地控制页 | 支持参数、服务和发布 |
| 虚拟激光雷达和 IMU | 没有，由脚本提供数据 | 有 |
| ROS 2 | 不支持 | 配合 `dev.unity2foxglove.ros2bridge` 或 `dev.unity2foxglove.ros2forunity` |

按团队使用的查看工具选择。需要 ROS 2，或者要从查看工具修改 Unity 里的值，请选 Foxglove SDK。

## 为什么不能同时装

两个包带有同一批库的不同版本，而且两个 Manager 会各自录制和回放同一个场景。同时安装时，Unity 会停止编译，Console 会写出这两个包的名字，移除其中一个即可。

本仓库的 ROS 2 扩展包依赖 Foxglove SDK，所以也不能和 Rerun 包一起装。

两个产品都要用时，请各建一个 Unity 工程，它们可以同时运行。

## 用 Rerun 打开 Foxglove 的录制

Rerun 命令行可以转换 `.mcap` 文件，例如 Foxglove SDK 的录制：

```powershell
rerun mcap convert recording.mcap -o recording.rrd
```

转换后的文件用于 Viewer。它没有 `source_time` 时间线，所以不能在 Unity 里回放。
