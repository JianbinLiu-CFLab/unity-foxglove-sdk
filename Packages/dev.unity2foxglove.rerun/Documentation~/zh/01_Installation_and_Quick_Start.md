# 安装与快速上手

## 通过 UPM 安装

1. 打开 Unity，进入 `Window > Package Manager`
2. 点击 `+` > `Add package from disk...`
3. 选择 `Packages/dev.unity2foxglove.rerun/package.json`
4. 点击 `Open`。Unity 会同时安装 `com.unity.collections`

本包不能和 Foxglove SDK（`dev.unity2foxglove.sdk`）装在同一个工程里。两者同时存在时，Unity 会停止编译并在 Console 说明原因，移除其中一个即可。

如果工程里装过旧包 `dev.unity2rerun.sdk`，请先移除它，再安装本包。两个包含有相同的脚本，不能同时保留。场景和 Prefab 里的组件引用不受影响。

## 快速上手（无需写代码）

1. 创建空的 GameObject，命名为 `Rerun`
2. 添加 `RerunManager` 组件（保持默认设置）
3. 添加 `RerunTextLogPublisher`，设置 `_message` 为 "Hello Rerun"
4. 进入 Play Mode，等待 1 秒，然后停止
5. 在 Console 中查看 `.rrd` 输出路径
6. 用 `rerun <path>` 打开，或拖入 Rerun Viewer

## 快速上手（代码）

```csharp
using Unity.RerunSDK.Unity;
using UnityEngine;

public class MinimalRecorder : MonoBehaviour
{
    private RerunManager _mgr;

    void Start()
    {
        _mgr = GetComponent<RerunManager>();
        _mgr.StartRecording();
    }

    void Update()
    {
        if (!_mgr.IsRecording) return;
        _mgr.SetTimeSequence("frame", Time.frameCount);
        _mgr.LogText("logs/unity", $"第 {Time.frameCount} 帧");
        _mgr.LogScalar("metrics/fps", 1.0 / Time.deltaTime);
        _mgr.LogTransform("world/cube", transform);
    }

    void OnDestroy()
    {
        _mgr?.StopRecording();
    }
}
```
