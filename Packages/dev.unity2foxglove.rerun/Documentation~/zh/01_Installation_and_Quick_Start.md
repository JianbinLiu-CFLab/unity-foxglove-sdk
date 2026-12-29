# 安装与快速上手

本页从一个空的 Unity 工程开始，录下一段数据，在 Rerun Viewer 里查看，再在 Unity 里回放。不需要写代码。

需要 Windows 上的 Unity 6000.0 或更高版本，以及 Rerun Viewer：`pip install rerun-sdk`。见[前置条件](00_Prerequisites.md)。

## 安装

1. 打开 `Window > Package Manager`。Unity 6000.3 中是 `Window > Package Management > Package Manager`。
2. 点击 `+` > `Install package from git URL...`，输入：

   ```text
   https://github.com/Brotarbeiter/csharp-terun-sdk.git?path=/Packages/dev.unity2foxglove.rerun
   ```

   要固定在某个已发布的版本，在末尾加上它的 tag，例如 `#rerun-v0.5.0`。[发布页](https://github.com/Brotarbeiter/csharp-terun-sdk/releases)列出已有的 tag，本包的 tag 以 `rerun-v` 开头。

   如果本机有仓库的副本，也可以用 `Install package from disk...` 选择 `Packages/dev.unity2foxglove.rerun/package.json`。

Unity 会同时安装 `com.unity.collections`。

本包不能和 Foxglove SDK（`dev.unity2foxglove.sdk`）装在同一个工程里，见[选哪个包](09_Choosing_a_Package.md)。

## 录制并回放示例场景

### 1. 打开场景

在 Package Manager 中选中 **Unity2Rerun SDK**，在 **Samples** 页导入 **Complete Scene**，然后打开 `Assets/Samples` 里导入的 `CompleteScene.unity`。

### 2. 录制

按 Play。一个小机器人会绕着箱子行驶。大约十秒后停止。

### 3. 找到文件

选中物体 `Rerun`，点击 Inspector 顶部的 **Open Folder**。录制期间，这里也会显示文件名。录制默认保存在 Unity 工程的 `Recordings` 文件夹，文件名里有开始时间。

### 4. 在 Viewer 里查看

把文件拖进 Rerun Viewer，或运行 `rerun <文件>`。可以看到机器人、箱子、相机图像、测距数据、帧率和一条日志。

### 5. 在 Unity 里回放

1. 选中 `Rerun`，在 Inspector 中展开 **RRD Record & Replay**。
2. 点击 **Use Latest**，再点击 **Check File**。它会显示录制时长，并且没有缺少的物体。
3. 勾选 **Enable Replay**，按 Play。机器人按录下的路线行驶。可以拖动 Inspector 顶部的时间滑块。

取消 **Enable Replay** 后恢复录制。更多内容见[在 Unity 中回放录制](08_Replay.md)。

### 6. 实时查看

1. 按[前置条件](00_Prerequisites.md)安装实时传输。
2. 选中 `Rerun`，在 **Output & Security** 中把 **Output Mode** 设为 `File And Live`。
3. 按 Play，Viewer 会自动打开并实时显示场景。

出现问题时，`Rerun` 的 Inspector 顶部会写明原因。另见[排错](10_Troubleshooting.md)。

## 用到自己的场景里

1. 新建空物体，命名为 `Rerun`，添加 **Rerun Manager**。默认设置会录制到文件。
2. 给需要显示的物体添加发布组件：

   | 想看到 | 添加 |
   | --- | --- |
   | 物体的位置 | **Rerun Transform Publisher**。机器人请加在最上层物体上，并勾选 **Include Children** |
   | 用方块表示的外形 | **Rerun Box Publisher** |
   | 相机画面 | 在相机上同时添加 **Rerun Camera Image Publisher** 和 **Rerun Pinhole Camera Publisher** |
   | 传感器的点或距离 | **Rerun Point Cloud Publisher** 或 **Rerun Laser Scan Publisher**，并由脚本提供数据 |
   | 随时间变化的数值 | **Rerun Scalar Publisher** |
   | 帧率和内存 | 在 `Rerun` 上添加 **Rerun System Info Publisher** |

3. 按 Play。

发布组件会自己找到场景里的 `RerunManager`。各项设置见[发布组件](02_Publisher_Components.md)。

## 用脚本

```csharp
using Unity.RerunSDK.Unity;
using UnityEngine;

public class MinimalRecorder : MonoBehaviour
{
    [SerializeField] private RerunManager _rerun;

    private void Update()
    {
        if (!_rerun.IsRecording) return;
        _rerun.LogTransform("world/cube", transform);
        _rerun.LogScalar("metrics/speed", 1.5);
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (_rerun.IsRecording) _rerun.LogText("logs/collisions", $"碰到 {collision.collider.name}");
    }
}
```

把脚本加到物体上，再把 `Rerun` 拖到脚本的 **Rerun** 栏。`RerunManager` 会自己开始和停止录制。如果想由脚本调用 `StartRecording()` 和 `StopRecording()`，请取消 **Record On Start**。经常变化的字段可以用 [`[Terun]`](06_Terun_Attribute.md) 自动生成这些代码。
