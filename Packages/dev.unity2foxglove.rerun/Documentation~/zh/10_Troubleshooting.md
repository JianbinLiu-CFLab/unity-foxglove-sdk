# 排错

先看 `RerunManager` 的 Inspector 最上方。录制、实时连接和回放的问题都写在那里，并说明怎样处理。

## 编译停止，提示不能同时安装两个包

Console 显示：

```text
Unity2Foxglove SDK (dev.unity2foxglove.sdk) and Unity2Rerun SDK (dev.unity2foxglove.rerun) cannot be installed in the same project. Remove one of them in Window > Package Manager.
```

保留需要的包，移除另一个。如果 Unity 询问是否进入 Safe Mode，先退出 Safe Mode，或者直接从 `Packages/manifest.json` 删除那一行。保留 Rerun 包时，也要移除 `dev.unity2foxglove.ros2bridge` 和 `dev.unity2foxglove.ros2forunity`，它们依赖 Foxglove SDK。

## 没有 `.rrd` 文件，或文件是空的

1. `RerunManager` 已启用，并且状态是 `Recording`。
2. **Output Mode** 是 `File Only` 或 `File And Live`。
3. **Recording Directory** 可以写入。不能写入时，Console 会说明原因。
4. 场景里至少有一个发布组件，或者有脚本写入数据。

然后试一下[示例场景](01_Installation_and_Quick_Start.md)。它能录制的话，把它的 `Rerun` 物体和你的比较。

## 录制提前结束

- Unity 崩溃或被强制关闭时，还没有写到磁盘的数据会丢失，文件也没有索引。位姿、数值和日志通常先等待约 0.2 秒再写入，磁盘慢时丢失的更多。Viewer 和回放仍能打开文件。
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
