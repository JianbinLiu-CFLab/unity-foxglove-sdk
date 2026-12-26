# Publisher 组件

Publisher 组件让你通过 Unity Inspector 录制 Rerun 数据——无需编写代码。

## RerunManager

核心组件。每个场景一个，通常挂在一个名为 `Rerun` 的专用 GameObject 上。

| 字段 | 说明 |
|------|------|
| Application Id | 在 Rerun Viewer 中显示的应用名称 |
| Output Mode | FileOnly / LiveOnly / FileAndLive |
| Recording Directory | 存放 `.rrd` 的文件夹。为空时使用 Unity 工程里的 `Recordings` |
| Recording Prefix | 文件名的开头。每个文件都会加上 UTC 开始时间 |
| Default Publish Rate Hz | 跟随 Manager 的发布组件，以及没写 `Hz` 的 `[Terun]` 使用的频率 |
| Record On Start | 自动在 Play 时开始录制 |
| Write View Coordinates | 在 `world` entity 上写入 `RIGHT_HAND_Y_UP` |

## RerunTransformPublisher

将 Transform 的位置和旋转发布到 `world/<entity>`。

| 字段 | 说明 |
|------|------|
| Target | 要发布的 Transform。为空时使用自身 |
| Use Local Transform | 写相对父对象的位姿，父对象也必须发布。关闭时，对象显示在它的世界位置 |
| Include Children | 同时发布目标下面所有激活的对象 |
| Entity Path | 自定义路径。为空时自动从 GameObject 生成 |
| Publish Rate Source | 跟随 Manager 的频率（在编辑器里添加的组件默认如此），或使用本组件自己的频率（运行时由脚本添加的组件默认如此） |
| Publish Rate Hz | 0 = 每帧，10 = 10 Hz。每次录制开始时也会先发布一次 |

Rerun 会沿 Entity 路径叠加位姿：`world/Base/Arm` 跟着 `world/Base` 一起移动。位姿、方块、相机、点云和激光组件都会考虑这一点，放在哪条路径下，对象和点都显示在它们的世界位置。移动对象下面的数据可以用自己的频率：它按该对象最后一次录下的位姿计算位置，下次发布之前，Viewer 会让它跟着该对象一起移动。因此在同一次录制里，自己设置的时间轴（`SetTimeSequence`、`SetTimeTimestampNs`、`SetTimeDurationNs`）不能往回走，否则 Console 会提示一次。需要从零开始时，请重新开始录制。

机器人这类层级，在最上层对象上打开 **Include Children** 即可。一个组件发布全部位姿，在同一时刻采集，在后台写入。目标下面的 Entity 用对象名命名，所以同一父对象下的对象不能重名。

`RerunManager` 的 `Log...` 方法按你传入的数值写入。Entity 上方有位姿时，传入的位置必须相对那个 Entity。

同一层级里的发布组件配合不当时，Inspector 会给出提示。Entity 没有缩放；距离按世界坐标计算，所以父对象带缩放时，子对象的位置仍然正确。

每个位姿占一行。在 Unity Editor 中每秒约能编码 2,700 个位姿，例如 90 个对象、30 Hz。更大的层级会低于设定的频率，Inspector 会显示跳过的次数。每个输出要么录下整个层级的位姿，要么一个也不录，所以队列要放得下全部位姿：文件最多 8,192 个对象，Viewer 由 `Max Live Queue Messages` 决定（默认 2,048）。排队等待写入的数据也占用这些位置。

## RerunBoxPublisher

把对象显示成一个方块，例如立方体、障碍物或机器人的外形范围。

| 字段 | 说明 |
|------|------|
| Target | 要显示成方块的对象。为空时使用自身 |
| Size | 应用对象缩放之前的边长。Unity 的 Cube 是 1, 1, 1 |
| Color | 方块颜色 |

方块以对象原点为中心。组件会同时发布对象的位姿；已有 `RerunTransformPublisher` 发布时不重复写。

## RerunSystemInfoPublisher

在 `system` 下发布帧率和内存，并在每次录制时写一次设备说明。

| Entity | 内容 |
|--------|------|
| `system/fps`、`system/frame_time_ms` | 上次发布以来的平均值 |
| `system/gc_memory_mb`、`system/mono_used_mb` | 托管内存 |
| `system/allocated_mb`、`system/reserved_mb` | Unity 使用和预留的内存 |
| `system/info` | 应用、Unity 版本、操作系统、设备型号、处理器和显卡。不记录计算机名 |

默认每 5 秒发布一次，每秒最多 5 次。部分内存数值 Unity 只在 Editor 和开发版本中统计，正式版本不写这些行。

## RerunScalarPublisher

将数值发布到 `<entity>`。

| 字段 | 说明 |
|------|------|
| Source | 内置数据源（Fps、DeltaTime、TransformPosition、Constant 等） |
| Constant Value | Source 为 Constant 时的固定值 |
| Target | position/rotation 类 source 的目标 Transform |

## RerunTextLogPublisher

将文本日志发布到 `logs/<entity>`。

| 字段 | 说明 |
|------|------|
| Message | 日志正文 |
| Level | INFO、WARN、ERROR、DEBUG、TRACE |
| Repeat | 持续发布（关闭则为一次性） |
| Append Frame Count | 在消息后追加帧号 |

## 相机、点云和激光

相机图像、内参、点云和激光扫描组件的字段见[英文说明](../en/02_Publisher_Components.md)。要点：

- 把 `RerunCameraImagePublisher` 或 `RerunPinholeCameraPublisher` 加到带相机的物体上时，`Camera` 会自动填好。留空则使用 `Camera.main`。
- `RerunPinholeCameraPublisher` 的默认路径是相机对象的路径，与 `RerunCameraImagePublisher` 相同，Viewer 会把图像画进视锥。两者请用相同的分辨率。
- `RerunPointCloudPublisher.PublishPoints(positions, colors)` 立即发布一帧点云，不受发布频率限制。
- `RerunLaserScanPublisher` 不发射射线，距离由脚本提供：`PublishRanges(ranges)` 立即发布，`SetRanges(ranges)` 按组件的频率发布。从未提供数据或调用 `ClearRanges()` 之后，显示生成的演示扫描；空的扫描会移除 Viewer 里的上一帧。
- 图像、点云和层级位姿在后台编码。来不及编码时跳过新数据，Play 模式下 Inspector 显示实际频率和跳过的次数。

## 从脚本清除和写静态数据

`RerunManager.LogClear("world/part")` 从当前时刻起在 Viewer 中移除一个 Entity，`recursive: true` 时连同它下面的全部 Entity。之前的数据仍留在录制里，往回拖时间轴还能看到。

位姿、内参、方块、折线和点的 `Log...` 方法都有 `isStatic` 参数。静态数据在所有时刻有效，写一次就够，适合地图、固定的传感器和不动的几何体。同一 Entity 的静态数据会遮住后来带时间的同类数据，所以不要混用。
