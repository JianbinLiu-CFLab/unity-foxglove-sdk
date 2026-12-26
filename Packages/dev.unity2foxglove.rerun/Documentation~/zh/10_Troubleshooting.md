# 排错

先看 `RerunManager` 的 Inspector 最上方。录制、实时连接和回放的问题都写在那里，并说明怎样处理。

## 编译停止，提示不能同时安装两个包

Console 显示：

```text
Unity2Foxglove SDK (dev.unity2foxglove.sdk) and Unity2Rerun SDK (dev.unity2foxglove.rerun) cannot be installed in the same project. Remove one of them in Window > Package Manager.
```

保留需要的包，移除另一个。如果 Unity 询问是否进入 Safe Mode，先退出 Safe Mode，或者直接从 `Packages/manifest.json` 删除那一行。保留 Rerun 包时，也要移除 `dev.unity2foxglove.ros2bridge` 和 `dev.unity2foxglove.ros2forunity`，它们依赖 Foxglove SDK。

<a id="moving"></a>

## 从旧包 dev.unity2rerun.sdk 迁移

本包取代 `dev.unity2rerun.sdk` 0.4.0。脚本引用、程序集名和命名空间不变，场景和 Prefab 都能继续使用。你的脚本也一样，只有第 4 步的特性要改。

1. 不保存、直接关闭打开的场景，或者先提交工程。
2. 在 Package Manager 中移除 `dev.unity2rerun.sdk`。工程里有 Foxglove SDK 时也一起移除。完成下一步之前，Console 会有报错。
3. 按[安装](01_Installation_and_Quick_Start.md)安装 `dev.unity2foxglove.rerun`。
4. 如果脚本用了 `[RerunLog]`、`[RerunScalar]` 或 `[RerunTransform]`，[换成 `[Terun]`](06_Terun_Attribute.md#从-rerunlog-换到-terun)。
5. 删除 `Assets/Samples` 里旧的示例，需要时重新导入。
6. 打开带 `RerunManager` 的场景，检查它的 Inspector。

之后的不同：

- 文件名总会加上开始时间。原来 `Output Path` 里的固定文件名变成前缀。
- 针孔相机的路径就是相机物体的路径。要保留旧路径，把 `Entity Path` 设为 `world/camera`。
- 名字带空格、标点或中文的物体，路径可以正常阅读。`Demo Points` 以前是 `Demo32Points`。
- 禁用 `RerunManager` 会停止录制。

完整列表见[更新日志](../../CHANGELOG.md)。

## 没有 `.rrd` 文件，或文件是空的

1. `RerunManager` 已启用，并且状态是 `Recording`。
2. **Output Mode** 是 `File Only` 或 `File And Live`。
3. **Recording Directory** 可以写入。不能写入时，Console 会说明原因。
4. 场景里至少有一个发布组件，或者有脚本写入数据。

然后试一下[示例场景](01_Installation_and_Quick_Start.md)。它能录制的话，把它的 `Rerun` 物体和你的比较。

## 录制提前结束

- Unity 崩溃或被强制关闭时，末尾最多缺少 0.2 秒的位姿、数值和日志，文件也没有索引。Viewer 和回放仍能打开它。
- **Diagnostics** 里的 **Dropped** 不为零，说明写入的数据超过了磁盘速度。请降低发布频率或图像尺寸。

## 图像、点云或层级位姿比设置的频率低

发布组件的 Inspector 中，**Actual Rate** 是实际频率，**Skipped** 是跳过的数量。每个组件最多同时编码三份数据，来不及时跳过下一份，这样 Unity 不会卡顿。可以减小图像、用 JPEG 代替 PNG、给点云设置 **Voxel Size Meters** 或 **Max Points**，或降低频率。

## 连不上 Viewer

1. **Output Mode** 是 `Live Only` 或 `File And Live`。
2. 已安装 `YetAnotherHttpHandler`，见[前置条件](00_Prerequisites.md)。
3. 已启用 **Auto Launch Viewer**，或者 Viewer 已在 **Live Endpoint** 上运行。
4. 该端口没有被其他程序占用。

更多情况见[输出模式与实时传输故障排除](03_Output_Modes_and_Live_Troubleshooting.md)。

## 回放没有开始，或物体不动

1. Console 提示正在录制：按 Play 之前勾选 **Enable Replay**，或先点击 **Stop Recording**。
2. Inspector 顶部显示错误：点击 **Check File**，它会指出文件是否损坏、不完整或不适用。
3. **Check File** 列出没有对应物体的位姿：打开录制时的场景，或在 **Replay Targets** 中指定物体。
4. 物体马上又回到原处：另一个脚本在 `LateUpdate` 里移动它。回放时请关闭那个脚本。
5. 位置不对：在 Rerun Viewer 里看同一时刻。如果那里也不对，说明录制时的发布组件配合有误，见[发布组件](02_Publisher_Components.md)。

## 其他问题

英文手册的 [Troubleshooting](../en/11_Troubleshooting.md) 和 [Inspector Reference](../en/10_Inspector_Reference.md) 更详细。
