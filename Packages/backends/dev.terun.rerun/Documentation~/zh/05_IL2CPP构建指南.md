# IL2CPP 构建指南

## 前置条件

- Unity 6000.0 LTSC 或更高版本（开发环境为 6000.3.14f1 LTSC；兼容 6000.0.74f1 LTSC）
- 通过 Unity Hub 安装 Windows Build Support (IL2CPP)
- Cysharp `YetAnotherHttpHandler`，仅实时输出需要（Git 依赖，见前置条件）

## 构建

1. 打开 `Edit > Project Settings > Player`，把 `Scripting Backend` 设为 `IL2CPP`
2. 打开 `File > Build Profiles`，选择 `Windows` 平台
3. 把包含 `RerunManager` 的场景加入场景列表
4. 点击 `Build`，选择 `Assets` 以外的输出目录

## Player.log 位置

`%USERPROFILE%\AppData\LocalLow\<公司名>\<产品名>\Player.log`

## 常见问题

### asmdef / DLL 加载错误

- 确认 `Runtime/Plugins` 中所有 DLL 与 `Runtime/Unity.RerunSDK.asmdef` 的 references 一致
- 确认 `Runtime/link.xml` 保留了所有必需的 assembly

### IL2CPP stripping / missing method

- 每次构建都会用上包自带的 `Runtime/link.xml`，不需要复制
- 它也会保留实时输出用的 `YetAnotherHttpHandler`
- `Assets` 下自己的 `link.xml` 会与它同时生效

### Protobuf / Arrow 缺少方法

- Google.Protobuf 和 Apache.Arrow 需要反射支持
- 两者都由包内的 `link.xml` 保留

### RRD footer verify 失败

- SDK 在停止录制时写入 footer，请先正常退出 Player 再验证
- 被强制结束的 Player 留下的文件没有 footer，仍可在 Rerun Viewer 中打开
