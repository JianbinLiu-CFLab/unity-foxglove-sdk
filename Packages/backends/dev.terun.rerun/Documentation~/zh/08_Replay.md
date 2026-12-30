# 在 Unity 中回放录制

`RerunManager` 可以让场景中的物体按 `.rrd` 文件里录下的位姿运动，不需要 Viewer，也不需要其他包。

## 开始回放

1. 选中 `RerunManager`，展开 **RRD Record & Replay**。
2. 用 `...` 选择文件，或点击 **Use Latest** 使用录制文件夹里最新的文件。
3. 点击 **Check File**，查看录制时长，以及哪些位姿在当前打开的场景中没有对应的物体。
4. 勾选 **Enable Replay**，进入 Play 模式。此时不录制，也不发送。

Play 模式下，Inspector 顶部的状态框里有 **Play**、**Pause**、**Stop Replay** 和时间滑块。不勾选 **Enable Replay** 时，也可以用 **Start Replay** 打开文件；正在录制时，先点击 **Stop Recording**。

脚本接口：`StartReplay()`、`PlayReplay()`、`PauseReplay()`、`StopReplay()`、`SeekReplay(秒)`、`SetReplayTarget(路径, 物体)`，以及 `ReplayFilePath`、`ReplaySpeed`、`ReplayLoop`、`ReplayTime`、`ReplayDuration`、`ReplayState`、`ReplayError`。录制期间或 `RerunManager` 已停用时，`StartReplay()` 返回 `false`。回放速度不受 `Time.timeScale` 影响。

## 哪个物体会动

每个带位姿的 Entity 按以下顺序查找物体：

1. **Replay Targets** 或 `SetReplayTarget` 指定的物体；
2. 使用该路径的位姿、方块或相机内参发布组件所对应的物体，包括 `Include Children` 下面的子物体；
3. 层级位置与路径一致的物体：`world/Robot/Arm` 对应 `Robot` 下面的 `Arm`。

启用的物体优先。找不到物体的位姿会列在 Console 中，不影响其他物体。

位姿沿 Entity 路径合成，与 Viewer 一致：在 Viewer 里位置不对的物体，回放时也在同样不对的位置。当前时刻没有位姿的物体（例如 `LogClear` 之后）保持回放前的位置。多个 Entity 对应同一个物体时（例如频率不同的 Transform 与 Box 发布组件），以记录时间最新的位姿为准。没有对应物体的方块画成线框，最多 1000 个。

## 回放期间

- 不录制也不发送：`StartRecording()` 只给出警告，发布组件和日志不起作用。
- 控制页拒绝命令。
- 整个场景的 3D 物理模拟暂停。
- 位姿在脚本和动画之后写入。如果有脚本在自己的 `LateUpdate` 里移动物体，请在回放时关闭它。

停止回放、禁用 `RerunManager` 或退出 Play 模式后，物体回到原位，物理模拟恢复。

## 限制

- 只在文件打开时查找一次物体。加载其他场景后，请调用 `SetReplayTarget` 或重新开始回放。
- 只回放位姿和方块。图像、点云、曲线和日志请用 Rerun Viewer 查看。
- 录制需要有 `source_time` 时间线，本包总会写入它。
- 其他程序写入的缩放、矩阵和坐标系名称不使用。
- 中途中断的录制（例如崩溃后）只回放到中断处，并且打开较慢，因为没有索引。
