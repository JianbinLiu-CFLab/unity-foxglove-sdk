# 16. 从 FoxRun 迁移到 Terun

1.10.0 版把 FoxRun 改名为 Terun（取自 **te**lemetry **run**）。1.9 版的代码改名之前无法编译，旧名称也没有保留别名。包里带了一个小工具来完成改名，只需要做一次。

## 升级项目

1. 提交或备份你的项目，然后关闭 Unity。
2. 把 `Packages/manifest.json` 里所有 Unity2Foxglove 包改为 1.10.0 版。
3. 先预览改动。工具需要 Python 3.8 或更新版本：

   ```bash
   python foxrun_to_terun.py "你的项目路径"
   ```

   文件在 `dev.unity2foxglove.sdk` 包的 `Tools~` 文件夹里。如果用 Git URL 安装，也可以从仓库下载：`Packages/dev.unity2foxglove.sdk/Tools~/foxrun_to_terun.py`。
4. 加上 `--apply` 再运行一次。旧文件会先复制到项目下的 `TerunMigrationBackup`。
5. 查看以 `check:` 开头的行，这些是需要你自己处理或查看的内容。代码字符串里剩下的旧名，可能是你自己的标签或话题名，也可能指向包里的东西，例如 ROS 2 类型。
6. 打开 Unity，它会用新名称重新生成那些生成文件。

工具只改这些包自己声明的名称。你的类、命名空间、数据类型和话题名保持不变，即使里面含有 `FoxRun`。可以重复运行，第二次不会再有改动。

场景和预制体不用改。Manager 能按旧名称读取 1.9 版保存的设置，Unity 之后会用新名称保存。

## 新旧名称对照

| 1.9 版 | 1.10 版 |
|---|---|
| `[FoxRun]`、`[FoxRunMessage]`、`[FoxRunField]` | `[Terun]`、`[TerunMessage]`、`[TerunField]` |
| `[FoxService]` | `[TerunService]` |
| `FoxRunFlow`、`FoxRunPolicy`、`FoxRunEncoding`、`FoxRunStream<T>` 及其他 `FoxRun…` 类型 | `TerunFlow`、`TerunPolicy`、`TerunEncoding`、`TerunStream<T>`、`Terun…` |
| `FoxRun_Publish_name()`、`FoxRun_Apply_name()` | `Terun_Publish_name()`、`Terun_Apply_name()` |
| 诊断码 `FOXRUN…`、`FOXSERVICE…` | `TERUN…`、`TERUNSERVICE…` |
| 编译宏 `UNITY2FOXGLOVE_FOXRUN_…` | `TERUN_…` |
| 文件 `*_FoxRun.g.cs`、`Assets/Generated/FoxRun`、`Assets/FoxRun_link.xml` | `*_Terun.g.cs`、`Assets/Generated/Terun`、`Assets/Terun_link.xml` |
| 包 `dev.unity2foxglove.foxrun.ros2.interfaces` | `dev.terun.ros2.interfaces` |
| ROS 2 包 `unity2foxglove_foxrun_interfaces_v1` | `terun_interfaces_v1` |
| Foxglove 面板 `FoxRun Publish` | `Terun Publish` |

你在自己代码里直接写的类型移到了 `Terun` 命名空间：各个特性、`TerunEncoding`、`TerunFlow`、`TerunPolicy`、投递选项，以及 `TerunStream` 和它的选项。用到它们的文件要加 `using Terun;`。其他类型的命名空间不变。

## 没有 Python 时

按上表手工替换，加上 `using Terun;`，并在打开 Unity 之前删除上表列出的生成文件。`ProjectSettings` 里的 `FoxRunRos2InterfacePackageSettings.asset` 改名为 `TerunRos2InterfacePackageSettings.asset`。

## 旧录制

1.9 版的 MCAP 文件在 1.10 版里仍可回放和打开。新录制使用新名称，1.9 版不认识这些名称。

## Foxglove 面板和布局

安装新扩展 `terun-publish-panel`，移除 `foxrun-publish-panel`。导出你的布局，交给工具处理，再导入改好的文件：

```bash
python foxrun_to_terun.py "你的项目路径" --layout layout.json --apply
```

## ROS 2

- 新旧接口不能互通。Unity 和所有使用生成接口的其他节点要同时升级。
- 如果你为自己的数据类型生成过接口，请删除旧接口包，重新生成，并用它重新构建 typesupport 和其他节点。
- 用旧接口录的 bag 里是旧类型名，新节点不能直接订阅。
- 写了旧节点名或旧话题名的 launch 重映射和 SROS 2 策略，要改成新名称。
